package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.os.Handler;
import android.os.Looper;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Future;
import ime.eevee.StickerStore.Item;

/** One editor, one in-keyboard gallery. An editor switch revokes every pending UI callback. */
final class StickerSession {
    enum Tab { LOCAL, ONLINE, CUSTOM, SAVED, RECENT, EMOJI }
    static final int[] COLORS = {0xff282337, 0xffac2353, 0xff1657c2, 0xffffffff, 0xffffd151};
    static final int MAX_TEXT = 30;
    final String spelling;
    final boolean chinese, shift;
    final int symbols;
    final KeyboardService ime;
    private final StickerStore store;
    private final ExecutorService disk, network;
    private final Handler main = new Handler(Looper.getMainLooper());
    private Future<?> work, writing;
    private int version, request;
    private final Set<String> seen = new HashSet<>();
    Tab tab = Tab.LOCAL;
    List<Item> items = Collections.emptyList();
    int page, offset;
    String topic, status = "";
    boolean fetching, creating, favorite, saving, inserting, aiBusy;
    boolean confirmingRemoval, savedCustom;
    Item original, preview;
    String caption = "", edit;
    String[] lines;
    boolean top;
    int size = 1, color;

    StickerSession(KeyboardService ime, String topic, String spelling, boolean chinese, boolean shift,
                   int symbols, ExecutorService disk, ExecutorService network) {
        this.ime = ime;
        this.topic = topic;
        this.spelling = spelling;
        this.chinese = chinese;
        this.shift = shift;
        this.symbols = symbols;
        this.disk = disk;
        this.network = network;
        store = new StickerStore(ime.getApplicationContext());
    }

    private void redraw() { ime.refreshStickers(this); }

    private void note(String text) {
        if (ime.currentStickers(this)) Toast.makeText(ime, text, Toast.LENGTH_SHORT).show();
    }

    void cancel() {
        version++;
        request++;
        if (work != null) work.cancel(true);
        if (writing != null) writing.cancel(true);
        fetching = creating = aiBusy = saving = inserting = false;
    }

    void back() {
        if (confirmingRemoval) {
            confirmingRemoval = false;
            redraw();
        } else if (edit != null) {
            finishEdit(false);
        } else if (original != null) {
            cancel();
            original = preview = null;
            if (tab == Tab.SAVED || tab == Tab.CUSTOM) {
                items = Collections.emptyList();
                load();
            }
            else redraw();
        } else {
            ime.closeStickers(this, false);
        }
    }

    static List<Item> local(String tag) throws IOException {
        List<Item> result = new ArrayList<>(6);
        for (int i = 0; i < 6 && !Thread.currentThread().isInterrupted(); i++) {
            Bitmap art = StickerArt.reaction(tag, i);
            try { result.add(StickerStore.decode(StickerArt.png(art))); }
            finally { art.recycle(); }
        }
        return result;
    }

    void open(Tab source, String tag) {
        if (!StickerTopics.valid(tag) || original != null || !ime.currentStickers(this)) return;
        cancel();
        topic = tag;
        tab = source;
        page = offset = 0;
        seen.clear();
        items = Collections.emptyList();
        if (source == Tab.EMOJI) {
            status = "";
            redraw();
            return;
        }
        load();
    }

    void next() {
        if (fetching) return;
        if (tab == Tab.ONLINE) load();
        else {
            offset = offset + 6 >= items.size() ? 0 : offset + 6;
            redraw();
        }
    }

