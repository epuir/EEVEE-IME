package ime.eevee;

import android.content.Intent;
import android.widget.Toast;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;

/** A finished draft. Never persist an Intent, the originating editor or its AI context. */
final class GenerationResult {
    private enum Format { CODE, MINI, FILTER, TASK }

    private final Format format;
    private final String source, title, note;
    // DiscussionActivity verifies this against the active model. Only the live handoff
    // may carry it. A draft read back from disk opens independently of the conversation.
    private final String discussionScope;

    private GenerationResult(Format format, String source, String title, String note, String discussionScope) {
        this.format = format;
        this.source = source;
        this.title = title;
        this.note = note;
        this.discussionScope = discussionScope;
    }

    String title() { return title; }

    GenerationResult forDiscussion(AiProfile profile) {
        return format == Format.TASK
                ? new GenerationResult(format,source,title,note,TaskRevision.scope(profile)) : this;
    }

    String codeSource() throws IOException {
        if (format != Format.CODE) throw invalid();
        return source;
    }
    TaskBook.Entry taskEntry() throws IOException {
        if (format != Format.TASK) throw invalid();
        return readTask(source);
    }

    static GenerationResult code(String html) throws IOException {
        String source = CodeBook.parse(html, true);
        return new GenerationResult(Format.CODE, source, CodeBook.title(source), "", null);
    }

    static GenerationResult mini(MiniSpec spec) {
        return new GenerationResult(Format.MINI, spec.source, spec.title, "", null);
    }

    static GenerationResult filter(FilterDesign recipe, String note) {
        return new GenerationResult(Format.FILTER, recipe.encode(), recipe.title, note, null);
    }

    static GenerationResult task(TaskBook.Entry entry) {
        return new GenerationResult(Format.TASK, entry.encode(), entry.title, "", null);
    }

    static GenerationResult revision(TerminalCompose edit, Intent result) throws IOException {
        if (edit == null || result == null) throw invalid();
        if (edit.kind == 0) {
            TaskBook.Entry entry = readTask(result.getStringExtra("version"));
            return new GenerationResult(Format.TASK, entry.encode(), entry.title, "", result.getStringExtra("scope"));
        }
        String output = TerminalCompose.output(result);
        if (output == null) throw invalid();
        return switch (edit.kind) {
            case TerminalCompose.EDIT_CODE -> code(output);
            case TerminalCompose.EDIT_MINI -> mini(MiniSpec.parse(output));
            case TerminalCompose.EDIT_FILTER -> filter(FilterDesign.parse(output), TerminalCompose.note(result));
            default -> throw invalid();
        };
    }

    String encode() {
        try {
            return new JSONObject().put("format", format.name()).put("source", source)
                    .put("note", note).toString();
        } catch (JSONException impossible) { throw new IllegalStateException(impossible); }
    }

    static GenerationResult decode(String encoded) throws IOException {
        if (encoded == null) throw invalid();
        try {
            JSONObject item = new JSONObject(encoded);
            if (!(item.opt("source") instanceof String source)) throw invalid();
            return switch (Format.valueOf(item.getString("format"))) {
                case CODE -> code(source);
                case MINI -> mini(MiniSpec.parse(source));
                case FILTER -> filter(FilterDesign.parse(source), item.getString("note"));
                case TASK -> task(readTask(source));
            };
        } catch (JSONException | IllegalArgumentException malformed) { throw invalid(); }
    }

    private static TaskBook.Entry readTask(String source) throws IOException {
        TaskBook.Entry entry = TaskBook.Entry.decode(source);
        if (entry == null || entry.id.isEmpty() || entry.title.isEmpty()) throw invalid();
        if (!entry.visual() && (entry.script.isEmpty() || entry.script.length() > ScriptRunner.LIMIT
                || entry.script.indexOf(0) >= 0)) throw invalid();
        return entry;
    }

    private static IOException invalid() { return new IOException("无法读取这份生成结果。"); }

    /** Pre-edit text only. Never use a saved discussion, grants or runtime data to reconstruct it. */
    static GenerationResult previous(String snapshot) throws IOException {
        if (snapshot==null) throw invalid();
        int separator=snapshot.indexOf('\n');
        if (separator<=0 || separator>16) throw invalid();
        String raw=snapshot.substring(separator+1);
        try {
            return switch (AiProfile.Purpose.valueOf(snapshot.substring(0,separator))) {
                case CODE -> {
                    String code=CodeBook.parse(raw,false);
                    yield new GenerationResult(Format.CODE,code,CodeBook.title(code),"",null);
                }
                case FILTER -> filter(FilterDesign.parse(raw),"");
                case MINI -> mini(MiniSpec.parse(raw));
                case SCRIPT, DESIGN, CREATIVE -> task(readTask(raw).variant());
                default -> throw invalid();
            };
        } catch (IllegalArgumentException malformed) { throw invalid(); }
    }

    // Call only for the matching edit session. A null result falls back to show().
    Intent forOwner(String command) {
        if (format != Format.TASK) return TerminalCompose.result(source, note);
        if (discussionScope == null) return null;
        return new Intent().putExtra("version", source).putExtra("request", command)
                .putExtra("scope", discussionScope);
    }

    void show(TerminalActivity ui) throws IOException {
        show(ui,null);
    }

    void show(TerminalActivity ui,String baseId) throws IOException {
        switch (format) {
            case CODE -> CodeStudioActivity.compose(ui, source, -1,baseId);
            case MINI -> MiniStudioActivity.open(ui, source);
            case FILTER -> {
                ui.startActivity(new Intent(ui, FilterCenterActivity.class).putExtra("importFilter", source));
                if (!note.isEmpty()) Toast.makeText(ui, note, Toast.LENGTH_LONG).show();
            }
            case TASK -> {
                TaskBook.Entry task = readTask(source);
                // Opening the generated draft again must not replace later tuning or a rename.
                if (task.visual() && TaskBook.lookup(ui, false, task.id) == null)
                    TaskBook.save(ui, false, task.stamp("已生成"));
                ui.open(task);
            }
        }
    }
}
