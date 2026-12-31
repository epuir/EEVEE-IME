package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.os.Bundle;

import org.json.JSONObject;

import java.io.IOException;
import java.util.Collections;

/** Offline draft checks. No launches or execution of generated code. */
final class GenerationResultChecks {
    static void run(Context app) throws Exception {
        String html = "<html><title>口袋星图</title><body>星图</body></html>";
        MiniSpec mini = MiniSpec.parse(MiniDesign.EXAMPLES[0]);
        FilterDesign filter = FilterDesign.presets().get(0);
        roundTrip(GenerationResult.code(html), "口袋星图");
        roundTrip(GenerationResult.mini(mini), mini.title);
        roundTrip(GenerationResult.filter(filter, ""), filter.title);
        check(GenerationResult.previous("MINI\n"+mini.source).title().equals(mini.title),"original mini");
        check(GenerationResult.previous("FILTER\n"+filter.encode()).title().equals(filter.title),"original filter");
        check(GenerationResult.previous("CODE\n"+html).codeSource().equals(html),"original HTML");

        for (TaskBook.Entry entry : new TaskBook.Entry[]{
                TaskRequests.parse("Python\nprint(123)", "数字"),
                TaskRequests.parse("Shell\necho 你好", "问好"),
                TaskBook.sample(0).variant(), EffectDesigns.example(0),
                TaskBook.creative(CreativeProgram.parse(CreativeExample.SAIL.open(app).creative.format()))}) {
            GenerationResult draft = roundTrip(GenerationResult.task(entry), entry.title);
            String kind=entry.creative!=null?"CREATIVE":entry.visual()?"DESIGN":"SCRIPT";
            TaskBook.Entry restored=GenerationResult.previous(kind+"\n"+entry.encode()).taskEntry();
            check(!entry.id.equals(restored.id) && entry.kind.equals(restored.kind),"old task must open independently");
            check(draft.forOwner("") == null, "disk draft must not impersonate a discussion");
            check(entry.encode().equals(new JSONObject(draft.encode()).getString("source")), "task changed");
        }

        editor(TerminalCompose.EDIT_CODE, "<html>PRIVATE_BASE</html>", html, "", "口袋星图");
        editor(TerminalCompose.EDIT_MINI, MiniDesign.EXAMPLES[1], mini.source, "", mini.title);
        editor(TerminalCompose.EDIT_FILTER, FilterDesign.presets().get(1).encode(),
                filter.encode(), "已跳过不可用的感应", filter.title);

        Bundle history = TaskRevision.history(null, Collections.singletonList(
                new AiProfile.Turn("PRIVATE_QUESTION", "PRIVATE_ANSWER")));
        history.putString("base", TaskBook.sample(0).encode());
        TerminalCompose edit = TerminalCompose.from(new Intent().putExtra("revision", history));
        Intent update = edit.generate(app, "慢一点", null, count -> {});
        update.putExtra("scope", "PRIVATE_SCOPE");
        GenerationResult revision = GenerationResult.revision(edit, update);
        Intent handoff = revision.forOwner("慢一点");
        check("PRIVATE_SCOPE".equals(handoff.getStringExtra("scope"))
                && "慢一点".equals(handoff.getStringExtra("request"))
                && update.getStringExtra("version").equals(handoff.getStringExtra("version")), "discussion handoff");
        check(!revision.encode().contains("PRIVATE_"), "persisted private discussion data");
        check(roundTrip(revision, revision.title()).forOwner("慢一点") == null, "replayed expired discussion");

        reject(null);
        reject("{");
        reject(new JSONObject().put("format", "ADB").put("source", "打开应用").toString());
        for (String format : new String[]{"CODE", "MINI", "FILTER", "TASK"})
            reject(new JSONObject().put("format", format).put("source", "broken").put("note", "").toString());
    }

    private static void editor(int kind, String original, String output, String note, String title) throws Exception {
        TerminalCompose edit = TerminalCompose.from(new Intent()
                .putExtra("terminalEdit", kind).putExtra("terminalBase", original));
        GenerationResult changed = GenerationResult.revision(edit, TerminalCompose.result(output, note));
        check(!changed.encode().contains("PRIVATE_BASE"), "persisted original source");
        Intent result = roundTrip(changed, title).forOwner("修改");
        check(output.equals(TerminalCompose.output(result)) && note.equals(TerminalCompose.note(result)),
                "editor result changed");
    }

    private static GenerationResult roundTrip(GenerationResult draft, String title) throws Exception {
        GenerationResult restored = GenerationResult.decode(draft.encode());
        check(title.equals(restored.title()) && draft.encode().equals(restored.encode()), "round trip " + title);
        return restored;
    }

    private static void reject(String encoded) {
        try {
            GenerationResult.decode(encoded);
            throw new AssertionError("accepted an invalid generation result");
        } catch (IOException expected) { }
    }

    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError(detail);
    }
}
