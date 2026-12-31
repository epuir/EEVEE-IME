package ime.eevee;

import android.app.Dialog;
import android.app.WallpaperManager;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.InputFilter;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import ime.eevee.TaskBook.Entry;
import static java.nio.charset.StandardCharsets.UTF_8;

public final class TaskDetailActivity extends Page {
    static Intent preview(android.content.Context c, String source) {
        return ProgramTransfer.put(c, new Intent(c, TaskDetailActivity.class), "task", source);
    }

    // The ongoing notification may be opened repeatedly. Resolve its active task by ID.
    private Entry fromIntent(Intent intent) {
        String live = intent.getStringExtra("liveEffect");
        if (live != null) {
            Entry current = TaskSession.effect;
            return current != null && live.equals(current.id) ? current : null;
        }
        return Entry.decode(ProgramTransfer.get(this, intent, "task"));
    }

    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final Runnable changes = this::refresh;
    private Entry task;
    private TextView title, status, result, scope;
    private Button favorite, run, pause, save, load, language, discuss, desktop;
    private Button wallpaper;
    private Switch feedback;
    private static final int CHOOSE_WALLPAPER = 31;
    private final SeekBar[] tuning = new SeekBar[3];
    private static final int NOTIFY = 30;
    private boolean requestedDesktop, awaitingLaunch;
    private EditText code, input;
    private EffectStage scene;
    private final WorkPerformance performance=new WorkPerformance();
    private FrameLayout previewSlot;
    private SignalControls sensors;
    private Dialog expanded;
    private String output = "";
    private boolean python, active, edited;
    private boolean resumed, previousLive, soundStopped;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        task = state == null ? fromIntent(getIntent()) : Entry.decode(ProgramTransfer.get(this, state, "task"));
        if (task == null) { finish(); return; }
        setup();
        requestedDesktop = state != null && state.getBoolean("requestedDesktop");
        if (isLive()) task = TaskSession.effect;
        LinearLayout top = header(task.visual() ? "特效任务" : "脚本预览");
        if (hasSound()) {
            top.addView(button("声音", CLAY, WASH, v -> {
                soundStopped = false;
                syncPreviewSound();
                SynthControls.show(this, task.creative.source);
            }));
            top.addView(new View(this), dp(6), 1);
        }
        favorite = button("", CLAY, WASH, v -> toggleFavorite());
        top.addView(favorite);
        if (task.visual()) new OverlayResumeRow(this);
        LinearLayout heading = row();
        title = text(task.title, 19, INK, true);
        flex(heading, title, 0);
        status = text("", 13, CLAY, true);
        status.setPadding(dp(10), dp(5), dp(10), dp(5));
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        heading.addView(status);
        add(page, heading, 18);
        if (task.visual()) visual(state);
        else script(state);
        refresh();
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        // A notification may return to this exact preview or arrive above another editor.
        Entry target = fromIntent(intent);
        if (target != null && !TaskSession.same(target, task)) {
            startActivity(preview(this, target.encode()));
        }
    }

    private void visual(Bundle state) {
        scene = new EffectStage(this, task, false, reason -> {
            if (isLive() && !TaskSession.desktop) TaskSession.closeEffect(this);
            refresh();
        });
        if (task.creative != null) {
            scene.view.setBackground(round(0xff090f20, 16));
            scene.view.setClipToOutline(true);
        }
        LinearLayout.LayoutParams layout = new LinearLayout.LayoutParams(-1, dp(task.creative == null ? 172 : 202));
        layout.topMargin = dp(12);
        previewSlot = new FrameLayout(this);
        previewSlot.addView(scene.view, -1, -1);
        page.addView(previewSlot, layout);
        LinearLayout hint = row();
        flex(hint, text(scene.view.getContentDescription().toString(), 14, MUTED, false), 0);
        if (task.creative != null) {
            hint.addView(button("代码", CLAY, WASH, v -> editDrawing()));
            hint.addView(new View(this), dp(6), 1);
        }
        if (task.program != null || task.creative != null) {
            hint.addView(button("全屏", CLAY, WASH, v -> expandPreview()));
            hint.addView(new View(this), dp(6), 1);
        }
        discuss = button("讨论", CLAY, WASH, v -> openDiscussion());
        hint.addView(discuss);
        add(page, hint, 8);
        if (task.creative != null && !task.creative.signals.isEmpty()) {
            sensors = new SignalControls(this, scene, task, state);
        }
        slider(0, "速度", task.speed);
        if (task.hasIntensity()) {
            slider(1, task.sample == 1 ? "亮度" : "密度", task.intensity);
        }
        if (task.hasWind()) {
            slider(2, "风力", task.wind);
        }
        LinearLayout options = row();
        boolean touch = touchLayers();
        wallpaper = button("跟手壁纸", touch ? ON_ACCENT : CLAY, touch ? CLAY : WASH, v -> wallpaperOptions());
        wallpaper.setCompoundDrawablesRelative(icon(R.drawable.effect_wallpaper, touch ? ON_ACCENT : CLAY, 18), null, null, null);
        wallpaper.setCompoundDrawablePadding(dp(6));
        options.addView(wallpaper);
        flex(options, new View(this), 4);
        feedback = new Switch(this);
        feedback.setText(touch ? "悬浮点按反馈" : "点按反馈");
        feedback.setTextSize(14);
        feedback.setTextColor(INK);
        feedback.setSwitchPadding(dp(8));
        feedback.setMinHeight(dp(44));
        feedback.setChecked(EffectPrefs.taps(this));
        feedback.setOnClickListener(v -> {
            if (!feedback.isChecked()) { EffectPrefs.taps(this, false); refresh(); return; }
            feedback.setChecked(false);
            new Prompt.Builder(this).setTitle("开启点按反馈？")
                    .setMessage((touch ? "这个开关只控制悬浮演示。触点特效会在屏幕上方回应，无法定位手指。主屏跟手无需开启。"
                            : "桌面运行时，其他应用收到按下操作，伊布会在特效所在位置做出回应。")
                            + "只使用系统提供的按下信号，不读取位置、不记录点按，也不拦截操作。部分应用不支持。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("开启", (d, w) -> {
                        EffectPrefs.taps(this, true);
                        refresh();
                    }).show();
        });
        options.addView(feedback);
        add(page, options, 6);
        LinearLayout controls = row();
        desktop = button(touch ? "悬浮演示" : "桌面运行", touch ? CLAY : ON_ACCENT, touch ? WASH : CLAY, v -> desktopPrompt());
        pause = button("暂停", CLAY, SAND, v -> TaskSession.pause(this, !TaskSession.paused));
        flex(controls, pause, 0);
        run = button("运行", CLAY, SAND, v -> {
            if (isLive()) TaskSession.closeEffect(this);
            else if (canRun()) {
                String prompt = TaskSession.effect == null ? "在伊布里运行「" + task.title + "」？"
                        : "关闭「" + TaskSession.effect.title + "」并运行「" + task.title + "」？";
                new Prompt.Builder(this).setTitle(prompt).setMessage("仅在任务页面显示，不会覆盖其他应用。")
                        .setNegativeButton("取消", null)
                        .setPositiveButton("确认运行", (d, w) -> TaskSession.play(this, task, false)).show();
            }
        });
        flex(controls, run, 0);
        flex(controls, desktop, 6);
        add(page, controls, 10);
        LinearLayout extras=row();
        flex(extras,button("添加为小组件", CLAY, WASH, v -> HomeWork.add(this,null,null,task)),0);
        flex(extras,button("性能实测",CLAY,WASH,v->{
            if (!canRun()) return;
            scroll.smoothScrollTo(0,0);
            performance.start(this,draft->startActivity(DiscussionActivity.open(this, capture())
                    .putExtra(WorkPerformance.OPTIMIZE,draft)));
        }),6);
        add(page,extras,8);
        add(page, button("叠加全局滤镜", CLAY, WASH, v -> FilterCenterActivity.open(this, "")), 8);
        add(page, button("导出独立 APK", CLAY, WASH, v -> ApkExportActivity.openEffect(this, task)), 8);
        if ("design-0".equals(task.id) && task.program != null) {
            Button trial = button("全局跟手 · Shizuku", CLAY, SAND,
                    v -> startActivity(new Intent(this, TouchTrialActivity.class)));
            trial.setCompoundDrawablesRelative(icon(R.drawable.task_crack, CLAY, 20), null,
                    icon(R.drawable.home_next, CLAY, 18), null);
            add(page, trial, 10);
        }
        scope = text("", 13, MUTED, false);
        add(page, scope, 10);
    }

    private boolean canRun() {
        if (scene.ready()) return true;
        notice(scene.error() == null ? "画布正在启动，稍后再试" : "请先修改代码，或点「修复」生成修改版");
        return false;
    }

    private void editDrawing() {
        EditText field = editor("function draw(f) { … }", 7, 14, true);
        field.setTextSize(12);
        field.setHorizontallyScrolling(true);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(CreativeProgram.MAX_ANSWER)});
        field.setText(task.creative.format());
        Prompt dialog = new Prompt.Builder(this).setTitle("画布代码 · 修改后另存")
                .setView(field).setNegativeButton("取消", null)
                .setNeutralButton("复制", (d, w) -> {
                    getSystemService(android.content.ClipboardManager.class).setPrimaryClip(
                            android.content.ClipData.newPlainText(task.title, field.getText().toString()));
                    if (Build.VERSION.SDK_INT < 33) notice("已复制代码");
                }).setPositiveButton("预览新版", null).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            try {
                Entry next = TaskBook.creative(CreativeProgram.parse(field.getText().toString()))
                        .tune(task.speed, task.intensity, task.wind);
                TaskBook.save(this, false, next.stamp("已修改"));
                dialog.dismiss();
                startActivity(preview(this, next.encode()));
            } catch (IOException invalid) { field.setError(invalid.getMessage()); }
        });
    }

    private void expandPreview() {
        if (expanded != null || !canRun()) return;
        Dialog window = new Dialog(this, android.R.style.Theme_Material_NoActionBar_Fullscreen);
        FrameLayout root = new FrameLayout(this);
        // A running Worker owns the player's world. Move its view instead of replaying the source.
        boolean move = task.creative != null;
        EffectStage view = move ? scene : new EffectStage(this, task, false,
                reason -> notice("请收起全屏，检查绘图代码"));
        if (move) previewSlot.removeView(scene.view);
        else scene.setPaused(true);
        view.view.setClipToOutline(false);
        root.addView(view.view, -1, -1);
        Button exit = button("收起", android.graphics.Color.WHITE, 0x80202b47, v -> window.dismiss());
        exit.setTextSize(12);
        exit.setMinimumHeight(dp(38));
        exit.setMinHeight(dp(38));
        FrameLayout.LayoutParams position = new FrameLayout.LayoutParams(-2, -2, Gravity.END | Gravity.TOP);
        position.setMargins(dp(10), dp(8), dp(10), dp(8));
        root.addView(exit, position);
        window.setContentView(root);
        window.setOnDismissListener(d -> {
            if (move) {
                root.removeView(scene.view);
                if (!isDestroyed() && !isFinishing()) {
                    scene.view.setClipToOutline(true);
                    previewSlot.addView(scene.view, -1, -1);
                }
            } else view.release();
            expanded = null;
            if (active) refresh();
        });
        expanded = window;
        fullscreen(window);
    }

    private boolean touchLayers() {
        return task.program != null && task.program.hasTouchOrigin();
    }

    private void applyHomeScene() {
        // An older overlay otherwise immediately overrides the chosen wallpaper.
        if (touchLayers() && TaskSession.desktop) TaskSession.closeEffect(this);
        EffectPrefs.select(this, TaskSession.desktop ? TaskSession.effect : task, true);
        refresh();
        notice(touchLayers() ? "请回主屏，在空白处点按或拖动" : "主屏已换成跟手壁纸");
    }

    private void wallpaperOptions() {
        if (!canRun()) return;
        if (EffectPrefs.installed(this)) {
            if (TaskSession.desktop) {
                if (touchLayers()) {
                    new Prompt.Builder(this).setTitle("只在主屏跟手？")
                            .setMessage("关闭正在运行的悬浮特效，主屏使用「" + task.title + "」。在主屏空白处点按或拖动即可体验。")
                            .setNegativeButton("取消", null)
                            .setPositiveButton("主屏跟手", (d, w) -> applyHomeScene()).show();
                    return;
                }
                new Prompt.Builder(this).setTitle("跟手壁纸已启用")
                        .setMessage("主屏会跟随正在运行的桌面特效。关闭任务后会保留静态背景。"
                                + "如需单独更换壁纸场景，请先关闭当前桌面任务。")
                        .setPositiveButton("知道了", null).show();
                return;
            }
            boolean playing = EffectPrefs.playing(this);
            new Prompt.Builder(this).setTitle("跟手壁纸")
                    .setItems(new String[]{"使用「" + task.title + "」和当前参数",
                            playing ? "暂停壁纸动画" : "恢复壁纸动画", "打开系统壁纸设置"}, (d, which) -> {
                        if (which == 0) { applyHomeScene(); return; }
                        else if (which == 1) EffectPrefs.play(this, !playing);
                        else {
                            try { startActivity(new Intent(Intent.ACTION_SET_WALLPAPER)); }
                            catch (ActivityNotFoundException missing) { notice("请在系统设置中更换壁纸"); }
                            return;
                        }
                        refresh();
                        notice(EffectPrefs.playing(this) ? "回到主屏即可体验" : "已暂停壁纸动画");
                    }).show();
            return;
        }
        String help = touchLayers() ? "在主屏空白处点按或拖动，特效会跟着手指。图标和桌面手势仍由系统处理。"
                + (TaskSession.desktop ? "应用壁纸后会关闭当前悬浮特效。" : "")
                + "\n\n主屏跟手不需要悬浮窗权限。其他应用上的悬浮演示无法定位手指。"
                : "手指滑动时，桌面图标和原有手势仍可操作。\n\n只在主屏跟手无需悬浮窗权限。"
                + "要在其他应用上显示，请返回这里开启「桌面运行」。";
        new Prompt.Builder(this).setTitle("在主屏用手指玩「" + task.title + "」")
                .setMessage("确认后进入系统壁纸预览。选择「主屏幕」会将原壁纸换为当前特效。"
                        + help)
                .setNegativeButton("取消", null)
                .setPositiveButton("预览壁纸", (d, w) -> {
                    EeveeWallpaper.preview(task);
                    try {
                        startActivityForResult(new Intent(WallpaperManager.ACTION_CHANGE_LIVE_WALLPAPER)
                                .putExtra(WallpaperManager.EXTRA_LIVE_WALLPAPER_COMPONENT,
                                        new ComponentName(this, EeveeWallpaper.class)), CHOOSE_WALLPAPER);
                    } catch (ActivityNotFoundException | SecurityException missing) {
                        EeveeWallpaper.preview(null);
                        notice("系统未提供动态壁纸预览，请在系统壁纸设置中选择伊布");
                    }
                }).show();
    }

    private String particleOverlayHint() {
        return feedback.isChecked()
                ? "收到按下信号后在屏幕上方触发。没有反应时可关闭「悬浮点按反馈」改为自动演示。"
                : "触点效果在屏幕上方自动演示。打开「悬浮点按反馈」可改为按下时触发。";
    }

    private void desktopPrompt() {
        if (!canRun()) return;
        if (!Settings.canDrawOverlays(this)) {
            new Prompt.Builder(this).setTitle("允许伊布显示在其他应用上层")
                    .setMessage("在系统列表选择「伊布输入法」，打开允许开关。返回这里后，再点「" + desktop.getText() + "」。"
                            + "\n\n悬浮特效不读取屏幕，不拦截操作。只用跟手壁纸或在伊布内运行无需授权。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("去设置", (d, w) -> overlaySettings()).show();
            return;
        }
        String change = TaskSession.effect != null && !isLive() ? "将替换「" + TaskSession.effect.title + "」。" : "";
        String placement = touchLayers() ? particleOverlayHint()
                : feedback.isChecked() ? "悬浮时响应点按，不读取位置。" : sensors == null ? "悬浮时自动播放。" : "";
        new Prompt.Builder(this).setTitle((touchLayers() ? "悬浮演示「" : "在桌面运行「") + task.title + "」？")
                .setMessage(change + "伊布将退到后台。" + (EffectPrefs.installed(this) ? "主屏壁纸跟随手指。" : "悬浮窗无法跟随手指。")
                        + placement
                        + (hasSound() ? "已允许的合成声音会随特效播放，可在「声音」中关闭。" : "")
                        + (sensors == null ? "" : sensors.desktopNotice())
                        + "\n\n可在通知栏或伊布终端的「任务管理」里暂停和关闭。锁屏时隐藏，部分应用不允许显示。")
                .setNegativeButton("取消", null)
                .setPositiveButton("确认运行", (d, w) -> notificationPermission()).show();
    }

    private void overlaySettings() {
        try {
            Intent settings = new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
            if (Build.VERSION.SDK_INT < 30) settings.setData(Uri.parse("package:" + getPackageName()));
            startActivity(settings);
        } catch (ActivityNotFoundException | SecurityException unavailable) {
            notice("请在系统设置的「特殊应用权限」中允许伊布显示在其他应用上层");
        }
    }

    private void notificationPermission() {
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                && !getPreferences(MODE_PRIVATE).getBoolean("askedNotifications", false)) {
            requestedDesktop = true;
            getPreferences(MODE_PRIVATE).edit().putBoolean("askedNotifications", true).apply();
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, NOTIFY);
        } else launchDesktop();
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request == SignalChoices.PERMISSION && sensors != null) sensors.choices.permissionResult(results);
        if (request == NOTIFY && requestedDesktop) {
            requestedDesktop = false;
            if (results.length > 0) launchDesktop();
        }
    }

    private void launchDesktop() {
        if (!Settings.canDrawOverlays(this)) { desktopPrompt(); return; }
        if (!getSystemService(android.app.NotificationManager.class).areNotificationsEnabled()) {
            notice("通知未开启，回到伊布终端的「任务管理」可关闭特效");
        }
        try {
            awaitingLaunch = true;
            OverlayService.launch(this, task, sensors == null ? 0 : sensors.mask());
        } catch (SecurityException | IllegalStateException denied) {
            awaitingLaunch = false;
            notice("系统未允许后台运行，请改用应用内运行");
        }
    }

    private void applyTuning() {
        scene.tune(task);
    }

    private void slider(int index, String label, float initial) {
        LinearLayout line = row();
        line.addView(text(label, 15, INK, true));
        SeekBar bar = new SeekBar(this);
        tuning[index] = bar;
        bar.setContentDescription(label);
        bar.setMax(index == 2 ? 20 : 15);
        int start = index == 2 ? -10 : 5;
        bar.setProgress(Math.round(initial * 10) - start);
        bar.setProgressTintList(android.content.res.ColorStateList.valueOf(CLAY));
        bar.setThumbTintList(android.content.res.ColorStateList.valueOf(CLAY));
        bar.setMinimumHeight(dp(44));
        flex(line, bar, 6);
        TextView shown = text(EffectChanges.value(index, initial), 14, CLAY, true);
        shown.setGravity(Gravity.END | Gravity.CENTER_VERTICAL);
        line.addView(shown, dp(62), dp(44));
        add(page, line, 2);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar b, int step, boolean user) {
                float value = (start + step) / 10f;
                shown.setText(EffectChanges.value(index, value));
                if (!user) return;
                task = task.tune(index == 0 ? value : task.speed, index == 1 ? value : task.intensity,
                        index == 2 ? value : task.wind);
                applyTuning();
                if (isLive()) TaskSession.effect = TaskSession.effect.tune(task.speed, task.intensity, task.wind);
            }
            @Override public void onStartTrackingTouch(SeekBar bar) {}
            @Override public void onStopTrackingTouch(SeekBar bar) {
                if (isSaved()) TaskBook.save(TaskDetailActivity.this, true, task.stamp("已收藏"));
                if (isLive() && TaskSession.desktop && EffectPrefs.installed(TaskDetailActivity.this)) {
                    EffectPrefs.select(TaskDetailActivity.this, task, true);
                }
            }
        });
    }

    private void openDiscussion() {
        Entry current = capture();
        if (!current.visual() && current.script.trim().isEmpty()) { code.setError("请先输入脚本"); return; }
        Intent intent = DiscussionActivity.open(this, current);
        if (scene != null && scene.error() != null) intent.putExtra("drawError",
                sensors == null ? scene.error() : "感应特效绘制失败，请检查传感器字段和缺省值。");
        startActivity(intent);
    }

    private boolean isLive() { return TaskSession.same(task, TaskSession.effect); }
    private boolean isRunning() { return TaskSession.same(task, TaskSession.running); }
    private boolean isSaved() { return TaskBook.lookup(this, true, task.id) != null; }

    private void script(Bundle state) {
        python = TaskBook.PYTHON.equals(task.kind);
        code = editor("输入脚本，或在伊布终端描述需求", 3, 11, true);
        input = editor("选填，粘贴或导入 UTF-8 文本", 1, 5, false);
        code.setFilters(new InputFilter[]{new InputFilter.LengthFilter(ScriptRunner.LIMIT)});
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(ScriptRunner.LIMIT)});
        code.setText(task.script);
        input.setText(state != null ? state.getString("stdin", "")
                : task.sample < 4 ? "" : TaskBook.INPUTS[task.sample - 4]);
        LinearLayout editBar = row();
        language = button(python ? "Python  ▾" : "Shell  ▾", CLAY, WASH, v -> chooseLanguage());
        editBar.addView(language);
        flex(editBar, new View(this), 4);
        editBar.addView(button("改名", CLAY, PAPER, v -> rename()));
        discuss = button("讨论", CLAY, SAND, v -> openDiscussion());
        editBar.addView(discuss);
        add(page, editBar, 10);
        add(page, code, 9);
        LinearLayout sources = row();
        flex(sources, text(task.sample == 4 ? "名单 · 每行一个名字" : task.sample == 5
                ? "数字 · 用空格分隔" : "输入文本", 15, INK, true), 0);
        load = button("导入文本", CLAY, PAPER, v -> startActivityForResult(
                new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                        .setType("*/*").putExtra(Intent.EXTRA_MIME_TYPES,
                                new String[]{"text/*", "application/json", "application/xml"}), 2));
        sources.addView(load);
        add(page, sources, 8);
        add(page, input, 0);
        run = button("运行", ON_ACCENT, CLAY, v -> {
            if (isRunning()) TaskSession.stopScript();
            else preview();
        });
        add(page, run, 14);
        LinearLayout caption = row();
        flex(caption, text("上次运行结果", 16, INK, true), 0);
        save = button("另存文本", CLAY, PAPER, v -> startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE).setType("text/plain")
                .putExtra(Intent.EXTRA_TITLE, "EEVEE-output.txt"), 1));
        caption.addView(save);
        add(page, caption, 14);
        result = text("", 14, skin.dark ? INK : android.graphics.Color.WHITE, false);
        privacy.watch(code, input, result);
        result.setTypeface(Typeface.MONOSPACE);
        result.setTextIsSelectable(true);
        result.setMinLines(2);
        result.setBackground(round(skin.dark ? CARD : INK, 12));
        result.setPadding(dp(14), dp(12), dp(14), dp(12));
        add(page, result, 8);
        add(page, text("脚本限时 30 秒。运行后脚本保存在本机「最近任务」，输入和输出不写入历史。", 13, MUTED, false), 12);
        code.addTextChangedListener(new android.text.TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(android.text.Editable s) {
                if (edited != isEdited()) refresh();
            }
        });
    }

    private boolean isEdited() {
        return !task.visual() && (python != TaskBook.PYTHON.equals(task.kind)
                || !task.script.contentEquals(code.getText()));
    }

    private void chooseLanguage() {
        new Prompt.Builder(this).setTitle("脚本语言").setItems(new String[]{"Shell", "Python 3.14"},
            (d, index) -> {
                python = index == 1;
                language.setText(python ? "Python  ▾" : "Shell  ▾");
                refresh();
            }).show();
    }

    private Entry capture() {
        if (task.visual()) return task;
        String body = code.getText().toString();
        String kind = python ? TaskBook.PYTHON : TaskBook.SHELL;
        String name = task.title.equals("新建脚本") && !body.trim().isEmpty() ? kind + " 脚本" : task.title;
        return task.edit(name, kind, body);
    }

    private void rename() {
        EditText field = editor("任务名称", 1, 1, false);
        field.setSingleLine(true);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(36)});
        field.setText(task.title);
        field.selectAll();
        new Prompt.Builder(this).setTitle("任务名称").setView(field).setNegativeButton("取消", null)
            .setPositiveButton("保存", (d, w) -> {
                String name = field.getText().toString().trim();
                if (name.isEmpty()) return;
                task = capture().rename(name);
                for (boolean saved : new boolean[]{false, true}) {
                    Entry old = TaskBook.lookup(this, saved, task.id);
                    if (old != null) TaskBook.save(this, saved, old.rename(name));
                }
                refresh();
            }).show();
    }

    private void toggleFavorite() {
        Entry current = capture();
        if (!current.visual() && current.script.trim().isEmpty()) { code.setError("请先输入脚本"); return; }
        boolean remove = TaskBook.lookup(this, true, current.id) != null;
        if (remove) TaskBook.remove(this, true, current.id);
        else if (!TaskBook.save(this, true, current.stamp("已收藏"))) {
            notice("已收藏 24 个任务，请先移除一个");
            return;
        }
        task = current;
        refresh();
        notice(remove ? "已取消收藏" : "已加入收藏");
    }

    private void preview() {
        Entry current = capture();
        String stdin = input.getText().toString();
        if (current.script.trim().isEmpty()) { code.setError("请先输入脚本"); return; }
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(code.getWindowToken(), 0);
        new Prompt.Builder(this).setTitle("运行「" + current.title + "」？")
            .setMessage(current.script + "\n\n" + current.kind + "  ·  " + stdin.length()
                    + " 字符输入\n脚本会保存在本机「最近任务」。请勿在脚本中写入密钥。")
            .setNegativeButton("返回修改", null)
            .setPositiveButton("确认运行", (dialog, which) -> {
                if (TaskSession.running != null) { notice("请先在「任务管理」关闭运行中的脚本"); return; }
                task = current;
                TaskSession.run(this, current, stdin);
            }).show();
    }

    private boolean hasSound() {
        return task.creative != null && SynthBus.uses(task.creative.source);
    }

    private void syncPreviewSound() {
        if (scene != null && scene.view instanceof CreativeView effect)
            effect.soundForeground(resumed && !soundStopped);
    }

    private void refresh() {
        title.setText(task.title);
        edited = isEdited();
        favorite.setText(!edited && isSaved() ? "★ 已收藏" : "☆ 收藏");
        if (task.visual()) {
            boolean live = isLive();
            // Closing a live task leaves its visual preview open. Do not resume sound from that preview.
            if (previousLive != live) {
                previousLive = live;
                soundStopped = !live;
                syncPreviewSound();
            }
            boolean global = live && TaskSession.desktop;
            if (live && task != TaskSession.effect) {
                task = TaskSession.effect;
                applyTuning();
                tuning[0].setProgress(Math.round(task.speed * 10) - 5);
                if (tuning[1] != null) tuning[1].setProgress(Math.round(task.intensity * 10) - 5);
                if (tuning[2] != null) tuning[2].setProgress(Math.round(task.wind * 10) + 10);
            }
            status.setText(live ? TaskSession.effect.status : "预览");
            status.setBackground(round(live ? SELECTED : SAND, 10));
            pause.setVisibility(live ? View.VISIBLE : View.GONE);
            pause.setText(TaskSession.paused ? "继续" : "暂停");
            desktop.setVisibility(global ? View.GONE : View.VISIBLE);
            run.setText(live ? "关闭任务" : "应用内运行");
            ((LinearLayout.LayoutParams)run.getLayoutParams()).setMarginStart(live ? dp(6) : 0);
            run.setTextColor(global ? ON_ACCENT : CLAY);
            surface(run, global ? CLAY : SAND, 11);
            boolean installed = EffectPrefs.installed(this);
            wallpaper.setText(touchLayers() ? "主屏跟手" : installed ? "壁纸设置" : "跟手壁纸");
            boolean allowWallpaper = installed || VisualCapabilities.liveWallpaper(this);
            wallpaper.setVisibility(allowWallpaper ? View.VISIBLE : View.GONE);
            feedback.setChecked(EffectPrefs.taps(this));
            scope.setText(global ? (installed ? "关闭特效后，主屏会保留静态背景。" : "可从通知或「任务管理」暂停、关闭。")
                    : installed ? "主屏使用伊布壁纸。桌面运行可在其他应用上显示。"
                    : "跟手壁纸用于主屏。桌面运行可在其他应用上显示。");
            if (task.program != null) {
                scope.setText("design-0".equals(task.id)
                        ? "「主屏跟手」会更换壁纸。想保留壁纸，可用 Shizuku 试用 60 秒。普通悬浮演示无法定位手指。"
                        : touchLayers()
                        ? "要跟随手指，请选「主屏跟手」或在伊布内体验。悬浮演示无法定位手指。"
                        : "在伊布内和跟手壁纸上可以互动。悬浮窗无法定位触点。");
            }
            if (task.creative != null) {
                boolean failed = scene.error() != null;
                discuss.setText(failed ? "修复" : "讨论");
                if (failed) status.setText("预览失败");
                scope.setText(failed ? "点「代码」修改，或点「修复」去讨论。"
                        : sensors != null ? "按需切换感应。普通感应可随桌面特效运行，暂停或锁屏后停止。缺少读数时可试试触摸。"
                        : "fx-rail".equals(task.id) ? "画出轨道后放球闯关。切换全屏可继续这一局，其他应用上只展示自动演示。"
                        : "fx-lagoon".equals(task.id) ? "长按水面投喂，拖动拨水。在伊布里可以倾斜手机。主屏壁纸也能用手指喂鱼。"
                        : "离线画布 · 直接拖动画面试用。主屏壁纸支持跟手，其他应用上只能响应点按信号。密度和风力取决于绘图代码。");
            }
            if (!allowWallpaper && !global && scene.error() == null)
                scope.setText("本机暂不可设动态壁纸。可在伊布内跟手互动，桌面悬浮无法定位触点。");
            scene.setPaused(!active || (expanded != null && task.creative == null) || (live ? TaskSession.paused
                    : task.program == null && task.creative == null));
            if (global && awaitingLaunch && active) {
                awaitingLaunch = false;
                moveTaskToBack(true);
            }
            return;
        }
        boolean working = isRunning();
        boolean ended = !edited && TaskSession.same(task, TaskSession.finished);
        boolean wasRunning = !code.isEnabled();
        status.setText(working ? "运行中" : ended ? TaskSession.finished.status : "待运行");
        status.setBackground(round(working ? SELECTED : SAND, 10));
        for (View v : new View[]{language, code, input, load, discuss}) v.setEnabled(!working);
        run.setText(working ? "停止运行" : ended ? "再次运行" : "运行");
        output = ended ? TaskSession.output : "";
        save.setVisibility(output.isEmpty() ? View.GONE : View.VISIBLE);
        result.setText(working ? "正在执行…" : !ended ? "等待运行" : output.isEmpty() ? "没有输出" : output);
        if (wasRunning && ended) scroll.post(() -> scroll.smoothScrollTo(0, Math.max(0, result.getTop() - dp(65))));
    }

    @Override protected void onStart() {
        super.onStart();
        if (task == null) return;
        active = true;
        TaskSession.watch(changes);
        refresh();
    }

    @Override protected void onResume() {
        super.onResume();
        resumed = true;
        syncPreviewSound();
        if (sensors != null) sensors.resume(true);
    }

    @Override protected void onPause() {
        performance.cancel();
        resumed = false;
        syncPreviewSound();
        if (sensors != null) sensors.resume(false);
        super.onPause();
    }

    @Override protected void onStop() {
        active = false;
        if (sensors != null) sensors.leave();
        if (expanded != null) expanded.dismiss();
        awaitingLaunch = false;
        if (scene != null) scene.setPaused(true);
        TaskSession.unwatch(changes);
        super.onStop();
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        if (task == null) return;
        ProgramTransfer.put(this, state, "task", capture().encode());
        if (sensors != null) sensors.choices.saveState(state);
        state.putBoolean("requestedDesktop", requestedDesktop);
        if (input != null) state.putString("stdin", input.getText().toString());
    }

    @Override protected void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request, code, data);
        if (request == CHOOSE_WALLPAPER) {
            EeveeWallpaper.preview(null);
            if (code == RESULT_OK) applyHomeScene();
            else refresh();
            return;
        }
        if (code != RESULT_OK || data == null || data.getData() == null) return;
        Uri uri = data.getData();
        if (!"content".equals(uri.getScheme())) { notice("请选择系统文件"); return; }
        if (request == 2) {
            io.execute(() -> importText(uri));
            return;
        }
        if (request != 1) return;
        String text = output;
        if (text.isEmpty()) { notice("输出已失效，请重新运行并保存"); return; }
        io.execute(() -> {
            try (OutputStream stream = getContentResolver().openOutputStream(uri, "wt")) {
                if (stream == null) throw new IOException();
                stream.write(text.getBytes(UTF_8));
            } catch (IOException | RuntimeException e) {
                runOnUiThread(() -> notice("无法保存到所选位置"));
                return;
            }
            runOnUiThread(() -> notice("已保存输出"));
        });
    }

    private void importText(Uri uri) {
        try (InputStream stream = getContentResolver().openInputStream(uri)) {
            if (stream == null) throw new IOException();
            InputStreamReader reader = new InputStreamReader(stream, UTF_8.newDecoder());
            char[] buffer = new char[2048];
            StringBuilder text = new StringBuilder();
            for (int n; (n = reader.read(buffer)) != -1;) {
                if (text.length() + n > ScriptRunner.LIMIT) {
                    runOnUiThread(() -> notice("文本超过 " + ScriptRunner.LIMIT + " 字符，未导入"));
                    return;
                }
                text.append(buffer, 0, n);
            }
            if (text.length() > 0 && text.charAt(0) == '\ufeff') text.deleteCharAt(0);
            if (text.indexOf("\u0000") >= 0) throw new IOException();
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || isRunning()) return;
                if (input.length() == 0) input.setText(text);
                else new Prompt.Builder(this).setTitle("用文件内容替换标准输入？")
                        .setNegativeButton("取消", null)
                        .setPositiveButton("替换", (d, w) -> input.setText(text)).show();
            });
        } catch (IOException | RuntimeException e) {
            runOnUiThread(() -> notice("无法读取，请选择 UTF-8 文本文件"));
        }
    }

    private void notice(String message) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show();
    }

    @Override protected void onDestroy() {
        if (scene != null) scene.release();
        io.shutdownNow();
        if (isFinishing()) ProgramTransfer.forget(this, getIntent(), "task");
        super.onDestroy();
    }
}
