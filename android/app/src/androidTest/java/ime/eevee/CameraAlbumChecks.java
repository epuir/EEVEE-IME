package ime.eevee;

import android.content.ContentValues;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.net.Uri;
import android.os.Build;
import android.provider.MediaStore;
import android.util.Base64;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.List;

/** Explicit emulator check (-e cameraDemo album). Only creates and removes its own synthetic files. */
final class CameraAlbumChecks {
    static void run(Context app) throws Exception {
        if (Build.VERSION.SDK_INT < 29) throw new AssertionError("MediaStore test requires Android 10+");
        Bitmap frame=Bitmap.createBitmap(53,37,Bitmap.Config.ARGB_8888);
        frame.eraseColor(0xff112266);
        frame.setPixel(2,12,0xffcc8899);
        ByteArrayOutputStream encoded=new ByteArrayOutputStream();
        frame.compress(Bitmap.CompressFormat.PNG,100,encoded);
        String png=Base64.encodeToString(encoded.toByteArray(),Base64.NO_WRAP);
        try {
            CameraFiles.saveCanvas(app,"YWJj");
            throw new AssertionError("bad canvas accepted");
        } catch (IOException expected) { }
        try (CameraFiles empty=new CameraFiles(app,"png")) {
            try {
                empty.publish();
                throw new AssertionError("empty image published");
            } catch (IOException expected) { }
        }
        String oldName="EEVEE_legacy_"+System.nanoTime()+".jpg";
        ContentValues legacy=new ContentValues();
        legacy.put(MediaStore.MediaColumns.RELATIVE_PATH,"Pictures/EEVEE");
        legacy.put(MediaStore.MediaColumns.DISPLAY_NAME,oldName);
        legacy.put(MediaStore.MediaColumns.MIME_TYPE,"image/jpeg");
        legacy.put(MediaStore.MediaColumns.IS_PENDING,1);
        Uri images=MediaStore.Images.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY);
        Uri old=app.getContentResolver().insert(images,legacy);
        if (old==null) throw new AssertionError("legacy fixture");
        String saved=null;
        try {
            try (OutputStream out=app.getContentResolver().openOutputStream(old)) {
                if (out==null || !frame.compress(Bitmap.CompressFormat.JPEG,96,out)) throw new AssertionError("legacy encode");
            }
            if (CameraFiles.recent(app).stream().anyMatch(p->old.equals(p.uri()))) throw new AssertionError("pending visible");
            ContentValues ready=new ContentValues();
            ready.put(MediaStore.MediaColumns.IS_PENDING,0);
            app.getContentResolver().update(old,ready,null,null);
            saved=CameraFiles.saveCanvas(app,png);
            List<CameraFiles.Photo> photos=CameraFiles.recent(app);
            if (photos.stream().noneMatch(p->old.equals(p.uri()) && oldName.equals(p.name())))
                throw new AssertionError("missing older photo");
            String name=saved;
            CameraFiles.Photo found=photos.stream().filter(p->name.equals(p.name())).findFirst()
                    .orElseThrow(()->new AssertionError("missing new image"));
            if (!"DCIM/EEVEE/".equals(found.directory())) throw new AssertionError("wrong gallery directory");
            if (Build.VERSION.SDK_INT>=34) {
                try (android.database.Cursor row=app.getContentResolver().query(found.uri(),
                        new String[]{MediaStore.MediaColumns.DATE_TAKEN},null,null,null)) {
                    if (row==null || !row.moveToFirst() || row.getLong(0)<=0)
                        throw new AssertionError("canvas date missing");
                }
            }
            try (InputStream in=app.getContentResolver().openInputStream(found.uri())) {
                Bitmap actual=BitmapFactory.decodeStream(in);
                if (!frame.sameAs(actual)) throw new AssertionError("rendered pixels changed");
                actual.recycle();
            }
        } finally {
            app.getContentResolver().delete(old,null,null);
            if (saved!=null) app.getContentResolver().delete(images,"_display_name=? AND owner_package_name=? AND relative_path=?",
                    new String[]{saved,app.getPackageName(),"DCIM/EEVEE/"});
            frame.recycle();
        }
    }
}
