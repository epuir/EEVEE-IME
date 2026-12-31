package ime.eevee;

import android.app.Activity;
import android.content.Intent;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** One native panel for the terminal and HOME. Only the selected desktop role is changed here. */
final class DesktopManager extends ActionSheet {
    private boolean child;
    private int savedPosition;

    private DesktopManager(Activity ui) { super(ui); }

    static void show(Activity ui) {
        DesktopManager sheet = new DesktopManager(ui);
        sheet.overview();
        sheet.show();
    }

    static void details(Activity ui, DesktopTask task) {
        DesktopManager sheet = new DesktopManager(ui);
        sheet.options(task);
        sheet.show();
    }

    static void samples(Activity ui) {
        DesktopManager sheet = new DesktopManager(ui);
        sheet.choices();
        sheet.show();
    }

    static String summary(Activity ui, List<DesktopTask> tasks) {
        if (tasks.isEmpty()) return "添加功能 · 组合预览";
        int layers = tasks.size() - (tasks.get(0).layer ? 0 : 1);
        boolean paused = true;
        for (DesktopTask task : tasks) if (!task.paused) paused = false;
        String state = paused ? "已暂停" : DesktopTask.isHome(ui) ? "已设为主屏" : "可预览";
        return (layers == 0 ? "基础场景" : layers + " 项功能") + " · " + state;
    }

    // System Back, tapping the backdrop and the back arrow pop the same panel level.
    @Override public void cancel() {
        if (child) {
            overview();
            restorePosition(savedPosition);
        }
        else super.cancel();
    }

    private void launch(Intent intent) {
        dismiss();
        ui.startActivity(intent);
    }

    private void overview() {
        child = false;
        List<DesktopTask> tasks = DesktopTask.all(ui);
        DesktopTask base = tasks.isEmpty() || tasks.get(0).layer ? null : tasks.get(0);
        int count = tasks.size() - (base == null ? 0 : 1);
        boolean home = DesktopTask.isHome(ui);
        title("我的桌面", home ? "伊布已设为主屏" : "预览会保留原桌面布局", false);
        LinearLayout actions = row();
        actions.addView(button("到终端添加", false, () -> launch(CodeStudioActivity.desktop(ui, false))), flex(0));
        actions.addView(button("示例与作品", false, this::browse), flex(10));
        add(body, actions, 6);
        HomeLayout layout = HomeLayout.load(ui);
        link(item(group()), icon(R.drawable.home_desktop, accent, 22), "继承原桌面",
                layout == null ? "一键继承 · 布局与手势" : layout.style.title + " · " + layout.pages.size() +
                        (HomeSync.enabled(ui) ? " 页 · 持续同步中" : " 页 · 持续同步设置"),
                () -> launch(new Intent(ui, HomeImportActivity.class)));

        section("基础场景", "添加功能会保留当前场景");
        LinearLayout scene = group();
        if (base == null) {
            LinearLayout line = item(scene);
            ImageView icon = icon(R.drawable.home_desktop, accent, 22);
            line.addView(icon, inset());
            line.addView(text(layout == null ? "默认布局" : "已继承布局", 15, ink, true), flex(10));
            line.addView(button("重新设计", false, () -> launch(CodeStudioActivity.desktop(ui, true))));
        } else task(scene, base, 0);

        int active = DesktopTask.runningLayers(tasks);
        int budget = DesktopTask.layerBudget(ui);
        section("叠加功能   " + count, "运行 " + active + " / " + budget);
        LinearLayout layers = group();
        if (count == 0) {
            link(item(layers), icon(R.drawable.task_petal, accent, 24), "挑一个功能试试",
                    "节拍弹跳、风中花瓣、长按光环", this::browse);
        } else {
            for (int i = tasks.size() - 1; i >= 0 && tasks.get(i).layer; i--)
                task(layers, tasks.get(i), tasks.size() - i);
        }
        if (active >= budget) note(DesktopTask.capacityMessage(ui) + "。");
        else if (count > 1) note("暂停的功能不占运行名额。同一手势优先响应上层。");
        LinearLayout system = row();
        system.addView(text("滤镜、悬浮窗和全局特效可在终端直接使用。", 12, muted, false), flex(0));
        Button settings = button("主屏设置", false, () -> { dismiss(); DesktopTask.settings(ui); });
        system.addView(settings);
        add(body, system, 7);
        boolean preview = ui instanceof LauncherActivity launcher && launcher.combinationPreview();
        primary(preview ? "返回组合预览" : "组合预览", () -> {
            if (preview) dismiss();
            else launch(DesktopPreviewActivity.combined(ui));
        });
    }

    private LinearLayout.LayoutParams inset() {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(dp(22), dp(22));
        lp.setMarginStart(dp(12));
        return lp;
    }

    private void task(LinearLayout group, DesktopTask task, int position) {
        String name = CodeBook.title(task.source);
        LinearLayout line = item(group);
        View art;
        if (task.layer) {
            TextView number = text(Integer.toString(position), 13, accent, true);
            number.setGravity(Gravity.CENTER);
            number.setBackground(round(wash, 9));
            number.setLayoutParams(new LinearLayout.LayoutParams(dp(28), dp(28)));
            art = number;
        } else art = icon(R.drawable.home_desktop, accent, 25);
        String state = task.paused ? "已暂停" : DesktopAccess.usesMusic(task.source)
                ? DesktopTask.DEMO.equals(task.mode) ? "演示节拍" : DesktopTask.LIVE.equals(task.mode) ? "跟随音乐" : "" : "";
        LinearLayout details = link(line, art, name, state, () -> {
            savedPosition = scrollPosition();
            child = true;
            options(task);
        });
        details.setContentDescription("管理" + name + " " + state);
        Button toggle = button(task.paused ? "继续" : "暂停", false, () -> {
            int y = scrollPosition();
            task.pause(ui, !task.paused, "");
            overview();
            restorePosition(y);
        });
        toggle.setContentDescription((task.paused ? "继续" : "暂停") + name);
        line.addView(toggle);
        if (!task.issue.isEmpty()) {
            TextView issue = text(task.issue, 12, warning, false);
            issue.setPadding(dp(12), 0, dp(12), dp(9));
            group.addView(issue, -1, -2);
        }
    }

