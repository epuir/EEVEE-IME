package ime.eevee;

import android.Manifest;
import android.app.NotificationManager;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ShortcutInfo;
import android.content.pm.ShortcutManager;
import android.graphics.drawable.Icon;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.Toast;

import java.util.Collections;

/** An individual user-created document, with its own Recents entry and optional launcher shortcut. */
public final class MiniRunActivity extends Page {
    private static final int NOTICE = 31;
    private String id;
    private MiniSpec spec;
    private MiniPanel panel;
    private LinearLayout options;
    private boolean pendingRule;
    private final Runnable refresh = () -> {
        if (MiniStore.load(this, id) == null) finishAndRemoveTask();
        else if (panel != null) panel.refresh();
    };
    private final Runnable running = this::actions;

    static Intent intent(Context context, String id) {
        return new Intent(context, MiniRunActivity.class).setAction(Intent.ACTION_VIEW)
                .setData(Uri.parse("eevee-mini://run/" + id)).addFlags(Intent.FLAG_ACTIVITY_NEW_DOCUMENT);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        if (state != null) pendingRule = state.getBoolean("pendingRule");
        display(getIntent());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        display(intent);
    }

    @SuppressWarnings("deprecation")
    private void display(Intent intent) {
        Uri data = intent.getData();
        id = data == null ? null : data.getLastPathSegment();
        spec = MiniStore.load(this, id);
        if (spec == null) { toast("小应用已删除"); finishAndRemoveTask(); return; }
        setTaskDescription(Build.VERSION.SDK_INT >= 28
                ? new android.app.ActivityManager.TaskDescription(spec.title, R.drawable.ic_eevee, spec.color)
                : new android.app.ActivityManager.TaskDescription(spec.title));
        page.removeAllViews();
        LinearLayout top = header("我的小应用");
        top.addView(button("修改", CLAY, WASH, v -> MiniStudioActivity.edit(this, id)));
        MiniState model = MiniStore.state(this, id);
        panel = new MiniPanel(this, spec, model, false, () -> MiniStore.saveState(this, id, model));
        add(page, panel, 16);
        options = column();
        add(page, options, 16);
        actions();
        add(page, text("操作自动保存在本机，桌面和悬浮组件共用数据。请勿在作品中记录密码等敏感信息。", 12, MUTED, false), 14);
        LinearLayout more = row();
        flex(more, button("重置数据", CLAY, WASH, v -> reset()), 0);
        flex(more, button("删除作品", skin.warning, skin.blend(skin.warning, 10), v -> remove()), 8);
        add(page, more, 10);
    }

    private void actions() {
        if (spec == null || options == null) return;
        options.removeAllViews();
        LinearLayout controls = row();
        flex(controls, session(false), 0);
        flex(controls, button("添加桌面组件", spec.kind.equals("widget") ? ON_ACCENT : CLAY,
                spec.kind.equals("widget") ? CLAY : WASH, v -> MiniWidget.pin(this, id)), 8);
        add(options, controls, 0);
        add(options, button("创建桌面快捷方式", CLAY, WASH, v -> pin()), 8);
        add(options, button("导出独立 APK", CLAY, WASH, v -> ApkExportActivity.open(this, id, true)), 8);
        if (spec.rule != null) {
            LinearLayout task = column();
            card(task);
            task.setPadding(dp(13), dp(12), dp(13), dp(12));
            add(task, text("自动化", 16, INK, true), 0);
            add(task, text(spec.describeRule(), 14, MUTED, false), 6);
            if (MiniService.runningRule(id)) {
                boolean paused = MiniService.rulePaused(id);
                LinearLayout jobs = row();
                Button toggle = button(paused ? "继续自动化" : "暂停自动化", CLAY, WASH,
                        v -> MiniService.pauseRule(id, !paused));
                toggle.setFilterTouchesWhenObscured(true);
                flex(jobs, toggle, 0);
                flex(jobs, session(true), 8);
                add(task, jobs, 10);
            } else add(task, session(true), 10);
            add(options, task, 12);
        }
    }

    private Button session(boolean rule) {
        boolean active = rule ? MiniService.runningRule(id) : id.equals(MiniService.active(false));
        String label = rule ? (active ? "停止自动化" : "开启自动化") : (active ? "关闭悬浮" : "悬浮运行");
        boolean primary = !active && (rule || spec.kind.equals("float"));
        Button action = button(label, primary ? ON_ACCENT : CLAY, active ? SELECTED : primary ? CLAY : WASH, v -> {
            if (rule && MiniService.runningRule(id)) MiniService.stopRule(this, id);
            else if (!rule && id.equals(MiniService.active(false))) MiniService.stop(this, false);
            else prepare(rule);
        });
        action.setFilterTouchesWhenObscured(true);
        return action;
    }