    private void load() {
        final int ticket = ++version, requested = page + 1;
        final Tab source = tab;
        final String tag = topic;
        final Set<String> exclude = new HashSet<>(seen);
        fetching = true;
        status = source == Tab.ONLINE ? "正在搜「" + tag + "」…" : "加载中…";
        redraw();
        work = (source == Tab.ONLINE ? network : disk).submit(() -> {
            List<Item> batch;
            try {
                switch (source) {
                    case ONLINE: batch = store.search(tag, requested, exclude); break;
                    case CUSTOM: batch = store.custom(); break;
                    case SAVED: batch = store.favorites(); break;
                    case RECENT: batch = store.recent(); break;
                    default: batch = local(tag);
                }
            } catch (IOException | RuntimeException | OutOfMemoryError failed) {
                batch = Collections.emptyList();
            }
            final List<Item> results = batch;
            main.post(() -> {
                if (ticket != version || !ime.currentStickers(this)) return;
                fetching = false;
                status = "";
                if (results.isEmpty()) {
                    if (source != Tab.ONLINE) items = Collections.emptyList();
                    if (source == Tab.ONLINE && items.isEmpty()) {
                        note("暂时没搜到图片，已显示本地表情");
                        open(Tab.LOCAL, tag);
                        return;
                    }
                    if (source == Tab.ONLINE) {
                        note("暂无更多图片，再点换一批从头查看");
                        page = 0;
                        seen.clear();
                    } else if (source == Tab.CUSTOM) status = "从相册选图，或给表情包配字后存到这里";
                    else if (source == Tab.SAVED) status = "还没有收藏，点开表情后可收藏";
                    else if (source == Tab.RECENT) status = "用过的表情会出现在这里";
                    else status = "加载失败，请重试";
                } else {
                    items = results;
                    page = requested;
                    for (Item image : items) seen.add(image.id);
                    if (offset >= items.size()) offset = 0;
                }
                redraw();
            });
        });
    }

    void choose(Item image) {
        if (original != null || !items.contains(image) || !ime.currentStickers(this)) return;
        cancel();
        if (StickerTopics.valid(image.topic)) topic = image.topic;
        original = image;
        caption = "";
        lines = StickerArt.suggestions(topic);
        top = false;
        size = 1;
        color = 0;
        compose("");
    }

    static Item render(Item source, String text, boolean above, int scale, int ink) throws IOException {
        if (text.isEmpty()) return source;
        Bitmap full = BitmapFactory.decodeByteArray(source.bytes, 0, source.bytes.length);
        if (full == null) throw new IOException();
        try {
            Bitmap composed = StickerArt.caption(full, text, above, scale, ink);
            try { return StickerStore.decode(StickerArt.png(composed)); }
            finally { composed.recycle(); }
        } finally { full.recycle(); }
    }

    void compose(String text) {
        if (saving || inserting || confirmingRemoval) return;
        if (work != null) work.cancel(true);
        final int ticket = ++version, scale = size, ink = COLORS[color];
        final boolean above = top;
        final Item source = original;
        caption = text.trim();
        final String value = caption;
        creating = true;
        savedCustom = confirmingRemoval = false;
        favorite = false;
        preview = null;
        redraw();
        work = disk.submit(() -> {
            try {
                Item result = render(source, value, above, scale, ink);
                boolean saved = store.isFavorite(result);
                main.post(() -> {
                    if (ticket != version || !ime.currentStickers(this)) return;
                    creating = false;
                    preview = result;
                    favorite = saved;
                    redraw();
                });
            } catch (IOException | RuntimeException | OutOfMemoryError error) {
                main.post(() -> {
                    if (ticket != version || !ime.currentStickers(this)) return;
                    creating = false;
                    if (!value.isEmpty()) compose("");
                    else redraw();
                    note("制图失败，请换一张图片");
                });
            }
        });
    }

    void style(int option) {
        if (saving || inserting) return;
        if (option == 0) top = !top;
        else if (option == 1) size = (size + 1) % 3;
        else color = (color + 1) % COLORS.length;
        compose(caption.isEmpty() ? lines[0] : caption);
    }

    void startEdit() {
        if (saving || inserting) return;
        edit = caption;
        ime.editStickerText(this);
    }

    void type(String text) {
        if (edit.codePointCount(0, edit.length()) + text.codePointCount(0, text.length()) <= MAX_TEXT) edit += text;
        else note("配字最多 30 个字");
    }

