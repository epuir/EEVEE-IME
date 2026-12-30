package ime.eevee;

import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.provider.Settings;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Toast;

/** System UI owns color settings. Only a confirmed, manual backlight change writes to Settings. */
final class DisplayControls {
    private static final String ORIGINAL = "manual_brightness";
    private final Page ui;
    private final SharedPreferences prefs;
    private final LinearLayout controls;

    static void show(Page ui) { new DisplayControls(ui); }

    private DisplayControls(Page ui) {
        this.ui = ui;
        prefs = ui.getSharedPreferences("display_controls", Context.MODE_PRIVATE);
        ScrollView scroll = new ScrollView(ui);
        LinearLayout body = ui.column();
        body.setPadding(ui.dp(20), ui.dp(10), ui.dp(20), ui.dp(6));
        scroll.addView(body);
        ui.add(body, ui.text("系统调色", 16, ui.INK, true), 0);
        ui.add(body, ui.text("在手机设置中调整整屏颜色。不同设备的名称和可用选项可能不同。", 13, ui.MUTED, false), 4);
        LinearLayout links = ui.row();
        ui.flex(links, ui.button("灰度设置", ui.CLAY, ui.WASH, v -> openGrayscale(ui)), 0);
        ui.flex(links, ui.button("夜间显示", ui.CLAY, ui.WASH, v -> {
            if (!open(ui, new Intent(Settings.ACTION_NIGHT_DISPLAY_SETTINGS))) {
                displaySettings(ui, "请在设置里查找「夜间显示」或「护眼模式」");
            }
        }), 8);
        ui.add(body, links, 10);
        ui.add(body, ui.button("显示设置", ui.CLAY, ui.WASH, v -> displaySettings(ui, "")), 8);
        controls = ui.column();
        ui.add(body, controls, 18);
        render();
        // Refresh when returning from the system settings or a permission screen.
        scroll.getViewTreeObserver().addOnWindowFocusChangeListener(focused -> {
            if (focused && scroll.isAttachedToWindow()) render();
        });
        new AlertDialog.Builder(ui).setTitle("显示与亮度").setView(scroll)
                .setNegativeButton("关闭", null).show();
    }

    static boolean canWrite(Context context) {
        try { return Settings.System.canWrite(context); }
        catch (RuntimeException unavailable) { return false; }
    }

    private int read(String key) {
        try { return Settings.System.getInt(ui.getContentResolver(), key, -1); }
        catch (RuntimeException unavailable) { return -1; }
    }

    private static boolean valid(int level) { return level >= 1 && level <= 255; }
    private static int percent(int level) { return Math.max(1, Math.round(level * 100f / 255)); }

    private void render() {
        controls.removeAllViews();
        int mode = read(Settings.System.SCREEN_BRIGHTNESS_MODE);
        int current = read(Settings.System.SCREEN_BRIGHTNESS);
        int original = prefs.getInt(ORIGINAL, -1);
        ui.add(controls, ui.text("系统亮度", 16, ui.INK, true), 0);
        if (mode == Settings.System.SCREEN_BRIGHTNESS_MODE_AUTOMATIC) {
            hint("当前使用自动亮度。若要在伊布中手动调整，请先到「显示设置」关闭自动亮度。");
        } else if (mode != Settings.System.SCREEN_BRIGHTNESS_MODE_MANUAL || !valid(current)) {
            hint("本机未提供标准亮度读数，请在「显示设置」中调整。");
        } else if (!canWrite(ui)) {
            hint("在伊布中调整亮度需允许「修改系统设置」。授权后仍要手动确认，使用滤镜无需授权。");
            addButton("去授权", true, this::requestAccess);
        } else {
            hint("约 " + percent(current) + "% · 滑动选择，确认后才修改。关闭滤镜不会恢复系统亮度。");
            int[] target = {current};
            ui.add(controls, FilterLayerDialog.slider(ui, "亮度 %", 1, 100, percent(current),
                    value -> target[0] = Math.round(value * 255f / 100)), 6);
            addButton("调整亮度", true, () -> confirm(current, target[0], false));
            if (valid(original)) addButton("恢复原亮度 · " + percent(original) + "%", false,
                    () -> confirm(current, original, true));
            return;
        }
        if (valid(original)) hint("已保存原亮度约 " + percent(original) + "%，可在系统设置中手动恢复。");
    }