    private void options(DesktopTask task) {
        title(CodeBook.title(task.source), (task.layer ? "叠加功能" : "基础场景")
                + (task.paused ? " · 已暂停" : ""), child);
        if (!task.issue.isEmpty()) add(body, text(task.issue, 14, warning, false), 5);
        LinearLayout tools = row();
        tools.addView(button("让 AI 修改", false,
                () -> launch(CodeStudioActivity.edit(ui, task.id, task.issue))), flex(0));
        tools.addView(button(task.paused ? "继续运行" : "暂停运行", false, () -> {
            task.pause(ui, !task.paused, "");
            cancel();
        }), flex(10));
        add(body, tools, 7);
        LinearLayout actions = group();
        if (task.layer) {
            List<DesktopTask> tasks = DesktopTask.all(ui);
            if (!tasks.isEmpty() && !tasks.get(tasks.size() - 1).id.equals(task.id))
                link(item(actions), null, "移到最上层", "优先响应手势", () -> {
                    DesktopTask.raise(ui, task.id);
                    cancel();
                });
        } else {
            link(item(actions), null, "重新设计基础场景", "保留叠加功能",
                    () -> launch(CodeStudioActivity.desktop(ui, true)));
        }
        link(item(actions), null, "查看或编辑源码", "",
                () -> launch(CodeStudioActivity.edit(ui, task.id, task.issue).putExtra("editor", true)));
        if (SynthBus.uses(task.source))
            link(item(actions), null, "合成声音", "", () -> SynthControls.show(ui, task.source));
        link(item(actions), null, task.layer ? "从桌面移除" : "恢复默认场景", "作品和数据会保留", () -> {
            DesktopTask.stop(ui, task.id);
            Toast.makeText(ui, "已移除，可从「我的作品」重新添加", Toast.LENGTH_SHORT).show();
            cancel();
        });
        primary("预览 · 权限与音乐", () -> launch(DesktopPreviewActivity.saved(ui, task.id)));
    }

    private void browse() {
        savedPosition = scrollPosition();
        child = true;
        choices();
    }

    private void choices() {
        title("示例与作品", "点选预览，确认后才会应用", child);
        Set<String> seen = new HashSet<>();
        Set<String> active = new HashSet<>();
        for (DesktopTask task : DesktopTask.all(ui)) {
            active.add(task.id);
            seen.add(task.source);
        }
        LinearLayout saved = null;
        for (String id : CodeBook.ids(ui)) {
            String code = CodeBook.load(ui, id);
            if (!DesktopTask.uses(code) || active.contains(id)) continue;
            if (saved == null) {
                section("已保存", "");
                saved = group();
            }
            seen.add(code);
            link(item(saved), icon(R.drawable.home_folder, accent, 23), CodeBook.title(code),
                    DesktopTask.defaultLayer(ui, code) ? "叠加功能" : "基础场景",
                    () -> launch(DesktopPreviewActivity.saved(ui, id)));
        }
        int[] examples = {DesktopTask.AURORA, DesktopTask.CUBE, DesktopTask.COMET, DesktopTask.PULSE, DesktopTask.PETALS, DesktopTask.HALO,
                DesktopTask.TIDE, DesktopTask.GLASS, DesktopTask.CITY, DesktopTask.SHATTER, DesktopTask.DANCE,
                DesktopTask.COMPASS, DesktopTask.ORBIT, DesktopTask.FLOAT, EeveeRuntime.EXAMPLE};
        LinearLayout layers = null, scenes = null;
        for (int i : examples) try {
            String code = CodeBook.example(ui, CodeBook.EXAMPLES[i]);
            if (!seen.add(code)) continue;
            boolean layer = DesktopTask.defaultLayer(ui, code);
            if (layer && layers == null) {
                section("叠加功能", "可搭配使用");
                layers = group();
            } else if (!layer && scenes == null) {
                section("基础场景", "更换场景会保留功能");
                scenes = group();
            }
            String hint = CodeStudioActivity.TAGS[i].replace("桌面叠加 · ", "");
            link(item(layer ? layers : scenes), cover(i), CodeBook.title(code), hint,
                    () -> launch(DesktopPreviewActivity.preview(ui, code)));
        } catch (IOException ignored) { /* Other saved works remain available. */ }
        if (layers == null && scenes == null && saved == null)
            note("暂无可添加的作品。可以让 AI 为桌面添加功能。");
    }

    private View cover(int index) {
        String key = switch (index) {
            case DesktopTask.PULSE -> "audio";
            case DesktopTask.HALO -> "compass";
            default -> CodeBook.EXAMPLES[index];
        };
        if (index == DesktopTask.PETALS) {
            ImageView flower = icon(R.drawable.task_petal, 0xff945267, 30);
            flower.setBackground(round(0xffffe7ee, 10));
            flower.setPadding(dp(10), dp(6), dp(10), dp(6));
            flower.setLayoutParams(new LinearLayout.LayoutParams(dp(58), dp(40)));
            return flower;
        }
        TerminalCover art = new TerminalCover(ui, key);
        art.setLayoutParams(new LinearLayout.LayoutParams(dp(58), dp(40)));
        art.setBackground(round(wash, 10));
        art.setClipToOutline(true);
        return art;
    }
}
