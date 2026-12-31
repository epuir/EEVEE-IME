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
    static final String PARENT = "versionParent";
    private static final String EDIT = "terminalEdit", BASE = "terminalBase";
    private static final String OUTPUT = "terminalOutput", NOTE = "terminalNote";
    final int kind;
    final String title, baseId;
    private final String source;
    private final TaskRevision revision;

    static Intent open(Context c, String draft) {
        return new Intent(c, TerminalActivity.class).putExtra(DRAFT, draft)
                .addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP);
    }

    @SuppressWarnings("deprecation")
    private static void edit(Activity ui, int kind, String source, String draft,String baseId) {
        Intent intent = new Intent(ui, TerminalActivity.class).putExtra(DRAFT, draft)
                .putExtra(EDIT, kind).putExtra(PARENT,baseId);
        ProgramTransfer.put(ui, intent, BASE, source);
        ui.startActivityForResult(intent, kind);
    }

    static void editCode(Activity ui, String source, String draft) {
        editCode(ui,source,draft,null);
    }

    static void editCode(Activity ui,String source,String draft,String baseId) {
        edit(ui, EDIT_CODE, source, draft,baseId);
    }

    static void editMini(Activity ui, String source, String draft) {
        edit(ui, EDIT_MINI, source, draft,null);
    }

    static void editFilter(Activity ui, FilterDesign base, String draft) {
        edit(ui, EDIT_FILTER, base.encode(), draft,null);
    }

    static String output(Intent data) { return data == null ? null : data.getStringExtra(OUTPUT); }
    static Intent forDelivery(Context app, Intent result) {
        String field = result.hasExtra("version") ? "version" : OUTPUT;
        return ProgramTransfer.put(app, result, field, result.getStringExtra(field));
    }

    static String takeOutput(Context app, Intent data) {
        return ProgramTransfer.take(app, data, OUTPUT);
    }

    static void forget(Context app, Intent intent) {
        ProgramTransfer.forget(app, intent, BASE);
        android.os.Bundle revision = intent.getBundleExtra("revision");
        ProgramTransfer.forget(app, revision, "base");
        ProgramTransfer.forget(app, revision, "pairs");
    }

    static String note(Intent data) {
        String note = data == null ? null : data.getStringExtra(NOTE);
        return note == null ? "" : note;
    }

    static Intent result(String output, String note) {
        return new Intent().putExtra(OUTPUT, output).putExtra(NOTE, note);
    }

    static TerminalCompose from(Intent intent) throws IOException {
        return from(null, intent);
    }

    static TerminalCompose from(Context app, Intent intent) throws IOException {
        if (!intent.hasExtra(EDIT) && !intent.hasExtra("revision")) return null;
        return new TerminalCompose(app, intent);
    }

    private TerminalCompose(Context app, Intent intent) throws IOException {
        kind = intent.getIntExtra(EDIT, 0);
        baseId = kind==EDIT_CODE ? intent.getStringExtra(PARENT) : null;
        source = ProgramTransfer.get(app, intent, BASE);
        revision = TaskRevision.from(app, intent);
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
            case EDIT_MINI, EDIT_FILTER -> ProjectEngine.create(app,kind == EDIT_MINI
                    ? AiProfile.Purpose.MINI : AiProfile.Purpose.FILTER,request,source,profile,
                    java.util.Collections.emptyList()).forOwner(request);
            default -> throw new IOException("未知的修改请求");
        };
    }
}
