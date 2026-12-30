package ime.eevee;

import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Bundle;
import android.os.Build;
import android.provider.Settings;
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
    private TextView destination, addressLabel, modelLabel, notice;
    private AioaSettings aioa;
    private LinearLayout connection;
    private EditText address, model, secret;
    private Button test, save, clear;
    private Button once, untilLock, stopSharing, directShot;
    private TextView captureInfo;
    private final Runnable captureChanged = this::showCaptureMode;
    private Service service;
    private AiProfile active;
    private Thread testing;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        header("AI 能力").addView(button("主人记忆", CLAY, WASH,
                v -> startActivity(new android.content.Intent(this, OwnerMemoryActivity.class))));
        connection = section("模型连接");
        add(connection, text("服务商", 13, MUTED, false), 12);
        LinearLayout services = row();
        services.setBackground(round(WASH, 10));
        services.setPadding(dp(3), dp(3), dp(3), dp(3));
        add(connection, services, 5);
        for (Service option : Service.values()) {
            Button choice = button(option.label, INK, WASH, v -> select(option));
            choice.setPadding(dp(2), 0, dp(2), 0);
            choice.setTextSize(13);
            choice.setSingleLine(true);
            choice.setAutoSizeTextTypeUniformWithConfiguration(10, 14, 1, android.util.TypedValue.COMPLEX_UNIT_SP);
            choices[option.ordinal()] = choice;
            flex(services, choice, 0);
        }
        addressLabel = text("服务地址", 13, MUTED, false);
        add(connection, addressLabel, 12);
        address = field("https://example.com/v1", InputType.TYPE_TEXT_VARIATION_URI, 512);
        destination = text("", 12, MUTED, false);
        add(connection, destination, 6);
        modelLabel = text("模型名称", 13, MUTED, false);
        add(connection, modelLabel, 12);
        model = field("填写模型 ID", InputType.TYPE_TEXT_VARIATION_URI, 160);
        add(connection, text("API 密钥", 13, MUTED, false), 12);
        secret = field("", InputType.TYPE_TEXT_VARIATION_PASSWORD, 2048);
        secret.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        secret.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        aioa = new AioaSettings(this, connection, secret);
        secret.setOnEditorActionListener((view, action, event) -> {
            if (service != Service.AIOA || action != EditorInfo.IME_ACTION_DONE) return false;
            aioa.reload();
            return true;
        });
        TextWatcher watch = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                notice.setVisibility(View.GONE);
                if (service == Service.AIOA && s == secret.getText()) aioa.reset(true, active);
                if (service == Service.CUSTOM && s == address.getText()) {
                    secret.setText("");
                    hint();
                }
            }
        };
        add(connection, text("密钥仅加密保存在本机。AIOA 单独保存，其他服务共用一份配置。", 13, MUTED, false), 9);
        notice = text("", 14, CLAY, true);
        notice.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(connection, notice, 8);
        for (EditText field : new EditText[]{address, model, secret}) field.addTextChangedListener(watch);
        LinearLayout actions = row();
        test = button("测试连接", CLAY, CARD, v -> submit(true));
        save = button("保存并启用", ON_ACCENT, CLAY, v -> submit(false));
        flex(actions, test, 0);
        flex(actions, save, 8);
        add(connection, actions, 14);

        LinearLayout capture = section("键盘截图授权");
        if (Build.VERSION.SDK_INT >= 30) {
            directShot = button("系统单次截图", CLAY, WASH, v -> chooseSystemShot());
            add(capture, directShot, 10);
        }
        add(capture, text("屏幕共享", 13, MUTED, false), 10);
        LinearLayout modes = row();
        once = button("每次询问", CLAY, WASH, v -> chooseCaptureMode(false));
        untilLock = button("授权到锁屏", CLAY, WASH, v -> chooseCaptureMode(true));
        flex(modes, once, 0);
        flex(modes, untilLock, 8);
        add(capture, modes, 10);
        captureInfo = text("", 14, MUTED, false);
        add(capture, captureInfo, 10);
        stopSharing = button("停止本次共享", ON_ACCENT, CLAY, v -> ScreenCaptureService.stopSharing());
        add(capture, stopSharing, 10);
        LinearLayout usage = section("系统输入与指令");
        add(usage, text("拼音选词在本机完成。AI 指令默认只发文字。截图时键盘会暂时收成一行。截图和相册图片合计最多 "
                        + KeyboardImages.MAX + " 张。请核对顺序和隐私，选择支持图片的模型。点「发送图文」才会提交指令和图片。",
                14, MUTED, false), 8);
        add(usage, text("对话可附带最近问答，任务讨论会附带脚本或特效设计。API 请求由服务商计费。",
                14, MUTED, false), 8);
        clear = button("删除配置并关闭 AI", CLAY, PAPER, v -> new AlertDialog.Builder(this)
                .setTitle("删除全部 AI 配置？").setMessage("本机保存的所有服务地址、模型和密钥都将删除，包括单独保存的 AIOA。")
                .setNegativeButton("取消", null).setPositiveButton("删除", (d, i) -> update(null, "", false)).show());
        add(page, clear, 8);
        active = AiClient.current(this);
        clear.setVisibility(active == null ? View.GONE : View.VISIBLE);
        select(active == null ? Service.OPENAI : active.service);
        page.requestFocus();
    }

    @Override protected void onStart() {
        super.onStart();
        ScreenCaptureService.watch(captureChanged);
        showCaptureMode();
    }

    @Override protected void onStop() {
        ScreenCaptureService.unwatch(captureChanged);
        super.onStop();
    }

    private void chooseCaptureMode(boolean reuse) {
        ScreenCaptureService.untilLock(this, reuse);
        showCaptureMode();
    }

    private void chooseSystemShot() {
        if (Build.VERSION.SDK_INT < 30) return;
        if (ScreenCaptureService.direct(this)) {
            openAccessibility();
            return;
        }
        new AlertDialog.Builder(this).setTitle("使用系统单次截图？")
                .setMessage("需要在系统无障碍设置中开启「伊布 · 单次截图」。该服务有截取整个屏幕的能力。"
                        + "伊布只在你预览截图或点「＋截图」时取一张图，裁掉键盘和状态栏后附到当前指令。"
                        + "画面中可能包含通知或其他应用的内容。\n\n不会监听操作、读写相册或启动屏幕共享。"
                        + "请检查图片，点「发送图文」后才会提交给当前模型。切回共享模式会停用该服务。")
                .setNegativeButton("取消", null)
                .setPositiveButton("同意并继续", (d, w) -> {
                    ScreenCaptureService.chooseDirect(this);
                    showCaptureMode();
                    if (!SystemShotService.ready()) openAccessibility();
                }).show();
    }

    private void openAccessibility() {
        try {
            startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));
        } catch (RuntimeException unavailable) {
            notifyUser("请在系统无障碍设置中开启「伊布 · 单次截图」", true);
        }
    }

    private void showCaptureMode() {
        boolean reuse = ScreenCaptureService.untilLock(this);
        boolean direct = ScreenCaptureService.direct(this);
        if (directShot != null && Build.VERSION.SDK_INT >= 30) {
            directShot.setSelected(direct);
            directShot.setTextColor(direct ? ON_ACCENT : CLAY);
            surface(directShot, direct ? CLAY : WASH, 12);
            directShot.setText(!direct ? "系统单次截图" : SystemShotService.ready() ? "系统单次截图 · 已开启" : "系统单次截图 · 去授权");
        }
        for (Button button : new Button[]{once, untilLock}) {
            boolean chosen = !direct && reuse == (button == untilLock);
            button.setSelected(chosen);
            button.setTextColor(chosen ? ON_ACCENT : CLAY);
            surface(button, chosen ? CLAY : WASH, 12);
        }
        if (direct && Build.VERSION.SDK_INT >= 30) {
            captureInfo.setText(SystemShotService.ready()
                    ? "点「预览」或「＋截图」时，键盘会收成一行再截图，无需共享屏幕。受保护内容可能无法截取。"
                    : "请在系统无障碍设置里开启「伊布 · 单次截图」。未授权时不会改用屏幕共享。");
        } else {
            String hint = directShot != null ? "系统单次截图需要单独开启无障碍服务，无需共享屏幕。\n" : "";
            hint += "选择「授权到锁屏」后，首次预览需同意系统共享屏幕。切换应用后共享仍会保持，仅在预览截图或点「＋截图」时取图。息屏或停止共享后，下次需重新授权。";
            captureInfo.setText(hint);
        }
        stopSharing.setVisibility(ScreenCaptureService.sharing() ? View.VISIBLE : View.GONE);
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
        active = AiClient.saved(this, service == Service.AIOA);
        notice.setVisibility(View.GONE);
        for (Button choice : choices) {
            boolean chosen = choice == choices[service.ordinal()];
            choice.setSelected(chosen);
            choice.setTextColor(chosen ? INK : MUTED);
            surface(choice, chosen ? SELECTED : WASH, 8);
        }
        boolean current = active != null && service == active.service;
        boolean custom = service == Service.CUSTOM;
        model.setVisibility(service == Service.AIOA ? View.GONE : View.VISIBLE);
        modelLabel.setVisibility(model.getVisibility());
        address.setVisibility(custom ? View.VISIBLE : View.GONE);
        addressLabel.setVisibility(address.getVisibility());
        address.setText(custom && current ? active.base : "");
        destination.setText(custom ? "仅支持 HTTPS，自动补全 /chat/completions。请先核对地址。"
                : service.base + service.path());
        model.setText(current ? active.model : service.model);
        secret.setText("");
        aioa.reset(service == Service.AIOA, active);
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
            profile = service == Service.AIOA ? new AiProfile(aioa.selected(), "")
                    : new AiProfile(service, model.getText().toString(), address.getText().toString());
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
        if (deleting) ScreenCaptureService.untilLock(this, false);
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
        aioa.destroy();
        if (testing != null) testing.interrupt();
        super.onDestroy();
    }

    private void enabled(boolean value) {
        aioa.enabled(value);
        for (Button choice : choices) choice.setEnabled(value);
        for (View view : new View[]{model, address, secret, test, save, clear}) view.setEnabled(value);
        test.setText("测试连接");
        save.setText("保存并启用");
    }

    private void notifyUser(String message, boolean error) {
        notice.setTextColor(error ? skin.warning : CLAY);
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
        GradientDrawable focus = round(CARD, 8), idle = round(PAPER, 8);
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
