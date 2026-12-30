package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.Dialog;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Rect;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.net.Uri;
import android.provider.Settings;
import android.text.InputFilter;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.Window;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.util.List;

import ime.eevee.LocalOpen.App;

/** Native home actions. Only native launch targets are used, including in a scripted scene. */
final class HomeMenu {
    interface Actions {
        void open(App app);
        void add(App app);
        void remove(App app);
        void edit();
        void extend();
        void rename(HomeLayout.Cell folder, String title);
        void dissolve(HomeLayout.Cell folder);
    }

    private final Activity owner;
    private final LauncherAppsStore store;
    private final HomeStyle style;
    private final Actions actions;
    private Dialog current;
    private Skin skin;

    private final java.util.function.BiConsumer<ImageView,App> bindIcon;

    HomeMenu(Activity owner, LauncherAppsStore store, HomeStyle style, Actions actions,
             java.util.function.BiConsumer<ImageView,App> bindIcon) {
        this.bindIcon = bindIcon;
        this.owner = owner;
        this.store = store;
        this.style = style;
        this.actions = actions;
    }

    boolean showing() { return current != null && current.isShowing(); }

    void dismiss() {
        Dialog dialog = current;
        current = null;
        if (dialog != null) dialog.dismiss();
    }

    private boolean alive() { return !owner.isFinishing() && !owner.isDestroyed(); }

    void app(View anchor, App item, boolean onDesktop) {
        if (!alive()) return;
        Rect location = bounds(anchor);
        dismiss();
        skin = Skin.current(owner);
        LinearLayout panel = column();
        ImageView image = new ImageView(owner);
        bindIcon.accept(image,item);
        heading(panel, image, item.label, "打开应用", () -> actions.open(item));
        divider(panel);
        boolean strip = switch (style) {
            case XIAOMI, OPPO, VIVO, HONOR, HUAWEI, SAMSUNG -> true;
            default -> false;
        };
        if (owner.getResources().getConfiguration().fontScale > 1.25f || width(282) < dp(255)) strip = false;
        LinearLayout tools = strip ? row() : column();
        panel.addView(tools, -1, -2);
        action(tools, android.R.drawable.ic_menu_info_details, "应用信息", skin.ink, () -> info(item));
        action(tools, R.drawable.home_tune, "编辑桌面", skin.ink, actions::edit);
        if (onDesktop) {
            action(tools, android.R.drawable.ic_menu_close_clear_cancel, "移除图标", skin.warning,
                    () -> confirm("移除「" + item.label + "」？", "只从伊布桌面移除，应用仍在手机上。", "移除",
                            () -> actions.remove(item)));
        } else {
            action(tools, R.drawable.home_desktop, "添加到桌面", skin.ink, () -> actions.add(item));
        }
        if (onDesktop) {
            TextView expand = action(panel, R.drawable.home_ai, "添加 AI 功能", skin.accent, actions::extend);
            expand.setBackground(ripple(skin.wash));
        }
        Dialog dialog = show(panel, location, strip ? 282 : 254);
        if (dialog == null) return;
        LauncherShortcuts.load(owner, item, entries -> {
            // Do not attach late results to a new app, a renamed folder, or a dismissed surface.
            if (current != dialog || !dialog.isShowing() || entries.isEmpty()) return;
            TextView caption = text("应用快捷方式", 12, skin.muted, false);
            caption.setPadding(dp(12), dp(13), dp(12), dp(2));
            panel.addView(caption, -1, -2);
            for (LauncherShortcuts.Entry entry : entries)
                action(panel, R.drawable.home_next, entry.label, skin.ink, () -> entry.launch(owner));
        });
    }

