package ime.eevee;

import android.content.res.ColorStateList;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

public final class AppearanceActivity extends Page {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        drawChoices();
    }

    private void drawChoices() {
        setup();
        header("外观");
        displayModes();
        LinearLayout title = row();
        flex(title, text("主题皮肤", 17, INK, true), 0);
        TextView current = text("当前 · " + skin.name, 13, INK, true);
        current.setBackground(round(SELECTED, 9));
        current.setPadding(dp(10), dp(5), dp(10), dp(5));
        title.addView(current);
        add(page, title, 20);

        int width = getResources().getConfiguration().screenWidthDp;
        int columns = width < 320 || getResources().getConfiguration().fontScale > 1.35f ? 2 : 3;
        int height = getResources().getConfiguration().screenHeightDp;
        int size = Math.min(Math.min(96, Math.max(56, (height - 480) / 3)), (width - 52) / columns - 14);
        for (int i = 0; i < Skin.ALL.length; i += columns) {
            LinearLayout line = row();
            for (int j = 0; j < columns; j++) {
                View tile = i + j < Skin.ALL.length ? tile(Skin.get(i + j, skin.dark), size) : new View(this);
                flex(line, tile, j == 0 ? 0 : 9);
            }
            add(page, line, i == 0 ? 14 : 10);
        }
        add(page, text("小屋、键盘、聊天和终端会一起换装。", 13, MUTED, false), 14);
    }

    private void displayModes() {
        Skin.Mode current = Skin.mode(this);
        LinearLayout title = row();
        flex(title, text("显示模式", 17, INK, true), 0);
        if (current == Skin.Mode.SYSTEM)
            title.addView(text(skin.dark ? "当前为黑夜" : "当前为日间", 13, MUTED, false));
        add(page, title, 20);
        LinearLayout modes = row();
        modes.setBackground(round(SAND, 16));
        modes.setPadding(dp(4), dp(4), dp(4), dp(4));
        for (Skin.Mode mode : Skin.Mode.values()) {
            boolean selected = mode == current;
            int symbol = switch (mode) {
                case SYSTEM -> R.drawable.mode_system;
                case LIGHT -> R.drawable.task_light;
                case DARK -> R.drawable.mode_night;
            };
            int color = selected ? CLAY : MUTED;
            Button option = button(mode.title, color, selected ? (skin.dark ? SELECTED : CARD) : SAND, v -> {
                if (current == mode) return;
                mode.select(this);
                if (skin.dark != Skin.current(this).dark) recreate();
                else drawChoices();
            });
            option.setSelected(selected);
            option.setTextSize(14);
            option.setPadding(dp(3), dp(9), dp(3), dp(8));
            option.setCompoundDrawablesRelative(null, icon(symbol, color, 20), null, null);
            option.setCompoundDrawablePadding(dp(4));
            flex(modes, option, 0);
        }
        add(page, modes, 10);
    }

    private View tile(Skin item, int size) {
        boolean selected = skin.id == item.id;
        FrameLayout box = new FrameLayout(this);
        GradientDrawable paint = new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM,
                new int[]{item.paper, item.soft});
        paint.setStroke(dp(selected ? 2 : 1), selected ? item.accent : item.border);
        paint.setCornerRadius(dp(14));
        box.setBackground(new RippleDrawable(ColorStateList.valueOf(0x44FFFFFF), paint, null));
        box.setContentDescription(item.name + "，" + item.element + "属性");
        box.setSelected(selected);
        box.setOnClickListener(v -> {
            if (item.id == skin.id) return;
            int position = scroll.getScrollY();
            item.select(this);
            drawChoices();
            scroll.post(() -> scroll.scrollTo(0, position));
            page.announceForAccessibility("已选用" + item.name);
        });
        LinearLayout body = column();
        body.setGravity(Gravity.CENTER_HORIZONTAL);
        body.setPadding(dp(4), dp(10), dp(4), dp(9));
        ImageView avatar = new ImageView(this);
        avatar.setImageResource(item.image);
        body.addView(avatar, dp(size), dp(size));
        TextView name = text(item.name, 14, item.ink, true);
        name.setGravity(Gravity.CENTER);
        add(body, name, 5);
        TextView element = text(item.element, 12, item.accent, false);
        element.setGravity(Gravity.CENTER);
        add(body, element, 1);
        box.addView(body, -1, -2);
        if (selected) {
            ImageView check = new ImageView(this);
            check.setImageDrawable(icon(R.drawable.home_check, item.onAccent, 15));
            check.setBackground(round(item.accent, 12));
            check.setPadding(dp(3), dp(3), dp(3), dp(3));
            FrameLayout.LayoutParams badge = new FrameLayout.LayoutParams(dp(21), dp(21), Gravity.END | Gravity.TOP);
            badge.topMargin = dp(7);
            badge.setMarginEnd(dp(7));
            box.addView(check, badge);
        }
        return box;
    }
}
