package ime.eevee;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import ime.eevee.AioaCatalog.Option;

/** UI-only catalog. Never persist the catalog, the typed key or a pending refresh. */
final class AioaSettings {
    private final Page ui;
    private final EditText secret;
    private final LinearLayout panel;
    private final TextView status;
    private final Button refresh, model, connectors, expert;
    private final CheckBox stream, summary;
    private final ExecutorService executor = Executors.newFixedThreadPool(3);
    private final List<Future<?>> work = new ArrayList<>();
    private final List<String> selected = new ArrayList<>();
    private final Group models = new Group("models", "模型");
    private final Group tools = new Group("connectors", "连接器");
    private final Group experts = new Group("experts", "专家");
    private final Group[] groups = {models, tools, experts};
    private String modelId = "", expertId = "";
    private boolean firstSelection, enabled = true;
    private int generation, remaining;

    private static final class Group {
        final String kind, title;
        List<Option> rows;
        String error;
        Group(String kind, String title) { this.kind = kind; this.title = title; }
        int index(String id) {
            if (rows != null) for (int i = 0; i < rows.size(); i++) if (rows.get(i).id.equals(id)) return i;
            return -1;
        }
        String name(String id) {
            int i = index(id);
            return i < 0 ? id : rows.get(i).name;
        }
    }

    AioaSettings(Page ui, LinearLayout parent, EditText secret) {
        this.ui = ui;
        this.secret = secret;
        panel = ui.column();
        ui.add(parent, panel, 12);
        LinearLayout heading = ui.row();
        heading.setGravity(Gravity.CENTER_VERTICAL);
        ui.flex(heading, ui.text("AIOA 可用资源", 15, ui.INK, true), 0);
        refresh = ui.button("刷新列表", ui.CLAY, ui.WASH, v -> reload());
        heading.addView(refresh);
        ui.add(panel, heading, 0);
        status = ui.text("", 13, ui.MUTED, false);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        ui.add(panel, status, 6);
        model = choice(models, v -> pick(models, modelId));
        connectors = choice(tools, v -> chooseConnectors());
        expert = choice(experts, v -> pick(experts, expertId));
        LinearLayout toggles = ui.row();
        stream = toggle("流式输出");
        summary = toggle("思考摘要");
        ui.flex(toggles, stream, 0);
        ui.flex(toggles, summary, 4);
        ui.add(panel, toggles, 6);
        ui.add(panel, ui.text("连接器可访问对应服务的数据。聊天摘要单独显示，不带入追问。", 12, ui.MUTED, false), 2);
    }

    private Button choice(Group group, View.OnClickListener listener) {
        LinearLayout line = ui.row();
        line.setGravity(Gravity.CENTER_VERTICAL);
        TextView title = ui.text(group.title, 14, ui.INK, false);
        title.setMinWidth(ui.dp(64));
        line.addView(title);
        Button button = ui.button("", ui.CLAY, ui.WASH, listener);
        button.setSingleLine(true);
        button.setEllipsize(TextUtils.TruncateAt.END);
        ui.flex(line, button, 4);
        ui.add(panel, line, 8);
        return button;
    }

    private CheckBox toggle(String text) {
        CheckBox box = new CheckBox(ui);
        box.setText(text);
        box.setTextSize(14);
        box.setTextColor(ui.INK);
        box.setMinHeight(ui.dp(44));
        box.setButtonTintList(ColorStateList.valueOf(ui.CLAY));
        return box;
    }

    void reset(boolean visible, AiProfile stored) {
        cancel();
        panel.setVisibility(visible ? View.VISIBLE : View.GONE);
        if (!visible) return;
        boolean reuse = stored != null && secret.length() == 0;
        AioaConfig options = reuse ? stored.aioa : AioaConfig.defaults("");
        modelId = options.model;
        expertId = options.expert;
        selected.clear();
        selected.addAll(options.connectors);
        firstSelection = !reuse;
        stream.setChecked(options.stream);
        summary.setChecked(options.summary);
        status.setText(R.string.aioa_catalog_hint);
        render();
    }

    private void cancel() {
        generation++;
        for (Future<?> task : work) task.cancel(true);
        work.clear();
        remaining = 0;
        for (Group group : groups) { group.rows = null; group.error = null; }
    }

    void destroy() {
        cancel();
        executor.shutdownNow();
    }

    void enabled(boolean value) {
        enabled = value;
        for (View control : new View[]{refresh, model, connectors, expert, stream, summary})
            control.setEnabled(enabled && remaining == 0);
    }

    void reload() {
        if (!enabled || remaining != 0 || panel.getVisibility() != View.VISIBLE) return;
        String key = secret.getText().toString().trim();
        String issue = key.isEmpty() && AiClient.saved(ui, true) != null ? null : AioaCatalog.keyIssue(key);
        if (issue != null) { status.setText(issue); return; }
        ui.getSystemService(InputMethodManager.class).hideSoftInputFromWindow(secret.getWindowToken(), 0);
        cancel();
        int ticket = generation;
        remaining = groups.length;
        status.setText("正在读取当前密钥的可用列表…");
        render();
        for (Group group : groups) work.add(executor.submit(() -> {
            try {
                List<Option> list = AiClient.catalog(ui.getApplicationContext(), key, group.kind);
                ui.runOnUiThread(() -> complete(ticket, group, list, null));
            } catch (IOException problem) {
                ui.runOnUiThread(() -> complete(ticket, group, null, problem.getMessage()));
            } catch (RuntimeException problem) {
                ui.runOnUiThread(() -> complete(ticket, group, null, "读取失败，请刷新重试。"));
            }
        }));
    }

