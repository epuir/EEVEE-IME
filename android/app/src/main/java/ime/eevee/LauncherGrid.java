package ime.eevee;

import android.animation.Animator;
import android.animation.AnimatorListenerAdapter;
import android.animation.ValueAnimator;
import android.app.Activity;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Outline;
import android.graphics.PointF;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.SystemClock;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.VelocityTracker;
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
import ime.eevee.LauncherPageTransform.Sheet;

/** A native launcher page. The script may transform the actual targets, never supply one. */
@android.annotation.SuppressLint("ViewConstructor") // The grid is never inflated from XML.
final class LauncherGrid extends FrameLayout {
    private final Activity owner;
    private final LauncherAppsStore store;
    private final Runnable layoutChanged;
    private final BiConsumer<String,Integer> gesture;
    private Sheet sheet, previous, next;
    private LauncherPageTransform transition;
    private LauncherPageTransform.Live live;
    private DesktopShaders pageShader;
    private int liveVersion, turnTicket, turnDirection;
    private long turnTime;
    private float velocityPages;
    private float scrollOffset;
    private final FrameLayout pinnedBar;
    private HomeWorkspace home;
    String pendingWork;
    final HomeTools tools;
    private View nativeTarget;
    private WidgetFrame frame;
    private HomeWorkTile.Lift workLift;
    private int resizeEdges;
    private WidgetDrag widgetDrag;
    private WidgetPlacement iconPlacement;
    private final Runnable widgetHold = this::holdWidget;
    private void holdWidget() {
        View target = nativeTarget;
        if (target == null || !finger || paging() || !target.isAttachedToWindow() || !hasWindowFocus()) return;
        // Cancel only the RemoteViews stream. The grid still owns this finger,
        // including when the initial down landed on a clickable widget child.
        MotionEvent cancel = MotionEvent.obtain(SystemClock.uptimeMillis(),SystemClock.uptimeMillis(),
                MotionEvent.ACTION_CANCEL,startX,startY,0);
        super.dispatchTouchEvent(cancel);
        cancel.recycle();
        heldTile = target;
        performHapticFeedback(android.view.HapticFeedbackConstants.LONG_PRESS);
        selectWidget(target, target instanceof HomeWorkTile work ? work.lift() : null);
    }

    private void selectWidget(View tile, HomeWorkTile.Lift lift) {
        dismissFrame();
        workLift=lift;
        frame = new WidgetFrame(this, tile, () -> {
            dismissFrame();
            tile.performLongClick();
        }, this::dismissFrame);
        addView(frame,new LayoutParams(-1,-1));
    }