    private void info(App item) {
        Intent intent = new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                Uri.fromParts("package", item.component.getPackageName(), null));
        try { owner.startActivity(intent); }
        catch (RuntimeException unavailable) {
            Toast.makeText(owner, "无法打开应用信息", Toast.LENGTH_SHORT).show();
        }
    }

    void folder(View anchor, HomeLayout.Cell cell, List<App> members, boolean longPress) {
        if (!alive()) return;
        Rect location = bounds(anchor);
        dismiss();
        skin = Skin.current(owner);
        LinearLayout panel = column();
        String title = TextUtils.isEmpty(cell.title) ? "文件夹" : cell.title;
        ImageView image = new ImageView(owner);
        image.setImageDrawable(icon(R.drawable.home_folder, skin.accent, 21));
        image.setPadding(dp(7), dp(7), dp(7), dp(7));
        image.setBackground(round(skin.wash, 12));
        heading(panel, image, title, longPress ? "打开" : "重命名", longPress
                ? () -> folder(anchor, cell, members, false) : () -> rename(cell));
        divider(panel);
        if (longPress) {
            action(panel, android.R.drawable.ic_menu_edit, "重命名", skin.ink, () -> rename(cell));
            action(panel, R.drawable.home_ai, "添加 AI 功能", skin.accent, actions::extend);
            action(panel, R.drawable.home_tune, "编辑桌面", skin.ink, actions::edit);
            action(panel, R.drawable.home_desktop, "解散文件夹", skin.warning,
                    () -> confirm("解散「" + title + "」？", "取消分组，不会卸载应用。", "解散",
                            () -> actions.dissolve(cell)));
            show(panel, location, 254);
            return;
        }
        int columns = width(360) >= dp(326) && (style == HomeStyle.SAMSUNG || style == HomeStyle.PIXEL) ? 4 : 3;
        int size = Math.min(dp(style.size), Math.max(dp(24), (width(360) - dp(20)) / columns - dp(14)));
        LinearLayout line = null;
        int count = 0;
        for (App app : members) {
            if (app == null) continue;
            if (count++ % columns == 0) {
                line = row();
                panel.addView(line, -1, -2);
            }
            LinearLayout tile = column();
            tile.setGravity(Gravity.CENTER);
            tile.setPadding(dp(3), dp(10), dp(3), dp(8));
            tile.setBackground(ripple(Color.TRANSPARENT));
            tile.setContentDescription(app.label);
            tile.setFocusable(true);
            ImageView icon = new ImageView(owner);
            icon.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            bindIcon.accept(icon,app);
            tile.addView(icon, size, size);
            TextView name = text(app.label, style.font, skin.ink, false);
            name.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            name.setGravity(Gravity.CENTER);
            name.setPadding(0, dp(5), 0, 0);
            tile.addView(name, -1, -2);
            tile.setOnClickListener(v -> run(() -> actions.open(app)));
            tile.setOnLongClickListener(v -> { app(v, app, true); return true; });
            line.addView(tile, flex());
        }
        boolean missingApps = count == 0 || count < cell.items.size();
        while (count % columns != 0) {
            line.addView(new View(owner), flex());
            count++;
        }
        if (missingApps) {
            TextView missing = text("部分应用暂不可用", 13, skin.muted, false);
            missing.setGravity(Gravity.CENTER);
            missing.setPadding(0, dp(14), 0, dp(8));
            panel.addView(missing, -1, -2);
        }
        action(panel, R.drawable.home_tune, "编辑桌面", skin.accent, actions::edit);
        show(panel, null, 360);
    }

    private void rename(HomeLayout.Cell folder) {
        EditText name = new EditText(owner);
        name.setSingleLine();
        name.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        name.setSaveEnabled(false);
        name.setFilters(new InputFilter[]{new InputFilter.LengthFilter(40)});
        name.setText(folder.title);
        name.selectAll();
        name.setTextColor(skin.ink);
        name.setBackground(round(skin.wash, 14));
        name.setPadding(dp(14), dp(10), dp(14), dp(10));
        AlertDialog dialog = new AlertDialog.Builder(owner, alertTheme()).setTitle("重命名文件夹")
                .setView(name).setNegativeButton("取消", null)
                .setPositiveButton("保存", (d, which) -> {
                    if (alive()) actions.rename(folder, HomeLayout.Cell.name(name.getText().toString()));
                }).create();
        name.setOnEditorActionListener((view, action, event) -> {
            if (action != EditorInfo.IME_ACTION_DONE || dialog != current) return false;
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).performClick();
            return true;
        });
        dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_VISIBLE);
        name.requestFocus();
        display(dialog);
    }

    private void confirm(String title, String message, String ok, Runnable accept) {
        display(new AlertDialog.Builder(owner, alertTheme()).setTitle(title).setMessage(message)
                .setNegativeButton("取消", null)
                .setPositiveButton(ok, (d, w) -> { if (alive()) accept.run(); }).create());
    }

    private int alertTheme() {
        return skin.dark ? android.R.style.Theme_Material_Dialog_Alert
                : android.R.style.Theme_Material_Light_Dialog_Alert;
    }

    private void heading(LinearLayout panel, ImageView image, String title, String action, Runnable click) {
        LinearLayout bar = row();
        bar.setPadding(dp(8), dp(2), 0, dp(4));
        bar.addView(image, dp(34), dp(34));
        TextView label = text(title, 16, skin.ink, true);
        label.setPadding(dp(9), 0, dp(6), 0);
        bar.addView(label, flex());
        TextView button = text(action, 13, skin.accent, true);
        button.setPadding(dp(9), 0, dp(9), 0);
        button.setGravity(Gravity.CENTER);
        button.setBackground(ripple(Color.TRANSPARENT));
        button.setOnClickListener(v -> run(click));
        button.setFocusable(true);
        bar.addView(button, -2, dp(48));
        panel.addView(bar, -1, -2);
    }

    private void divider(LinearLayout panel) {
        View line = new View(owner);
        line.setBackgroundColor(skin.line);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, Math.max(1, dp(1) / 2));
        lp.setMargins(dp(9), 0, dp(9), dp(4));
        panel.addView(line, lp);
    }

    private TextView action(LinearLayout parent, int resource, String label, int color, Runnable click) {
        boolean strip = parent.getOrientation() == LinearLayout.HORIZONTAL;
        TextView view = text(label, strip ? 12 : 14, color, false);
        view.setBackground(ripple(Color.TRANSPARENT));
        view.setGravity(strip ? Gravity.CENTER : Gravity.START | Gravity.CENTER_VERTICAL);
        view.setMinHeight(dp(strip ? 66 : 48));
        if (strip) {
            view.setCompoundDrawablesRelative(null, icon(resource, color, 21), null, null);
            view.setCompoundDrawablePadding(dp(6));
            parent.addView(view, flex());
        } else {
            view.setPadding(dp(11), dp(5), dp(11), dp(5));
            view.setCompoundDrawablesRelative(icon(resource, color, 19), null, null, null);
            view.setCompoundDrawablePadding(dp(11));
            view.setSingleLine(false);
            view.setMaxLines(2);
            parent.addView(view, -1, -2);
        }
        view.setFocusable(true);
        view.setOnClickListener(v -> run(click));
        return view;
    }

    private void run(Runnable action) {
        dismiss();
        if (alive()) action.run();
    }

    private static Rect bounds(View anchor) {
        if (anchor == null || !anchor.isAttachedToWindow()) return null;
        int[] p = new int[2];
        anchor.getLocationOnScreen(p);
        return new Rect(p[0], p[1], p[0] + anchor.getWidth(), p[1] + anchor.getHeight());
    }

    // Keep the popup next to the touched icon, including after asynchronous shortcuts arrive.
    private Dialog show(LinearLayout panel, Rect anchor, int preferred) {
        Dialog dialog = new Dialog(owner, skin.dark ? android.R.style.Theme_Material_Dialog_NoActionBar
                : android.R.style.Theme_Material_Light_Dialog_NoActionBar);
        Window window = dialog.getWindow();
        window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setDimAmount(anchor == null ? .38f : .19f);
        FrameLayout root = new FrameLayout(owner);
        root.setPadding(dp(12), dp(12), dp(12), dp(12));
        root.setOnClickListener(v -> dialog.dismiss());
        ScrollView scroll = new ScrollView(owner);
        scroll.setOverScrollMode(View.OVER_SCROLL_IF_CONTENT_SCROLLS);
        scroll.setBackground(round(skin.card, style.corner + 4));
        scroll.setClipToOutline(true);
        scroll.setElevation(dp(10));
        panel.setPadding(dp(9), dp(7), dp(9), dp(9));
        panel.setClickable(true);
        scroll.addView(panel, new FrameLayout.LayoutParams(-1, -2));
        root.addView(scroll, new FrameLayout.LayoutParams(width(preferred), -2, Gravity.CENTER));
        if (anchor != null) {
            scroll.addOnLayoutChangeListener((view,l,t,r,b,oldL,oldT,oldR,oldB) -> {
                int[] origin = new int[2];
                root.getLocationOnScreen(origin);
                int left = root.getPaddingLeft();
                int top = root.getPaddingTop();
                int right = root.getWidth() - root.getPaddingRight() - view.getWidth();
                int bottom = root.getHeight() - root.getPaddingBottom() - view.getHeight();
                int x = anchor.centerX() - origin[0] - view.getWidth() / 2;
                int below = anchor.bottom - origin[1] + dp(3);
                int above = anchor.top - origin[1] - dp(3) - view.getHeight();
                int y = below <= bottom || below - bottom <= top - above ? below : above;
                view.setTranslationX(Math.max(left, Math.min(right, x)) - l);
                view.setTranslationY(Math.max(top, Math.min(bottom, y)) - t);
            });
        }
        dialog.setContentView(root);
        window.setLayout(-1, -1);
        return display(dialog) ? dialog : null;
    }

    private boolean display(Dialog dialog) {
        if (!alive()) return false;
        dialog.setOnDismissListener(d -> { if (current == d) current = null; });
        try {
            dialog.show();
            current = dialog;
            return true;
        } catch (WindowManager.BadTokenException closed) {
            return false;
        }
    }

    private TextView text(String value, int size, int color, boolean bold) {
        TextView label = new TextView(owner);
        label.setTextSize(size);
        label.setTextColor(color);
        if (bold) label.setTypeface(Typeface.DEFAULT_BOLD);
        label.setSingleLine();
        label.setEllipsize(TextUtils.TruncateAt.END);
        label.setText(value);
        return label;
    }

    private Drawable icon(int resource, int color, int side) {
        Drawable image = owner.getDrawable(resource).mutate();
        image.setTint(color);
        image.setBounds(0, 0, dp(side), dp(side));
        return image;
    }

    private GradientDrawable round(int color, int corner) {
        GradientDrawable box = new GradientDrawable();
        box.setCornerRadius(dp(corner));
        box.setColor(color);
        return box;
    }

    private RippleDrawable ripple(int color) {
        int radius = Math.max(10, style.corner - 3);
        return new RippleDrawable(ColorStateList.valueOf((skin.accent & 0xffffff) | 0x22000000),
                round(color, radius), round(Color.WHITE, radius));
    }

    private LinearLayout column() {
        LinearLayout box = new LinearLayout(owner);
        box.setOrientation(LinearLayout.VERTICAL);
        return box;
    }

    private LinearLayout row() {
        LinearLayout box = new LinearLayout(owner);
        box.setGravity(Gravity.CENTER_VERTICAL);
        return box;
    }

    private static LinearLayout.LayoutParams flex() { return new LinearLayout.LayoutParams(0, -2, 1); }
    private int width(int max) { return Math.max(1, Math.min(dp(max), owner.getWindow().getDecorView().getWidth() - dp(24))); }
    private int dp(int size) { return Math.round(owner.getResources().getDisplayMetrics().density * size); }
}
