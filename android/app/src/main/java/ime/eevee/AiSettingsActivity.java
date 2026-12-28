package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.graphics.drawable.StateListDrawable;
import android.os.Bundle;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextWatcher;
import android.text.Editable;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import ime.eevee.AiProfile.Service;

public final class AiSettingsActivity extends Activity {
    private static final int PAPER = 0xFFFFF8EF, INK = 0xFF382922, MUTED = 0xFF715E52;
    private static final int ACCENT = 0xFFA54D28, CREAM = 0xFFF3E9DE, WHITE = 0xFFFFFFFF;
    private final Button[] choices = new Button[Service.values().length];
    private LinearLayout page;
    private TextView destination, addressLabel, notice;
    private EditText address, model, secret;
    private Button save, clear;
    private Service service;
    private AiProfile active;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(PAPER);
        scroll.setFitsSystemWindows(true);
        page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setPadding(dp(20), dp(6), dp(20), dp(28));
        scroll.addView(page);
        setContentView(scroll);

        Button back = button("‹  返回", ACCENT, PAPER);
        back.setOnClickListener(v -> finish());
        page.addView(back, new LinearLayout.LayoutParams(-2, dp(48)));
        label("AI 服务", 28, INK, 4, true);
        label("仅在你主动提交指令时发送指令内容。API 可能单独计费，普通打字和拼音选词保持离线。",
                14, MUTED, 8, false);

        LinearLayout services = new LinearLayout(this);
        services.setBackground(round(CREAM, 14));
        services.setPadding(dp(4), dp(4), dp(4), dp(4));
        add(services, 20);
        for (Service option : Service.values()) {
            Button choice = button(option.label, INK, CREAM);
            choices[option.ordinal()] = choice;
            choice.setOnClickListener(v -> select(option));
            services.addView(choice, new LinearLayout.LayoutParams(0, dp(48), 1));
        }
        addressLabel = label("服务地址", 14, INK, 16, true);
        address = field("https://example.com/v1", InputType.TYPE_TEXT_VARIATION_URI, 512);
        destination = label("", 13, MUTED, 8, false);
        label("模型名称", 14, INK, 18, true);
        model = field("填入服务商提供的模型 ID", InputType.TYPE_TEXT_VARIATION_URI, 160);
        label("API 密钥", 14, INK, 18, true);
        secret = field("", InputType.TYPE_TEXT_VARIATION_PASSWORD, 2048);
        secret.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        secret.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        address.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                if (service == Service.CUSTOM) {
                    secret.setText("");
                    hint();
                }
            }
        });
        label("密钥使用 Android 密钥库加密保存在本机。仅保留当前服务的配置，换服务或地址后需重新填写密钥。",
                13, 0xFF466552, 10, false);
        notice = label("", 14, 0xFF962D1E, 8, false);
        notice.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        notice.setVisibility(View.GONE);
        save = button("保存并启用", WHITE, ACCENT);
        save.setOnClickListener(v -> update(false));
        add(save, 20);
        clear = button("删除配置并关闭 AI", ACCENT, PAPER);
        clear.setOnClickListener(v -> new AlertDialog.Builder(this)
                .setTitle("删除 AI 配置？").setMessage("本机保存的服务地址、模型和密钥都将删除。")
                .setNegativeButton("取消", null).setPositiveButton("删除", (d, i) -> update(true)).show());
        add(clear, 6);
        active = AiClient.current(this);
        clear.setVisibility(active == null ? View.GONE : View.VISIBLE);
        select(active == null ? Service.OPENAI : active.service);
        page.setFocusableInTouchMode(true);
        page.requestFocus();
    }

    private void select(Service selected) {
        if (selected == service) return;
        service = selected;
        notice.setVisibility(View.GONE);
        for (Button choice : choices) {
            boolean chosen = choice == choices[service.ordinal()];
            choice.setSelected(chosen);
            choice.setTextColor(chosen ? WHITE : INK);
            choice.setBackground(surface(chosen ? ACCENT : CREAM, 11));
        }
        boolean current = active != null && service == active.service;
        boolean custom = service == Service.CUSTOM;
        address.setVisibility(custom ? View.VISIBLE : View.GONE);
        addressLabel.setVisibility(address.getVisibility());
        address.setText(custom && current ? active.base : "");
        destination.setText(custom ? "仅支持 HTTPS。会自动补全 /chat/completions，请核对地址后再填入密钥。"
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

    private void update(boolean deleting) {
        AiProfile profile;
        try {
            profile = deleting ? null : new AiProfile(service, model.getText().toString(), address.getText().toString());
        } catch (IllegalArgumentException problem) {
            error(problem.getMessage());
            return;
        }
        String key = deleting ? "" : secret.getText().toString().trim();
        String issue = deleting ? null : profile.keyIssue(key, active);
        if (issue != null) {
            error(issue);
            return;
        }
        enabled(false);
        new Thread(() -> {
            try {
                if (deleting) AiClient.clear(this);
                else AiClient.save(this, profile, key);
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    secret.setText("");
                    Toast.makeText(this, deleting ? "已关闭 AI" : "已保存 AI 设置", Toast.LENGTH_SHORT).show();
                    finish();
                });
            } catch (Exception failure) {
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    enabled(true);
                    error(deleting ? "删除未完成，请重试" : "无法保存，请重新填写密钥并检查系统密钥库");
                });
            }
        }, "eevee-ai-settings").start();
    }

    private void enabled(boolean value) {
        for (Button choice : choices) choice.setEnabled(value);
        for (View view : new View[]{model, address, secret, save, clear}) view.setEnabled(value);
        save.setText(value ? "保存并启用" : "正在更新…");
    }

    private void error(String message) {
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
        GradientDrawable focus = round(WHITE, 12), idle = round(WHITE, 12);
        focus.setStroke(dp(2), ACCENT);
        idle.setStroke(dp(1), 0xFFE0CFC0);
        borders.addState(new int[]{android.R.attr.state_focused}, focus);
        borders.addState(new int[]{}, idle);
        field.setBackground(borders);
        field.setImeOptions(EditorInfo.IME_ACTION_NEXT | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        field.setMinHeight(dp(50));
        field.setPadding(dp(14), dp(10), dp(14), dp(10));
        add(field, 6);
        return field;
    }

    private Button button(String label, int color, int background) {
        Button button = new Button(this);
        button.setAllCaps(false);
        button.setText(label);
        button.setTextColor(color);
        button.setTextSize(15);
        button.setMinHeight(dp(48));
        button.setPadding(dp(4), dp(6), dp(4), dp(6));
        button.setGravity(Gravity.CENTER);
        button.setBackground(surface(background, 14));
        return button;
    }

    private TextView label(String text, int size, int color, int top, boolean bold) {
        TextView label = new TextView(this);
        label.setText(text);
        label.setTextSize(size);
        label.setTextColor(color);
        if (bold) label.setTypeface(Typeface.DEFAULT_BOLD);
        label.setLineSpacing(dp(2), 1);
        add(label, top);
        return label;
    }

    private void add(View view, int top) {
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(-1, -2);
        params.topMargin = dp(top);
        page.addView(view, params);
    }

    private GradientDrawable round(int color, int radius) {
        GradientDrawable background = new GradientDrawable();
        background.setColor(color);
        background.setCornerRadius(dp(radius));
        return background;
    }

    private RippleDrawable surface(int color, int radius) {
        return new RippleDrawable(ColorStateList.valueOf(color == ACCENT ? 0x44FFFFFF : 0x22A54D28),
                round(color, radius), null);
    }

    private int dp(int size) {
        return Math.round(size * getResources().getDisplayMetrics().density);
    }
}
