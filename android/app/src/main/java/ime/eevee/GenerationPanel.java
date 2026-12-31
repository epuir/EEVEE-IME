package ime.eevee;

import android.content.Intent;
import android.text.TextUtils;
import android.view.Gravity;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

import ime.eevee.GenerationStore.Row;
import ime.eevee.GenerationStore.State;

/** Terminal-only views. Leaving the page detaches this observer, never the work. */
final class GenerationPanel {
    final String owner;
    final LinearLayout current, finished;
    int currentCount;
    boolean hasHistory;
    private final TerminalActivity ui;
    private final GenerationQueue queue;
    private final Map<Row,TextView> clocks = new LinkedHashMap<>();
    private final Runnable refresh = this::reload, tick = this::progress;
    private boolean visible, opening;
    private int serial, limit = 6;
    private List<Row> previous = java.util.Collections.emptyList();
    private int previousLimit;

    GenerationPanel(TerminalActivity ui, String owner) {
        this.ui = ui;
        this.owner = owner;
        queue = GenerationQueue.get(ui);
        current = ui.column();
        finished = ui.column();
    }

    void start() {
        visible = true;
        queue.watch(refresh);
        reload();
    }

    void stop() {
        visible = false;
        serial++;
        queue.unwatch(refresh);
        current.removeCallbacks(tick);
    }

    private void reload() {
        int revision = ++serial;
        queue.list(limit + 1, owner, rows -> {
            if (revision == serial && visible && !ui.isFinishing()) render(rows);
        });
    }

    private void render(List<Row> rows) {
        current.removeCallbacks(tick);
        current.removeAllViews();
        // The journal is newest-first within each section. Streaming progress must not recreate old cards.
        List<Row> history=new java.util.ArrayList<>();
        for (Row row:rows) if (!row.state.active()) history.add(row);
        boolean rebuild=previousLimit!=limit || previous.size()!=history.size();
        for (int i=0;!rebuild && i<history.size();i++) {
            Row a=previous.get(i), b=history.get(i);
            rebuild=!a.id.equals(b.id) || a.ended!=b.ended || a.state!=b.state || a.resumable!=b.resumable;
        }
        if (rebuild) {
            previousLimit=limit;
            previous=history;
            finished.removeAllViews();
        }
        clocks.clear();
        currentCount = 0;
        int saved = 0;
        if (!queue.issue().isEmpty())
            ui.add(current, ui.text(queue.issue(), 13, ui.skin.warning, true), 8);
        // Show running tasks before the waiting list, then the next available slot first.
        for (Row row : rows) if (row.state == State.RUNNING) card(current, row);
        for (int i = rows.size() - 1; i >= 0; i--) {
            Row row = rows.get(i);
            if (row.state == State.QUEUED) card(current, row);
        }
        for (Row row : rows) {
            if (row.state.active()) currentCount++;
            else if (++saved <= limit && rebuild) {
                if (saved == 1 && owner == null) {
                    LinearLayout heading = ui.row();
                    ui.flex(heading, ui.text("生成记录", 16, ui.INK, true), 0);
                    heading.addView(ui.text("保存在本机", 12, ui.MUTED, false));
                    ui.add(finished, heading, 18);
                }
                card(finished, row);
            }
        }
        if (rebuild && saved > limit)
            ui.add(finished, ui.button("查看更多记录", ui.CLAY, ui.WASH, v -> {
                limit += 10;
                reload();
            }), 10);
        hasHistory = saved > 0;
        ui.updateCount();
        progress();
    }

    private void progress() {
        for (Map.Entry<Row,TextView> entry : clocks.entrySet()) {
            Row row = entry.getKey();
            long seconds = Math.max(0, System.currentTimeMillis() - row.started) / 1000;
            int chars = queue.progress(row);
            String status = row.phase + (chars > 0 ? " · " + chars + " 字" : "") + " · " + seconds + " 秒";
            long idle = queue.idleSeconds(row);
            if (chars > 0 && idle >= 20) status += " · " + idle + " 秒未新增";
            entry.getValue().setText(status);
        }
        if (!clocks.isEmpty() && visible) current.postDelayed(tick, 1000);
    }

    private String label(Row row) {
        return switch (row.state) {
            case RUNNING -> row.phase;
            case QUEUED -> "排队中";
            case CANCELLED -> "已取消";
            case INTERRUPTED -> "已中断";
            case FAILED -> "生成失败";
            case DONE -> "已生成";
        };
    }

