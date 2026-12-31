package ime.eevee;

import android.content.ContentResolver;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.ColorSpace;
import android.graphics.ImageDecoder;
import android.graphics.LinearGradient;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Shader;
import android.media.ExifInterface;
import android.net.Uri;
import android.os.Build;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;

final class PhotoImages {
    private static final int EDGE = 2048, AREA = 2500000;

    // MediaStore can discard DATE_TAKEN while indexing a PNG without an embedded capture time.
    static void datePng(java.io.FileDescriptor fd) throws IOException {
        if (Build.VERSION.SDK_INT < 30) return;
        java.time.OffsetDateTime now=java.time.OffsetDateTime.now();
        String time=now.format(java.time.format.DateTimeFormatter.ofPattern("uuuu:MM:dd HH:mm:ss",java.util.Locale.ROOT));
        String offset=now.format(java.time.format.DateTimeFormatter.ofPattern("xxx",java.util.Locale.ROOT));
        ExifInterface exif=new ExifInterface(fd);
        exif.setAttribute(ExifInterface.TAG_DATETIME_ORIGINAL,time);
        exif.setAttribute(ExifInterface.TAG_OFFSET_TIME_ORIGINAL,offset);
        exif.saveAttributes();
    }

    static void requireDocument(Uri uri) throws IOException {
        if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) throw new IOException();
    }

    static InputStream open(ContentResolver resolver, Uri uri) throws IOException {
        requireDocument(uri);
        InputStream in = resolver.openInputStream(uri);
        if (in == null) throw new IOException();
        return in;
    }

    static double scale(int w, int h) throws IOException {
        if (w < 1 || h < 1 || w > 32768 || h > 32768 || (long) w * h > 160000000)
            throw new IOException();
        return Math.min(1, Math.min((double) EDGE / Math.max(w, h), Math.sqrt((double) AREA / (w * h))));
    }

    static Bitmap read(ContentResolver resolver, Uri uri) throws IOException {
        requireDocument(uri);
        if (Build.VERSION.SDK_INT >= 28) {
            // ImageDecoder uses the oriented dimensions and applies the full EXIF transform.
            return ImageDecoder.decodeBitmap(ImageDecoder.createSource(resolver, uri), (decoder, info, source) -> {
                int w = info.getSize().getWidth(), h = info.getSize().getHeight();
                double factor;
                try {
                    factor = scale(w, h);
                } catch (IOException badSize) {
                    throw new IllegalArgumentException(badSize);
                }
                decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
                decoder.setTargetColorSpace(ColorSpace.get(ColorSpace.Named.SRGB));
                decoder.setTargetSize(Math.max(1, (int) (w * factor)), Math.max(1, (int) (h * factor)));
            });
        }
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        try (InputStream in = open(resolver, uri)) {
            BitmapFactory.decodeStream(in, null, options);
        }
        double factor = scale(options.outWidth, options.outHeight);
        int orientation;
        try (InputStream in = open(resolver, uri)) {
            orientation = new ExifInterface(in).getAttributeInt(ExifInterface.TAG_ORIENTATION, 1);
        } catch (IOException noExif) {
            orientation = 1;
        }
        options.inJustDecodeBounds = false;
        options.inSampleSize = 1;
        options.inPreferredColorSpace = ColorSpace.get(ColorSpace.Named.SRGB);
        while (factor * options.inSampleSize < 1) options.inSampleSize *= 2;
        try (InputStream in = open(resolver, uri)) {
            Bitmap image = BitmapFactory.decodeStream(in, null, options);
            if (image == null || scale(image.getWidth(), image.getHeight()) < 1) throw new IOException();
            return orient(image, orientation);
        }
    }

    static Bitmap orient(Bitmap image, int exif) {
        Matrix matrix = new Matrix();
        switch (exif) {
            case ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> matrix.setScale(-1, 1);
            case ExifInterface.ORIENTATION_ROTATE_180 -> matrix.setRotate(180);
            case ExifInterface.ORIENTATION_FLIP_VERTICAL -> matrix.setScale(1, -1);
            case ExifInterface.ORIENTATION_TRANSPOSE -> {
                matrix.setRotate(90);
                matrix.postScale(-1, 1);
            }
            case ExifInterface.ORIENTATION_ROTATE_90 -> matrix.setRotate(90);
            case ExifInterface.ORIENTATION_TRANSVERSE -> {
                matrix.setRotate(-90);
                matrix.postScale(-1, 1);
            }
            case ExifInterface.ORIENTATION_ROTATE_270 -> matrix.setRotate(-90);
            default -> { return image; }
        }
        return Bitmap.createBitmap(image, 0, 0, image.getWidth(), image.getHeight(), matrix, false);
    }

    static void save(ContentResolver resolver, Uri uri, Bitmap image) throws IOException {
        requireDocument(uri);
        try (OutputStream out = resolver.openOutputStream(uri, "wt")) {
            if (out == null || !image.compress(Bitmap.CompressFormat.PNG, 100, out)) throw new IOException();
        }
    }

    /** A local swatch scene, with warm sails against cool sea and neutral highlights. */
    static Bitmap sample() {
        Bitmap image = Bitmap.createBitmap(900, 540, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(image);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        p.setShader(new LinearGradient(0, 0, 0, 315, 0xff8ed8f2, 0xfffff2c2, Shader.TileMode.CLAMP));
        canvas.drawRect(0, 0, 900, 320, p);
        p.setShader(null);
        p.setColor(0xffffb53d);
        canvas.drawCircle(680, 148, 83, p);
        p.setColor(0xff559a77);
        canvas.drawCircle(58, 472, 280, p);
        p.setColor(0xff276863);
        canvas.drawCircle(864, 460, 234, p);
        p.setShader(new LinearGradient(0, 315, 0, 540, 0xff64d6ca, 0xff22628d, Shader.TileMode.CLAMP));
        canvas.drawRect(0, 315, 900, 540, p);
        p.setShader(null);
        p.setStrokeCap(Paint.Cap.ROUND);
        p.setStrokeWidth(7);
        for (int i = 0; i < 16; i++) {
            p.setColor(i % 3 == 0 ? 0xbbfff1ae : 0x99e6ffff);
            int x = (i * 217 + 75) % 810, y = 335 + i * 12;
            canvas.drawLine(x, y, x + 45 + i * 5, y, p);
        }
        p.setColor(0xff2d3757);
        canvas.drawLine(430, 64, 430, 418, p);
        triangle(canvas, p, 0xffec3643, 417, 81, 211, 372, 417, 372);
        triangle(canvas, p, 0xfffffcf2, 444, 129, 444, 372, 591, 372);
        triangle(canvas, p, 0xfff36a34, 426, 58, 426, 102, 343, 78);
        p.setColor(0xff2d3757);
        canvas.drawArc(192, 332, 621, 450, 0, 180, true, p);
        p.setColor(0xfff2504d);
        canvas.drawRoundRect(180, 386, 632, 402, 8, 8, p);
        return image;
    }

    private static void triangle(Canvas canvas, Paint p, int color, int x, int y, int u, int v, int a, int b) {
        Path path = new Path();
        path.moveTo(x, y);
        path.lineTo(u, v);
        path.lineTo(a, b);
        path.close();
        p.setColor(color);
        canvas.drawPath(path, p);
    }
}
