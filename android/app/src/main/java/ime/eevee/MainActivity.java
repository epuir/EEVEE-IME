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
    private TextView date, greeting, keyboardState, service, latestTitle, latestWhen, latestDetail;
    private Button activate;
    private LinearLayout latestCard;
    private boolean enabled;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        LinearLayout heading = row();
        heading.addView(portrait(), dp(36), dp(36));
        flex(heading, text("伊布小屋", 21, INK, true), 10);
        Button appearance = button("外观", INK, WHITE, v -> open(AppearanceActivity.class));
        mark(appearance, R.drawable.home_shirt, CLAY);
        card(appearance);
        heading.addView(appearance);
        add(page, heading, 0);
        hero();
        recent();
        LinearLayout shortcuts = row();
        service = shortcut(shortcuts, "AI 能力", R.drawable.home_ai, SAND, 0,
                v -> open(AiSettingsActivity.class));
        keyboardState = shortcut(shortcuts, "输入设置", R.drawable.home_keyboard, SELECTED, 10,
                v -> startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS)));
        add(page, shortcuts, 12);

        LinearLayout test = row();
        flex(test, text("试试拼音", 17, INK, true), 0);
        activate = button("", CLAY, WASH, v -> {
            if (enabled) getSystemService(InputMethodManager.class).showInputMethodPicker();
            else startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS));
        });
        test.addView(activate);
        add(page, test, 12);
        add(page, editor("输入 nihaosj，选择「你好世界」", 1, 5, false), 6);
        add(page, text("拼音在本机处理。点「AI 指令」可编写需求。", 13, MUTED, false), 7);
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
        LinearLayout scene = row(), message = column();
        date = text("", 12, MUTED, false);
        greeting = text("", 25, INK, true);
        add(message, date, 0);
        add(message, greeting, 4);
        add(message, text("我是" + skin.name + "，\n今天想一起做点什么？", 13, MUTED, false), 4);
        scene.addView(message, new LinearLayout.LayoutParams(0, -2, 0.56f));
        scene.addView(buddy, new LinearLayout.LayoutParams(0, dp(122), 0.44f));
        add(sky, scene, 0);
        LinearLayout actions = row();
        Button terminal = button("终端任务中心", WHITE, CLAY, v -> open(TerminalActivity.class));
        mark(terminal, R.drawable.home_terminal, WHITE);
        Button chat = button("和伊布聊聊", INK, WHITE, v -> open(ChatActivity.class));
        chat.setContentDescription("AI 对话，和伊布聊聊");
        mark(chat, R.drawable.home_chat, CLAY);
        actions.addView(terminal, new LinearLayout.LayoutParams(0, -2, 1.14f));
        flex(actions, chat, 10);
        add(sky, actions, 10);
        add(page, sky, 12);
    }

    private void recent() {
        LinearLayout caption = row();
        flex(caption, text("最近在做", 17, INK, true), 0);
        Button all = button("全部任务", CLAY, PAPER, v -> open(TerminalActivity.class));
        all.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 15), null);
        all.setCompoundDrawablePadding(dp(3));
        all.setTextSize(13);
        all.setPadding(dp(10), 0, 0, 0);
        caption.addView(all);
        add(page, caption, 10);

        latestCard = column();
        card(latestCard);
        latestCard.setPadding(dp(15), dp(14), dp(15), dp(14));
        LinearLayout heading = row();
        latestTitle = text("", 16, INK, true);
        latestTitle.setSingleLine(true);
        latestTitle.setEllipsize(TextUtils.TruncateAt.END);
        latestTitle.setCompoundDrawablesRelative(icon(R.drawable.home_folder, CLAY, 20), null, null, null);
        latestTitle.setCompoundDrawablePadding(dp(8));
        flex(heading, latestTitle, 0);
        latestWhen = text("", 12, MUTED, false);
        latestWhen.setPadding(dp(8), 0, 0, 0);
        heading.addView(latestWhen);
        add(latestCard, heading, 0);
        latestDetail = text("", 14, MUTED, false);
        latestDetail.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 16), null);
        latestDetail.setCompoundDrawablePadding(dp(8));
        add(latestCard, latestDetail, 8);
        add(page, latestCard, 4);
    }

    private TextView shortcut(LinearLayout parent, String name, int id, int color,
                              int start, View.OnClickListener action) {
        LinearLayout box = row();
        card(box);
        box.setPadding(dp(10), dp(14), dp(10), dp(14));
        ImageView badge = new ImageView(this);
        badge.setImageDrawable(icon(id, CLAY, 20));
        badge.setPadding(dp(8), dp(8), dp(8), dp(8));
        badge.setBackground(round(color, 11));
        box.addView(badge, dp(36), dp(36));
        LinearLayout labels = column();
        add(labels, text(name, 15, INK, true), 0);
        TextView state = text("", 12, MUTED, false);
        state.setSingleLine(true);
        state.setEllipsize(TextUtils.TruncateAt.END);
        add(labels, state, 3);
        flex(box, labels, 9);
        box.setOnClickListener(action);
        flex(parent, box, start);
        return state;
    }

    @Override protected void onResume() {
        super.onResume();
        LocalDateTime now = LocalDateTime.now();
        date.setText(now.format(DateTimeFormatter.ofPattern("M 月 d 日    EEEE", Locale.CHINA)));
        int h = now.getHour();
        greeting.setText(h < 5 ? "夜深了！" : h < 11 ? "早上好！" : h < 14 ? "中午好！" : h < 18 ? "下午好！" : "晚上好！");
        AiProfile profile = AiClient.current(this);
        service.setText(profile == null ? "设置服务" : profile.service.label);
        refreshTask();
        refreshKeyboard();
    }

    @Override protected void onStart() {
        super.onStart();
        TaskSession.watch(updateRecent);
    }

    @Override protected void onStop() {
        TaskSession.unwatch(updateRecent);
        super.onStop();
    }

    private void refreshTask() {
        TaskBook.Entry last = TaskBook.latest(this);
        latestTitle.setText(last != null ? last.title : "试试第一个终端任务");
        String when = "";
        if (last != null && last.when > 0) {
            LocalDateTime changed = LocalDateTime.ofInstant(Instant.ofEpochMilli(last.when), ZoneId.systemDefault());
            boolean today = changed.toLocalDate().equals(LocalDateTime.now().toLocalDate());
            when = changed.format(DateTimeFormatter.ofPattern(today ? "HH:mm 更新" : "M 月 d 日", Locale.CHINA));
        }
        latestWhen.setText(when);
        latestDetail.setText(last != null ? last.kind + "   ·   " + last.status
                : "输入「让屏幕下雨」，用指尖接雨滴。");
        latestCard.setOnClickListener(v -> {
            Intent intent = new Intent(this, TerminalActivity.class);
            if (last != null) intent.putExtra("taskId", last.id);
            startActivity(intent);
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
        activate.setText(active ? "切换键盘" : enabled ? "选用伊布键盘" : "启用伊布键盘");
    }
}
