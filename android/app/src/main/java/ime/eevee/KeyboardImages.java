package ime.eevee;

import android.graphics.Bitmap;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** An ordered draft owned by one IME editor. No URIs, disk cache or cross-editor history. */
final class KeyboardImages {
    static final int MAX = AiProfile.MAX_IMAGES;
    private final ArrayList<Item> items = new ArrayList<>(MAX);
    private int selected;

    static final class Item {
        final Bitmap bitmap;
        final boolean gallery;
        private Boolean soft;

        Item(Bitmap bitmap, boolean gallery) {
            this.bitmap = bitmap;
            this.gallery = gallery;
        }

        boolean soft() {
            if (soft == null) soft = ScreenFrame.lacksDetail(bitmap);
            return soft;
        }
    }

    // Keep a single phone screenshot at its original resolution. Bound each additional batch
    // before decoding it, without repeatedly resampling images that are already in the draft.
    static double scaleFor(int width, int height, int totalCount) {
        double scale = ScreenFrame.scaleFor(width, height);
        if (totalCount <= 1) return scale;
        double pixels = Math.min(2_400_000, 10_800_000 / totalCount);
        return Math.min(scale, Math.sqrt(pixels / ((double) width * height)));
    }

    int size() { return items.size(); }
    boolean empty() { return items.isEmpty(); }
    int selected() { return selected; }
    Item get(int index) { return items.get(index); }

    void append(List<Bitmap> batch, boolean gallery) {
        if (batch.isEmpty() || batch.size() > MAX - size()) throw new IllegalArgumentException();
        for (Bitmap image : batch) {
            if (image == null || image.isRecycled()) throw new IllegalArgumentException();
        }
        int first = size();
        int total = first + batch.size();
        ArrayList<Item> added = new ArrayList<>(batch.size());
        for (Bitmap image : batch) {
            // Gallery images were sampled by SelectedImage. Live captures start at display size.
            double scale = gallery ? 1 : scaleFor(image.getWidth(), image.getHeight(), total);
            if (scale < 1) {
                Bitmap smaller = Bitmap.createScaledBitmap(image, Math.max(1, (int) (image.getWidth() * scale)),
                        Math.max(1, (int) (image.getHeight() * scale)), true);
                if (smaller != image) image.recycle();
                image = smaller;
            }
            added.add(new Item(image, gallery));
        }
        items.addAll(added);
        selected = first;
    }

    void select(int index) {
        if (index >= 0 && index < size()) selected = index;
    }

    void move(int from, int to) {
        if (from < 0 || to < 0 || from >= size() || to >= size()) return;
        items.add(to, items.remove(from));
        selected = to;
    }

    void removeSelected() {
        if (!empty()) items.remove(selected);
        selected = Math.max(0, Math.min(selected, size() - 1));
    }

    // Only release references here. The preview or an in-flight encoder can still own the pixels.
    void clear() {
        items.clear();
        selected = 0;
    }

    List<Bitmap> snapshot() {
        List<Bitmap> ordered = new ArrayList<>(size());
        for (Item item : items) ordered.add(item.bitmap);
        return Collections.unmodifiableList(ordered);
    }

    static void discardUnpublished(List<Bitmap> batch) {
        if (batch != null) for (Bitmap bitmap : batch) {
            if (bitmap != null && !bitmap.isRecycled()) bitmap.recycle();
        }
    }
}
