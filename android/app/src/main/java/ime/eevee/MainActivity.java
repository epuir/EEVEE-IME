package ime.eevee;

import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.Intent;
import android.os.Bundle;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.View;
import android.view.inputmethod.InputMethodInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.time.Instant;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
import java.util.Locale;

public final class MainActivity extends Page {
    private final Runnable updateRecent = this::refreshTask;
    private TextView date, greeting, keyboardState, speech, latestTitle, latestWhen, latestDetail;
    private ImageView latestIcon;
    private TextView ownerState, webState, recentState;
    private Button activate;
    private LinearLayout latestCard;
    private boolean enabled;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        int margin = page.getPaddingLeft();
        page.setPadding(margin, 0, margin, dp(28));
        page.setClipToPadding(false);
        if (android.os.Build.VERSION.SDK_INT < 35) getWindow().setStatusBarColor(skin.soft);
        hero();
        new OverlayResumeRow(this);
        recent();
        keyboard();
        add(page, text("记忆与偏好", 18, INK, true), 22);
        LinearLayout memory = column();
        panel(memory);
        ownerState = preference(memory, "主人记忆", R.drawable.home_heart, v -> open(OwnerMemoryActivity.class));
        webState = preference(memory, "网页记忆", R.drawable.home_folder, v -> open(WebMemoryActivity.class));
        recentState = preference(memory, "最近网站", R.drawable.home_history, v -> open(RecentSitesActivity.class));
        add(page, memory, 10);
    }

    private void keyboard() {
        LinearLayout title = row();
        title.addView(text("伊布键盘", 18, INK, true));
        keyboardState = text("", 12, MUTED, false);
        flex(title, keyboardState, 10);
        activate = button("", CLAY, WASH, v -> {
            if (enabled) getSystemService(InputMethodManager.class).showInputMethodPicker();
            else startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS));
        });
        activate.setTextSize(13);
        title.addView(activate);
        add(page, title, 12);
        LinearLayout group = column();
        panel(group);
        LinearLayout tryout = column();
        tryout.setPadding(dp(14), dp(14), dp(14), dp(12));
        EditText trial = editor("试试拼音，输入 nihaosj", 1, 5, false);
        trial.setId(R.id.keyboard_trial);
        trial.setInputType(trial.getInputType() & ~android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        trial.setContentDescription("试试拼音，输入 nihaosj，选择你好世界");
        trial.setBackground(round(PAPER, 13));
        trial.setHintTextColor(skin.blend(INK, 66));
        trial.setTextSize(15);
        trial.setMinHeight(dp(48));
        add(tryout, trial, 0);
        add(tryout, text("空格左右滑动移光标，长按说话，上滑取消。", 12, MUTED, false), 8);
        group.addView(tryout);
        preference(group, "打字与手感", R.drawable.home_keyboard,
                v -> open(TypingSettingsActivity.class)).setText("词库、联想与按键");
        speech = preference(group, "听写设置", R.drawable.keyboard_mic, v -> voiceSettings(speech));
        speech.setText(voiceLabel());
        preference(group, "输入设置", R.drawable.home_keyboard,
                v -> startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS))).setText("管理系统键盘");
        add(page, group, 7);
    }

    private TextView preference(LinearLayout parent, String name, int icon, View.OnClickListener run) {
        if (parent.getChildCount() > 0) divider(parent, 49);
        LinearLayout line = row();
        line.setMinimumHeight(dp(55));
        surface(line, android.graphics.Color.TRANSPARENT, 15);
        line.setPadding(dp(16), dp(9), dp(13), dp(9));
        TextView title = text(name, 15, INK, false);
        title.setGravity(android.view.Gravity.CENTER_VERTICAL);
        title.setCompoundDrawablesRelative(icon(icon, CLAY, 20), null, null, null);
        title.setCompoundDrawablePadding(dp(12));
        line.addView(title);
        TextView value = text("", 13, MUTED, false);
        value.setGravity(android.view.Gravity.END | android.view.Gravity.CENTER_VERTICAL);
        value.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, skin.blend(INK, 52), 15), null);
        value.setCompoundDrawablePadding(dp(6));
        flex(line, value, 10);
        line.setOnClickListener(run);
        add(parent, line, 0);
        return value;
    }

    private String voiceLabel() {
        return VoiceInput.useSystem(this) ? "系统识别 · 可能联网" : "SenseVoice · 离线识别";
    }

    private void voiceSettings(TextView current) {
        int[] selected = {VoiceInput.useSystem(this) ? 1 : 0};
        new AlertDialog.Builder(this).setTitle("听写设置")
                .setSingleChoiceItems(new String[]{"SenseVoice 离线识别（推荐）", "系统语音识别（可能联网）"},
                        selected[0], (dialog, index) -> selected[0] = index)
                .setNeutralButton("模型说明", (dialog, which) -> modelInfo())
                .setNegativeButton("取消", null)
                .setPositiveButton("保存", (dialog, which) -> {
                    getSharedPreferences("keyboard", MODE_PRIVATE).edit().putBoolean("useSystemDictation", selected[0] == 1)
                            .remove("systemSpeechNotice").apply();
                    current.setText(voiceLabel());
                }).show();
    }

    private void modelInfo() {
        TextView content = text("内置听写只用伊布的麦克风权限。录音仅在内存中处理，每段最长 30 秒。长按空格边说边出字，松开校正整句，上滑取消。点麦克风听写会在停顿后自动结束。\n\n"
                + "SenseVoiceSmall 由阿里巴巴集团 FunAudioLLM / FunASR 团队开发。使用 sherpa-onnx 提供的 INT8 量化模型，在手机 CPU 上自动识别语种。\n\n"
                + "原始模型\nhttps://huggingface.co/FunAudioLLM/SenseVoiceSmall\n\n"
                + "模型许可\nhttps://github.com/QwenAudio/SenseVoice/blob/main/MODEL_LICENSE.md\n\n"
                + "模型转换与运行库\nhttps://github.com/k2-fsa/sherpa-onnx", 14, INK, false);
        content.setPadding(dp(24), dp(12), dp(24), dp(8));
        android.text.util.Linkify.addLinks(content, android.text.util.Linkify.WEB_URLS);
        android.widget.ScrollView scroller = new android.widget.ScrollView(this);
        scroller.addView(content);
        new AlertDialog.Builder(this).setTitle("离线听写说明").setView(scroller)
                .setPositiveButton("知道了", null).show();
    }

    private void open(Class<?> activity) {
        startActivity(new Intent(this, activity));
    }

    private ImageView portrait() {
        ImageView view = new ImageView(this);
        view.setImageResource(skin.image);
        view.setScaleType(ImageView.ScaleType.FIT_CENTER);
        view.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        return view;
    }

    private void mark(Button button, int drawable, int tint) {
        button.setCompoundDrawablesRelative(icon(drawable, tint, 17), null, null, null);
        button.setCompoundDrawablePadding(dp(6));
        button.setTextSize(14);
    }

    private void hero() {
        ImageView buddy = portrait();
        buddy.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_YES);
        buddy.setContentDescription(skin.name + "，更换皮肤");
        buddy.setOnClickListener(v -> open(AppearanceActivity.class));
        HomeSky sky = new HomeSky(this, buddy);
        LinearLayout heading = row();
        TextView title = text("伊布小屋", 19, INK, true);
        title.setGravity(android.view.Gravity.CENTER_VERTICAL);
        title.setCompoundDrawablesRelative(icon(R.drawable.home_house, INK, 22), null, null, null);
        title.setCompoundDrawablePadding(dp(7));
        flex(heading, title, 0);
        Button appearance = button("外观", INK, CARD, v -> open(AppearanceActivity.class));
        mark(appearance, R.drawable.home_shirt, INK);
        appearance.setTextSize(13);
        surface(appearance, skin.dark ? skin.blend(INK, 10) : 0xAAFFFFFF, 23);
        heading.addView(appearance);
        add(sky, heading, 0);

        LinearLayout scene = row(), message = column();
        date = text("", 13, MUTED, false);
        greeting = text("", 29, INK, true);
        add(message, date, 0);
        add(message, greeting, 6);
        add(message, text("我是" + skin.name + (compactLabels() ? "。" : "，\n今天想一起做点什么？"), 14, INK, false), 4);
        message.setPadding(dp(3), 0, 0, dp(12));
        scene.addView(message, new LinearLayout.LayoutParams(0, -2, .55f));
        scene.addView(buddy, new LinearLayout.LayoutParams(0, dp(154), .45f));
        add(sky, scene, 3);
        LinearLayout.LayoutParams banner = new LinearLayout.LayoutParams(-1, -2);
        banner.leftMargin = banner.rightMargin = -dp(16);
        page.addView(sky, banner);

        LinearLayout hub = column();
        panel(hub);
        hub.setPadding(dp(12), dp(12), dp(12), dp(7));
        LinearLayout actions = row();
        actions.setBaselineAligned(false);
        heroAction(actions, "伊布终端", R.drawable.home_terminal, true, TerminalActivity.class);
        heroAction(actions, "和伊布聊聊", R.drawable.home_chat, false, ChatActivity.class);
        add(hub, actions, 0);

        LinearLayout links = row();
        links.setGravity(android.view.Gravity.TOP);
        boolean compact = compactLabels();
        shortcut(links, compact ? "桌面" : "我的桌面", R.drawable.home_desktop, CLAY, SAND, v -> DesktopManager.show(this));
        shortcut(links, compact ? "作品" : "我的作品", R.drawable.home_folder, 0xFF966025, 0xFFFFEED1, v -> open(TerminalLibraryActivity.class));
        shortcut(links, compact ? "网页" : "网页中心", R.drawable.home_web, 0xFF19766E, 0xFFD7F6ED, v -> open(WebActivity.class));
        shortcut(links, compact ? "AI" : "AI 能力", R.drawable.home_ai, 0xFF754AB4, 0xFFF0E8FF, v -> open(AiSettingsActivity.class));
        add(hub, links, 9);
        add(page, hub, -27);
    }

    private void heroAction(LinearLayout parent, String label, int symbol, boolean primary, Class<?> screen) {
        LinearLayout target = row();
        surface(target, primary ? CLAY : WASH, 15);
        target.setGravity(android.view.Gravity.CENTER);
        target.setMinimumHeight(dp(54));
        target.setPadding(dp(5), dp(8), dp(5), dp(8));
        TextView name = text(label, 15, primary ? ON_ACCENT : INK, true);
        name.setGravity(android.view.Gravity.CENTER);
        if (getResources().getConfiguration().screenWidthDp >= 355 * getResources().getConfiguration().fontScale) {
            name.setCompoundDrawablesRelative(icon(symbol, primary ? ON_ACCENT : CLAY, 20), null, null, null);
            name.setCompoundDrawablePadding(dp(8));
        }
        target.addView(name);
        target.setOnClickListener(v -> open(screen));
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(0, -1, 1);
        if (!primary) params.setMarginStart(dp(9));
        parent.addView(target, params);
    }

    private void recent() {
        latestCard = row();
        panel(latestCard);
        latestCard.setPadding(dp(14), dp(13), dp(14), dp(13));
        latestIcon = badge(R.drawable.home_history, CLAY, WASH, 42, 10);
        latestCard.addView(latestIcon);
        LinearLayout copy = column();
        latestTitle = text("", 15, INK, true);
        latestTitle.setSingleLine(true);
        latestTitle.setEllipsize(TextUtils.TruncateAt.END);
        add(copy, latestTitle, 0);
        latestDetail = text("", 12, MUTED, false);
        latestDetail.setMaxLines(2);
        latestDetail.setEllipsize(TextUtils.TruncateAt.END);
        add(copy, latestDetail, 3);
        flex(latestCard, copy, 11);
        latestWhen = text("", 13, CLAY, true);
        latestWhen.setPadding(dp(6), 0, 0, 0);
        latestWhen.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 15), null);
        latestWhen.setGravity(android.view.Gravity.CENTER_VERTICAL);
        latestWhen.setCompoundDrawablePadding(dp(2));
        latestCard.addView(latestWhen);
        add(page, latestCard, 13);
    }

    @Override protected void onResume() {
        super.onResume();
        LocalDateTime now = LocalDateTime.now();
        date.setText(now.format(DateTimeFormatter.ofPattern("M月d日   EEEE", Locale.CHINA)));
        int h = now.getHour();
        greeting.setText(h < 5 ? "夜深了！" : h < 11 ? "早上好！" : h < 14 ? "中午好！" : h < 18 ? "下午好！" : "晚上好！");
        OwnerMemory.Snapshot owner = OwnerMemory.view(this);
        if (owner.enabled) greeting.setText(owner.greeting);
        greeting.setTextSize(!owner.enabled ? 29 : owner.greeting.length() > 8 ? 19 : 23);
        ownerState.setText(!owner.problem.isEmpty() ? "查看状态" : !owner.enabled ? "称呼 · 偏好"
                : owner.learn ? "正在学习" : "已启用");
        webState.setText(WebMemory.enabled(this) ? "短期已开启" : "短期 · 官网");
        recentState.setText(RecentSites.enabled(this) ? "本机记录已开启"
                : WebMemory.enabled(this) ? "仅短期记录" : "查看与设置");
        refreshTask();
        refreshKeyboard();
    }

    @Override protected void onStart() {
        super.onStart();
        TaskSession.watch(updateRecent);
        RuntimeTasks.watch(updateRecent);
        DesktopTask.watch(updateRecent);
        MiniService.watch(updateRecent);
        GenerationQueue.get(this).watch(updateRecent);
    }

    @Override protected void onStop() {
        TaskSession.unwatch(updateRecent);
        RuntimeTasks.unwatch(updateRecent);
        DesktopTask.unwatch(updateRecent);
        MiniService.unwatch(updateRecent);
        GenerationQueue.get(this).unwatch(updateRecent);
        super.onStop();
    }

    private void refreshTask() {
        GenerationQueue queue = GenerationQueue.get(this);
        int running = queue.running(), waiting = queue.waiting();
        if (running + waiting > 0) {
            latestIcon.setImageDrawable(icon(R.drawable.home_terminal, CLAY, 22));
            latestTitle.setText(running > 0 ? "终端正在生成" : "终端任务排队中");
            String progress = running + " 个生成中" + (waiting == 0 ? "" : " · " + waiting + " 个排队");
            String detail = progress + " · 完成后自动保存";
            latestDetail.setText(detail);
            latestWhen.setText("管理");
            latestCard.setOnClickListener(v -> open(TerminalActivity.class));
            return;
        }
        TaskBook.Entry live = TaskSession.running != null ? TaskSession.running : TaskSession.effect;
        boolean automation = !TextUtils.isEmpty(MiniService.active(true));
        boolean floating = !TextUtils.isEmpty(MiniService.active(false));
        FilterPlan filters = TaskSession.filters;
        java.util.List<ProgramWindows> programs = MiniService.programs();
        java.util.List<DesktopTask> desktop = DesktopTask.all(this);
        java.util.List<RuntimeTasks> runtime = RuntimeTasks.list(this, desktop, programs);
        if (live != null || automation || floating || filters != null || !programs.isEmpty()
                || !desktop.isEmpty() || !runtime.isEmpty()) {
            boolean desktopOnly = live == null && !automation && !floating && filters == null && programs.isEmpty()
                    && runtime.stream().allMatch(job -> job.home != null && !job.hasApp());
            latestIcon.setImageDrawable(icon(desktopOnly ? R.drawable.home_desktop : R.drawable.home_terminal, CLAY, 22));
            latestTitle.setText(!programs.isEmpty() ? programs.get(0).title : live != null ? live.title : filters != null ? filters.now().title
                    : automation ? "自动化任务" : floating ? "悬浮组件"
                    : desktopOnly ? CodeBook.title(desktop.get(desktop.size() - 1).source) : "当前任务");
            latestWhen.setText("管理");
            latestDetail.setText(desktopOnly ? "我的桌面 · " + DesktopManager.summary(this, desktop) : "在终端管理当前任务");
            latestCard.setOnClickListener(v -> open(TerminalActivity.class));
            return;
        }
        java.util.List<TerminalWorks.Item> items = TerminalWorks.list(this, TerminalWorks.ALL);
        TerminalWorks.Item last = items.isEmpty() ? null : items.get(0);
        latestTitle.setText(last != null ? last.title : "试试窗沿接雨");
        latestIcon.setImageDrawable(icon(last == null ? R.drawable.task_rain : R.drawable.home_history, CLAY, 22));
        String when = "";
        if (last != null && last.when > 0) {
            LocalDateTime changed = LocalDateTime.ofInstant(Instant.ofEpochMilli(last.when), ZoneId.systemDefault());
            boolean today = changed.toLocalDate().equals(LocalDateTime.now().toLocalDate());
            when = changed.format(DateTimeFormatter.ofPattern(today ? "HH:mm 更新" : "M 月 d 日", Locale.CHINA));
        }
        latestWhen.setText(last == null ? "预览" : "继续");
        latestDetail.setText(last != null ? "上次使用 · " + last.type + (when.isEmpty() ? "" : " · " + when)
                : "拖动木槽接雨滴");
        latestCard.setOnClickListener(v -> {
            if (last == null) startActivity(new Intent(this, TaskDetailActivity.class)
                    .putExtra("task", TaskBook.sample(0).encode()));
            else last.open(this);
        });
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && activate != null) refreshKeyboard();
    }

    private void refreshKeyboard() {
        ComponentName keyboard = new ComponentName(this, KeyboardService.class);
        enabled = false;
        for (InputMethodInfo info : getSystemService(InputMethodManager.class).getEnabledInputMethodList()) {
            if (keyboard.equals(info.getComponent())) enabled = true;
        }
        String selected = Settings.Secure.getString(getContentResolver(), Settings.Secure.DEFAULT_INPUT_METHOD);
        boolean active = selected != null && keyboard.equals(ComponentName.unflattenFromString(selected));
        keyboardState.setText(active ? "正在使用" : enabled ? "已启用" : "尚未启用");
        activate.setText(active ? "切换键盘" : enabled ? (compactLabels() ? "选用" : "选用伊布键盘")
                : (compactLabels() ? "启用" : "启用伊布键盘"));
        activate.setTextColor(active ? CLAY : ON_ACCENT);
        surface(activate, active ? CARD : CLAY, 14);
    }
}
