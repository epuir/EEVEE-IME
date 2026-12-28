package ime.eevee;

import android.content.ComponentName;
import android.content.Intent;
import android.os.Bundle;
import android.provider.Settings;
import android.view.Gravity;
import android.view.inputmethod.InputMethodInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

public final class MainActivity extends Page {
    private TextView title, note, service;
    private Button activate;
    private boolean enabled;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        LinearLayout heading = row();
        ImageView icon = new ImageView(this);
        icon.setImageResource(R.drawable.ic_eevee);
        heading.addView(icon, dp(46), dp(46));
        flex(heading, text("伊布输入法", 23, INK, true), 12);
        heading.addView(text("EEVEE", 13, CLAY, true));
        add(page, heading, 8);

        LinearLayout panel = column();
        panel.setBackground(round(0xFFF9E5D3, 22));
        panel.setPadding(dp(19), dp(17), dp(19), dp(18));
        title = text("", 21, INK, true);
        note = text("", 14, MUTED, false);
        activate = button("", WHITE, CLAY, v -> {
            if (enabled) getSystemService(InputMethodManager.class).showInputMethodPicker();
            else startActivity(new Intent(Settings.ACTION_INPUT_METHOD_SETTINGS));
        });
        add(panel, title, 0);
        add(panel, note, 5);
        add(panel, activate, 16);
        add(page, panel, 22);

        add(page, text("试试拼音", 17, INK, true), 22);
        add(page, editor("输入 nihaosj，选择「你好世界」", 2, 5, false), 10);
        add(page, text("工具", 17, INK, true), 22);
        card(">_", SAGE, "本机终端", "Shell  ·  Python 3.14", TerminalActivity.class);
        service = card("AI", CLAY, "AI 指令", "", AiSettingsActivity.class);
        TextView foot = text("拼音选词在本机完成。AI 仅在主动提交时联网。", 13, MUTED, false);
        foot.setGravity(Gravity.CENTER);
        add(page, foot, 20);
    }

    private TextView card(String badge, int color, String label, String sub, Class<?> target) {
        LinearLayout line = row();
        surface(line, WHITE, 17);
        line.setPadding(dp(15), dp(15), dp(15), dp(15));
        TextView mark = text(badge, 17, WHITE, true);
        mark.setGravity(Gravity.CENTER);
        mark.setBackground(round(color, 12));
        line.addView(mark, dp(42), dp(42));
        LinearLayout labels = column();
        add(labels, text(label, 17, INK, true), 0);
        TextView detail = text(sub, 13, MUTED, false);
        add(labels, detail, 2);
        flex(line, labels, 14);
        line.addView(text("›", 24, CLAY, false));
        line.setOnClickListener(v -> startActivity(new Intent(this, target)));
        add(page, line, 10);
        return detail;
    }

    @Override protected void onResume() {
        super.onResume();
        refresh();
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && activate != null) refresh();
    }

    private void refresh() {
        ComponentName keyboard = new ComponentName(this, KeyboardService.class);
        enabled = false;
        for (InputMethodInfo info : getSystemService(InputMethodManager.class).getEnabledInputMethodList()) {
            if (keyboard.equals(info.getComponent())) enabled = true;
        }
        String current = Settings.Secure.getString(getContentResolver(), Settings.Secure.DEFAULT_INPUT_METHOD);
        boolean active = current != null && keyboard.equals(ComponentName.unflattenFromString(current));
        title.setText(active ? "伊布键盘已就绪" : enabled ? "切换到伊布键盘" : "启用伊布键盘");
        note.setText(active ? "用拼音选词，轻点 AI 可以单独编写指令。"
                : enabled ? "在系统列表选中「伊布输入法」，然后在下方试打。"
                : "在系统设置中打开「伊布输入法」，再返回这里选择键盘。");
        activate.setText(active ? "切换输入法" : enabled ? "选择输入法" : "打开键盘设置");
        AiProfile profile = AiClient.current(this);
        service.setText(profile == null ? "设置服务与密钥" : profile.service.label + "  ·  " + profile.model);
    }
}
