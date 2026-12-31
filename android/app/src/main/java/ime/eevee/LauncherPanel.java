package ime.eevee;

import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import static android.view.ViewGroup.LayoutParams.MATCH_PARENT;
import static android.view.ViewGroup.LayoutParams.WRAP_CONTENT;

/** Native home controls stay reachable even when a desktop program has stopped responding. */
final class LauncherPanel {
    private final LauncherActivity ui;
    private final Skin skin;
    private final Prompt dialog;
    private final LinearLayout body, primary, tools;
    private final int columns;
    private LinearLayout row;
    private int count;

    LauncherPanel(LauncherActivity ui, String title, int page, int pages) {
        this.ui = ui;
        skin = Skin.panel(ui);
        float width = ui.getResources().getConfiguration().screenWidthDp
                / Math.max(1,ui.getResources().getConfiguration().fontScale);
        columns = width < 308 ? 2 : 3;
        LinearLayout header = line();
        ImageView face = new ImageView(ui);
        face.setImageResource(Skin.current(ui).image);
        face.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        header.addView(face, dp(44), dp(44));
        LinearLayout names = column();
        TextView name = text(title, 20, skin.ink, true);
        name.setSingleLine();
        name.setEllipsize(TextUtils.TruncateAt.END);
        names.addView(name);
        if (pages > 1) names.addView(text("第 " + (page + 1) + " 页  ·  共 " + pages + " 页", 12, skin.muted, false));
        names.setPadding(dp(10), 0, dp(6), 0);
        header.addView(names, new LinearLayout.LayoutParams(0, WRAP_CONTENT, 1));
        ImageView close = new ImageView(ui);
        close.setImageDrawable(icon(R.drawable.home_dismiss, skin.muted, 21));
        close.setScaleType(ImageView.ScaleType.CENTER);
        close.setContentDescription("关闭");
        close.setBackground(ripple(skin.wash, 24));
        close.setFocusable(true);
        header.addView(close, dp(48), dp(48));

        body = column();
        body.setPadding(0, dp(16), 0, 0);
        primary = width < 320 ? column() : line();
        body.addView(primary, MATCH_PARENT, WRAP_CONTENT);
        tools = column();
        tools.setBackground(round(skin.wash, 19));
        tools.setPadding(dp(4), dp(5), dp(4), dp(5));
        LinearLayout.LayoutParams group = new LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT);
        group.setMargins(0, dp(10), 0, dp(7));
        body.addView(tools, group);
        dialog = new Prompt.Builder(ui).setCustomTitle(header).setView(body).create();
        close.setOnClickListener(v -> dialog.cancel());
    }

    void main(String label, int image, Runnable action) {
        boolean first = primary.getChildCount() == 0;
        LinearLayout tile = line();
        tile.setGravity(Gravity.CENTER);
        tile.setPadding(dp(10), dp(12), dp(10), dp(12));
        tile.setMinimumHeight(dp(58));
        TextView name = text(label, 15, first ? skin.onAccent : skin.accent, true);
        name.setCompoundDrawablePadding(dp(7));
        name.setCompoundDrawablesRelative(icon(image, name.getCurrentTextColor(), 21), null, null, null);
        tile.addView(name, WRAP_CONTENT, WRAP_CONTENT);
        tile.setBackground(ripple(first ? skin.accent : skin.soft, 17));
        bind(tile, action);
        boolean stacked = primary.getOrientation() == LinearLayout.VERTICAL;
        LinearLayout.LayoutParams params = stacked ? new LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT)
                : new LinearLayout.LayoutParams(0, MATCH_PARENT, 1);
        if (!first) {
            if (stacked) params.topMargin = dp(8);
            else params.setMarginStart(dp(9));
        }
        primary.addView(tile, params);
    }

    void tool(String label, int image, Runnable action) {
        if (count++ % columns == 0) {
            row = line();
            tools.addView(row, MATCH_PARENT, WRAP_CONTENT);
        }
        TextView key = text(label, 13, skin.ink, false);
        key.setGravity(Gravity.CENTER);
        key.setMinHeight(dp(78));
        key.setPadding(dp(3), dp(11), dp(3), dp(11));
        key.setCompoundDrawablePadding(dp(8));
        key.setCompoundDrawables(null, icon(image, skin.accent, 24), null, null);
        key.setBackground(ripple(Color.TRANSPARENT, 15));
        bind(key, action);
        row.addView(key, new LinearLayout.LayoutParams(0, MATCH_PARENT, 1));
    }

    void action(String label, Runnable action) {
        TextView key = text(label, 14, skin.muted, false);
        key.setMinHeight(dp(48));
        key.setPadding(dp(12), dp(8), dp(12), dp(8));
        key.setGravity(Gravity.CENTER_VERTICAL);
        key.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, skin.muted, 16), null);
        key.setBackground(ripple(Color.TRANSPARENT, 14));
        bind(key, action);
        body.addView(key, MATCH_PARENT, WRAP_CONTENT);
    }

    private void bind(View view, Runnable action) {
        view.setFocusable(true);
        view.setOnClickListener(v -> {
            if (!dialog.isShowing() || ui.isFinishing() || ui.isDestroyed()) return;
            dialog.dismiss();
            action.run();
        });
    }

    Prompt show() {
        dialog.getWindow().setGravity(Gravity.BOTTOM);
        dialog.show();
        return dialog;
    }

    private int dp(int value) { return Math.round(ui.getResources().getDisplayMetrics().density * value); }

    private LinearLayout line() {
        LinearLayout result = new LinearLayout(ui);
        result.setGravity(Gravity.CENTER_VERTICAL);
        return result;
    }

    private LinearLayout column() {
        LinearLayout result = new LinearLayout(ui);
        result.setOrientation(LinearLayout.VERTICAL);
        return result;
    }

    private TextView text(String label, int sp, int color, boolean bold) {
        TextView text = new TextView(ui);
        text.setText(label);
        text.setTextSize(sp);
        text.setTextColor(color);
        if (bold) text.setTypeface(Typeface.DEFAULT_BOLD);
        return text;
    }

    private Drawable icon(int id, int tint, int size) {
        Drawable icon = ui.getDrawable(id).mutate();
        icon.setTint(tint);
        icon.setBounds(0, 0, dp(size), dp(size));
        return icon;
    }

    private GradientDrawable round(int color, int radius) {
        GradientDrawable shape = new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(radius));
        return shape;
    }

    private Drawable ripple(int color, int radius) {
        return new RippleDrawable(ColorStateList.valueOf(skin.line), round(color, radius), round(Color.WHITE, radius));
    }
}
