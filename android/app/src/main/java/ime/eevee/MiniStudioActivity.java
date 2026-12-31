package ime.eevee;

import android.content.Intent;
import android.os.Bundle;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.Toast;

import java.io.IOException;

public final class MiniStudioActivity extends Page {
    private LinearLayout content;
    private String note = "";
    private MiniSpec draft;
    private MiniState demo;

    static void open(Page ui, String instruction) {
        ui.startActivity(new Intent(ui, MiniStudioActivity.class).putExtra("instruction", instruction));
    }

    static void compose(Page ui, String command, int example) {
        open(ui, example >= 0 && example < MiniDesign.EXAMPLES.length ? MiniDesign.EXAMPLES[example] : command);
    }

    static void edit(Page ui, String id) {
        ui.startActivity(new Intent(ui, MiniStudioActivity.class).putExtra("edit", id));
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        LinearLayout header = header("小应用编辑器");
        header.addView(button("我的作品", CLAY, WASH, v ->
                startActivity(new Intent(this, TerminalLibraryActivity.class))));
        content = column();
        add(page, content, 12);
        String command = getIntent().getStringExtra("instruction");
        if (command == null || command.matches("(?:打开|进入|查看)?(?:AI )?小应用(?:创作中心|中心)?")) command = "";
        if (state != null) {
            note = state.getString("note", "");
            String source = state.getString("draft");
            if (source != null) try {
                draft = MiniSpec.parse(source);
                demo = new MiniState(this, draft, state.getString("demo"));
            } catch (IOException failure) { note = failure.getMessage(); }
        } else {
            draft = MiniStore.load(this, getIntent().getStringExtra("edit"));
            if (command.startsWith("{") || command.startsWith("```")) {
                String raw = command;
                try { draft = MiniSpec.parse(raw); }
                catch (IOException error) {
                    note = error.getMessage();
                    page.post(() -> MiniEditor.json(this, raw, this::preview));
                }
            } else if (draft == null && !command.isEmpty()) {
                startActivity(TerminalCompose.open(this, command));
                finish();
                return;
            }
            if (draft != null) demo = new MiniState(this, draft, null);
        }
        render();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("note", note);
        if (draft != null) {
            state.putString("draft", draft.source);
            state.putString("demo", demo.encode());
        }
    }

    private void render() {
        content.removeAllViews();
        page.requestFocus();
        scroll.scrollTo(0, 0);
        if (draft != null) {
            LinearLayout bar = row();
            bar.addView(button("终端修改", CLAY, WASH,
                    v -> TerminalCompose.editMini(this, draft.source, "")));
            flex(bar, text("  " + MiniSpec.kindName(draft.kind) + "预览", 14, CLAY, true), 0);
            bar.addView(button("保存并打开", ON_ACCENT, CLAY, v -> save()));
            add(content, bar, 0);
            add(content, new MiniPanel(this, draft, demo, false, null), 10);
            if (draft.rule != null) add(content, text("待启用的规则\n" + draft.describeRule(), 14, CLAY, true), 10);
            LinearLayout tools = row();
            flex(tools, button("调整设计", CLAY, WASH, v -> MiniEditor.form(this, draft, this::preview)), 0);
            flex(tools, button("编辑 JSON", CLAY, WASH, v -> MiniEditor.json(this, draft.source, this::preview)), 8);
            add(content, tools, 10);
            add(content, text("可以直接试用。保存时创建新作品，试用数据不带入。悬浮、桌面和自动化需在保存后另行开启。", 12, MUTED, false), 8);
        } else {
            LinearLayout caption = row();
            flex(caption, text("从示例开始", 18, INK, true), 0);
            caption.addView(button("导入 JSON", CLAY, WASH, v -> MiniEditor.json(this, "", this::preview)));
            add(content, caption, 0);
            add(content, text("离线可试用，点开就能调整设计。", 13, MUTED, false), 2);
            for (int i = 0; i < MiniDesign.EXAMPLES.length; i += 2) {
                LinearLayout pair = row();
                for (int j = i; j < i+2 && j < MiniDesign.EXAMPLES.length; j++) try {
                    MiniSpec sample = MiniSpec.parse(MiniDesign.EXAMPLES[j]);
                    LinearLayout card = column();
                    int color = sample.color;
                    surface(card, skin.blend(color, 10), 16);
                    if (skin.dark) color = Skin.tint(color, 40);
                    card.setPadding(dp(13), dp(12), dp(12), dp(13));
                    LinearLayout heading = row();
                    View dot = new View(this);
                    dot.setBackground(round(color, 6));
                    heading.addView(dot, dp(9), dp(9));
                    flex(heading, text(MiniSpec.kindName(sample.kind), 12, color, true), 6);
                    add(card, heading, 0);
                    add(card, text(sample.title, 17, INK, true), 6);
                    card.setOnClickListener(v -> preview(sample));
                    flex(pair, card, j == i ? 0 : 9);
                } catch (IOException invalid) { note = invalid.getMessage(); }
                add(content, pair, 9);
            }
        }
        if (!note.isEmpty()) add(content, text(note, 13, MUTED, false), 8);
        if (draft == null) add(content, button("去终端新建", CLAY, WASH,
                v -> startActivity(TerminalCompose.open(this, ""))), 14);
        else add(content, button("查看其他示例", CLAY, WASH, v -> open(this, "")), 14);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code != TerminalCompose.EDIT_MINI || result != RESULT_OK || data == null || draft == null) return;
        try {
            preview(MiniSpec.parse(TerminalCompose.takeOutput(this, data)));
        } catch (IOException invalid) {
            Toast.makeText(this, "未应用修改，原设计已保留", Toast.LENGTH_LONG).show();
        }
    }

    private void preview(MiniSpec spec) {
        draft = spec;
        demo = new MiniState(this, draft, null);
        note = "";
        render();
    }

    private void save() {
        if (draft == null) return;
        try {
            String id = MiniStore.create(this, draft);
            note = "已保存到「我的作品」，再次保存会创建副本。";
            render();
            startActivity(MiniRunActivity.intent(this, id));
        } catch (IOException failure) { Toast.makeText(this, failure.getMessage(), Toast.LENGTH_LONG).show(); }
    }
}
