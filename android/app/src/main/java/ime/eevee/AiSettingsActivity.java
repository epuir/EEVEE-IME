package ime.eevee;

import android.app.AlertDialog;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Bundle;
import android.text.Editable;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;

import ime.eevee.AiProfile.Service;

public final class AiSettingsActivity extends Page {
    private final Button[] choices = new Button[Service.values().length];
    private TextView destination, addressLabel, notice;
    private LinearLayout connection;
    private EditText address, model, secret;
    private Button test, save, clear;
    private Service service;
    private AiProfile active;
    private Thread testing;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        header("AI 能力");
        connection = section("模型连接");
        add(connection, text("服务商", 13, MUTED, false), 12);
        LinearLayout services = row();
        services.setBackground(round(WASH, 10));
        services.setPadding(dp(3), dp(3), dp(3), dp(3));
        add(connection, services, 5);
        for (Service option : Service.values()) {
            Button choice = button(option.label, INK, WASH, v -> select(option));
            choice.setPadding(dp(2), 0, dp(2), 0);
            choice.setTextSize(14);
            choices[option.ordinal()] = choice;
            flex(services, choice, 0);
        }
        addressLabel = text("服务地址", 13, MUTED, false);
        add(connection, addressLabel, 12);
        address = field("https://example.com/v1", InputType.TYPE_TEXT_VARIATION_URI, 512);
        destination = text("", 12, MUTED, false);
        add(connection, destination, 6);
        add(connection, text("模型名称", 13, MUTED, false), 12);
        model = field("填写模型 ID", InputType.TYPE_TEXT_VARIATION_URI, 160);
        add(connection, text("API 密钥", 13, MUTED, false), 12);
        secret = field("", InputType.TYPE_TEXT_VARIATION_PASSWORD, 2048);
        secret.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        secret.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        TextWatcher watch = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                notice.setVisibility(View.GONE);
                if (service == Service.CUSTOM && s == address.getText()) {
                    secret.setText("");
                    hint();
                }
            }
        };
        add(connection, text("密钥仅加密保存在本机。切换服务商或地址后须重新填写。", 13, MUTED, false), 9);
        notice = text("", 14, CLAY, true);
        notice.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(connection, notice, 8);
        for (EditText field : new EditText[]{address, model, secret}) field.addTextChangedListener(watch);
        LinearLayout actions = row();
        test = button("测试连接", CLAY, WHITE, v -> submit(true));
        save = button("保存并启用", WHITE, CLAY, v -> submit(false));
        flex(actions, test, 0);
        flex(actions, save, 8);
        add(connection, actions, 14);

        LinearLayout usage = section("系统输入与指令");
        add(usage, text("拼音选词在本机完成。键盘仅发送你提交的 AI 指令。对话可附带最近问答，任务讨论会附带脚本或特效参数。API 请求由服务商计费。",
                14, MUTED, false), 8);
        clear = button("删除配置并关闭 AI", CLAY, PAPER, v -> new AlertDialog.Builder(this)
                .setTitle("删除 AI 配置？").setMessage("本机保存的服务地址、模型和密钥都将删除。")
                .setNegativeButton("取消", null).setPositiveButton("删除", (d, i) -> update(null, "", false)).show());
        add(page, clear, 8);
        active = AiClient.current(this);
        clear.setVisibility(active == null ? View.GONE : View.VISIBLE);
        select(active == null ? Service.OPENAI : active.service);
        page.requestFocus();
    }

    private LinearLayout section(String title) {
        LinearLayout panel = column();
        card(panel);
        panel.setPadding(dp(14), dp(14), dp(14), dp(14));
        add(panel, text(title, 17, INK, true), 0);
        add(page, panel, 14);
        return panel;
    }

    private void select(Service selected) {
        if (selected == service) return;
        service = selected;
        notice.setVisibility(View.GONE);
        for (Button choice : choices) {
            boolean chosen = choice == choices[service.ordinal()];
            choice.setSelected(chosen);
            choice.setTextColor(chosen ? INK : MUTED);
            surface(choice, chosen ? SELECTED : WASH, 8);
        }
        boolean current = active != null && service == active.service;
        boolean custom = service == Service.CUSTOM;
        address.setVisibility(custom ? View.VISIBLE : View.GONE);
        addressLabel.setVisibility(address.getVisibility());
        address.setText(custom && current ? active.base : "");
        destination.setText(custom ? "仅支持 HTTPS，自动补全 /chat/completions。请先核对地址。"
                : service.base + (service == Service.OPENAI ? "/responses" : "/chat/completions"));
        model.setText(current ? active.model : service.model);
        secret.setText("");
        hint();
    }

    private void hint() {
        boolean same = active != null && active.service == service
                && (service != Service.CUSTOM || address.getText().toString().trim().equals(active.base));
        secret.setHint(same ? "已加密保存，留空沿用" : "填写该服务的 API 密钥");
    }

    private void submit(boolean checking) {
        AiProfile profile;
        try {
            profile = new AiProfile(service, model.getText().toString(), address.getText().toString());
        } catch (IllegalArgumentException problem) {
            notifyUser(problem.getMessage(), true);
            return;
        }
        String key = secret.getText().toString().trim();
        String issue = profile.keyIssue(key, active);
        if (issue != null) {
            notifyUser(issue, true);
            return;
        }
        if (checking) {
            new AlertDialog.Builder(this).setTitle("测试模型连接？")
                    .setMessage(profile.model + "\n" + profile.endpoint
                            + "\n\n将发送一次「请仅回复 OK」，可能产生费用。测试不会保存配置。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("发送测试", (d, w) -> update(profile, key, true)).show();
        } else {
            update(profile, key, false);
        }
    }

    private void update(AiProfile profile, String key, boolean checking) {
        boolean deleting = profile == null;
        notice.setVisibility(View.GONE);
        enabled(false);
        if (checking) test.setText("测试中…");
        else save.setText("正在更新…");
        Thread worker = new Thread(() -> {
            try {
                if (checking) AiClient.testConnection(this, profile, key);
                else if (deleting) AiClient.clear(this);
                else AiClient.save(this, profile, key);
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    if (checking) {
                        enabled(true);
                        notifyUser("连接成功，模型已回复。", false);
                    } else {
                        secret.setText("");
                        Toast.makeText(this, deleting ? "已关闭 AI" : "已保存 AI 设置", Toast.LENGTH_SHORT).show();
                        finish();
                    }
                });
            } catch (Exception failure) {
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    enabled(true);
                    notifyUser(checking ? failure instanceof IOException ? failure.getMessage() : "连接失败，请重试"
                            : deleting ? "删除未完成，请重试" : "无法保存，请重新填写密钥并检查系统密钥库", true);
                });
            }
        }, "eevee-ai-settings");
        if (checking) testing = worker;
        worker.start();
    }

    @Override protected void onDestroy() {
        if (testing != null) testing.interrupt();
        super.onDestroy();
    }

    private void enabled(boolean value) {
        for (Button choice : choices) choice.setEnabled(value);
        for (View view : new View[]{model, address, secret, test, save, clear}) view.setEnabled(value);
        test.setText("测试连接");
        save.setText("保存并启用");
    }

    private void notifyUser(String message, boolean error) {
        notice.setTextColor(error ? 0xFF962D1E : CLAY);
        notice.setText(message);
        notice.setVisibility(View.VISIBLE);
        notice.post(() -> notice.requestRectangleOnScreen(
                new android.graphics.Rect(0, 0, notice.getWidth(), notice.getHeight())));
    }

    private EditText field(String hint, int variant, int limit) {
        EditText field = new EditText(this);
        field.setSingleLine(true);
        field.setSaveEnabled(false);
        field.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS | variant);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(limit)});
        field.setTextColor(INK);
        field.setTextSize(15);
        field.setHint(hint);
        field.setHintTextColor(MUTED);
        StateListDrawable borders = new StateListDrawable();
        GradientDrawable focus = round(WHITE, 8), idle = round(PAPER, 8);
        focus.setStroke(dp(2), CLAY);
        idle.setStroke(dp(1), BORDER);
        borders.addState(new int[]{android.R.attr.state_focused}, focus);
        borders.addState(new int[]{}, idle);
        field.setBackground(borders);
        field.setImeOptions(EditorInfo.IME_ACTION_NEXT | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        field.setMinHeight(dp(48));
        field.setPadding(dp(12), dp(8), dp(12), dp(8));
        add(connection, field, 5);
        return field;
    }
}
