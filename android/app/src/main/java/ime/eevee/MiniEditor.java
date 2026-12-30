package ime.eevee;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.text.InputFilter;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;

/** Edits only a copy of a design. Runtime field contents are never imported into the editor. */
final class MiniEditor {
    private final Page ui;
    private final LinearLayout body;
    private final List<Edit> edits = new ArrayList<>();
    private interface Edit { void apply() throws JSONException; }

    private MiniEditor(Page page) {
        ui = page;
        body = ui.column();
        body.setPadding(ui.dp(18), ui.dp(5), ui.dp(18), ui.dp(10));
    }

    private void field(JSONObject target, String key, String label, boolean numeric) {
        ui.add(body, ui.text(label, 13, ui.CLAY, true), 10);
        EditText input = ui.editor(label, 1, 3, false);
        if (numeric) input.setInputType(android.text.InputType.TYPE_CLASS_NUMBER | android.text.InputType.TYPE_NUMBER_FLAG_SIGNED);
        input.setText(target.optString(key));
        ui.add(body, input, 4);
        edits.add(() -> {
            String value = input.getText().toString().trim();
            if (numeric) target.put(key, Integer.parseInt(value));
            else target.put(key, value);
        });
    }

    private void choices(String label, MiniSpec.Block block, JSONObject target, JSONObject paired) {
        ui.add(body, ui.text(label + "（每行一项，2 至 20 项）", 13, ui.CLAY, true), 10);
        EditText input = ui.editor("输入选项", 2, 7, false);
        input.setText(String.join("\n", block.options));
        ui.add(body, input, 4);
        edits.add(() -> {
            JSONArray options = new JSONArray();
            for (String line : input.getText().toString().split("\n"))
                if (!line.trim().isEmpty()) options.put(line.trim());
            target.put("options", options);
            if (paired != null) paired.put("options", options);
        });
    }

    private void show(String title, Consumer<AlertDialog> onApply) {
        ScrollView scroll = new ScrollView(ui);
        scroll.addView(body);
        AlertDialog dialog = new AlertDialog.Builder(ui).setTitle(title).setView(scroll)
                .setNegativeButton("取消", null).setPositiveButton("应用到预览", null).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v -> {
            try { onApply.accept(dialog); }
            catch (IllegalArgumentException invalid) {
                Toast.makeText(ui, invalid.getMessage(), Toast.LENGTH_LONG).show();
            }
        });
    }

    static void form(Page ui, MiniSpec spec, Consumer<MiniSpec> done) {
        try {
            JSONObject data = new JSONObject(spec.source);
            MiniEditor editor = new MiniEditor(ui);
            editor.field(data, "title", "作品名称", false);
            editor.field(data, "subtitle", "说明", false);
            editor.field(data, "color", "主题色（#RRGGBB）", false);
            if (spec.rule != null) {
                JSONObject rule = data.getJSONObject("rule");
                String unit = switch (spec.rule.trigger) {
                    case "interval" -> "提醒间隔（秒，10 至 86400）";
                    case "daily" -> "每日时间（从午夜开始的分钟数）";
                    case "batteryLow" -> "低电量阈值（1 至 99）";
                    default -> "";
                };
                if (!unit.isEmpty()) editor.field(rule, "value", unit, true);
                editor.field(rule, "message", "通知文字", false);
            }
            JSONArray blocks = data.getJSONArray("blocks");
            MiniSpec.Block automatic = spec.rule == null ? null : spec.rule.action;
            JSONObject ruleOptions = automatic != null && automatic.action.matches("pick|cycle")
                    ? data.getJSONObject("rule").getJSONObject("action") : null;
            for (int i = 0; i < blocks.length(); i++) {
                JSONObject b = blocks.getJSONObject(i);
                MiniSpec.Block block = spec.blocks.get(i);
                String prefix = "组件 " + (i+1) + " · ";
                if (b.has("label")) editor.field(b, "label", prefix + "标签", false);
                if (block.action.matches("pick|cycle")) {
                    boolean linked = ruleOptions != null && automatic.key.equals(block.key)
                            && automatic.options.equals(block.options);
                    editor.choices(prefix + (linked ? "按钮与自动化共用选项" : "选项"), block, b,
                            linked ? ruleOptions : null);
                    if (linked) ruleOptions = null;
                }
                if (block.action.equals("calc")) editor.field(b, "text", prefix + "计算公式", false);
                if (block.type.equals("text") || block.type.equals("metric") && b.has("text"))
                    editor.field(b, "text", prefix + "文案（保留花括号中的变量）", false);
                if (block.type.equals("timer") || block.type.equals("progress") || block.action.equals("add")) {
                    boolean bar = block.type.equals("progress");
                    String key = bar ? "max" : "value";
                    b.put(key, bar ? block.max : block.value);
                    editor.field(b, key, prefix + (bar ? "进度上限" : block.type.equals("timer") ? "倒计时秒数" : "每次变化量"), true);
                }
            }
            if (ruleOptions != null) editor.choices("自动化选项", automatic, ruleOptions, null);
            editor.show("调整设计", dialog -> {
                try {
                    for (Edit edit : editor.edits) edit.apply();
                    MiniSpec result = MiniSpec.parse(data.toString());
                    dialog.dismiss();
                    done.accept(result);
                } catch (NumberFormatException | JSONException invalid) {
                    throw new IllegalArgumentException("请检查数值，使用整数");
                } catch (IOException invalid) { throw new IllegalArgumentException(invalid.getMessage()); }
            });
        } catch (JSONException invalid) { Toast.makeText(ui, "无法读取设计", Toast.LENGTH_LONG).show(); }
    }

    static void json(Page ui, String source, Consumer<MiniSpec> done) {
        MiniEditor editor = new MiniEditor(ui);
        EditText field = ui.editor("粘贴伊布小应用 JSON", 7, 14, true);
        field.setTextSize(13);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(16000)});
        try {
            MiniSpec spec = MiniSpec.parse(source);
            String pretty = new JSONObject(spec.source).toString(2);
            field.setText(pretty.length() > MiniSpec.LIMIT ? spec.source : pretty);
        } catch (IOException | JSONException invalid) { field.setText(source); }
        ui.add(editor.body, field, 0);
        ui.add(editor.body, ui.button("复制设计", ui.CLAY, ui.WASH, v -> {
            ui.getSystemService(ClipboardManager.class).setPrimaryClip(ClipData.newPlainText("伊布小应用", field.getText().toString()));
            Toast.makeText(ui, "已复制设计，不包含运行数据", Toast.LENGTH_SHORT).show();
        }), 8);
        editor.show("小应用 JSON", dialog -> {
            try {
                MiniSpec spec = MiniSpec.parse(field.getText().toString());
                dialog.dismiss();
                done.accept(spec);
            } catch (IOException invalid) { field.setError(invalid.getMessage()); }
        });
    }
}
