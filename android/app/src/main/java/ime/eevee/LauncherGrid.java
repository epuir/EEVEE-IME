package ime.eevee;

import android.animation.Animator;
import android.animation.AnimatorListenerAdapter;
import android.animation.ValueAnimator;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Outline;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.SystemClock;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.ViewOutlineProvider;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.function.BiConsumer;
import java.util.function.Consumer;

import ime.eevee.LocalOpen.App;

/** A native launcher page. The script may transform the actual targets, never supply one. */
@android.annotation.SuppressLint("ViewConstructor") // The grid is never inflated from XML.
final class LauncherGrid extends FrameLayout {
    private final Activity owner;
    private final LauncherAppsStore store;
    private final Runnable layoutChanged;
    private final BiConsumer<String,Integer> gesture;
    private FrameLayout sheet, previous, next;
    private final FrameLayout pinnedBar;
    private HomeWorkspace home;
    final HomeTools tools;
    private View nativeTarget;
    private final Runnable widgetHold = this::openWidgetMenu;
    private void openWidgetMenu() {
        View target = nativeTarget;
        if (target == null || !finger || !target.isAttachedToWindow() || !hasWindowFocus()) return;
        MotionEvent cancel = MotionEvent.obtain(SystemClock.uptimeMillis(),SystemClock.uptimeMillis(),
                MotionEvent.ACTION_CANCEL,startX,startY,0);
        dispatchTouchEvent(cancel);
        cancel.recycle();
        target.performLongClick();
    }
    private String saved = "";
    private int iconRevision = HomeSync.revision();
    private View heldIcon;
    private ImageView ghost;
    private boolean finger;
    private ValueAnimator settling;
    private long sampledAt;
    private float sampledX, speed, carry;
    private final LinearLayout dots;
    private final TextView empty;
    private final ArrayList<View> targets = new ArrayList<>();
    private final List<View> exposed = Collections.unmodifiableList(targets);
    private final int slop;
    private List<App> inventory = Collections.emptyList(), order = Collections.emptyList();
    private AlertDialog menu;
    private LauncherAppsDrawer drawer;
    private int columns = 1, rows = 1, page, generation;
    private int anchorLeft, anchorTop;
    private String anchors;
    private float startX, startY;
    private boolean dragging, closed, swallow;
    private boolean capture, interact, customArt, tracking, moved;
    private final Matrix inverse = new Matrix();
    private final float[] point = new float[2];

    LauncherGrid(Activity activity, Runnable layoutChanged, BiConsumer<String,Integer> gesture) {
        super(activity);
        owner = activity;
        this.layoutChanged = layoutChanged;
        this.gesture = gesture;
        store = new LauncherAppsStore(activity);
        tools = activity instanceof LauncherActivity ? new HomeTools(activity,this) : null;
        slop = ViewConfiguration.get(activity).getScaledTouchSlop();
        setClipChildren(false);
        sheet = newSheet();
        previous = newSheet();
        next = newSheet();
        pinnedBar = newSheet();
        dots = new LinearLayout(activity);
        dots.setGravity(Gravity.CENTER);
        addView(dots, new LayoutParams(-1, dp(28), Gravity.BOTTOM));
        empty = label("正在读取应用…", 14);
        empty.setOnClickListener(v -> refresh());
        addView(empty, new LayoutParams(-1, dp(52), Gravity.CENTER));
        setClickable(true);
    }

    private FrameLayout newSheet() {
        FrameLayout layer = new FrameLayout(owner);
        layer.setLayoutDirection(LAYOUT_DIRECTION_LTR);
        layer.setClipChildren(false);
        layer.setVisibility(INVISIBLE);
        addView(layer, new LayoutParams(-1, -1));
        return layer;
    }

    boolean paging() { return dragging || settling != null; }
    float pageOffset() { return sheet.getTranslationX(); }
    List<View> icons() { return exposed; }
    int contentHeight() { return Math.max(1, getHeight() - (inherited() ? 0 : dp(28))); }
    boolean inherited() { return home != null; }
    int dockCount() { return inherited() ? home.layout.dockCount : 0; }
    private int dockHeight() { return dockCount() == 0 ? 0 : Math.min(dp(84), getHeight()/6); }
    private int barHeight() {
        return home != null && home.layout.searchBar ? Math.min(dp(60), getHeight()/7) : 0;
    }
    private int bodyTop() { return home != null && home.layout.searchTop ? barHeight() : 0; }
    private int bodyHeight() { return Math.max(1, getHeight() - dp(28) - dockHeight() - barHeight()); }
    boolean hasSearch() { return barHeight()>0; }
    boolean nativeArea(float x,float y) {
        return inherited() && !paging() && tools != null && tools.target(sheet,x,y)!=null;
    }
    String controlsGeometry(int left,int top) {
        return tools != null && inherited() ? tools.geometry(sheet,left,top) : ",\"searchBar\":null,\"widgets\":[]";
    }
    HomeLayout.Action binding(int index, HomeLayout.Action fallback) {
        return inherited() ? home.layout.gestures[index] : fallback;
    }
    int columns() { return columns; }
    int rows() { return rows; }
    int pageIndex() { return page; }
    int generation() { return generation; }
    int pages() { return inherited() ? home.layout.pages.size() : Math.max(1, (order.size() + columns * rows - 1) / (columns * rows)); }