    private void prepare(boolean rule) {
        if (spec == null || (rule && spec.rule == null)) return;
        if (!rule && !Settings.canDrawOverlays(this)) {
            new Prompt.Builder(this).setTitle("允许伊布显示悬浮组件")
                    .setMessage("请在系统设置中允许「伊布输入法」显示在其他应用上层，然后回来再次点悬浮运行。")
                    .setNegativeButton("取消", null).setPositiveButton("去设置", (d,w) -> {
                        Intent i = new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
                        if (Build.VERSION.SDK_INT < 30) i.setData(Uri.parse("package:" + getPackageName()));
                        settings(i);
                    }).show();
            return;
        }
        if (rule && "shake".equals(spec.rule.trigger) && !Signal.ACCEL.supported(this)) {
            toast("本机不支持摇动感应，可点修改换一种触发条件");
            return;
        }
        if (!getSystemService(NotificationManager.class).areNotificationsEnabled()) {
            new Prompt.Builder(this).setTitle("先允许通知")
                    .setMessage("运行中的组件和任务可以从通知栏停止。允许后请再次点按启动。")
                    .setNegativeButton("取消", null).setPositiveButton("继续", (d,w) -> {
                        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)
                                != PackageManager.PERMISSION_GRANTED) {
                            pendingRule = rule;
                            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTICE);
                        } else notificationSettings();
                    }).show();
            return;
        }
        String work = id;
        String other = rule ? "" : MiniService.active(false);
        MiniSpec previous = MiniStore.load(this, other);
        String replace = previous == null ? (other.isEmpty() ? "" : "\n\n会替换正在运行的悬浮程序。")
                : "\n\n会替换正在运行的「" + previous.title + "」。";
        String message = rule ? spec.describeRule() + "\n\n只在伊布的前台服务运行期间生效，系统休眠或省电限制可能延迟或停止任务。"
                + ("shake".equals(spec.rule.trigger) ? "只在亮屏解锁时响应摇动。" : "")
                + (spec.rule.message.isEmpty() ? "" : "提醒内容会显示在通知栏。")
                : "卡片内可点击，卡片外可操作手机。拖动标题移动，点标题打开完整页面，右侧可收起或关闭。请勿在卡片里显示私密内容。";
        new Prompt.Builder(this).setTitle(rule ? "开启自动化？" : "悬浮显示「" + spec.title + "」？")
                .setMessage(message + replace + (rule ? "\n\n可同时运行多个作品。在终端任务管理中逐个暂停或停止。" : "\n\n可以随时从通知栏停止。"))
                .setNegativeButton("取消", null).setPositiveButton("确认运行", (d,w) -> {
                    if (work.equals(id) && (rule ? !MiniService.runningRule(id) : other.equals(MiniService.active(false))))
                        MiniService.start(this, id, rule);
                    else toast("运行状态已变更，请重新确认");
                }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void settings(Intent intent) {
        try { startActivity(intent); }
        catch (RuntimeException missing) { toast("请从系统设置中找到伊布输入法并授权"); }
    }

    private void notificationSettings() {
        settings(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName()));
    }

    @Override public void onRequestPermissionsResult(int code, String[] names, int[] results) {
        super.onRequestPermissionsResult(code, names, results);
        if (code != NOTICE || spec == null || results.length == 0) return;
        if (results[0] == PackageManager.PERMISSION_GRANTED) prepare(pendingRule);
        else new Prompt.Builder(this).setTitle("通知未开启").setMessage("可以继续在应用内使用。")
                .setNegativeButton("返回", null).setPositiveButton("通知设置", (d,w) -> notificationSettings()).show();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putBoolean("pendingRule", pendingRule);
    }

    private void pin() {
        try {
            ShortcutManager launcher = getSystemService(ShortcutManager.class);
            if (launcher != null && launcher.isRequestPinShortcutSupported()) {
                ShortcutInfo shortcut = new ShortcutInfo.Builder(this, "mini_" + id).setShortLabel(spec.title)
                        .setIcon(Icon.createWithResource(this, R.drawable.ic_eevee)).setIntent(intent(this, id)).build();
                if (launcher.requestPinShortcut(shortcut, null)) return;
            }
        } catch (RuntimeException unavailable) { /* Launcher restrictions. */ }
        toast("当前桌面未允许创建快捷方式，请从创作中心打开");
    }

    static void disableShortcut(Context c, String id) {
        try {
            c.getSystemService(ShortcutManager.class).disableShortcuts(Collections.singletonList("mini_" + id), "作品已删除");
        } catch (RuntimeException ignored) { /* Opening a stale link will also reject the missing id. */ }
    }

    private void reset() {
        new Prompt.Builder(this).setTitle("重置「" + spec.title + "」？")
                .setMessage("输入内容、计数和计时将恢复初始值。已开启的自动化会继续运行。")
                .setNegativeButton("取消", null).setPositiveButton("重置", (d,w) -> {
                    MiniState model = MiniStore.state(this, id);
                    if (model != null) { model.clear(); MiniStore.saveState(this, id, model); }
                }).show();
    }

    private void remove() {
        new Prompt.Builder(this).setTitle("删除「" + spec.title + "」？")
                .setMessage("将删除本机作品和全部数据，停止关联任务。已添加的桌面组件需要从桌面移除。")
                .setNegativeButton("取消", null).setPositiveButton("删除", (d,w) -> {
                    MiniStore.delete(this, id);
                    finishAndRemoveTask();
                }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void toast(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }

    @Override protected void onStart() {
        super.onStart();
        MiniStore.watch(refresh);
        MiniService.watch(running);
        if (spec != null) { refresh.run(); actions(); }
    }

    @Override protected void onStop() {
        MiniStore.unwatch(refresh);
        MiniService.unwatch(running);
        if (id != null) MiniStore.flush(this, id);
        super.onStop();
    }
}
