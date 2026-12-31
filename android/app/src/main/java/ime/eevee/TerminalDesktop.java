package ime.eevee;

import android.content.Intent;
import android.text.TextUtils;
import android.view.Gravity;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.List;

/** Inline terminal view of the same launcher stack managed by DesktopManager on HOME. */
final class TerminalDesktop {
    static void render(TerminalActivity ui, LinearLayout pane, List<DesktopTask> tasks) {
        pane.removeAllViews();
        boolean home = DesktopTask.isHome(ui);
        HomeLayout layout = HomeLayout.load(ui);
        boolean hasBase = !tasks.isEmpty() && !tasks.get(0).layer;
        int layers = tasks.size() - (hasBase ? 1 : 0);
        LinearLayout overview = ui.column();
        ui.panel(overview);
        overview.setPadding(ui.dp(14), ui.dp(14), ui.dp(14), ui.dp(12));
        LinearLayout hero = ui.row();
        hero.addView(ui.badge(R.drawable.home_desktop, ui.CLAY, ui.WASH, 44, 10));
        LinearLayout copy = ui.column();
        ui.add(copy, ui.text("伊布桌面", 17, ui.INK, true), 0);
        ui.add(copy, ui.text(home ? "已设为主屏" : "预览不会更换系统桌面", 13, ui.MUTED, false), 2);
        ui.flex(hero, copy, 10);
        ui.add(overview, hero, 0);
        LinearLayout controls = ui.row();
        ui.flex(controls, ui.button("主屏设置", ui.CLAY, ui.WASH, v -> DesktopTask.settings(ui)), 0);
        ui.flex(controls, ui.button("组合预览", ui.ON_ACCENT, ui.CLAY,
                v -> ui.startActivity(DesktopPreviewActivity.combined(ui))), 8);
        ui.add(overview, controls, 14);
        ui.add(pane, overview, 12);

        ui.add(pane, ui.text("基础场景", 17, ui.INK, true), 19);
        LinearLayout base = ui.column();
        ui.panel(base);
        String sync = layout == null ? "导入布局、图标和手势" : layout.style.title + " · " + layout.pages.size()
                + (HomeSync.enabled(ui) ? " 页 · 同步中" : " 页");
        link(ui, base, layout == null ? "继承原桌面" : "原桌面同步", sync,
                () -> ui.startActivity(new Intent(ui, HomeImportActivity.class)), null);
        if (hasBase) task(ui, base, tasks.get(0));
        else link(ui, base, layout == null ? "默认布局" : "已继承布局", "重新设计基础场景",
                () -> ui.startActivity(CodeStudioActivity.desktop(ui, true)), null);
        ui.add(pane, base, 9);

        LinearLayout line = ui.row();
        ui.flex(line, ui.text("叠加功能", 17, ui.INK, true), 0);
        int live = DesktopTask.runningLayers(tasks), budget = DesktopTask.layerBudget(ui);
        String label = live + " / " + budget + " 运行中";
        line.addView(ui.text(label, 12, ui.MUTED, false));
        ui.add(pane, line, 19);
        LinearLayout actions = ui.row();
        ui.flex(actions, ui.button("示例与作品", ui.CLAY, ui.WASH, v -> DesktopManager.samples(ui)), 0);
        ui.flex(actions, ui.button("添加功能", ui.ON_ACCENT, ui.CLAY,
                v -> ui.startActivity(CodeStudioActivity.desktop(ui, false))), 8);
        ui.add(pane, actions, 10);
        if (layers > 0) {
            LinearLayout stack = ui.column();
            ui.panel(stack);
            for (int i = tasks.size() - 1; i >= 0 && tasks.get(i).layer; i--) task(ui, stack, tasks.get(i));
            ui.add(pane, stack, 10);
        }
        String hint = live >= budget ? DesktopTask.capacityMessage(ui)
                : layers > 1 ? "同一手势优先响应最上层的功能。" : "叠加功能会保留基础场景和已有图标。";
        ui.add(pane, ui.text(hint, 13, ui.MUTED, false), 10);
    }

    private static void task(TerminalActivity ui, LinearLayout group, DesktopTask task) {
        String title = CodeBook.title(task.source);
        String status = task.paused ? "已暂停" : !DesktopAccess.usesMusic(task.source) ? "已启用"
                : DesktopTask.DEMO.equals(task.mode) ? "演示节拍" : DesktopTask.LIVE.equals(task.mode) ? "跟随音乐" : "已启用";
        Button toggle = ui.button(task.paused ? "继续" : "暂停", ui.CLAY, ui.WASH,
                v -> task.pause(ui, !task.paused, ""));
        toggle.setContentDescription((task.paused ? "继续" : "暂停") + title);
        link(ui, group, title, task.issue.isEmpty() ? status : task.issue,
                () -> DesktopManager.details(ui, task), toggle);
    }

    private static void link(TerminalActivity ui, LinearLayout group, String title, String detail,
                             Runnable action, Button side) {
        if (group.getChildCount() > 0) ui.divider(group, 14);
        LinearLayout row = ui.row(), copy = ui.column();
        row.setPadding(ui.dp(4), ui.dp(3), ui.dp(10), ui.dp(3));
        copy.setPadding(ui.dp(10), ui.dp(8), ui.dp(8), ui.dp(8));
        copy.setGravity(Gravity.CENTER_VERTICAL);
        ui.surface(copy, android.graphics.Color.TRANSPARENT, 14);
        TextView name = ui.text(title, 15, ui.INK, true);
        name.setSingleLine(true);
        name.setEllipsize(TextUtils.TruncateAt.END);
        name.setCompoundDrawablesRelative(null, null, ui.icon(R.drawable.home_next, ui.MUTED, 15), null);
        ui.add(copy, name, 0);
        ui.add(copy, ui.text(detail, 13, ui.MUTED, false), 2);
        copy.setOnClickListener(v -> action.run());
        ui.flex(row, copy, 0);
        if (side != null) row.addView(side);
        ui.add(group, row, 0);
    }
}
