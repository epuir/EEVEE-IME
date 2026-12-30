package ime.eevee.player;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.NotificationManager;
import android.app.WallpaperManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.res.Configuration;
import android.graphics.Insets;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import org.json.JSONObject;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;

/** Trusted controls surround the work. No JavaScript bridge can grant access or start a service. */
public final class Player extends Activity {
    private static final int OVERLAY = 41, NOTICE = 42;
    private JSONObject features;
    private SharedPreferences prefs;
    private WorkView work;
    private LinearLayout bar;
    private int ink, accent, fill;
    private String pending;
    private AlertDialog menu;

    static JSONObject features(Context context) {
        try (InputStream in = context.getAssets().open("features.json");
             ByteArrayOutputStream out = new ByteArrayOutputStream()) {
            byte[] block = new byte[4096];
            for (int n; (n = in.read(block)) != -1;) out.write(block, 0, n);
            return new JSONObject(new String(out.toByteArray(), StandardCharsets.UTF_8));
        } catch (Exception invalid) { return new JSONObject(); }
    }

    @Override protected void onCreate(Bundle state) {
        boolean dark = (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
                == Configuration.UI_MODE_NIGHT_YES;
        setTheme(dark ? android.R.style.Theme_Material_NoActionBar : android.R.style.Theme_Material_Light_NoActionBar);
        super.onCreate(state);
        features = features(this);
        prefs = getSharedPreferences("player", MODE_PRIVATE);
        if (state != null) pending = state.getString("pending");
        ink = dark ? 0xffebeeff : 0xff1e2c4d;
        accent = dark ? 0xffced8ff : 0xff374d93;
        fill = dark ? 0xff303954 : 0xffe6ebfd;
        int background = dark ? 0xff151823 : 0xfff6f7fc;
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        root.setBackgroundColor(background);
        getWindow().setStatusBarColor(background);
        getWindow().setNavigationBarColor(background);
        getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        if (!dark) getWindow().getDecorView().setSystemUiVisibility(
                View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            root.setOnApplyWindowInsetsListener((view, insets) -> {
                Insets safe = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                int keyboard = insets.getInsets(WindowInsets.Type.ime()).bottom;
                int height = view.getHeight() > 0 ? view.getHeight() : getResources().getDisplayMetrics().heightPixels;
                // A hidden IME can report the whole content area when a hardware keyboard is connected.
                int bottom = height - safe.top - keyboard < dp(48) ? safe.bottom : Math.max(safe.bottom, keyboard);
                view.setPadding(safe.left, safe.top, safe.right, bottom);
                return WindowInsets.CONSUMED;
            });
        }
        boolean wall = features.optBoolean("wallpaper");
        if (wall || features.optBoolean("sound") || features.optBoolean("sensors")
                || features.optBoolean("overlay") || features.has("rule")) {
            bar = new LinearLayout(this);
            bar.setGravity(Gravity.CENTER_VERTICAL);
            bar.setPadding(dp(14), dp(6), dp(10), dp(6));
            TextView title = new TextView(this);
            title.setText(getTitle());
            title.setTextColor(ink);
            title.setTextSize(16);
            title.setSingleLine();
            title.setEllipsize(TextUtils.TruncateAt.END);
            bar.addView(title, new LinearLayout.LayoutParams(0, -2, 1));
            if (wall) bar.addView(action("设为壁纸", this::wallpaper));
            bar.addView(action("功能", this::actions));
            root.addView(bar, -1, -2);
        }
        work = new WorkView(this, false, false);
        root.addView(work, new LinearLayout.LayoutParams(-1, 0, 1));
        setContentView(root);
    }

    private int dp(int amount) { return Math.round(amount * getResources().getDisplayMetrics().density); }

    private Button action(String label, Runnable command) {
        Button b = new Button(this, null, android.R.attr.borderlessButtonStyle);
        b.setFilterTouchesWhenObscured(true);
        b.setText(label);
        b.setAllCaps(false);
        b.setTextColor(accent);
        b.setTextSize(14);
        b.setMinWidth(0);
        b.setMinimumWidth(dp(56));
        b.setPadding(dp(13), dp(6), dp(13), dp(6));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(fill);
        bg.setCornerRadius(dp(13));
        b.setBackground(bg);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-2, dp(42));
        lp.leftMargin = dp(6);
        b.setLayoutParams(lp);
        b.setOnClickListener(v -> command.run());
        return b;
    }

    private void wallpaper() {
        try {
            WallpaperManager manager = WallpaperManager.getInstance(this);
            if (!manager.isWallpaperSupported() || !manager.isSetWallpaperAllowed()) {
                notice("当前设备或系统策略不允许更换壁纸");
                return;
            }
            startActivity(new Intent(WallpaperManager.ACTION_CHANGE_LIVE_WALLPAPER)
                    .putExtra(WallpaperManager.EXTRA_LIVE_WALLPAPER_COMPONENT, new ComponentName(this, LiveWallpaper.class)));
        } catch (RuntimeException blocked) {
            try {
                startActivity(new Intent(WallpaperManager.ACTION_LIVE_WALLPAPER_CHOOSER));
                notice("请在动态壁纸列表选择「" + getTitle() + "」");
            } catch (RuntimeException missing) {
                notice("系统没有提供动态壁纸预览，请从系统壁纸设置中选择「" + getTitle() + "」");
            }
        }
    }