    private void dismissFrame() {
        if (frame != null) removeView(frame);
        frame = null;
        workLift = null;
    }
    private String saved = "";
    private int iconRevision = HomeSync.revision();
    private View heldTile, hiddenOrigin, swapTarget;
    private final LauncherReorder reorder = new LauncherReorder();
    private int dragStartPage, previewCell = -1;
    private ImageView ghost;
    private View iconShadow, dragShade;
    private TextView dropHint;
    private VelocityTracker velocityTracker;
    private final View marker;
    private int hover = -1, markedCell = -1, pageStep;
    private boolean merging, edgeTurning, repeatedEdge, extraPage;
    private float dragX, dragY;
    private boolean finger;
    private ValueAnimator settling;
    private long sampledAt;
    private float sampledX, speed, carry;
    private final LauncherPageDots dots;
    private final TextView empty;
    private final ArrayList<View> targets = new ArrayList<>();
    private final List<View> exposed = Collections.unmodifiableList(targets);
    private final int slop;
    private List<App> inventory = Collections.emptyList(), order = Collections.emptyList();
    private Prompt menu;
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
        marker = new View(activity);
        GradientDrawable landing = new GradientDrawable();
        landing.setCornerRadius(dp(18));
        marker.setBackground(landing);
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
        dots = new LauncherPageDots(activity, this::move);
        addView(dots, new LayoutParams(-2, dp(28), Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL));
        empty = label("正在读取应用…", 14);
        empty.setOnClickListener(v -> refresh());
        addView(empty, new LayoutParams(-1, dp(52), Gravity.CENTER));
        setClickable(true);
    }

    private Sheet newSheet() {
        Sheet layer = new Sheet(owner);
        layer.setLayoutDirection(LAYOUT_DIRECTION_LTR);
        layer.setClipChildren(false);
        layer.setVisibility(INVISIBLE);
        addView(layer, new LayoutParams(-1, -1));
        return layer;
    }

    boolean paging() { return dragging || settling != null; }
    // Gesture thresholds, neighbour selection and dot progress never depend on the
    // transform. For instance, a card stack can keep the outgoing page stationary.
    float pageOffset() { return scrollOffset; }

    void pageTransform(LauncherPageTransform value, LauncherPageTransform.Live dynamic, DesktopShaders shader) {
        if (transition==value && pageShader==shader && live==dynamic && (live==null || live.version==liveVersion)) return;
        transition = value;
        live = dynamic;
        liveVersion = dynamic==null ? 0 : dynamic.version;
        if (pageShader!=shader) {
            if (pageShader!=null) pageShader.pages(false);
            pageShader=shader;
            if (shader!=null) shader.pages(true);
        }
        if (scrollOffset != 0) position(scrollOffset);
    }

    boolean singlePageDemo() {
        return (transition!=null || live!=null || pageShader!=null)
                && owner instanceof DesktopPreviewActivity && pages()==1 && !arranging();
    }

    int turnDirection() { return turnDirection; }
    float turnProgress() {
        return turnDirection==0 ? 0 : Math.min(1,Math.abs(scrollOffset)/Math.max(1,getWidth()));
    }
    View turnFace(boolean incoming) { return !incoming ? sheet : turnDirection<0 ? previous : next; }

    int appendTurn(StringBuilder out) {
        int target=page;
        if (turnDirection!=0 && !singlePageDemo() && turnFace(true).getTag() instanceof Integer p) target=p;
        out.append(",\"turn\":{\"active\":").append(turnDirection!=0)
                .append(",\"direction\":").append(turnDirection)
                .append(",\"target\":").append(target)
                .append(",\"progress\":").append(turnProgress())
                .append(",\"velocity\":").append(SystemClock.uptimeMillis()-turnTime>90 ? 0 : velocityPages)
                .append(",\"dragging\":").append(dragging)
                .append(",\"demo\":").append(singlePageDemo()).append('}');
        return turnTicket;
    }
    List<View> icons() { return exposed; }
    int contentHeight() { return Math.max(1, getHeight() - (inherited() ? 0 : dp(28))); }
    boolean inherited() { return home != null; }
    int dockCount() { return inherited() ? home.layout.dockCount : 0; }
    private int dockHeight() { return dockCount() == 0 ? 0 : Math.min(dp(84), getHeight()/6); }
    private int barHeight() {
        return tools != null && (home == null || home.layout.searchBar) ? Math.min(dp(60), getHeight()/7) : 0;
    }
    private int bodyTop() { return home == null || home.layout.searchTop ? barHeight() : 0; }
    private int bodyHeight() { return Math.max(1, getHeight() - dp(28) - dockHeight() - barHeight()); }
    boolean hasSearch() { return barHeight()>0; }
    boolean nativeArea(float x,float y) {
        if (frame != null && (frame.inMenu(x,y) || frame.hit(x,y) >= 0)) return true;
        return !paging() && tools != null && tools.target(sheet,x,y)!=null;
    }
    String controlsGeometry(int left,int top) {
        return tools != null ? tools.geometry(sheet,left,top) : ",\"searchBar\":null,\"widgets\":[]";
    }
    HomeLayout.Action binding(int index, HomeLayout.Action fallback) {
        return inherited() ? home.layout.gestures[index] : fallback;
    }
    int columns() { return columns; }
    int rows() { return rows; }
    int pageIndex() { return page; }
    int generation() { return generation; }
    private int savedPages() {
        return inherited() ? home.layout.pages.size() : Math.max(1, (order.size() + columns * rows - 1) / (columns * rows));
    }

    int pages() { return savedPages() + (extraPage ? 1 : 0); }

    void appendPager(StringBuilder out, int left, int top, double time, boolean preview) {
        LayoutParams rail = (LayoutParams)dots.getLayoutParams();
        dots.appendFrame(out,left,top+getHeight()-rail.bottomMargin-rail.height,getWidth(),rail.height,time,preview,
                singlePageDemo() ? -scrollOffset / Math.max(1,getWidth()) : Float.NaN);
    }

    void customPager(boolean enabled) { dots.custom(enabled); }

    // Every guest uses the same untransformed cells. Tiles have fixed bounds for a published
    // sheet. The sheet's page translation and the individual icon poses are never anchors.
    String anchors(int left, int top) {
        left += sheet.getLeft() - sheet.getScrollX();
        top += sheet.getTop() - sheet.getScrollY();
        if (anchors != null && anchorLeft == left && anchorTop == top) return anchors;
        if (targets.isEmpty()) return inherited() || !order.isEmpty() ? "[]" : null;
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
                    .append(",\"row\":").append(slot == null ? positionOf(icon)/columns%rows : slot.row)
                    .append(",\"col\":").append(slot == null ? positionOf(icon)%columns : slot.col);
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
        ArrayList<App> items = new ArrayList<>();
        for (View target : targets) items.add(order.get(positionOf(target)));
        store.artwork(items, revision, send);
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

    void reveal(String key) {
        pendingWork = key;
        refresh();
    }

    void removeWork(HomeLayout.Widget w) {
        if (home==null || !w.local()) return;
        new Prompt.Builder(owner).setTitle("从伊布桌面移除？")
                .setMessage("已保存的作品和其他小组件都会保留。")
                .setNegativeButton("取消",null).setPositiveButton("移除",(d,i) -> {
                    if (home!=null && home.layout.widgets.remove(w)) {
                        saveWorkspace(home.layout);
                        HomeLayout.cleanup(owner);
                    }
                }).show();
    }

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
            if (pendingWork==null && !iconsChanged && identical(list, inventory) && identical(next, order) && saved.equals(raw)) return;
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
            if (l == r) continue;
            if (l == null || r == null || !l.component.equals(r.component) || !l.label.equals(r.label)) return false;
        }
        return true;
    }

    boolean firstPage() {
        if (frame != null || arranging()) {
            cancelArrange();
            return true;
        }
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
        App item = order.get(positionOf(target));
        if (launch) confirmOpen(item);
        else actions(item);
    }

    private void confirmOpen(App item) {
        if (closed || menu != null || owner.isFinishing()) return;
        // Artwork can represent anything. Confirm the real native target, independent of JS.
        Prompt dialog = new Prompt.Builder(owner).application(item, "桌面作品")
                .setNegativeButton("取消", null).setPositiveButton("打开", (d,w) -> open(item)).create();
        menu = dialog;
        dialog.setOnDismissListener(d -> { if (menu == dialog) menu = null; });
        dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        MiniService.protect(dialog);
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
        menu = new Prompt.Builder(owner).setTitle(item.label)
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
                    store.pin(item, which == 1, inventory);
                    order = store.arranged(inventory);
                    dismissMenus();
                    page = which == 1 ? 0 : Math.max(0, order.indexOf(item)) / (columns * rows);
                    rebuild();
                }).setNegativeButton("取消", null).create();
        if (owner instanceof LauncherActivity launcher) {
            menu.setButton(Prompt.BUTTON_NEUTRAL, "桌面管理",
                    (android.content.DialogInterface.OnClickListener)(d, w) -> launcher.manage());
        }
        menu.setOnDismissListener(d -> { if (menu == d) menu = null; });
        menu.show();
        Prompt current = menu;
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
        extraPage = false;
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
        rows = Math.max(1, Math.min(7, bodyHeight() / dp(90)));
        if (home != null) {
            columns = home.layout.cols;
            rows = home.layout.rows;
            if (dockCount() > 0) populateHome(pinnedBar,-1);
            if (pendingWork!=null) {
                for (HomeLayout.Widget w : home.layout.widgets) if (pendingWork.equals(w.idKey)) page=w.page;
                pendingWork=null;
            }
        }
        page = Math.min(page, pages() - 1);
        populate(sheet, page);
        publish();
    }

    // The public target list contains only visible icons. Keep their sparse grid positions private.
    private static final class TileParams extends LayoutParams {
        final int position;
        TileParams(int width, int height, int position) {
            super(width, height, Gravity.TOP | Gravity.START);
            this.position = position;
        }
    }

    private static int positionOf(View tile) { return ((TileParams)tile.getLayoutParams()).position; }

    // Keep both neighbours measured and their real app artwork loaded before a swipe.
    // An inactive sheet never owns a hit target in the desktop program.
    private void populate(FrameLayout layer, int index) {
        if (Integer.valueOf(index).equals(layer.getTag())) return;
        layer.setTag(index);
        if (index < 0 || index >= savedPages()) { layer.removeAllViews(); return; }
        if (home != null) { populateHome(layer,index); return; }
        layer.removeAllViews();
        int width = getWidth(), height = bodyHeight();
        int offset = index * columns * rows;
        int cellWidth = width / columns;
        int cellHeight = height / rows;
        int tileWidth = Math.max(1, Math.min(dp(90), cellWidth - dp(4)));
        int tileHeight = Math.max(1, Math.min(dp(88), cellHeight - dp(2)));
        for (int i = 0; i < columns * rows && offset + i < order.size(); i++) {
            if (order.get(offset + i) == null) continue;
            View tile = icon(order.get(offset + i), null, tileWidth, tileHeight);
            LayoutParams lp = new TileParams(tileWidth, tileHeight, offset+i);
            lp.leftMargin = (i % columns * 2 + 1) * width / (2 * columns) - tileWidth / 2;
            lp.topMargin = bodyTop() + (i / columns * 2 + 1) * height / (2 * rows) - tileHeight / 2;
            layer.addView(tile, lp);
            if (ghost != null && positionOf(heldTile) == offset+i) hideOrigin(tile);
        }
    }

    private void populateHome(FrameLayout layer, int p) {
        boolean dock = p < 0;
        // Keep the same host across a same-page move or resize. Recreating a
        // WebView here would flash a blank frame and reset the program.
        java.util.HashMap<String,View> retained = new java.util.HashMap<>();
        for (int i=layer.getChildCount()-1;i>=0;i--) {
            View tile=layer.getChildAt(i);
            if (tile.getTag() instanceof HomeLayout.Widget w) retained.put(w.idKey,tile);
            else layer.removeViewAt(i);
        }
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
            if (ghost != null && heldTile.getTag() instanceof HomeWorkspace.Slot original
                    && original.cell == slot.cell) hideOrigin(tile);
        }
        // Keep widgets last. They follow page translation, never the programs' icon transforms.
        if (!dock && tools!=null) for (HomeLayout.Widget widget : home.layout.widgets) {
            if (widget.page != p) continue;
            View reuse = retained.remove(widget.idKey);
            if (reuse!=null && reuse.getTag() instanceof HomeLayout.Widget old
                    && (old.widgetId!=widget.widgetId || !old.provider.equals(widget.provider))) {
                layer.removeView(reuse);
                reuse=null;
            }
            View tile = tools.mount(layer,widget,top,w,h,count,lines,reuse);
            if (ghost != null && heldTile.getTag() == widget) hideOrigin(tile);
        }
        for (View unused:retained.values()) layer.removeView(unused);
    }

    private void publish() {
        int ticket = ++generation;
        if (tools!=null) { tools.invalidate(); tools.show(sheet); }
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
            if (finger) heldTile = v;
            else if (slot == null) actions(item);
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
        dots.bind(pages(), page);
    }

    private void position(float x) {
        float old = scrollOffset;
        scrollOffset = x;
        boolean demo = singlePageDemo();
        boolean back = x > 0 && (page > 0 || demo);
        boolean forward = x < 0 && (page + 1 < pages() || demo);
        int width = getWidth();
        int direction = back ? -1 : forward ? 1 : 0;
        if (direction!=turnDirection) {
            turnDirection=direction;
            turnTicket++;
            velocityPages=0;
            turnTime=SystemClock.uptimeMillis();
        } else if (old!=x && direction!=0 && width>0) {
            long now=SystemClock.uptimeMillis();
            velocityPages=Math.max(-20,Math.min(20,(old-x)*1000f/width/Math.max(1,now-turnTime)));
            turnTime=now;
        }
        if ((transition!=null || live!=null || pageShader!=null) && width > 0 && direction!=0) {
            Sheet incoming = back ? previous : next;
            (back ? next : previous).flat(x + (back ? width : -width));
            incoming.mirror(demo ? sheet : null);
            int top = bodyTop(), height = bodyHeight();
            LauncherPageTransform.apply(sheet,false,x,width,top,height,transition,live,turnTicket);
            LauncherPageTransform.apply(incoming,true,x,width,top,height,transition,live,turnTicket);
        } else {
            sheet.flat(x);
            previous.flat(x-width);
            next.flat(x+width);
        }
        if (x > 0 && previous.getVisibility() != VISIBLE || x < 0 && next.getVisibility() != VISIBLE) {
            alignNeighbour();
        }
        previous.setVisibility(back ? VISIBLE : INVISIBLE);
        next.setVisibility(forward ? VISIBLE : INVISIBLE);
        dots.follow((x > 0 ? previous : next).getTag(), x / Math.max(1, getWidth()));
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
            } else if (positionOf(src) % (rows*columns) != positionOf(dst) % (rows*columns)) continue;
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
        if (edge && !singlePageDemo()) x /= 3f + Math.abs(x) / dp(54);
        position(Math.max(-getWidth(), Math.min(getWidth(), x)));
    }

    void finishPageDrag(boolean cancel) {
        finishPageDrag(cancel, SystemClock.uptimeMillis() - sampledAt > 100 ? 0 : speed);
    }

    private void finishPageDrag(boolean cancel, float velocity) {
        if (!dragging) return;
        dragging = false;
        float x = pageOffset();
        boolean fling = Math.abs(velocity) > dp(350) && Math.abs(x) > slop * 1.3f;
        boolean turn = !cancel && (fling ? velocity * x > 0 : Math.abs(x) >= Math.min(getWidth() * .15f, dp(60)));
        int destination = turn ? page + (x < 0 ? 1 : -1) : page;
        if (!singlePageDemo()) destination = Math.max(0, Math.min(pages()-1,destination));
        settle(destination, Math.abs(velocity));
    }

    private void settle(int destination, float velocity) {
        // A completed preview rotation returns to the same sheet, never a stored page.
        int landing = singlePageDemo() ? page : destination;
        float start = pageOffset(), end = Integer.compare(page, destination) * getWidth();
        float distance = Math.abs(end - start);
        if (distance < 1) { land(landing); return; }
        float duration = 104 + 138 * distance / getWidth();
        float floor = 108;
        if (transition != null && transition.duration > 0) {
            float base = Math.min(104, transition.duration * .5f);
            duration = base + (transition.duration - base) * distance / getWidth();
            floor = Math.min(floor, transition.duration * .5f);
        }
        if (velocity > 0) duration = Math.min(duration, 2050 * distance / velocity);
        settling = ValueAnimator.ofFloat(start, end);
        settling.setDuration(Math.max(1, Math.round(Math.max(floor, duration))));
        settling.setInterpolator(transition == null ? new DecelerateInterpolator(1.25f) : transition);
        settling.addUpdateListener(animation -> position((float)animation.getAnimatedValue()));
        settling.addListener(new AnimatorListenerAdapter() {
            @Override public void onAnimationEnd(Animator animation) {
                if (animation != settling) return;
                settling = null;
                land(landing);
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
        Sheet old = sheet;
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
        if (edgeTurning) {
            reorder.reset();
            edgeTurning = false;
            if (ghost != null) updateDrop();
        }
    }

    boolean arranging() { return heldTile != null; }

    // Keep the slot occupied but do not draw it twice. A program may change tile
    // alpha every frame, and a trip of two pages can recycle the original sheet.
    private void hideOrigin(View tile) {
        if (hiddenOrigin != null) hiddenOrigin.setVisibility(VISIBLE);
        hiddenOrigin = tile;
        tile.setVisibility(INVISIBLE);
    }

    void cancelArrange() {
        dismissFrame();
        removeCallbacks(widgetHold);
        removeCallbacks(turnPage);
        pageStep = 0;
        edgeTurning = repeatedEdge = false;
        resetHover();
        nativeTarget=null;
        finger = false;
        if (hiddenOrigin != null) hiddenOrigin.setVisibility(VISIBLE);
        hiddenOrigin = null;
        reorder.reset();
        heldTile = null;
        widgetDrag = null;
        resizeEdges = 0;
        if (ghost != null) {
            if (iconShadow != null) {
                getOverlay().remove(iconShadow);
                iconShadow = null;
            } else getOverlay().remove(marker);
            ghost.animate().cancel();
            getOverlay().remove(ghost);
            View shade = dragShade;
            dragShade = null;
            shade.animate().alpha(0).setDuration(115).withEndAction(() -> getOverlay().remove(shade)).start();
            getOverlay().remove(dropHint);
            dropHint = null;
            ghost = null;
        }
        if (velocityTracker != null) {
            velocityTracker.recycle();
            velocityTracker = null;
        }
        if (extraPage) {
            extraPage = false;
            stopPaging();
            if (page >= savedPages()) land(savedPages()-1);
            else { indicators(); position(0); }
        }
    }

    // Keep an ordinary tap with the host. After a hold, icons and widgets use
    // one pointer stream, one overlay, one edge timer and one commit on UP.
    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        int action = event.getActionMasked();
        float x = event.getX(), y = event.getY();
        if (action == MotionEvent.ACTION_DOWN) {
            if (frame != null && frame.inMenu(x,y)) {
                nativeTarget = frame;
                return super.dispatchTouchEvent(event);
            }
            int edge = frame == null ? WidgetFrame.OUTSIDE : frame.hit(x,y);
            View selected = edge >= 0 ? frame.tile : null;
            HomeWorkTile.Lift lift = workLift;
            cancelArrange();
            finger = true;
            if (selected != null && selected.isAttachedToWindow()) {
                startX = x;
                startY = y;
                heldTile = selected;
                workLift = lift;
                resizeEdges = edge;
                return true;
            }
            velocityTracker = VelocityTracker.obtain();
            if (!paging() && tools!=null) nativeTarget=tools.target(sheet,x,y);
            if (nativeTarget!=null && nativeTarget.getTag() instanceof HomeLayout.Widget)
                postDelayed(widgetHold,ViewConfiguration.getLongPressTimeout());
        }
        if (action != MotionEvent.ACTION_DOWN && (action != MotionEvent.ACTION_MOVE || distance(event)>slop))
            removeCallbacks(widgetHold);
        if (action == MotionEvent.ACTION_CANCEL) {
            boolean owned = ghost != null || heldTile != null && heldTile.getTag() instanceof HomeLayout.Widget;
            cancelArrange();
            if (owned) return true;
        }
        if (action == MotionEvent.ACTION_UP) finger = false;
        if (heldTile == null) {
            if (velocityTracker != null) velocityTracker.addMovement(event);
            boolean handled = super.dispatchTouchEvent(event);
            if (action == MotionEvent.ACTION_UP) {
                nativeTarget = null;
                if (velocityTracker != null) {
                    velocityTracker.recycle();
                    velocityTracker = null;
                }
            }
            return handled;
        }
        if (ghost == null && distance(event) > slop) beginDrag(event);
        int dest = -1;
        if (ghost != null) {
            // A release mid-animation belongs to the incoming page, never the old one.
            if (action == MotionEvent.ACTION_UP && edgeTurning && settling != null) settling.end();
            dragX = x;
            dragY = y;
            if (widgetDrag != null) widgetDrag.follow(ghost,x,y,getWidth(),bodyTop(),bodyHeight(),columns,rows);
            else {
                int pad = dp(5);
                ghost.setX(Math.max(pad,Math.min(getWidth()-ghost.getWidth()-pad,x-ghost.getWidth()*.5f)));
                ghost.setY(Math.max(pad,y-ghost.getHeight()*.5f-dp(15)));
            }
            dest = updateDrop();
        }
        if (action == MotionEvent.ACTION_UP) releaseTile(event,dest);
        return true;
    }

    private void beginDrag(MotionEvent event) {
        View art;
        if (heldTile.getTag() instanceof HomeLayout.Widget widget) {
            HomeWorkTile.Lift previous = workLift;
            dismissFrame();
            workLift=previous;
            widgetDrag = new WidgetDrag(widget,resizeEdges,dp(5),startX,startY);
            art = heldTile;
        } else {
            MotionEvent cancel = MotionEvent.obtain(event);
            cancel.setAction(MotionEvent.ACTION_CANCEL);
            super.dispatchTouchEvent(cancel);
            cancel.recycle();
            art = ((LinearLayout)heldTile).getChildAt(0);
        }
        int w = Math.max(1,art.getWidth()), h = Math.max(1,art.getHeight());
        dragStartPage = page;
        ghost = new ImageView(owner);
        // A bounded local rendering of this view only. No screen capture or
        // widget contents go to a desktop program, disk or another process.
        float scale = Math.min(1f, 1200f/Math.max(w,h));
        if (workLift!=null) {
            GradientDrawable backing=new GradientDrawable();
            backing.setCornerRadius(dp(18));
            backing.setColor(0xff122036);
            ghost.setBackground(backing);
            ghost.setClipToOutline(true);
            workLift.attach(ghost);
        } else try {
            android.graphics.Bitmap image = android.graphics.Bitmap.createBitmap(Math.max(1,Math.round(w*scale)),
                    Math.max(1,Math.round(h*scale)),android.graphics.Bitmap.Config.ARGB_8888);
            android.graphics.Canvas canvas = new android.graphics.Canvas(image);
            canvas.scale(scale,scale);
            art.draw(canvas);
            ghost.setImageBitmap(image);
        } catch (RuntimeException hardwareOnly) {
            // Some providers supply hardware-only bitmaps to RemoteViews.
            GradientDrawable placeholder = new GradientDrawable();
            placeholder.setColor(0xab264357);
            placeholder.setCornerRadius(dp(18));
            ghost.setBackground(placeholder);
        }
        hideOrigin(heldTile);
        ghost.setScaleType(ImageView.ScaleType.FIT_XY);
        ghost.layout(0,0,w,h);
        // Separate the lifted object from bright live wallpapers. This visual
        // layer lives only in the launcher's overlay, never in WindowManager.
        dragShade = new View(owner);
        dragShade.setBackgroundColor(0x5107192b);
        dragShade.setAlpha(0);
        dragShade.layout(0,0,getWidth(),getHeight());
        getOverlay().add(dragShade);
        dragShade.animate().alpha(1).setDuration(105).setInterpolator(LauncherReorder.EASE).start();
        dropHint = label("", 12);
        dropHint.setSingleLine();
        dropHint.setEllipsize(TextUtils.TruncateAt.END);
        dropHint.setMaxWidth(Math.min(dp(260),getWidth()));
        dropHint.setPadding(dp(10),dp(4),dp(10),dp(4));
        GradientDrawable pill = new GradientDrawable();
        pill.setColor(0xef122337);
        pill.setCornerRadius(dp(16));
        dropHint.setBackground(pill);
        if (widgetDrag == null) {
            // Keep the full grid cell as the hit target. Only a soft, icon-sized
            // shadow marks the landing point, even in a very tall row.
            GradientDrawable shade = new GradientDrawable();
            shade.setGradientType(GradientDrawable.RADIAL_GRADIENT);
            shade.setGradientRadius(w*.5f);
            shade.setColors(new int[]{0x70061223,0x36061223,0x00061223});
            iconShadow = new View(owner);
            iconShadow.setBackground(shade);
            iconShadow.layout(0,0,w,w);
            iconShadow.setScaleY(.26f);
            iconShadow.setVisibility(INVISIBLE);
            getOverlay().add(iconShadow);
        } else {
            getOverlay().add(marker);
        }
        getOverlay().add(ghost);
        float lift = widgetDrag==null ? 1.09f : widgetDrag.resizing() ? 1f : 1.025f;
        ghost.animate().scaleX(lift).scaleY(lift).setDuration(118).setInterpolator(LauncherReorder.EASE).start();
        getOverlay().add(dropHint);
    }

    private void showLanding(int x, int y, int rowHeight, boolean dock) {
        int side = iconShadow.getWidth();
        int caption = dock || rowHeight < dp(62) ? 0 : dp(10);
        int baseline = Math.min(rowHeight/2 - dp(4),side/2 - caption + dp(2));
        iconShadow.setX(x - side*.5f);
        iconShadow.setY(y + baseline - side*.5f);
        iconShadow.setVisibility(VISIBLE);
    }

    private void releaseTile(MotionEvent event, int dest) {
        View tile = heldTile;
        HomeWorkTile.Lift lift = workLift;
        if (ghost == null) {
            cancelArrange();
            if (tile.getTag() instanceof HomeLayout.Widget) {
                if (tile.getParent() == sheet) selectWidget(tile,lift);
            } else {
                super.dispatchTouchEvent(event);
                if (targets.contains(tile)) {
                    if (home == null) actions(order.get(positionOf(tile)));
                    else home.show(tile,true);
                }
            }
            return;
        }
        boolean merge = merging;
        LauncherReorder.Drop released = new LauncherReorder.Drop(ghost);
        boolean resize = widgetDrag != null && widgetDrag.resizing();
        WidgetPlacement plan = widgetDrag == null ? iconPlacement : widgetDrag.placement;
        var hosts = plan == null ? null : reorder.captureHosts(plan);
        int[] path = reorder.path();
        boolean dock = dest >= columns*rows;
        PointF[] landing = plan != null ? reorder.captureWidget(gridTiles(false),plan)
                : path != null ? reorder.capture(gridTiles(dock)) : null;
        // The tentative sheet becomes real only on a valid release in its grid.
        if (extraPage && page == savedPages() && dest >= 0 && !dock) {
            extraPage = false;
            if (home != null && plan == null) home.layout.insertPage(page);
        }
        cancelArrange();
        if (dest < 0) {
            if (resize && tile.getParent() == sheet) selectWidget(tile,lift);
            return;
        }
        if (plan != null) {
            if (!saved.equals(HomeLayout.saved(owner))) { refresh(); return; }
            plan.apply(home.layout);
            saveWorkspace(home.layout);
            reorder.finishHosts(sheet,hosts);
            if (plan.target!=null) for (int i = 0; i < sheet.getChildCount(); i++) {
                View updated = sheet.getChildAt(i);
                if (updated.getTag() == plan.target) {
                    reorder.landWidget(updated,released);
                    if (updated instanceof HomeWorkTile work) work.arrive(lift);
                    if (resize) selectWidget(updated,lift);
                    break;
                }
            }
        } else drop(tile, dest, merge, path);
        LinearLayout[] tiles = gridTiles(dock);
        if (landing != null) reorder.finish(tiles, landing);
        if (!merge && (plan==null || plan.target==null)) {
            int at = dock ? dest-columns*rows : dest;
            if (at>=0 && at<tiles.length) reorder.landIcon(tiles[at],released);
        }
    }

    private void resetHover() {
        if (widgetDrag != null) {
            widgetDrag.clear();
            reorder.retreat();
        }
        clearPreview();
        disarmFolder();
        markedCell = -1;
        if (iconShadow != null) iconShadow.setVisibility(INVISIBLE);
        marker.setVisibility(INVISIBLE);
    }

    private void disarmFolder() {
        removeCallbacks(armFolder);
        hover = -1;
        if (merging) markedCell = -1;
        merging = false;
    }

    private final Runnable armFolder = () -> {
        if (ghost == null || hover < 0) return;
        merging = true;
        reorder.retreat();
        iconShadow.setVisibility(INVISIBLE);
        hint("松开合并");
        performHapticFeedback(android.view.HapticFeedbackConstants.LONG_PRESS);
    };

    private final Runnable turnPage = () -> {
        int destination = page + pageStep;
        if (ghost == null || pageStep == 0 || destination < 0) return;
        if (destination == pages() && !extraPage && destination < 12) {
            extraPage = true;
            indicators();
        }
        if (destination >= pages()) return;
        resetHover();
        pageStep = 0;
        edgeTurning = repeatedEdge = true;
        hint("第 " + (destination+1) + " 页");
        settle(destination, 0);
    };

    private void clearPreview() {
        if (previewCell < 0) return;
        reorder.retreat();
        previewCell = -1;
        iconPlacement = null;
        swapTarget = null;
    }

    private LinearLayout[] gridTiles(boolean dock) {
        LinearLayout[] tiles = new LinearLayout[dock ? dockCount() : columns*rows];
        for (View tile : targets) {
            if (home == null) tiles[positionOf(tile) % tiles.length] = (LinearLayout)tile;
            else {
                HomeWorkspace.Slot slot = (HomeWorkspace.Slot)tile.getTag();
                if (slot.dock == dock) tiles[slot.index] = (LinearLayout)tile;
            }
        }
        return tiles;
    }

    private void previewDrop(int dest, int index, boolean dock) {
        if (previewCell == dest) return;
        iconPlacement = null;
        previewCell = dest;
        LinearLayout[] tiles = gridTiles(dock);
        swapTarget = tiles[index];
        if (swapTarget == null) {
            reorder.retreat();
            return;
        }
        HomeWorkspace.Slot source = (HomeWorkspace.Slot)heldTile.getTag();
        boolean fromDock = source != null && source.dock;
        int direction = fromDock ? 0 : Integer.compare(dragStartPage, page);
        int from = fromDock != dock || direction != 0 ? -1
                : source == null ? positionOf(heldTile) % tiles.length : source.index;
        reorder.preview(tiles, from, index, dock ? dockCount() : columns, (LinearLayout)heldTile, direction);
    }

    private void hint(String text) {
        if (swapTarget != null && merging) text += " · " + swapTarget.getContentDescription();
        if (!text.contentEquals(dropHint.getText())) {
            dropHint.setText(text);
            dropHint.measure(MeasureSpec.UNSPECIFIED, MeasureSpec.UNSPECIFIED);
            dropHint.layout(0,0,dropHint.getMeasuredWidth(),dropHint.getMeasuredHeight());
        }
        dropHint.setVisibility(text.isEmpty() ? INVISIBLE : VISIBLE);
        float top = ghost.getY() - dropHint.getHeight() - dp(9);
        dropHint.setX(Math.max(0,Math.min(getWidth()-dropHint.getWidth(),dragX-dropHint.getWidth()*.5f)));
        dropHint.setY(top >= 0 ? top : ghost.getY()+ghost.getHeight()+dp(8));
    }

    // Use the actual cell under the finger, including holes. Dock indices follow the page.
    private int updateDrop() {
        if (edgeTurning) return -1;
        int width = getWidth();
        boolean resizing = widgetDrag != null && widgetDrag.resizing();
        boolean dock = widgetDrag == null && dockCount()>0 && dragY >= getHeight()-dockHeight();
        int height = dock ? dockHeight() : bodyHeight();
        int top = dock ? getHeight()-height : bodyTop();
        boolean inside = dragX>=-dp(12) && dragX<width+dp(12) && dragY>=top && dragY<top+height;
        // Keep the centre of the outside columns available for swaps on dense grids.
        int edge = Math.min(dp(40), Math.round(width*.42f/columns));
        int step = 0;
        if (!inside || dock || (dragX >= edge && dragX < width-edge)) repeatedEdge = false;
        boolean canExtend = !extraPage && !repeatedEdge && pages() < 12;
        if (inside && !dock && !resizing) {
            if (dragX < edge && page>0) step = -1;
            else if (dragX >= width-edge && (page+1<pages() || canExtend)) step = 1;
        }
        boolean creating = step > 0 && page+1 == pages();
        String edgeHint = creating ? "停留新建一页" : step > 0 ? "下一页 →" : "← 上一页";
        if (step != pageStep) {
            removeCallbacks(turnPage);
            pageStep = step;
            if (step != 0) postDelayed(turnPage, creating ? 650 : repeatedEdge ? 460 : 265);
        }
        if (!inside && !resizing) { resetHover(); hint("松开取消"); return -1; }
        if (widgetDrag != null) {
            if (widgetDrag.update(home.layout,page,dragX,dragY,width,top,height,marker)) {
                if (widgetDrag.placement != null)
                    reorder.previewWidget(sheet,gridTiles(false),widgetDrag.placement,columns,width,height);
                else reorder.retreat();
            }
            hint(step != 0 ? edgeHint : widgetDrag.hint());
            return widgetDrag.placement == null ? -1 : widgetDrag.placement.target.row*columns + widgetDrag.placement.target.col;
        }
        int n = dock ? dockCount() : columns, lines = dock ? 1 : rows;
        float fx = Math.max(0,Math.min(width-1,dragX))*n/width, fy = (dragY-top)*lines/height;
        int col = Math.min(n-1, (int)fx), row = Math.min(lines-1, (int)fy);
        // Two neighbouring hit zones share a small dead band. Finger tremor
        // around the boundary must not repeatedly reverse the slide.
        if (markedCell >= 0 && (markedCell >= columns*rows) == dock && step == 0) {
            int last = dock ? markedCell-columns*rows : markedCell;
            int oldCol = last%n, oldRow = last/n;
            if (Math.abs(fx-oldCol-.5f) < .5f + dp(5)*n/(float)width) col = oldCol;
            if (Math.abs(fy-oldRow-.5f) < .5f + dp(5)*lines/(float)height) row = oldRow;
        }
        int index = row*n + col, dest = (dock ? columns*rows : 0) + index;
        int cx = (2*col+1)*width/(2*n), cy = top + (2*row+1)*height/(2*lines);
        if (!dock && home != null && home.layout.widgetAt(page,col,row) != null) {
            disarmFolder();
            if (previewCell != dest) {
                previewCell = markedCell = dest;
                swapTarget = null;
                HomeWorkspace.Slot origin = (HomeWorkspace.Slot)heldTile.getTag();
                iconPlacement = WidgetPlacement.icon(home.layout,origin.cells,origin.index,page,index);
                if (iconPlacement != null)
                    reorder.previewWidget(sheet,gridTiles(false),iconPlacement,columns,width,height);
                else reorder.retreat();
                if (iconPlacement == null) iconShadow.setVisibility(INVISIBLE);
                else showLanding(cx,cy,height/lines,false);
            }
            hint(step != 0 ? edgeHint : iconPlacement == null ? "无法放置 · 松开取消" : iconPlacement.hint(savedPages()));
            return iconPlacement == null ? -1 : dest;
        }
        boolean centre = step == 0 && Math.abs(fx-col-.5f)<.22f && Math.abs(fy-row-.5f)<.25f;
        HomeLayout.Cell other = home == null || (!dock && page >= savedPages()) ? null
                : (dock ? home.layout.dock : home.layout.pages.get(page))[index];
        if (hover != dest || !centre) {
            if (hover >= 0) {
                if (merging) clearPreview();
                disarmFolder();
            }
            if (home != null && centre && pageStep == 0) {
                HomeWorkspace.Slot origin = (HomeWorkspace.Slot)heldTile.getTag();
                if (HomeLayout.canMerge(origin.cell, other)) {
                    hover = dest;
                    postDelayed(armFolder, 1100);
                }
            }
        }
        int absolute = page*columns*rows+dest;
        boolean occupied = home != null ? other != null : absolute < order.size() && order.get(absolute) != null;
        boolean same = home != null ? other == ((HomeWorkspace.Slot)heldTile.getTag()).cell : absolute == positionOf(heldTile);
        // Retarget only on a cell change. The hit grid stays fixed while the
        // neighbours move, so their animation cannot trigger another move.
        if (!occupied || same) clearPreview();
        else if (!merging) previewDrop(dest, index, dock);
        if (step != 0) hint(edgeHint);
        else if (merging) hint("松开合并");
        else hint(hover >= 0 ? "停留合并" : "");
        if (markedCell != dest) {
            markedCell = dest;
            showLanding(cx,cy,height/lines,dock);
        }
        return dest;
    }

    private void drop(View tile, int dest, boolean merge, int[] path) {
        int perPage = columns*rows;
        if (home == null) {
            int from = positionOf(tile), to = page*perPage + dest;
            if (from == to) return;
            if (path != null) {
                order = new ArrayList<>(order);
                LauncherReorder.apply(order, page*perPage, path);
            } else order = LauncherAppsStore.relocate(order, from, to);
            store.place(order);
            rebuild();
        } else {
            HomeWorkspace.Slot origin = (HomeWorkspace.Slot)tile.getTag();
            HomeLayout.Cell[] cells = dest >= perPage ? home.layout.dock : home.layout.pages.get(page);
            if (path != null) LauncherReorder.apply(java.util.Arrays.asList(cells), 0, path);
            else if (!HomeLayout.move(origin.cells,origin.index,cells,dest >= perPage ? dest-perPage : dest,merge)) return;
            saveWorkspace(home.layout);
        }
        performHapticFeedback(android.view.HapticFeedbackConstants.VIRTUAL_KEY);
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
                if (nativeTarget instanceof HomeWorkTile || nativeTarget != null && !horizontal(event)) return false;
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
        return dx > slop && dx > Math.abs(event.getY() - startY);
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
                    if (velocityTracker != null) {
                        velocityTracker.computeCurrentVelocity(1000);
                        finishPageDrag(false, velocityTracker.getXVelocity());
                    } else finishPageDrag(false);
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