    private void card(LinearLayout group, Row row) {
        boolean done = row.state == State.DONE, active = row.state.active();
        boolean error = row.state == State.FAILED || row.state == State.INTERRUPTED;
        LinearLayout line = ui.row();
        ui.panel(line);
        line.setPadding(ui.dp(12), ui.dp(9), ui.dp(8), ui.dp(9));
        LinearLayout copy = ui.column();
        copy.setMinimumHeight(ui.dp(48));
        copy.setGravity(Gravity.CENTER_VERTICAL);
        String name = (row.revision ? "修改 · " : "") + TaskRequests.title(row.command);
        TextView title = ui.text(name, 15, ui.INK, true);
        title.setSingleLine();
        title.setEllipsize(TextUtils.TruncateAt.END);
        ui.add(copy, title, 0);
        String label=done && row.report.startsWith("试运行") ? row.report.split("\n",2)[0] : label(row);
        String subtitle = label + (done ? " · " + row.title : row.resumable ? " · 已存草稿" : "") + "   ›";
        TextView status = ui.text(subtitle, 12, error ? ui.skin.warning : active ? ui.CLAY : ui.MUTED, false);
        status.setMaxLines(2);
        status.setEllipsize(TextUtils.TruncateAt.END);
        if (row.state == State.RUNNING) clocks.put(row, status);
        ui.add(copy, status, 2);
        copy.setOnClickListener(v -> details(row));
        copy.setContentDescription("任务详情，" + name + "，" + label(row));
        ui.flex(line, copy, 0);
        String action = active ? "取消" : done ? "预览" : row.resumable ? "继续" : "查看";
        Button button = ui.button(action, active ? ui.skin.warning : ui.CLAY, ui.WASH, v -> {
            if (active) queue.cancel(row.id);
            else if (done) open(row);
            else if (row.resumable) resume(row);
            else details(row);
        });
        button.setContentDescription(action + name);
        line.addView(button);
        ui.add(group, line, 9);
    }

    private void details(Row row) {
        String time = java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.SHORT,
                java.text.DateFormat.SHORT).format(new java.util.Date(row.created));
        String message = time + "\n" + row.command;
        if (row.state == State.DONE) message += "\n\n" + row.title;
        if (!row.state.active() && row.started > 0) {
            message += "\n\n" + (row.state==State.DONE ? "本次生成" : row.phase);
            // Process death is detected on the next launch, not necessarily at the time of death.
            if (row.state != State.INTERRUPTED)
                message += " · " + Math.max(0, row.ended - row.started) / 1000 + " 秒";
            if (row.chars > 0) message += " · 已接收 " + row.chars + " 字";
        }
        if (row.problem != null && !row.problem.isEmpty()) message += "\n\n" + row.problem;
        if (!row.report.isEmpty()) message += "\n\n" + row.report;
        if (!row.resumable && row.chars > 0 && "AIOA 等待超时，云端可能仍在运行".equals(row.problem))
            message += "\n本次只保留了需求和已接收字数。请先检查有没有已生成的作品，重新生成可能再次计费。";
        if (row.resumable) message += "\n\n本机保留了草稿。可以从断点续写，原作品不会被覆盖。";
        if (row.hasOriginal)
            message += "\n\n可以打开修改前原稿。当前结果和已保存的作品都会保留。";
        else if (row.revision && owner == null && !row.resumable)
            message += "\n\n这是修改任务。要再次修改，请从原作品发起。";
        Prompt.Builder box = new Prompt.Builder(ui).setTitle(label(row)).setMessage(message)
                .setNegativeButton("关闭", null);
        if (!row.state.active()) {
            if (row.hasOriginal) box.setPositiveButton("修改前原稿",(d,w)->open(row,true));
            else if (row.resumable) box.setPositiveButton("继续生成", (d,w) -> resume(row));
            else if (!row.revision || owner != null && owner.equals(row.owner))
                box.setPositiveButton("填回需求", (d,w) -> ui.reuse(row));
            box.setNeutralButton("删除", (d,w) -> new Prompt.Builder(ui)
                    .setTitle("删除这条生成记录？")
                    .setMessage("将删除本机保存的这次需求、草稿、原稿和生成结果。另存的作品不受影响。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("删除", (confirm, which) -> queue.remove(row.id)).show());
        }
        box.show();
    }

    private void resume(Row row) {
        AiProfile profile = AiClient.current(ui);
        if (profile == null) {
            Toast.makeText(ui,"请先设置原 AI 服务",Toast.LENGTH_SHORT).show();
            return;
        }
        EngineSettings approved=EngineSettings.get(ui);
        new Prompt.Builder(ui).setTitle("从草稿继续？")
                .setMessage("将需求、已有草稿和相关源码发送给 " + profile.model + "（" + profile.base + "）。"
                        + "配置须与上次一致。不会重发聊天历史。"
                        + approved.budget(false) + approved.localHistory(row.revision)
                        + "云端可能仍在运行，新请求可能另外计费。")
                .setNegativeButton("取消",null)
                .setPositiveButton("继续生成",(d,w) -> {
                    try { queue.resume(row,profile,approved); ui.scroll.smoothScrollTo(0,0); }
                    catch (IOException e) { Toast.makeText(ui,e.getMessage(),Toast.LENGTH_LONG).show(); }
                }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void open(Row row) {
        open(row,false);
    }

    private void open(Row row,boolean before) {
        if (opening) return;
        opening = true;
        queue.read(row.id,before,result -> {
            opening = false;
            if (!visible || ui.isFinishing() || ui.isDestroyed() || !ui.hasWindowFocus()) return;
            try {
                if (result == null) throw new IOException("无法打开这份生成记录。");
                Intent handoff = !before && owner != null && owner.equals(row.owner) ? result.forOwner(row.command) : null;
                if (handoff != null) {
                    ui.setResult(TerminalActivity.RESULT_OK, TerminalCompose.forDelivery(ui, handoff));
                    ui.finish();
                } else result.show(ui,row.baseId);
            } catch (IOException invalid) {
                Toast.makeText(ui, invalid.getMessage(), Toast.LENGTH_LONG).show();
            }
        });
    }
}
