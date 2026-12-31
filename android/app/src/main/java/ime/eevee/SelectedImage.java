package ime.eevee;

import android.content.ContentResolver;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.ColorSpace;
import android.graphics.ImageDecoder;
import android.net.Uri;
import android.os.Build;

import java.io.IOException;
import java.io.InputStream;

/** Decode just the selected content URI. Only preview pixels, never the source file, go to AiClient. */
final class SelectedImage {
    static Bitmap read(ContentResolver resolver, Uri uri) throws IOException {
        return read(resolver, uri, 1);
    }

    static Bitmap read(ContentResolver resolver, Uri uri, int totalCount) throws IOException {
        return read(resolver, uri, totalCount, 0, 0);
    }

    static Bitmap read(ContentResolver resolver, Uri uri, int totalCount, int existing, int usedPixels)
            throws IOException {
        if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) throw new IOException();
        Bitmap image;
        if (Build.VERSION.SDK_INT >= 28) {
            image = ImageDecoder.decodeBitmap(ImageDecoder.createSource(resolver, uri), (decoder, info, source) -> {
                int width = info.getSize().getWidth(), height = info.getSize().getHeight();
                double scale = KeyboardImages.scaleFor(width, height, totalCount, existing, usedPixels);
                decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
                decoder.setTargetColorSpace(ColorSpace.get(ColorSpace.Named.SRGB));
                decoder.setTargetSize(Math.max(1, (int) (width * scale)), Math.max(1, (int) (height * scale)));
            });
        } else {
            BitmapFactory.Options options = new BitmapFactory.Options();
            options.inJustDecodeBounds = true;
            try (InputStream stream = resolver.openInputStream(uri)) {
                BitmapFactory.decodeStream(stream, null, options);
            }
            if (options.outWidth <= 0 || options.outHeight <= 0) throw new IOException();
            double scale = KeyboardImages.scaleFor(options.outWidth, options.outHeight, totalCount, existing, usedPixels);
            options.inJustDecodeBounds = false;
            options.inPreferredColorSpace = ColorSpace.get(ColorSpace.Named.SRGB);
            options.inSampleSize = 1;
            while (options.inSampleSize * scale < 1) options.inSampleSize *= 2;
            try (InputStream stream = resolver.openInputStream(uri)) {
                image = BitmapFactory.decodeStream(stream, null, options);
            }
        }
        if (image == null) throw new IOException();
        if (!image.hasAlpha()) return image;
        // JPEG has no transparency. Flatten now so the preview has exactly the same background.
        try {
            Bitmap opaque = Bitmap.createBitmap(image.getWidth(), image.getHeight(), Bitmap.Config.ARGB_8888);
            Canvas canvas = new Canvas(opaque);
            canvas.drawColor(Color.WHITE);
            canvas.drawBitmap(image, 0, 0, null);
            return opaque;
        } finally {
            image.recycle();
        }
    }
}
