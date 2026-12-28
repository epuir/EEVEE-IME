package ime.eevee;

import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.text.InputFilter;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import ime.eevee.TaskBook.Entry;

public final class TerminalActivity extends Page {
    private static final int[] ICONS = {R.drawable.task_rain, R.drawable.task_light, R.drawable.task_spark,
            R.drawable.task_snow, R.drawable.task_list, R.drawable.task_graph};
    private final Button[] tabs = new Button[3];
    private final ExecutorService network = Executors.newSingleThreadExecutor();
    private final Runnable refresh = this::render;
    private int tab, ticket;
    private LinearLayout content, composer, active;
    private Button generate;
    private EditText request;
    private Future<?> call;
    private Entry generated;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        LinearLayout tools = header("终端任务中心");
        tools.addView(button("写脚本", CLAY, WASH, v -> open(TaskBook.draft("新建脚本", TaskBook.SHELL, ""))));
        LinearLayout switcher = row();
        switcher.setBackground(round(SAND, 12));
        switcher.setPadding(dp(4), dp(4), dp(4), dp(4));
        String[] labels = {"当前", "最近", "收藏"};
        for (int i = 0; i < labels.length; i++) {
            int index = i;
            tabs[i] = button(labels[i], CLAY, SAND, v -> { tab = index; render(); });
            tabs[i].setMinimumHeight(dp(38));
            tabs[i].setMinHeight(dp(38));
            flex(switcher, tabs[i], 0);
        }
        add(page, switcher, 14);
        active = column();
        add(page, active, 0);
        composer = column();
        card(composer);
        composer.setPadding(dp(12), dp(5), dp(12), dp(10));
        request = editor("想让伊布做什么？", 1, 4, false);
        request.setBackground(null);
        request.setPadding(dp(2), dp(10), dp(2), dp(10));
        request.setFilters(new InputFilter[]{new InputFilter.LengthFilter(1500)});
        add(composer, request, 0);
        LinearLayout send = row();
        Button hint = button("<让屏幕下雨>", CLAY, WASH, v -> {
            request.setText("<让屏幕下雨>");
            request.setSelection(request.length());
        });
        send.addView(hint);
        flex(send, new View(this), 2);
        generate = button("生成", WHITE, CLAY, v -> submit());
        send.addView(generate);
        add(composer, send, 2);
        add(page, composer, 14);
        content = column();
        add(page, content, 0);
        if (state != null) {
            tab = state.getInt("tab");
            request.setText(state.getString("request", ""));
        } else resumeTask(getIntent());
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putInt("tab", tab);
        out.putString("request", request.getText().toString());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        resumeTask(intent);
    }

    private void resumeTask(Intent intent) {
        String id = intent.getStringExtra("taskId");
        if (id == null) return;
        Entry task = TaskBook.lookup(this, false, id);
        if (TaskSession.effect != null && id.equals(TaskSession.effect.id)) task = TaskSession.effect;
        if (TaskSession.running != null && id.equals(TaskSession.running.id)) task = TaskSession.running;
        if (task != null) open(task);
        else notifyUser("任务记录已移除");
    }

    @Override protected void onStart() {
        super.onStart();
        TaskSession.watch(refresh);
        render();
    }

    @Override protected void onStop() {
        TaskSession.unwatch(refresh);
        super.onStop();
    }

    @Override protected void onDestroy() {
        ticket++;
        network.shutdownNow();
        super.onDestroy();
    }

    private void render() {
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(i == tab);
            tabs[i].setTextColor(i == tab ? CLAY : MUTED);
            surface(tabs[i], i == tab ? WHITE : SAND, 9);
        }
        active.removeAllViews();
        content.removeAllViews();
        composer.setVisibility(tab == 0 ? View.VISIBLE : View.GONE);
        if (tab == 0) {
            if (TaskSession.effect != null) taskRow(active, TaskSession.effect, true);
            if (TaskSession.running != null) taskRow(active, TaskSession.running, true);
            if (generated != null) taskRow(active, generated, false);
            examples();
        } else history(tab == 2);
    }

    private void examples() {
        LinearLayout heading = row();
        flex(heading, text("使用示例", 18, INK, true), 0);
        heading.addView(text("离线可用", 13, CLAY, false));
        add(content, heading, 18);
        for (int n = 0; n < TaskBook.NAMES.length; n += 2) {
            LinearLayout line = row();
            for (int index = n; index <= n+1; index++) {
                int id = index;
                LinearLayout tile = column();
                surface(tile, WASH, 12);
                tile.setPadding(dp(12), dp(12), dp(10), dp(12));
                TextView title = text(TaskBook.NAMES[id], 15, INK, true);
                title.setCompoundDrawablesRelative(icon(ICONS[id], CLAY, 19), null, null, null);
                title.setCompoundDrawablePadding(dp(7));
                title.setGravity(Gravity.CENTER_VERTICAL);
                add(tile, title, 0);
                add(tile, text(TaskBook.HINTS[id], 13, MUTED, false), 5);
                tile.setOnClickListener(v -> open(TaskBook.sample(id)));
                flex(line, tile, id == n ? 0 : 10);
            }
            add(content, line, 10);
        }
        add(content, text(AiClient.isConfigured(this)
                ? "点示例先预览。自定义需求将发给当前 AI 服务，确认后才运行。"
                : "点示例先预览。配置「AI 能力」可生成脚本。", 13, MUTED, false), 14);
    }

    private void history(boolean saved) {
        List<Entry> list = TaskBook.items(this, saved);
        LinearLayout heading = row();
        flex(heading, text((saved ? "我的收藏" : "最近任务") + "  ·  " + list.size(), 17, INK, true), 0);
        if (!saved && !list.isEmpty()) {
            heading.addView(button("清空最近", CLAY, PAPER, v -> new AlertDialog.Builder(this)
                    .setTitle("清空最近任务？").setMessage("收藏和正在运行的任务不受影响。")
                    .setNegativeButton("取消", null).setPositiveButton("清空", (d, w) -> {
                        TaskBook.clearRecent(this);
                        render();
                    }).show()));
        }
        add(content, heading, 14);
        if (list.isEmpty()) {
            add(content, text(saved ? "在任务预览里点「收藏」，就能在这里找到它。"
                    : "还没有运行过任务，先试试窗沿接雨。", 15, MUTED, false), 14);
            add(content, button("查看示例", CLAY, SAND, v -> { tab = 0; render(); }), 16);
        } else {
            for (Entry entry : list) taskRow(content, entry, false);
            add(content, text("长按可移除记录。输入文本和运行输出不写入历史。", 13, MUTED, false), 14);
        }
    }

    private void taskRow(LinearLayout parent, Entry item, boolean live) {
        LinearLayout line = row();
        surface(line, live ? SELECTED : WASH, 12);
        line.setPadding(dp(13), dp(12), dp(10), dp(12));
        LinearLayout info = column();
        TextView title = text(item.title, 16, INK, true);
        title.setSingleLine();
        title.setEllipsize(TextUtils.TruncateAt.END);
        add(info, title, 0);
        String time = item.when == 0 ? "" : "  ·  " + new SimpleDateFormat("MM/dd HH:mm", Locale.CHINA)
                .format(new Date(item.when));
        add(info, text(item.kind + time, 13, MUTED, false), 4);
        flex(line, info, 0);
        line.addView(text((live || tab != 2 ? item.status : "已收藏") + "  ›", 14, CLAY, true));
        line.setOnClickListener(v -> {
            if (item == generated) generated = null;
            open(item);
        });
        if (tab != 0) {
            boolean saved = tab == 2;
            line.setOnLongClickListener(v -> {
                new AlertDialog.Builder(this).setTitle(saved ? "取消收藏？" : "移除这条记录？")
                        .setMessage(item.title).setNegativeButton("取消", null)
                        .setPositiveButton("移除", (d, w) -> {
                            TaskBook.remove(this, saved, item.id);
                            if (!saved && TaskSession.same(TaskSession.finished, item)) TaskSession.clearResult();
                            render();
                        }).show();
                return true;
            });
        }
        add(parent, line, 10);
    }

    private void open(Entry task) {
        startActivity(new Intent(this, TaskDetailActivity.class).putExtra("task", task.encode()));
    }

    private void submit() {
        if (call != null) {
            call.cancel(true);
            ticket++;
            idle();
            return;
        }
        String command = request.getText().toString().trim();
        if (command.isEmpty()) { request.setError("先写下想做的事"); return; }
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(request.getWindowToken(), 0);
        int sample = TaskBook.match(command);
        if (sample >= 0) { request.setText(""); open(TaskBook.sample(sample)); return; }
        AiProfile profile = AiClient.current(this);
        if (profile == null) {
            new AlertDialog.Builder(this).setTitle("设置 AI 能力")
                    .setMessage("示例可直接使用。要生成自定义脚本，请先配置 AI 服务。你的需求会保留在这里。")
                    .setNegativeButton("暂不设置", null).setPositiveButton("去设置", (d,w) ->
                            startActivity(new Intent(this, AiSettingsActivity.class))).show();
            return;
        }
        new AlertDialog.Builder(this).setTitle("生成脚本？")
                .setMessage("将需求发送给 " + profile.model + "（" + profile.base + "），可能产生 API 费用。"
                        + "生成后先预览，确认后才执行。")
                .setNegativeButton("取消", null)
                .setPositiveButton("发送需求", (d, w) -> generate(command, profile)).show();
    }

    private void generate(String command, AiProfile profile) {
        final int revision = ++ticket;
        generate.setText("停止生成");
        request.setEnabled(false);
        call = network.submit(() -> {
            try {
                Entry result = TaskRequests.generate(getApplicationContext(), command, profile, null,
                        java.util.Collections.emptyList());
                runOnUiThread(() -> {
                    if (ticket != revision) return;
                    idle();
                    if (tab == 0 && hasWindowFocus()) open(result);
                    else { generated = result; render(); }
                });
            } catch (IOException failure) {
                runOnUiThread(() -> {
                    if (ticket != revision) return;
                    idle();
                    notifyUser(failure.getMessage());
                });
            }
        });
    }

    private void idle() {
        call = null;
        request.setEnabled(true);
        generate.setText("生成");
    }

    private void notifyUser(String message) { Toast.makeText(this, message, Toast.LENGTH_LONG).show(); }
}