    void finishEdit(boolean apply) {
        if (edit == null) return;
        ime.finishStickerText(this, apply);
        String value = edit;
        edit = null;
        if (apply) compose(value);
        else redraw();
    }

    void writeCaptions() {
        final int ticket = ++request;
        if (aiBusy) {
            writing.cancel(true);
            writing = null;
            aiBusy = false;
            redraw();
            return;
        }
        AiProfile model = AiClient.current(ime);
        if (model == null) {
            note("请先在伊布小屋设置 AI，当前可用本地配字");
            return;
        }
        final String tag = topic;
        final Item source = original;
        aiBusy = true;
        redraw();
        writing = network.submit(() -> {
            String[] choices;
            try {
                choices = StickerTopics.captions(AiClient.discuss(ime.getApplicationContext(),
                        StickerTopics.prompt(tag), model, Collections.emptyList()));
            } catch (IOException | RuntimeException | OutOfMemoryError unavailable) {
                choices = new String[0];
            }
            if (Thread.currentThread().isInterrupted()) return;
            final String[] result = choices;
            main.post(() -> {
                if (ticket != request || !ime.currentStickers(this) || !aiBusy || original != source) return;
                aiBusy = false;
                if (result.length == 3) lines = result;
                else note("未生成三条配字，已保留原有选项");
                redraw();
            });
        });
    }

    void toggle() {
        if (saving || inserting || preview == null) return;
        final Item image = preview;
        final String tag = topic;
        final int ticket = version;
        saving = true;
        redraw();
        disk.execute(() -> {
            boolean saved = store.toggle(image, tag);
            main.post(() -> {
                if (ticket != version || !ime.currentStickers(this)) return;
                saving = false;
                if (saved == favorite) note(saved ? "取消收藏失败" : "收藏失败，请检查空间或清理收藏");
                favorite = saved;
                redraw();
            });
        });
    }

    boolean removable() {
        return tab == Tab.CUSTOM && original != null && preview == original;
    }

    void changeCustom() {
        if (saving || inserting || preview == null || !ime.currentStickers(this)) return;
        final boolean removing = removable();
        if (removing && !confirmingRemoval) {
            confirmingRemoval = true;
            redraw();
            return;
        }
        final Item image = preview;
        final String tag = topic;
        final int ticket = version;
        confirmingRemoval = false;
        saving = true;
        redraw();
        disk.execute(() -> {
            boolean changed = removing ? store.removeCustom(image) : store.saveCustom(image, tag);
            main.post(() -> {
                if (!ime.currentStickers(this) || ticket != version) return;
                saving = false;
                if (!changed) {
                    note(removing ? "未能移除这张表情" : "未能保存，请检查空间或清理自定义表情");
                } else if (removing) {
                    back();
                    return;
                } else {
                    savedCustom = true;
                    note("已存到自定义表情");
                }
                redraw();
            });
        });
    }

    void insert() {
        if (saving || inserting || preview == null || !ime.currentStickers(this) || !ime.isInputViewShown()) return;
        inserting = true;
        redraw();
        final int ticket = version;
        Item image = preview;
        String tag = topic;
        work = disk.submit(() -> {
            StickerDelivery.Prepared file = StickerDelivery.prepare(ime, image.bytes, image.mime);
            main.post(() -> {
                if (ticket != version || !ime.currentStickers(this) || !ime.isInputViewShown()) {
                    if (file.uri != null) StickerProvider.discard(ime, file.uri);
                    return;
                }
                inserting = false;
                StickerDelivery.Result result = file.insert(ime, ime.getCurrentInputConnection(),
                        ime.getCurrentInputEditorInfo());
                note(result.message);
                if (result.success) {
                    disk.execute(() -> store.remember(image, tag));
                    ime.closeStickers(this, true);
                } else redraw();
            });
        });
    }
}