    private void complete(int ticket, Group group, List<Option> options, String error) {
        if (ticket != generation || ui.isDestroyed() || ui.isFinishing()) return;
        group.rows = options;
        group.error = error;
        if (--remaining != 0) return;
        if (firstSelection && tools.rows != null) {
            if (tools.index("ga") >= 0) selected.add("ga");
            firstSelection = false;
        }
        List<String> counts = new ArrayList<>(), failures = new ArrayList<>();
        String reason = "";
        for (Group g : groups) {
            if (g.rows != null) counts.add(g.rows.size() + " 个" + g.title);
            else { failures.add(g.title); if (reason.isEmpty()) reason = g.error; }
        }
        String message = TextUtils.join(" · ", counts);
        if (!failures.isEmpty()) message += (message.isEmpty() ? "" : "\n")
                + TextUtils.join("、", failures) + "未加载。" + reason;
        if (invalid() != null) message += "\n" + invalid();
        status.setText(message);
        render();
    }

    private void render() {
        refresh.setText(remaining > 0 ? "读取中…" : "刷新列表");
        model.setText(modelId.isEmpty() ? "默认模型  ▾" : modelId + "  ▾");
        expert.setText(expertId.isEmpty() ? "不使用专家  ▾" : experts.name(expertId) + "  ▾");
        List<String> labels = new ArrayList<>();
        for (String id : selected) labels.add(tools.name(id));
        connectors.setText(labels.isEmpty() ? "不使用连接器  ▾" : TextUtils.join("、", labels) + "  ▾");
        enabled(enabled);
    }

    private void pick(Group group, String current) {
        List<String> labels = new ArrayList<>();
        labels.add(group == models ? "默认模型" : "不使用专家");
        if (group.rows != null) for (Option item : group.rows)
            labels.add(item.name + (group == models || item.description.isEmpty() ? "" : "\n" + item.description));
        AlertDialog.Builder dialog = new AlertDialog.Builder(ui).setTitle("选择" + group.title)
                .setSingleChoiceItems(labels.toArray(new String[0]), current.isEmpty() ? 0 : group.index(current) + 1,
                        (d, which) -> {
                            String next = which == 0 ? "" : group.rows.get(which - 1).id;
                            if (group == models) modelId = next;
                            else expertId = next;
                            d.dismiss();
                            render();
                        }).setNegativeButton("取消", null);
        if (group == models) dialog.setNeutralButton("手填 ID", (d, i) -> manual());
        if (group.rows == null) dialog.setPositiveButton("刷新列表", (d, i) -> reload());
        secure(dialog);
    }

    private void manual() {
        EditText input = ui.editor("留空使用默认模型", 1, 1, false);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        input.setSingleLine(true);
        input.setSaveEnabled(false);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(512)});
        input.setText(modelId);
        secure(new AlertDialog.Builder(ui).setTitle("AIOA 模型 ID").setView(input)
                .setNegativeButton("取消", null).setPositiveButton("确定", (d, w) -> {
                    modelId = input.getText().toString().trim();
                    render();
                }));
    }

    private void chooseConnectors() {
        List<String> labels = new ArrayList<>();
        if (tools.rows != null) for (Option item : tools.rows)
            labels.add(item.name + (item.description.isEmpty() ? "" : "\n" + item.description));
        boolean[] checked = new boolean[labels.size()];
        for (int i = 0; i < checked.length; i++) checked[i] = selected.contains(tools.rows.get(i).id);
        AlertDialog.Builder dialog = new AlertDialog.Builder(ui).setTitle("连接器 · 可多选")
                .setNegativeButton("取消", null).setNeutralButton("全部取消", (d, w) -> {
                    firstSelection = false;
                    selected.clear();
                    render();
                });
        if (tools.rows == null) dialog.setMessage("请刷新列表后选择连接器。")
                .setPositiveButton("刷新列表", (d, w) -> reload());
        else if (tools.rows.isEmpty()) dialog.setMessage("当前密钥没有可用的连接器。");
        else dialog.setMultiChoiceItems(labels.toArray(new String[0]), checked, (d, i, yes) -> checked[i] = yes)
                .setPositiveButton("完成", (d, w) -> {
                    selected.clear();
                    for (int i = 0; i < checked.length; i++) if (checked[i]) selected.add(tools.rows.get(i).id);
                    render();
                });
        secure(dialog);
    }

    private void secure(AlertDialog.Builder builder) {
        AlertDialog dialog = builder.create();
        dialog.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        dialog.show();
    }

    private String invalid() {
        if (models.rows != null && !modelId.isEmpty() && models.index(modelId) < 0) return "原模型不可用，请重新选择";
        if (experts.rows != null && !expertId.isEmpty() && experts.index(expertId) < 0) return "原专家不可用，请重新选择";
        if (tools.rows != null) for (String id : selected)
            if (tools.index(id) < 0) return "部分连接器不可用，请重新选择";
        return null;
    }

    AioaConfig selected() {
        if (remaining > 0) throw new IllegalArgumentException("正在刷新列表，请稍候");
        String issue = invalid();
        if (issue != null) throw new IllegalArgumentException(issue);
        return new AioaConfig(modelId, expertId, selected, stream.isChecked(), summary.isChecked());
    }
}