    // Every guest uses the same untransformed cells. Tiles have fixed bounds for a published
    // sheet. The sheet's page translation and the individual icon poses are never anchors.
    String anchors(int left, int top) {
        left += sheet.getLeft() - sheet.getScrollX();
        top += sheet.getTop() - sheet.getScrollY();
        if (anchors != null && anchorLeft == left && anchorTop == top) return anchors;
        if (targets.isEmpty()) return inherited() ? "[]" : null;
        float density = getResources().getDisplayMetrics().density;
        StringBuilder json = new StringBuilder(targets.size() * 80).append('[');
        for (int i = 0; i < targets.size(); i++) {
            View icon = targets.get(i);
            if (icon.getWidth() == 0 || icon.getHeight() == 0 || (icon.getParent() != sheet && icon.getParent() != pinnedBar)) return null;
            float x = left + icon.getLeft() + icon.getWidth() * .5f;
            float y = top + icon.getTop() + icon.getHeight() * .5f;
            if (i > 0) json.append(',');
            HomeWorkspace.Slot slot = (HomeWorkspace.Slot)icon.getTag();
            json.append("{\"x\":").append(x / density).append(",\"y\":").append(y / density)
                    .append(",\"w\":").append(icon.getWidth() / density)
                    .append(",\"h\":").append(icon.getHeight() / density)
                    .append(",\"row\":").append(slot == null ? i/columns : slot.row)
                    .append(",\"col\":").append(slot == null ? i%columns : slot.col);
            if (slot != null) json.append(",\"slot\":\"").append(slot.key).append("\"")
                    .append(",\"dock\":").append(slot.dock).append(",\"folder\":").append(slot.cell.folder());
            json.append('}');
        }
        anchorLeft = left;
        anchorTop = top;
        anchors = json.append(']').toString();
        return anchors;
    }

    boolean captures() { return capture; }

    void mode(boolean capture, boolean interact, boolean art, boolean immersive) {
        this.capture = capture;
        this.interact = interact;
        customArt = art;
        if (owner instanceof LauncherActivity launcher) launcher.immersive(immersive);
    }

    void artwork(int revision, Consumer<String> send) {
        if (inherited()) {
            ArrayList<App> items = new ArrayList<>();
            for (View target : targets) {
                HomeWorkspace.Slot slot = (HomeWorkspace.Slot)target.getTag();
                // Keep folder contents private. Native drawing remains available for this page.
                if (slot.cell.folder()) return;
                items.add(slot.apps.get(0));
            }
            store.artwork(items, revision, send);
            return;
        }
        int start = page * columns * rows;
        store.artwork(new ArrayList<>(order.subList(start, start + targets.size())), revision, send);
    }

    void cancelArtwork() { store.cancelArtwork(); }

    // Match Android's transformed touch targets, including Z ordering when icons overlap.
    int hit(float x, float y) {
        if (paging()) return -1;
        int best = -1;
        float depth = -Float.MAX_VALUE;
        for (int i = targets.size()-1; i >= 0; i--) {
            View v = targets.get(i);
            if (v.getZ() <= depth || !v.getMatrix().invert(inverse)) continue;
            point[0] = x - ((View)v.getParent()).getX() - v.getLeft();
            point[1] = y - ((View)v.getParent()).getY() - v.getTop();
            inverse.mapPoints(point);
            if (point[0] >= 0 && point[0] < v.getWidth() && point[1] >= 0 && point[1] < v.getHeight()) {
                best = i;
                depth = v.getZ();
            }
        }
        return best;
    }

    void refresh() { refresh(false); }

    void refresh(boolean checkSource) {
        boolean iconsChanged = iconRevision != HomeSync.revision();
        if (iconsChanged) store.invalidateIcons();
        store.reload(list -> {
            if (list == null) {
                if (inventory.isEmpty()) empty.setText("无法读取应用，点此重试");
                return;
            }
            empty.setText("暂时没有可用应用，点此刷新");
            if (checkSource) HomeSync.onHome(owner,list);
            List<App> next = store.arranged(list);
            String raw = HomeLayout.saved(owner);
            if (!iconsChanged && identical(list, inventory) && identical(next, order) && saved.equals(raw)) return;
            iconRevision = HomeSync.revision();
            if (home != null) home.menu.dismiss();
            saved = raw;
            HomeLayout layout = HomeLayout.decode(raw);
            home = layout == null ? null : new HomeWorkspace(owner,store,this,layout,list);
            inventory = list;
            order = next;
            if (drawer != null) drawer.update(list);
            rebuild();
        });
    }

