package ime.eevee;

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

import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.util.Locale;

public final class MainActivity extends Page {
    private final Runnable updateTerminal = this::refreshTask;
    private TextView date, greeting, keyboardState, speech, terminalState;
    private TextView ownerState, webState, recentState;
    private Button activate;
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
        new Prompt.Builder(this).setTitle("听写设置")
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
        new Prompt.Builder(this).setTitle("离线听写说明").setView(scroller)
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
        LinearLayout terminal = row();
        surface(terminal, CLAY, 16);
        terminal.setPadding(dp(16), dp(13), dp(12), dp(13));
        ImageView symbol = new ImageView(this);
        symbol.setImageDrawable(icon(R.drawable.home_terminal, ON_ACCENT, 26));
        symbol.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        terminal.addView(symbol, dp(26), dp(26));
        LinearLayout copy = column();
        add(copy, text("伊布终端", 17, ON_ACCENT, true), 0);
        terminalState = text("", 13, ON_ACCENT, false);
        terminalState.setAlpha(.9f);
        add(copy, terminalState, 2);
        flex(terminal, copy, 13);
        ImageView arrow = new ImageView(this);
        arrow.setImageDrawable(icon(R.drawable.home_next, ON_ACCENT, 18));
        arrow.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        terminal.addView(arrow, dp(18), dp(18));
        terminal.setOnClickListener(v -> open(TerminalActivity.class));
        add(hub, terminal, 0);

        LinearLayout links = row();
        links.setGravity(android.view.Gravity.TOP);
        boolean compact = compactLabels();
        shortcut(links, compact ? "聊天" : "和伊布聊聊", R.drawable.home_chat, CLAY, WASH, v -> open(ChatActivity.class));
        shortcut(links, compact ? "网页" : "网页中心", R.drawable.home_web, 0xFF19766E, 0xFFD7F6ED, v -> open(WebActivity.class));
        shortcut(links, compact ? "AI" : "AI 能力", R.drawable.home_ai, 0xFF754AB4, 0xFFF0E8FF, v -> open(AiSettingsActivity.class));
        add(hub, links, 6);
        add(page, hub, -27);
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
        TaskSession.watch(updateTerminal);
        RuntimeTasks.watch(updateTerminal);
        DesktopTask.watch(updateTerminal);
        MiniService.watch(updateTerminal);
        GenerationQueue.get(this).watch(updateTerminal);
    }

    @Override protected void onStop() {
        TaskSession.unwatch(updateTerminal);
        RuntimeTasks.unwatch(updateTerminal);
        DesktopTask.unwatch(updateTerminal);
        MiniService.unwatch(updateTerminal);
        GenerationQueue.get(this).unwatch(updateTerminal);
        super.onStop();
    }

    private void refreshTask() {
        GenerationQueue queue = GenerationQueue.get(this);
        int running = queue.running(), waiting = queue.waiting();
        if (running + waiting > 0) {
            String progress = running > 0 ? running + " 个生成中" : "";
            if (waiting > 0) progress += (running > 0 ? " · " : "") + waiting + " 个排队";
            terminalState.setText(progress);
            return;
        }
        boolean busy = TaskSession.running != null || TaskSession.effect != null || TaskSession.filters != null
                || !AutomationService.ids().isEmpty() || !TextUtils.isEmpty(MiniService.active(true)) || !TextUtils.isEmpty(MiniService.active(false))
                || !MiniService.programs().isEmpty() || !DesktopTask.all(this).isEmpty()
                || !RuntimeTasks.list(this, java.util.Collections.emptyList(), java.util.Collections.emptyList()).isEmpty();
        terminalState.setText(busy ? "查看当前任务 · 作品 · 桌面" : "创作与任务 · 作品 · 桌面");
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
