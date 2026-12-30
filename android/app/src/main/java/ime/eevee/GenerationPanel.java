package ime.eevee;

import android.app.AlertDialog;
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
        finished.removeAllViews();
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
            else if (++saved <= limit) {
                if (saved == 1 && owner == null) {
                    LinearLayout heading = ui.row();
                    ui.flex(heading, ui.text("生成记录", 16, ui.INK, true), 0);
                    heading.addView(ui.text("保存在本机", 12, ui.MUTED, false));
                    ui.add(finished, heading, 18);
                }
                card(finished, row);
            }
        }
        if (saved > limit)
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
            String status = (chars > 0 ? "已接收 " + chars + " 字" : row.phase) + " · " + seconds + " 秒";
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
        String subtitle = label(row) + (done ? " · " + row.title : "") + "   ›";
        TextView status = ui.text(subtitle, 12, error ? ui.skin.warning : active ? ui.CLAY : ui.MUTED, false);
        status.setMaxLines(2);
        status.setEllipsize(TextUtils.TruncateAt.END);
        if (row.state == State.RUNNING) clocks.put(row, status);
        ui.add(copy, status, 2);
        copy.setOnClickListener(v -> details(row));
        copy.setContentDescription("任务详情，" + name + "，" + label(row));
        ui.flex(line, copy, 0);
        String action = active ? "取消" : done ? "预览" : "查看";
        Button button = ui.button(action, active ? ui.skin.warning : ui.CLAY, ui.WASH, v -> {
            if (active) queue.cancel(row.id);
            else if (done) open(row);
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
            message += "\n\n" + row.phase;
            // Process death is detected on the next launch, not necessarily at the time of death.
            if (row.state != State.INTERRUPTED)
                message += " · " + Math.max(0, row.ended - row.started) / 1000 + " 秒";
            if (row.chars > 0) message += " · 已接收 " + row.chars + " 字";
        }
        if (row.problem != null && !row.problem.isEmpty()) message += "\n\n" + row.problem;
        if (row.revision && owner == null)
            message += "\n\n这是修改任务。要再次修改，请从原作品发起。";
        AlertDialog.Builder box = new AlertDialog.Builder(ui).setTitle(label(row)).setMessage(message)
                .setNegativeButton("关闭", null);
        if (!row.state.active()) {
            if (!row.revision || owner != null && owner.equals(row.owner))
                box.setPositiveButton("填回需求", (d,w) -> ui.reuse(row));
            box.setNeutralButton("删除", (d,w) -> new AlertDialog.Builder(ui)
                    .setTitle("删除这条生成记录？")
                    .setMessage("将删除本机保存的这次需求和生成结果。另存的作品不受影响。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("删除", (confirm, which) -> queue.remove(row.id)).show());
        }
        box.show();
    }

    private void open(Row row) {
        if (opening) return;
        opening = true;
        queue.read(row.id, result -> {
            opening = false;
            if (!visible || ui.isFinishing() || ui.isDestroyed() || !ui.hasWindowFocus()) return;
            try {
                if (result == null) throw new IOException("无法打开这份生成记录。");
                Intent handoff = owner != null && owner.equals(row.owner) ? result.forOwner(row.command) : null;
                if (handoff != null) {
                    ui.setResult(TerminalActivity.RESULT_OK, handoff);
                    ui.finish();
                } else result.show(ui);
            } catch (IOException invalid) {
                Toast.makeText(ui, invalid.getMessage(), Toast.LENGTH_LONG).show();
            }
        });
    }
}