    void saveWorkspace(HomeLayout layout) {
        if (closed || home == null || home.layout != layout) return;
        dismissMenus();
        if (!saved.equals(HomeLayout.saved(owner))) { refresh(); return; }
        layout.save(owner);
        saved = HomeLayout.saved(owner);
        rebuild();
    }

    static boolean identical(List<App> a, List<App> b) {
        if (a.size() != b.size()) return false;
        for (int i = 0; i < a.size(); i++) {
            App l = a.get(i), r = b.get(i);
            if (!l.component.equals(r.component) || !l.label.equals(r.label)) return false;
        }
        return true;
    }

    boolean firstPage() {
        boolean changed = page != 0 || paging() || drawer != null || menu != null || (home != null && home.menu.showing()) || (tools != null && tools.showing());
        dismissMenus();
        if (page != 0 || paging()) move(0);
        return changed;
    }

    void drawer() {
        if (closed || drawer != null || menu != null || owner.isFinishing()) return;
        drawer = new LauncherAppsDrawer(owner, store, this::open, this::actions);
        drawer.setOnDismissListener(d -> { if (drawer == d) drawer = null; });
        drawer.update(inventory);
        drawer.show();
    }

    void search() {
        drawer();
        if (drawer != null) drawer.focusSearch();
    }

    private void dismissMenus() {
        if (tools!=null) tools.dismiss();
        cancelArrange();
        if (home != null) home.menu.dismiss();
        if (menu != null) menu.dismiss();
        if (drawer != null) drawer.dismiss();
        menu = null;
        drawer = null;
    }

    void close() {
        closed = true;
        dismissMenus();
        stopPaging();
        if (tools!=null) tools.close();
        store.close();
    }

    void open(App item) {
        if (closed) return;
        dismissMenus();
        try { owner.startActivity(item.intent()); }
        catch (RuntimeException denied) {
            Toast.makeText(owner, "暂时无法打开该应用", Toast.LENGTH_SHORT).show();
            refresh();
        }
    }

    private void openFromScene(App item) {
        if (!customArt) { open(item); return; }
        confirmOpen(item);
    }

    // The scene can request only the real icon attached to the originating gesture.
    void sceneAction(View target, boolean launch) {
        int index = targets.indexOf(target);
        if (index < 0 || paging()) return;
        if (home != null) {
            HomeWorkspace.Slot slot = (HomeWorkspace.Slot)target.getTag();
            if (slot.cell.folder() || !launch) home.show(target,!launch);
            else confirmOpen(slot.apps.get(0));
            return;
        }
        App item = order.get(page * columns * rows + index);
        if (launch) confirmOpen(item);
        else actions(item);
    }

    private void confirmOpen(App item) {
        if (closed || menu != null || owner.isFinishing()) return;
        // Artwork can represent anything. Confirm the real native target, independent of JS.
        AlertDialog dialog = new AlertDialog.Builder(owner).setTitle("打开「" + item.label + "」？")
                .setMessage("桌面作品请求打开此应用。\n" + item.component.getPackageName())
                .setNegativeButton("取消", null).setPositiveButton("打开", (d,w) -> open(item)).create();
        menu = dialog;
        dialog.setOnDismissListener(d -> { if (menu == dialog) menu = null; });
        dialog.show();
    }

