package ime.eevee;

import android.content.ContentResolver;
import android.content.ContentUris;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.util.Base64;
import android.content.ContentValues;
import android.content.Context;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.os.ParcelFileDescriptor;
import android.provider.MediaStore;

import java.io.Closeable;
import java.io.File;
import java.io.IOException;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Only a native camera operation can create a new file. Guest code never gets paths or URIs. */
final class CameraFiles implements Closeable {
    static final boolean PUBLIC = Build.VERSION.SDK_INT >= 29;
    static final String ALBUM = "DCIM/EEVEE";
    private final ContentResolver resolver;
    private Uri uri;
    private File file;
    private boolean published;
    final String name;
    final ParcelFileDescriptor descriptor;

    CameraFiles(Context app, String ext) throws IOException {
        resolver = app.getContentResolver();
        name = "EEVEE_" + System.currentTimeMillis() + "." + ext;
        boolean video = "mp4".equals(ext);
        String kind = video ? Environment.DIRECTORY_MOVIES : Environment.DIRECTORY_PICTURES;
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                ContentValues row = new ContentValues();
                row.put(MediaStore.MediaColumns.DISPLAY_NAME,name);
                row.put(MediaStore.MediaColumns.MIME_TYPE,switch (ext) {
                    case "mp4" -> "video/mp4";
                    case "png" -> "image/png";
                    case "dng" -> "image/x-adobe-dng";
                    default -> "image/jpeg";
                });
                row.put(MediaStore.MediaColumns.DATE_TAKEN,System.currentTimeMillis());
                row.put(MediaStore.MediaColumns.RELATIVE_PATH,video ? kind+"/EEVEE" : ALBUM);
                row.put(MediaStore.MediaColumns.IS_PENDING,1);
                uri = resolver.insert(video ? MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
                        : MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY), row);
                if (uri == null) throw new IOException("无法创建相册文件");
                descriptor = resolver.openFileDescriptor(uri,"rw");
            } else {
                File dir = app.getExternalFilesDir(kind);
                if (dir == null) throw new IOException("存储不可用");
                file = new File(dir,name);
                descriptor = ParcelFileDescriptor.open(file,ParcelFileDescriptor.MODE_CREATE |
                        ParcelFileDescriptor.MODE_READ_WRITE | ParcelFileDescriptor.MODE_TRUNCATE);
            }
            if (descriptor==null) throw new IOException("无法写入");
        } catch (IOException | RuntimeException e) { discard(); throw e; }
    }

    OutputStream stream() throws IOException {
        return new ParcelFileDescriptor.AutoCloseOutputStream(ParcelFileDescriptor.dup(descriptor.getFileDescriptor()));
    }

    void publish() throws IOException {
        long length=descriptor.getStatSize();
        descriptor.close();
        if (length==0) throw new IOException("文件为空");
        if (Build.VERSION.SDK_INT>=29 && uri!=null) {
            ContentValues row = new ContentValues();
            row.put(MediaStore.MediaColumns.IS_PENDING,0);
            if (resolver.update(uri,row,null,null)<1) throw new IOException("保存未完成");
            try (Cursor cursor = resolver.query(uri, new String[]{MediaStore.MediaColumns.IS_PENDING},
                    null, null, null); ParcelFileDescriptor check = resolver.openFileDescriptor(uri,"r")) {
                if (cursor==null || !cursor.moveToFirst() || cursor.getInt(0)!=0 ||
                        check==null || check.getStatSize()<=0) throw new IOException("相册未收到完整文件");
            }
        } else if (file==null || file.length()==0) throw new IOException("文件没有写入");
        published = true;
    }

    static final int MAX_BASE64 = 8 * 1024 * 1024;
    // Decode and re-encode only the pixels. Never accept a guest path, encoded metadata or arbitrary bytes.
    static String saveCanvas(Context context, String data) throws IOException {
        if (data.isEmpty() || data.length()>MAX_BASE64) throw new IOException("图片大小无效");
        byte[] bytes=Base64.decode(data,Base64.NO_WRAP);
        BitmapFactory.Options bounds=new BitmapFactory.Options();
        bounds.inJustDecodeBounds=true;
        BitmapFactory.decodeByteArray(bytes,0,bytes.length,bounds);
        if (!"image/png".equals(bounds.outMimeType) || bounds.outWidth<=0 || bounds.outHeight<=0
                || bounds.outWidth>8192 || bounds.outHeight>8192
                || (long)bounds.outWidth*bounds.outHeight>8_388_608L) throw new IOException("无效的画布");
        Bitmap bitmap=BitmapFactory.decodeByteArray(bytes,0,bytes.length);
        if (bitmap==null) throw new IOException("无法读取画面");
        try (CameraFiles photo=new CameraFiles(context,"png")) {
            photo.writePng(bitmap);
            if (Build.VERSION.SDK_INT>=30) {
                try (ParcelFileDescriptor fd=photo.resolver.openFileDescriptor(photo.uri,"rw")) {
                    if (fd!=null) PhotoImages.datePng(fd.getFileDescriptor());
                } catch (IOException | RuntimeException unsupported) {
                    // Some vendor codecs cannot tag PNG. Restore clean pixels if tagging was interrupted.
                    photo.writePng(bitmap);
                }
            }
            photo.publish();
            return photo.name;
        } finally { bitmap.recycle(); }
    }

    private void writePng(Bitmap bitmap) throws IOException {
        try (OutputStream out=uri==null ? stream() : resolver.openOutputStream(uri,"wt")) {
            if (out==null || !bitmap.compress(Bitmap.CompressFormat.PNG,100,out)) throw new IOException("图片编码失败");
        }
    }

    record Photo(Uri uri, String name, String directory) {
        Bitmap preview(Context app) throws IOException {
            if (Build.VERSION.SDK_INT>=29)
                return app.getContentResolver().loadThumbnail(uri,new android.util.Size(1280,1280),null);
            BitmapFactory.Options opts=new BitmapFactory.Options();
            opts.inJustDecodeBounds=true;
            BitmapFactory.decodeFile(uri.getPath(),opts);
            opts.inSampleSize=1;
            while (Math.max(opts.outWidth,opts.outHeight)/opts.inSampleSize>1600) opts.inSampleSize*=2;
            opts.inJustDecodeBounds=false;
            return BitmapFactory.decodeFile(uri.getPath(),opts);
        }
    }

    // Only the native viewer sees these records. No broad read permission and no data sent to the work.
    static List<Photo> recent(Context app) {
        ArrayList<Photo> photos=new ArrayList<>();
        if (Build.VERSION.SDK_INT>=29) {
            Uri images=MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY);
            String[] fields={MediaStore.Images.Media._ID,MediaStore.MediaColumns.DISPLAY_NAME,
                    MediaStore.MediaColumns.RELATIVE_PATH};
            String where="is_pending=0 AND owner_package_name=? AND relative_path IN (?,?) " +
                    "AND _display_name LIKE 'EEVEE_%' AND mime_type IN ('image/jpeg','image/png')";
            try (Cursor rows=app.getContentResolver().query(images,fields,where,
                    new String[]{app.getPackageName(),ALBUM+"/","Pictures/EEVEE/"},"date_added DESC, _id DESC")) {
                if (rows==null) throw new IllegalStateException("相册暂不可用");
                while (photos.size()<100 && rows.moveToNext())
                    photos.add(new Photo(ContentUris.withAppendedId(images,rows.getLong(0)),rows.getString(1),rows.getString(2)));
            }
        } else {
            File dir=app.getExternalFilesDir(Environment.DIRECTORY_PICTURES);
            File[] files=dir==null ? null : dir.listFiles(f -> f.getName().matches("EEVEE_[0-9]+[.](jpg|png)"));
            if (files!=null) {
                Arrays.sort(files,(a,b)->Long.compare(b.lastModified(),a.lastModified()));
                for (File f : files) {
                    if (photos.size()>=100) break;
                    photos.add(new Photo(Uri.fromFile(f),f.getName(),"伊布专属目录/"));
                }
            }
        }
        return photos;
    }

    private void discard() {
        try {
            if (uri!=null) resolver.delete(uri,null,null);
            if (file!=null && !file.delete()) file.deleteOnExit();
        } catch (RuntimeException ignored) { }
    }

    @Override public void close() {
        try { descriptor.close(); } catch (IOException ignored) { }
        if (!published) discard();
    }
}
