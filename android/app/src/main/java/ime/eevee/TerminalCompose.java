package ime.eevee;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;

import java.io.IOException;
import java.util.function.Consumer;

/** Private, draft-only handoffs between the terminal and the original editor. */
final class TerminalCompose {
    static final int EDIT_CODE = 381, EDIT_MINI = 382, EDIT_FILTER = 383;
    static final String DRAFT = "terminalDraft";
    private static final String EDIT = "terminalEdit", BASE = "terminalBase";
    private static final String OUTPUT = "terminalOutput", NOTE = "terminalNote";
    final int kind;
    final String title;
    private final String source;
    private final TaskRevision revision;

    static Intent open(Context c, String draft) {
        return new Intent(c, TerminalActivity.class).putExtra(DRAFT, draft)
                .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP);
    }

    @SuppressWarnings("deprecation")
    private static void edit(Activity ui, int kind, String source, String draft) {
        Intent intent = new Intent(ui, TerminalActivity.class).putExtra(DRAFT, draft)
                .putExtra(EDIT, kind).putExtra(BASE, source);
        ui.startActivityForResult(intent, kind);
    }

    static void editCode(Activity ui, String source, String draft) {
        edit(ui, EDIT_CODE, source, draft);
    }

    static void editMini(Activity ui, String source, String draft) {
        edit(ui, EDIT_MINI, source, draft);
    }

    static void editFilter(Activity ui, FilterDesign base, String draft) {
        edit(ui, EDIT_FILTER, base.encode(), draft);
    }

    static String output(Intent data) { return data == null ? null : data.getStringExtra(OUTPUT); }
    static String note(Intent data) {
        String note = data == null ? null : data.getStringExtra(NOTE);
        return note == null ? "" : note;
    }

    static Intent result(String output, String note) {
        return new Intent().putExtra(OUTPUT, output).putExtra(NOTE, note);
    }

    static TerminalCompose from(Intent intent) throws IOException {
        if (!intent.hasExtra(EDIT) && !intent.hasExtra("revision")) return null;
        return new TerminalCompose(intent);
    }

    private TerminalCompose(Intent intent) throws IOException {
        kind = intent.getIntExtra(EDIT, 0);
        source = intent.getStringExtra(BASE);
        revision = TaskRevision.from(intent);
        if (intent.hasExtra("revision")) {
            if (revision == null || kind != 0) throw new IOException("修改记录已失效");
            title = revision.title();
            return;
        }
        if (source == null || source.isEmpty()) throw new IOException("原作品已失效");
        title = switch (kind) {
            case EDIT_CODE -> CodeBook.title(CodeBook.parse(source, false));
            case EDIT_MINI -> MiniSpec.parse(source).title;
            case EDIT_FILTER -> FilterDesign.parse(source).title;
            default -> throw new IOException("未知的修改请求");
        };
    }

    boolean offline() { return revision != null && revision.offline(); }

    String disclosure() {
        return switch (kind) {
            case EDIT_CODE -> "当前作品的完整源码";
            case EDIT_MINI -> "小应用设计（含初始文字）";
            case EDIT_FILTER -> "当前滤镜配方";
            default -> revision.disclosure();
        };
    }

    Intent generate(Context app, String request, AiProfile profile, Consumer<Integer> progress) throws IOException {
        if (revision != null) return revision.generate(app, request, profile);
        return switch (kind) {
            case EDIT_CODE -> result(AiClient.code(app, request, source, profile, progress), "");
            case EDIT_MINI -> {
                MiniSpec base = MiniSpec.parse(source);
                yield result(AiClient.mini(app, request, base.kind, base, profile).source, "");
            }
            case EDIT_FILTER -> {
                FilterCompatibility filter = AiClient.filter(app, request, profile,
                        FilterDesign.parse(source), VisualCapabilities.capture(app));
                yield result(filter.design.encode(), filter.note);
            }
            default -> throw new IOException("未知的修改请求");
        };
    }
}