    private void actions(App item) {
        if (closed || menu != null || owner.isFinishing()) return;
        if (home != null) { dismissMenus(); home.drawerMenu(item); return; }
        boolean pinned = store.pinned(item);
        String[] options = pinned ? new String[]{"打开应用", "移到首页首位", "取消置顶", "应用信息"}
                : new String[]{"打开应用", "移到首页首位", "应用信息"};
        ArrayList<LauncherShortcuts.Entry> shortcuts = new ArrayList<>();
        android.widget.ArrayAdapter<String> choices = new android.widget.ArrayAdapter<>(owner,
                android.R.layout.simple_list_item_1, new ArrayList<>(java.util.Arrays.asList(options)));
        menu = new AlertDialog.Builder(owner).setTitle(item.label)
                .setAdapter(choices, (d, which) -> {
                    if (closed) return;
                    if (which >= options.length) {
                        shortcuts.get(which - options.length).launch(owner);
                        return;
                    }
                    if (which == 0) { open(item); return; }
                    if (which == options.length - 1) {
                        try { owner.startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                                Uri.fromParts("package", item.component.getPackageName(), null))); }
                        catch (RuntimeException denied) {
                            Toast.makeText(owner, "无法打开应用信息", Toast.LENGTH_SHORT).show();
                        }
                        return;
                    }
                    store.pin(item, which == 1);
                    order = store.arranged(inventory);
                    dismissMenus();
                    page = which == 1 ? 0 : Math.max(0, order.indexOf(item)) / (columns * rows);
                    rebuild();
                }).setNegativeButton("取消", null).create();
        if (owner instanceof LauncherActivity launcher) {
            menu.setButton(AlertDialog.BUTTON_NEUTRAL, "桌面管理",
                    (android.content.DialogInterface.OnClickListener)(d, w) -> launcher.manage());
        }
        menu.setOnDismissListener(d -> { if (menu == d) menu = null; });
        menu.show();
        AlertDialog current = menu;
        LauncherShortcuts.load(owner, item, entries -> {
            if (menu != current || !current.isShowing()) return;
            shortcuts.addAll(entries);
            for (LauncherShortcuts.Entry entry : entries) choices.add("快捷 · " + entry.label);
        });
    }

    @Override protected void onSizeChanged(int w, int h, int oldW, int oldH) {
        super.onSizeChanged(w, h, oldW, oldH);
        // Build after this layout pass so newly added targets are measured before publication.
        post(() -> { if (!closed && w == getWidth() && h == getHeight()) rebuild(); });
    }

    private void rebuild() {
        if (closed || getWidth() == 0 || getHeight() == 0) return;
        stopPaging();
        sheet.setTag(null);
        previous.setTag(null);
        next.setTag(null);
        cancelArrange();
        pinnedBar.removeAllViews();
        pinnedBar.setVisibility(dockCount() > 0 ? VISIBLE : GONE);
        LayoutParams rail = (LayoutParams)dots.getLayoutParams();
        rail.bottomMargin = dockHeight() + barHeight() - bodyTop();
        if (tools != null) tools.searchBar(home == null ? null : home.layout,barHeight(),dockHeight());
        dots.setLayoutParams(rail);
        empty.setVisibility(!inherited() && order.isEmpty() ? VISIBLE : GONE);
        columns = Math.max(1, Math.min(8, getWidth() / dp(84)));
        rows = Math.max(1, Math.min(7, contentHeight() / dp(90)));
        if (home != null) {
            columns = home.layout.cols;
            rows = home.layout.rows;
            if (dockCount() > 0) populateHome(pinnedBar,-1);
        }
        page = Math.min(page, pages() - 1);
        populate(sheet, page);
        publish();
    }

    // Keep both neighbours measured and their real app artwork loaded before a swipe.
    // An inactive sheet never owns a hit target in the desktop program.
    private void populate(FrameLayout layer, int index) {
        if (Integer.valueOf(index).equals(layer.getTag())) return;
        layer.removeAllViews();
        layer.setTag(index);
        if (index < 0 || index >= pages()) return;
        if (home != null) { populateHome(layer,index); return; }
        int width = getWidth(), height = contentHeight();
        int offset = index * columns * rows;
        int cellWidth = width / columns;
        int cellHeight = height / rows;
        int tileWidth = Math.max(1, Math.min(dp(90), cellWidth - dp(4)));
        int tileHeight = Math.max(1, Math.min(dp(88), cellHeight - dp(2)));
        for (int i = 0; i < columns * rows && offset + i < order.size(); i++) {
            View tile = icon(order.get(offset + i), null, tileWidth, tileHeight);
            LayoutParams lp = new LayoutParams(tileWidth, tileHeight, Gravity.TOP | Gravity.START);
            lp.leftMargin = (i % columns * 2 + 1) * width / (2 * columns) - tileWidth / 2;
            lp.topMargin = (i / columns * 2 + 1) * height / (2 * rows) - tileHeight / 2;
            layer.addView(tile, lp);
        }
    }

    private void populateHome(FrameLayout layer, int p) {
        boolean dock = p < 0;
        HomeLayout.Cell[] cells = dock ? home.layout.dock : home.layout.pages.get(p);
        int count = dock ? dockCount() : columns, lines = dock ? 1 : rows;
        int h = dock ? dockHeight() : bodyHeight(), top = dock ? getHeight()-h : bodyTop();
        int w = getWidth(), tw = Math.max(1,Math.min(dp(104), w/count-dp(2)));
        int th = Math.max(1,Math.min(dp(96),h/lines-dp(2)));
        for (int i=0; i<cells.length; i++) {
            if (cells[i] == null) continue;
            HomeWorkspace.Slot slot = home.new Slot(p,i);
            if (slot.apps.isEmpty() && !slot.cell.folder()) continue;
            View tile = icon(slot.cell.folder() ? null : slot.apps.get(0), slot, tw, th);
            LayoutParams lp = new LayoutParams(tw,th,Gravity.TOP | Gravity.START);
            lp.leftMargin = (2*(i%count)+1)*w/(2*count) - tw/2;
            lp.topMargin = top + (2*(i/count)+1)*h/(2*lines) - th/2;
            layer.addView(tile,lp);
        }
        // Keep widgets last. They follow page translation, never the programs' icon transforms.
        if (!dock && tools!=null) for (HomeLayout.Widget widget : home.layout.widgets)
            if (widget.page==p) tools.mount(layer,widget,top,w,h,count,lines);
    }

    private void publish() {
        int ticket = ++generation;
        if (tools!=null) tools.invalidate();
        anchors = null;
        sheet.setVisibility(VISIBLE);
        sheet.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_AUTO);
        sheet.setDescendantFocusability(FOCUS_AFTER_DESCENDANTS);
        targets.clear();
        for (int i = 0; i < sheet.getChildCount(); i++)
            if (!(sheet.getChildAt(i).getTag() instanceof HomeLayout.Widget)) targets.add(sheet.getChildAt(i));
        for (int i = 0; i < pinnedBar.getChildCount(); i++) targets.add(pinnedBar.getChildAt(i));
        for (FrameLayout layer : new FrameLayout[]{previous, next}) {
            layer.clearFocus();
            layer.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
            layer.setDescendantFocusability(FOCUS_BLOCK_DESCENDANTS);
            populate(layer, page + (layer == previous ? -1 : 1));
        }
        indicators();
        position(0);
        if (targets.isEmpty() || targets.get(targets.size() - 1).isLaidOut()) {
            layoutChanged.run();
        } else {
            // Inform the host only when all children have real positions for this page.
            targets.get(targets.size() - 1).addOnLayoutChangeListener(new OnLayoutChangeListener() {
                @Override public void onLayoutChange(View v, int l, int t, int r, int b, int ol, int ot, int or, int ob) {
                    v.removeOnLayoutChangeListener(this);
                    if (!closed && ticket == generation) layoutChanged.run();
                }
            });
        }
    }

    private View icon(App item, HomeWorkspace.Slot slot, int width, int height) {
        LinearLayout tile = new LinearLayout(owner);
        tile.setGravity(Gravity.CENTER);
        tile.setOrientation(LinearLayout.VERTICAL);
        tile.setClipChildren(false);
        tile.setCameraDistance(dp(900));
        tile.setTag(slot);
        String name = slot == null ? item.label : slot.label();
        tile.setContentDescription(name);
        tile.setFocusable(true);
        tile.setOnClickListener(v -> {
            int index = targets.indexOf(v);
            if (index < 0) return;
            Runnable launch = interact ? null : () -> {
                if (!targets.contains(v)) return;
                if (slot != null && slot.cell.folder()) home.show(v,false);
                else openFromScene(item);
            };
            if (owner instanceof LauncherActivity launcher) launcher.iconTap(index, launch);
            else {
                gesture.accept("tap", index);
                if (launch != null) launch.run();
            }
        });
        tile.setOnLongClickListener(v -> {
            int index = targets.indexOf(v);
            if (index < 0) return true;
            if (owner instanceof LauncherActivity launcher && launcher.customHold(index)) return true;
            gesture.accept("hold", index);
            if (slot == null) actions(item);
            else if (finger) heldIcon = v;
            else home.show(v,true);
            return true;
        });
        HomeStyle style = slot == null ? null : home.layout.style;
        boolean names = (slot == null || !slot.dock) && height >= dp(62);
        int size = Math.max(1, Math.min(dp(style == null ? 55 : style.size), Math.min(width - dp(8), height - dp(names ? 25 : 6))));
        View image;
        if (slot != null && slot.cell.folder()) image = slot.folderIcon(size);
        else {
            ImageView art = new ImageView(owner);
            if (slot==null) store.bind(art,item);
            else home.bind(art,item);
            image = art;
        }
        image.setOutlineProvider(new ViewOutlineProvider() {
            @Override public void getOutline(View v, Outline outline) {
                float radius = style == null ? size*.31f : (float)size*style.corner/style.size;
                outline.setRoundRect(0, 0, size, size, radius);
                outline.setAlpha(.64f);
            }
        });
        image.setClipToOutline(style != null);
        image.setElevation(dp(style == null ? 5 : 2));
        image.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        tile.addView(slot==null ? image : new HomeBadges.Icon(owner,image,slot),
                new LinearLayout.LayoutParams(size, size));
        if (names) {
            TextView title = label(name, style == null ? 12 : style.font);
            title.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            title.setSingleLine(true);
            title.setEllipsize(TextUtils.TruncateAt.END);
            title.setIncludeFontPadding(false);
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(-1, -2);
            params.topMargin = dp(6);
            tile.addView(title, params);
        }
        return tile;
    }

    private TextView label(String text, int size) {
        TextView view = new TextView(owner);
        view.setText(text);
        view.setTextSize(size);
        view.setTextColor(Color.WHITE);
        view.setGravity(Gravity.CENTER);
        view.setShadowLayer(dp(4), 0, dp(1), 0xee001126);
        return view;
    }

    private void indicators() {
        dots.removeAllViews();
        int count = pages();
        if (count <= 1) return;
        int first = Math.max(0, Math.min(page - 3, count - 7));
        for (int i = first; i < Math.min(count, first + 7); i++) {
            int destination = i;
            FrameLayout target = new FrameLayout(owner);
            target.setTag(i);
            target.setContentDescription("第 " + (i + 1) + " 页，共 " + count + " 页");
            target.setSelected(i == page);
            target.setOnClickListener(v -> move(destination));
            View mark = new View(owner);
            GradientDrawable shape = new GradientDrawable();
            shape.setColor(Color.WHITE);
            shape.setCornerRadius(dp(4));
            mark.setBackground(shape);
            target.addView(mark, new LayoutParams(dp(5), dp(5), Gravity.CENTER));
            dots.addView(target, new LinearLayout.LayoutParams(dp(27), -1));
        }
    }

    private void position(float x) {
        sheet.setTranslationX(x);
        previous.setTranslationX(x - getWidth());
        next.setTranslationX(x + getWidth());
        if (x > 0 && previous.getVisibility() != VISIBLE || x < 0 && next.getVisibility() != VISIBLE) {
            alignNeighbour();
        }
        previous.setVisibility(x > 0 && page > 0 ? VISIBLE : INVISIBLE);
        next.setVisibility(x < 0 && page + 1 < pages() ? VISIBLE : INVISIBLE);
        if (dots.getChildCount() == 0) return;
        Object incoming = (x > 0 ? previous : next).getTag();
        float progress = Math.abs(x) / Math.max(1, getWidth());
        for (int i = 0; i < dots.getChildCount(); i++) {
            FrameLayout dot = (FrameLayout)dots.getChildAt(i);
            float amount = dot.isSelected() ? 1 - progress : dot.getTag().equals(incoming) ? progress : 0;
            View mark = dot.getChildAt(0);
            mark.setScaleX(1 + 2.4f * amount);
            mark.setAlpha(.4f + .6f * amount);
        }
    }

    // An incoming page uses the current program's per-cell transforms until the
    // program receives its new revision. Never publish neighbouring artwork to JS.
    void alignNeighbour() {
        if (pageOffset() == 0) return;
        FrameLayout layer = pageOffset() > 0 ? previous : next;
        for (int i = 0; i < Math.min(sheet.getChildCount(), layer.getChildCount()); i++) {
            if (!(sheet.getChildAt(i) instanceof LinearLayout src)
                    || !(layer.getChildAt(i) instanceof LinearLayout dst)) break;
            if (inherited()) {
                HomeWorkspace.Slot a=(HomeWorkspace.Slot)src.getTag(), b=(HomeWorkspace.Slot)dst.getTag();
                if (a.index!=b.index) continue;
            }
            dst.setTranslationX(src.getTranslationX());
            dst.setTranslationY(src.getTranslationY());
            dst.setTranslationZ(src.getTranslationZ());
            dst.setScaleX(src.getScaleX());
            dst.setScaleY(src.getScaleY());
            dst.setRotation(src.getRotation());
            dst.setRotationX(src.getRotationX());
            dst.setRotationY(src.getRotationY());
            dst.setAlpha(src.getAlpha() == 0 ? 1 : src.getAlpha());
            if (src.getChildCount() == 2 && dst.getChildCount() == 2)
                dst.getChildAt(1).setVisibility(src.getChildAt(1).getVisibility());
        }
    }

    void restoreTiles(Consumer<View> restore) {
        for (FrameLayout layer : new FrameLayout[]{previous, sheet, next, pinnedBar})
            for (int i=0; i<layer.getChildCount(); i++)
                if (!(layer.getChildAt(i).getTag() instanceof HomeLayout.Widget)) restore.accept(layer.getChildAt(i));
    }

    private void stopPaging() {
        dragging = false;
        if (settling != null) {
            ValueAnimator animation = settling;
            settling = null; // cancel() also calls onAnimationEnd
            animation.cancel();
        }
    }

    void move(int destination) {
        if (closed || getWidth() == 0 || destination < 0 || destination >= pages()) return;
        stopPaging();
        if (destination != page) populate(destination < page ? previous : next, destination);
        settle(destination, 0);
    }

    // Both normal one-finger scrolling and the host's two-finger pager use physical pixels.
    void dragPage(float dxPx) {
        if (closed || getWidth() == 0 || !Float.isFinite(dxPx)) return;
        long now = SystemClock.uptimeMillis();
        if (!dragging) {
            carry = 0;
            if (settling != null) {
                // A second swipe can catch an unfinished snap. Rebase to the new
                // page's origin without jumping the visible sheets to rest.
                int from = page;
                float offset = pageOffset();
                settling.end();
                if (Math.abs(from - page) <= 1) carry = offset + (page - from) * getWidth();
            }
            dragging = true;
            speed = 0;
            sampledX = 0;
            sampledAt = now;
        }
        long elapsed = now - sampledAt;
        if (elapsed > 0) {
            float velocity = (dxPx - sampledX) * 1000 / elapsed;
            speed = elapsed > 110 ? 0 : .65f * velocity + .35f * speed;
        }
        sampledX = dxPx;
        sampledAt = now;
        float x = dxPx + carry;
        boolean edge = x > 0 ? page == 0 : page + 1 == pages();
        if (edge) x /= 3f + Math.abs(x) / dp(54);
        position(Math.max(-getWidth(), Math.min(getWidth(), x)));
    }

    void finishPageDrag(boolean cancel) {
        if (!dragging) return;
        dragging = false;
        float x = pageOffset();
        float velocity = SystemClock.uptimeMillis() - sampledAt > 100 ? 0 : speed;
        boolean fling = Math.abs(velocity) > dp(550) && Math.abs(x) > slop * 1.5f;
        boolean turn = !cancel && (fling ? velocity * x > 0 : Math.abs(x) >= Math.min(getWidth() * .22f, dp(92)));
        int destination = turn ? Math.max(0, Math.min(pages() - 1, page + (x < 0 ? 1 : -1))) : page;
        settle(destination, Math.abs(velocity));
    }

    private void settle(int destination, float velocity) {
        float start = pageOffset(), end = Integer.compare(page, destination) * getWidth();
        float distance = Math.abs(end - start);
        if (distance < 1) { land(destination); return; }
        float duration = 100 + 175 * distance / getWidth();
        if (velocity > 0) duration = Math.min(duration, 1800 * distance / velocity);
        settling = ValueAnimator.ofFloat(start, end);
        settling.setDuration(Math.round(Math.max(90, duration)));
        settling.setInterpolator(new DecelerateInterpolator(1.5f));
        settling.addUpdateListener(animation -> position((float)animation.getAnimatedValue()));
        settling.addListener(new AnimatorListenerAdapter() {
            @Override public void onAnimationEnd(Animator animation) {
                if (animation != settling) return;
                settling = null;
                land(destination);
            }
        });
        settling.start();
    }

    private void land(int destination) {
        if (destination == page) {
            position(0);
            // Home/back can cancel a non-adjacent dot jump before it reaches the target.
            populate(previous, page - 1);
            populate(next, page + 1);
            return;
        }
        // Promote the exact views already on screen. Rebinding the visible sheet here
        // would replace the last frame with blank icons while their bitmaps reload.
        FrameLayout old = sheet;
        if (destination > page) {
            sheet = next;
            next = previous;
            previous = old;
        } else {
            sheet = previous;
            previous = next;
            next = old;
        }
        page = destination;
        publish();
    }

    boolean arranging() { return heldIcon != null; }

    void cancelArrange() {
        removeCallbacks(widgetHold);
        nativeTarget=null;
        finger = false;
        heldIcon = null;
        if (ghost != null) {
            getOverlay().remove(ghost);
            ghost = null;
        }
    }

    // Wait for release before opening the menu. Motion after the hold instead picks up
    // the tile. Its temporary image is drawn from our own View, never a screen capture.
    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) {
            cancelArrange();
            finger = true;
            if (home!=null && !paging() && tools!=null) nativeTarget=tools.target(sheet,event.getX(),event.getY());
            if (nativeTarget!=null && nativeTarget.getTag() instanceof HomeLayout.Widget)
                postDelayed(widgetHold,ViewConfiguration.getLongPressTimeout());
        }
        if (action != MotionEvent.ACTION_DOWN && (action != MotionEvent.ACTION_MOVE || distance(event)>slop))
            removeCallbacks(widgetHold);
        if (action == MotionEvent.ACTION_CANCEL) cancelArrange();
        if (action == MotionEvent.ACTION_UP) finger = false;
        if (heldIcon == null) {
            boolean handled = super.dispatchTouchEvent(event);
            if (action == MotionEvent.ACTION_UP) nativeTarget=null;
            return handled;
        }
        float x = event.getX(), y = event.getY();
        if (ghost == null && distance(event) > slop) {
            MotionEvent cancel = MotionEvent.obtain(event);
            cancel.setAction(MotionEvent.ACTION_CANCEL);
            super.dispatchTouchEvent(cancel);
            cancel.recycle();
            int w = Math.max(1,heldIcon.getWidth()), h = Math.max(1,heldIcon.getHeight());
            android.graphics.Bitmap image = android.graphics.Bitmap.createBitmap(w,h,android.graphics.Bitmap.Config.ARGB_8888);
            heldIcon.draw(new android.graphics.Canvas(image));
            ghost = new ImageView(owner);
            ghost.setImageBitmap(image);
            ghost.layout(0,0,w,h);
            ghost.setScaleX(1.14f);
            ghost.setScaleY(1.14f);
            getOverlay().add(ghost);
        }
        if (ghost != null) {
            ghost.setX(x-ghost.getWidth()*.5f);
            ghost.setY(y-ghost.getHeight()*.5f);
        }
        if (action == MotionEvent.ACTION_UP) {
            View tile = heldIcon;
            boolean dropping = ghost != null;
            cancelArrange();
            if (!dropping) super.dispatchTouchEvent(event);
            if (home != null && targets.contains(tile)) {
                if (dropping) drop((HomeWorkspace.Slot)tile.getTag(),x,y);
                else home.show(tile,true);
            }
        }
        return true;
    }

    private void drop(HomeWorkspace.Slot origin,float x,float y) {
        if (x<0 || x>=getWidth() || y<0 || y>=getHeight()) return;
        boolean dock = dockCount()>0 && y>=getHeight()-dockHeight();
        if (!dock) {
            y-=bodyTop();
            if (y<0 || y>=bodyHeight()) return;
        }
        int n = dock ? dockCount() : columns;
        float col = x*n/getWidth(), row = dock ? .5f : y*rows/bodyHeight();
        int dest = (int)row*n + (int)col;
        if (!dock && home.layout.widgetAt(page,(int)col,(int)row)!=null) return;
        HomeLayout.Cell[] cells = dock ? home.layout.dock : home.layout.pages.get(page);
        boolean merge = Math.abs(col-(int)col-.5f)<.27f && Math.abs(row-(int)row-.5f)<.29f;
        if (dest<cells.length && HomeLayout.move(origin.cells,origin.index,cells,dest,merge)) {
            performHapticFeedback(android.view.HapticFeedbackConstants.VIRTUAL_KEY);
            saveWorkspace(home.layout);
        }
    }

    @Override public boolean onInterceptTouchEvent(MotionEvent event) {
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_DOWN -> {
                startX = event.getX();
                startY = event.getY();
                tracking = nativeTarget==null && capture && startY < contentHeight();
                moved = false;
                swallow = paging();
                if (swallow) return true; // A moving view must never launch the app under it.
            }
            case MotionEvent.ACTION_POINTER_DOWN -> { if (tracking) { moved = true; return true; } }
            case MotionEvent.ACTION_MOVE -> {
                if (tracking) {
                    moved = distance(event) > slop;
                    return moved;
                }
                if (nativeTarget != null && !horizontal(event)) return false;
                // This event cancels a tile. A fast fling may leave only UP for onTouchEvent.
                if (horizontal(event)) {
                    dragPage(event.getX() - startX);
                    return true;
                }
                if (distance(event) > slop) { moved = true; return true; }
            }
        }
        return false;
    }

    private double distance(MotionEvent event) {
        return Math.hypot(event.getX() - startX, event.getY() - startY);
    }

    private boolean horizontal(MotionEvent event) {
        float dx = Math.abs(event.getX() - startX);
        return dx > slop && dx > 1.25f * Math.abs(event.getY() - startY);
    }

    @Override public boolean performClick() {
        super.performClick();
        gesture.accept("empty", -1);
        return true;
    }

    @android.annotation.SuppressLint("ClickableViewAccessibility") // Non-drag UP goes to super, which calls performClick.
    @Override public boolean onTouchEvent(MotionEvent event) {
        if (swallow && (tracking || (!dragging && !horizontal(event)))) return true;
        if (tracking) {
            if (moved || event.getPointerCount() > 1 || distance(event) > slop) {
                cancelLongPress();
                setPressed(false);
                moved = true;
                return true;
            }
            return super.onTouchEvent(event);
        }
        float dx = event.getX() - startX;
        switch (event.getActionMasked()) {
            case MotionEvent.ACTION_MOVE -> {
                if (dragging || distance(event) > slop) {
                    cancelLongPress();
                    setPressed(false);
                    moved = true;
                    if (dragging || horizontal(event)) dragPage(dx);
                    return true;
                }
            }
            case MotionEvent.ACTION_UP -> {
                if (dragging) {
                    setPressed(false);
                    if (dx != sampledX) dragPage(dx);
                    finishPageDrag(false);
                    return true;
                }
                if (moved || swallow) return true;
            }
            case MotionEvent.ACTION_CANCEL -> {
                finishPageDrag(true);
            }
        }
        return super.onTouchEvent(event);
    }

    private int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }
}