    private void actions() {
        LinearLayout list = new LinearLayout(this);
        list.setOrientation(LinearLayout.VERTICAL);
        list.setPadding(dp(18), dp(8), dp(18), 0);
        if (features.optBoolean("overlay")) {
            boolean on = WorkService.active(WorkService.FLOAT);
            option(list, on ? "关闭悬浮窗" : "悬浮运行",
                    features.optBoolean("wallpaper") ? "在其他应用上播放，触摸交给下方应用" : "拖动标题栏移动小窗，点减号收起",
                    () -> control(WorkService.FLOAT, on));
        }
        if (features.has("rule")) {
            boolean on = WorkService.active(WorkService.RULE);
            option(list, on ? "停止自动化" : "开启自动化", features.optString("ruleLabel") + "\n可在通知栏停止，系统省电时可能延迟。",
                    () -> control(WorkService.RULE, on));
        }
        if (features.optBoolean("sensors"))
            toggle(list, "sensors", "传感器联动", features.optString("sensorLabel") + " · 取决于设备支持");
        if (features.optBoolean("sound")) toggle(list, "sound", "声音合成", "作品可见时发声，不使用麦克风");
        option(list, "隐藏工具栏", "按返回键重新显示", () -> bar.setVisibility(View.GONE));
        android.widget.ScrollView scroll = new android.widget.ScrollView(this);
        scroll.addView(list);
        menu = new AlertDialog.Builder(this).setTitle("作品功能").setView(scroll)
                .setNegativeButton("关闭", null).show();
    }

    private void option(LinearLayout list, String label, String note, Runnable task) {
        Button button = action(label, () -> { menu.dismiss(); task.run(); });
        list.addView(button, -1, dp(45));
        TextView text = new TextView(this);
        text.setText(note);
        text.setTextSize(13);
        text.setTextColor(ink);
        text.setPadding(dp(8), dp(6), dp(5), dp(15));
        list.addView(text);
    }

    private void toggle(LinearLayout list, String key, String title, String detail) {
        boolean enabled = prefs.getBoolean(key, false);
        option(list, (enabled ? "关闭" : "开启") + title, detail, () -> {
            prefs.edit().putBoolean(key, !enabled).apply();
            work.settingsChanged();
            WorkService.settingsChanged();
            notice(title + (enabled ? "已关闭" : "已开启"));
        });
    }

    private void control(String action, boolean stop) {
        if (stop) {
            WorkService.stop(action);
            return;
        }
        pending = action;
        if (WorkService.FLOAT.equals(action) && !Settings.canDrawOverlays(this)) {
            try {
                startActivityForResult(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                        Uri.parse("package:" + getPackageName())), OVERLAY);
            } catch (RuntimeException missing) {
                pending = null;
                notice("请在应用权限中允许「显示在其他应用上层」");
            }
            return;
        }
        continueStart(true);
    }

    private void continueStart(boolean request) {
        if (pending == null) return;
        if (WorkService.FLOAT.equals(pending) && !Settings.canDrawOverlays(this)) {
            pending = null;
            notice("未允许悬浮窗，仍可在应用内使用");
            return;
        }
        if (request && Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)
                != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTICE);
            return;
        }
        String action = pending;
        pending = null;
        if (!getSystemService(NotificationManager.class).areNotificationsEnabled()) {
            new AlertDialog.Builder(this).setTitle("需要运行通知")
                    .setMessage("启动后可以从通知栏随时停止。请先允许通知，再重新开启。")
                    .setNegativeButton("取消", null).setPositiveButton("通知设置", (d, i) -> {
                        try { startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                                .putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName())); }
                        catch (RuntimeException ignored) { notice("请从系统设置中开启通知"); }
                    }).show();
            return;
        }
        try {
            startForegroundService(new Intent(this, WorkService.class).setAction(action));
        } catch (RuntimeException denied) { notice("系统未允许启动，请返回应用重试"); }
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code == OVERLAY) work.post(() -> continueStart(true));
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] result) {
        super.onRequestPermissionsResult(code, permissions, result);
        if (code == NOTICE) work.post(() -> continueStart(false));
    }

    private void notice(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }

    @Override public void onBackPressed() {
        if (bar != null && bar.getVisibility() == View.GONE) bar.setVisibility(View.VISIBLE);
        else super.onBackPressed();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("pending", pending);
    }

    @Override protected void onStart() { super.onStart(); WorkService.visible(true); }
    @Override protected void onResume() { super.onResume(); work.resumeWork(); }
    @Override protected void onPause() { work.pauseWork(); super.onPause(); }
    @Override protected void onStop() { WorkService.visible(false); super.onStop(); }

    @Override protected void onDestroy() {
        if (menu != null) menu.dismiss();
        work.closeWork();
        super.onDestroy();
    }
}