    private void hint(String text) {
        ui.add(controls, ui.text(text, 13, ui.MUTED, false), 5);
    }

    private void addButton(String text, boolean primary, Runnable action) {
        Button button = ui.button(text, primary ? ui.ON_ACCENT : ui.CLAY, primary ? ui.CLAY : ui.WASH,
                v -> action.run());
        button.setFilterTouchesWhenObscured(true);
        ui.add(controls, button, 8);
    }

    private void requestAccess() {
        Intent access = new Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS);
        if (!open(ui, new Intent(access).setData(Uri.fromParts("package", ui.getPackageName(), null)))
                && !open(ui, access)) {
            open(ui, new Intent(Settings.ACTION_SETTINGS));
            notice(ui, "请在设置中搜索「修改系统设置」，选择伊布输入法");
        }
    }

    private void confirm(int current, int target, boolean restoring) {
        if (!restoring && target == current) {
            notice(ui, "请先滑动选择亮度");
            return;
        }
        new AlertDialog.Builder(ui).setTitle(restoring ? "恢复原亮度？" : "调整系统亮度？")
                .setMessage("系统亮度将从约 " + percent(current) + "% 调到 " + percent(target)
                        + "%，对桌面和其他应用生效。"
                        + (restoring ? "" : "可随时回到这里恢复首次调整前的亮度。"))
                .setNegativeButton("取消", null)
                .setPositiveButton(restoring ? "确认恢复" : "确认调整",
                        (d, w) -> notice(ui, write(current, target, restoring)))
                .show().getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private String write(int current, int target, boolean restoring) {
        if (!valid(target) || !canWrite(ui) || read(Settings.System.SCREEN_BRIGHTNESS) != current
                || read(Settings.System.SCREEN_BRIGHTNESS_MODE) != Settings.System.SCREEN_BRIGHTNESS_MODE_MANUAL) {
            return "亮度或权限已变更，请重新确认";
        }
        // Save the exact 1..255 value before touching the system. Repeated edits keep the first value.
        boolean first = !prefs.contains(ORIGINAL);
        if (first && !prefs.edit().putInt(ORIGINAL, current).commit()) return "原亮度保存失败，未修改设置";
        boolean written;
        try {
            written = Settings.System.putInt(ui.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS, target);
        } catch (RuntimeException denied) { written = false; }
        int actual = read(Settings.System.SCREEN_BRIGHTNESS);
        if (!written || actual != target) {
            if (first && actual == current) prefs.edit().remove(ORIGINAL).apply();
            return "未能核实新亮度，请在「显示设置」中查看";
        }
        if (restoring) prefs.edit().remove(ORIGINAL).apply();
        return restoring ? "已恢复原亮度" : "已调整系统亮度";
    }

    static void openGrayscale(Page ui) {
        if (open(ui, new Intent("com.android.settings.ACCESSIBILITY_COLOR_SPACE_SETTINGS"))) return;
        if (!open(ui, new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))) open(ui, new Intent(Settings.ACTION_SETTINGS));
        notice(ui, "请查找「色彩校正」或「颜色校正」，选择灰度");
    }

    private static void displaySettings(Page ui, String hint) {
        if (!open(ui, new Intent(Settings.ACTION_DISPLAY_SETTINGS))) {
            open(ui, new Intent(Settings.ACTION_SETTINGS));
            if (hint.isEmpty()) hint = "请在设置中搜索「显示」或「亮度」";
        }
        if (!hint.isEmpty()) notice(ui, hint);
    }

    // Use system handlers without assuming a particular vendor's Settings package or class name.
    private static boolean open(Page ui, Intent intent) {
        int flags = PackageManager.MATCH_DEFAULT_ONLY | PackageManager.MATCH_SYSTEM_ONLY;
        try {
            for (ResolveInfo info : ui.getPackageManager().queryIntentActivities(intent, flags)) {
                if (info.activityInfo == null || !info.activityInfo.exported) continue;
                try {
                    ui.startActivity(new Intent(intent).setClassName(info.activityInfo.packageName, info.activityInfo.name));
                    return true;
                } catch (RuntimeException unavailable) { /* Try another system handler. */ }
            }
        } catch (RuntimeException unavailable) { /* Fall through to a more general settings page. */ }
        return false;
    }

    private static void notice(Page ui, String message) { Toast.makeText(ui, message, Toast.LENGTH_LONG).show(); }
}
