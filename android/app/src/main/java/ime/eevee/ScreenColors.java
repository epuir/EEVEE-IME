package ime.eevee;

import android.app.Dialog;
import android.content.Intent;
import android.graphics.ColorMatrix;
import android.graphics.ColorMatrixColorFilter;
import android.graphics.Paint;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;

import java.util.regex.Pattern;

/** Local preview with explicit navigation to Settings or a separate, unconfirmed filter draft. */
final class ScreenColors {
    private static final Pattern GRAY = Pattern.compile(
            "(?:我想要?|我要|请)?(?:帮我)?(?:让|把|将|给)?(?:整个|我的)?"
            + "(?:手机屏幕|手机桌面|屏幕|手机|显示屏|桌面|全屏|全局|系统)?"
            + "(?:变成|变为|变|调成|调为|设置成|设置为|设为|显示|改成|改为|切换到|切换成|打开|开启|启用)?"
            + "(?:灰色|灰度|灰阶|黑白色?|去色|灰)(?:模式|滤镜|效果|特效|屏幕)?");

    static boolean matches(String command) {
        String words = command.replaceAll("[<>＜＞。！!？?，,\\s]", "");
        return !words.equals("灰") && GRAY.matcher(words).matches();
    }

    private final Page ui;
    private final LinearLayout panel;
    private final Button toggle;
    private boolean grayscale;
    private Dialog solid;

    ScreenColors(Page ui) {
        this.ui = ui;
        panel = ui.column();
        ui.card(panel);
        panel.setPadding(ui.dp(12), ui.dp(8), ui.dp(12), ui.dp(12));
        LinearLayout heading = ui.row();
        ui.flex(heading, ui.text("屏幕灰度", 17, ui.INK, true), 0);
        heading.addView(ui.button("关闭", ui.CLAY, ui.WASH, v -> hide()));
        ui.add(panel, heading, 0);

        View strip = new View(ui);
        GradientDrawable spectrum = new GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,
                new int[]{0xffd43b51, 0xffffa839, 0xfff4df68, 0xff51c092, 0xff327ac4, 0xff593899});
        spectrum.setCornerRadius(ui.dp(8));
        strip.setBackground(spectrum);
        strip.setMinimumHeight(ui.dp(26));
        ui.add(panel, strip, 8);
        ui.add(panel, ui.text("预览只影响这一页。要让桌面和其他应用变黑白，请在系统「色彩校正」中选择「灰度」并开启。关闭校正可恢复彩色。",
                14, ui.MUTED, false), 10);

        LinearLayout actions = ui.row();
        toggle = ui.button("看原色", ui.CLAY, ui.WASH, v -> preview(!grayscale));
        ui.flex(actions, toggle, 0);
        ui.flex(actions, ui.button("手机灰度设置", ui.ON_ACCENT, ui.CLAY, v -> openSettings()), 8);
        ui.add(panel, actions, 12);
        if (android.os.Build.VERSION.SDK_INT >= 30) ui.add(panel, ui.button("用本机 ADB 预览全屏黑白", ui.CLAY, ui.WASH, v ->
                ui.startActivity(new Intent(ui, FilterCenterActivity.class).putExtra("grayDraft", true))), 8);
        ui.add(panel, ui.button("显示纯灰全屏 · 轻点退出", ui.CLAY, ui.WASH, v -> showSolid()), 8);
        panel.setVisibility(View.GONE);
        ui.add(ui.page, panel, 12);
    }

    void show() {
        ui.page.requestFocus();
        panel.setVisibility(View.VISIBLE);
        preview(true);
        panel.post(() -> {
            if (panel.isShown()) ui.scroll.smoothScrollTo(0, Math.max(0, panel.getBottom()
                    + ui.dp(18) - ui.scroll.getHeight() + ui.scroll.getPaddingBottom()));
        });
    }

    void hide() {
        preview(false);
        panel.setVisibility(View.GONE);
        if (solid != null) solid.dismiss();
    }

    private void preview(boolean enabled) {
        if (grayscale == enabled) return;
        grayscale = enabled;
        toggle.setText(enabled ? "看原色" : "预览灰度");
        if (enabled) {
            ColorMatrix matrix = new ColorMatrix();
            matrix.setSaturation(0);
            Paint paint = new Paint();
            paint.setColorFilter(new ColorMatrixColorFilter(matrix));
            ui.scroll.setLayerType(View.LAYER_TYPE_HARDWARE, paint);
        } else {
            ui.scroll.setLayerType(View.LAYER_TYPE_NONE, null);
        }
    }

    private void showSolid() {
        Dialog window = new Dialog(ui, android.R.style.Theme_Material_NoActionBar_Fullscreen);
        window.getWindow().setBackgroundDrawable(new ColorDrawable(0xff808080));
        View fill = new View(ui);
        fill.setContentDescription("纯灰屏，轻点退出");
        fill.setOnClickListener(v -> window.dismiss());
        window.setContentView(fill);
        window.setOnDismissListener(d -> solid = null);
        solid = window;
        Page.fullscreen(window);
    }

    private void openSettings() {
        preview(false);
        DisplayControls.openGrayscale(ui);
    }
}
