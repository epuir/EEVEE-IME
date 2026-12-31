package ime.eevee;

import android.app.Activity;
import android.appwidget.AppWidgetHost;
import android.appwidget.AppWidgetHostView;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProviderInfo;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.os.Build;
import android.os.Bundle;
import android.os.Process;
import android.util.SizeF;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.ForkJoinPool;
import java.util.function.Consumer;

import static android.appwidget.AppWidgetManager.*;
import static android.appwidget.AppWidgetProviderInfo.WIDGET_CATEGORY_HOME_SCREEN;

/** Local Android widget host. Its RemoteViews and provider metadata never cross the scene bridge. */
final class HomeWidgets {
    static final int HOST = 0x4545;
    private static final int BIND = 0x4b02, CONFIGURE = 0x4b03, LIST = 1;
    private static final String STATE = "eevee.home.widgets";
    // Uncommitted widget IDs belong to the editor, including while it is behind a system dialog.
    private static final Set<Integer> active = new HashSet<>();
    private final Set<Integer> draft = new HashSet<>();
    private final Activity ui;
    private final AppWidgetManager manager;
    private final Host host;
    private int stage, pending;
    private String expected;
    private Consumer<Selection> accept;
    private Prompt chooser;
    private boolean closed, stateSaved;

    HomeWidgets(Activity ui) {
        this.ui = ui;
        manager = AppWidgetManager.getInstance(ui);
        host = new Host(ui.getApplicationContext());
    }

    static final class Selection {
        final int widgetId, spanX, spanY;
        final String label, provider;
        private Selection(Context context, int id, AppWidgetProviderInfo info) {
            widgetId = id;
            provider = info.provider.flattenToString();
            label = title(context, info);
            float density = context.getResources().getDisplayMetrics().density;
            spanX = cells(Build.VERSION.SDK_INT >= 31 ? info.targetCellWidth : 0, info.minWidth, density);
            spanY = cells(Build.VERSION.SDK_INT >= 31 ? info.targetCellHeight : 0, info.minHeight, density);
        }
        private static int cells(int target, int pixels, float density) {
            return target > 0 ? target : Math.max(1, (int) Math.ceil((pixels / density + 30) / 70));
        }
    }

    private static String title(Context context, AppWidgetProviderInfo info) {
        try {
            String title = info.loadLabel(context.getPackageManager());
            if (title != null) {
                title = title.replaceAll("[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]", "").trim();
                if (!title.isEmpty()) return title.codePointCount(0, title.length()) <= 36 ? title
                        : title.substring(0, title.offsetByCodePoints(0, 35)) + "…";
            }
        } catch (RuntimeException unavailable) { /* Package was replaced. */ }
        return info.provider.getPackageName();
    }

    private static boolean available(AppWidgetProviderInfo info) {
        return info != null && info.provider != null && (info.widgetCategory & WIDGET_CATEGORY_HOME_SCREEN) != 0
                && Process.myUserHandle().equals(info.getProfile());
    }

    private AppWidgetProviderInfo lookup(int id, String expected) {
        try {
            AppWidgetProviderInfo info = manager.getAppWidgetInfo(id);
            if (available(info) && (expected == null || expected.equals(info.provider.flattenToString()))) return info;
        } catch (RuntimeException unavailable) { /* Removed or temporarily locked provider. */ }
        return null;
    }

    String label(HomeLayout.Widget widget) {
        if (widget.local()) return HomeWork.title(ui,widget);
        AppWidgetProviderInfo info = lookup(widget.widgetId, widget.provider);
        return info == null ? "组件暂不可用" : title(ui, info);
    }

    private boolean live() { return !closed && !ui.isDestroyed() && !ui.isFinishing(); }
    private void message(String text) {
        if (live()) Toast.makeText(ui, text, Toast.LENGTH_LONG).show();
    }

    void pick(Consumer<Selection> callback) {
        if (!live() || stage != 0) return;
        if (manager == null || !ui.getPackageManager().hasSystemFeature(PackageManager.FEATURE_APP_WIDGETS)) {
            message("当前系统没有提供桌面小组件服务");
            return;
        }
        try { pending = host.allocateAppWidgetId(); }
        catch (RuntimeException unavailable) { pending = 0; }
        if (pending <= 0) {
            message("无法申请小组件，请检查系统桌面服务");
            return;
        }
        draft.add(pending);
        active.add(pending);
        accept = callback;
        // Some ROMs advertise a picker that exits immediately after launch. Enumerate
        // providers here and leave only authorization and configuration to Android.
        list();
    }

    // Never pass the pending ID to an arbitrary third-party intent handler.
    private boolean requestBind(ComponentName provider) {
        try {
            Intent intent = new Intent(ACTION_APPWIDGET_BIND)
                    .putExtra(EXTRA_APPWIDGET_PROVIDER, provider)
                    .putExtra(EXTRA_APPWIDGET_PROVIDER_PROFILE, Process.myUserHandle());
            List<ResolveInfo> targets = ui.getPackageManager().queryIntentActivities(intent,
                    PackageManager.MATCH_DEFAULT_ONLY | PackageManager.MATCH_SYSTEM_ONLY);
            for (ResolveInfo target : targets) {
                if (target.activityInfo == null || !target.activityInfo.exported) continue;
                Bundle options = new Bundle();
                options.putInt(OPTION_APPWIDGET_HOST_CATEGORY, WIDGET_CATEGORY_HOME_SCREEN);
                intent.setClassName(target.activityInfo.packageName, target.activityInfo.name)
                        .putExtra(EXTRA_APPWIDGET_ID, pending).putExtra(EXTRA_APPWIDGET_OPTIONS, options);
                stage = BIND;
                try {
                    ui.startActivityForResult(intent, BIND);
                    return true;
                } catch (RuntimeException unavailable) { /* Try the next system handler. */ }
            }
        } catch (RuntimeException unavailable) { /* Some ROMs omit the system authorization UI. */ }
        return false;
    }

    private void list() {
        stage = LIST;
        int id = pending;
        Context context = ui.getApplicationContext();
        ForkJoinPool.commonPool().execute(() -> {
            List<Selection> entries = new ArrayList<>();
            try {
                for (AppWidgetProviderInfo info : manager.getInstalledProvidersForProfile(Process.myUserHandle())) {
                    try {
                        if (!available(info) || (Build.VERSION.SDK_INT >= 28
                                && (info.widgetFeatures & AppWidgetProviderInfo.WIDGET_FEATURE_HIDE_FROM_PICKER) != 0)) continue;
                        entries.add(new Selection(context, id, info));
                    } catch (RuntimeException unavailable) { /* Skip this provider, not the rest of the list. */ }
                }
                entries.sort(Comparator.comparing(choice -> choice.label));
            } catch (RuntimeException unavailable) { /* Keep any entries already read. */ }
            ui.runOnUiThread(() -> {
                if (!live() || pending != id || stage != LIST) return;
                if (entries.isEmpty()) {
                    cancel("系统没有提供可用的小组件");
                    return;
                }
                String[] names = new String[entries.size()];
                for (int i = 0; i < names.length; i++) {
                    Selection choice = entries.get(i);
                    names[i] = choice.label + "  " + choice.spanX + " × " + choice.spanY;
                }
                chooser = new Prompt.Builder(ui).setTitle("选择桌面小组件")
                        .setItems(names, (d, index) -> {
                            if (!live() || pending != id || stage != LIST) return;
                            chooser = null;
                            expected = entries.get(index).provider;
                            if (!requestBind(ComponentName.unflattenFromString(expected)))
                                cancel("系统无法打开小组件授权页面");
                        })
                        .setNegativeButton("取消", (d, which) -> cancel(null))
                        .setOnCancelListener(d -> cancel(null)).create();
                try { chooser.show(); }
                catch (RuntimeException unavailable) { cancel("暂时无法显示组件列表"); }
            });
        });
    }

    boolean result(int code, int result, Intent data) {
        if (code != BIND && code != CONFIGURE) return false;
        if (code != stage || !live() || pending <= 0) return true;
        if (result != Activity.RESULT_OK) {
            cancel(null);
            return true;
        }
        AppWidgetProviderInfo info;
        try {
            // Configuration activities can return null data. Only trust the ID we allocated.
            if (data != null && data.getIntExtra(EXTRA_APPWIDGET_ID, pending) != pending) {
                cancel("小组件编号不匹配，请重新选择");
                return true;
            }
            info = lookup(pending, expected);
            if (info == null) {
                cancel("未能确认组件绑定，请重新选择当前用户的小组件");
                return true;
            }
            if (code != CONFIGURE && info.configure != null) {
                expected = info.provider.flattenToString();
                stage = CONFIGURE;
                host.startAppWidgetConfigureActivityForResult(ui, pending, 0, CONFIGURE, null);
                return true;
            }
        } catch (RuntimeException unavailable) {
            cancel("无法完成小组件配置，请重新添加");
            return true;
        }
        Selection selection = new Selection(ui, pending, info);
        Consumer<Selection> callback = accept;
        reset();
        callback.accept(selection);
        return true;
    }

    private void cancel(String error) {
        discard(pending);
        reset();
        if (error != null) message(error);
    }

    private void reset() {
        pending = stage = 0;
        expected = null;
        accept = null;
        chooser = null;
    }

    void discard(int id) {
        if (!draft.remove(id)) return;
        active.remove(id);
        try { host.deleteAppWidgetId(id); }
        catch (RuntimeException unavailable) { /* Retry on the next layout cleanup. */ }
    }

    void save(Bundle out) {
        if (draft.isEmpty()) return;
        stateSaved = true;
        Bundle state = new Bundle();
        state.putIntegerArrayList("draft", new ArrayList<>(draft));
        state.putInt("stage", stage);
        state.putInt("pending", pending);
        state.putString("provider", expected);
        out.putBundle(STATE, state);
    }

    void restore(Bundle in, Consumer<Selection> callback) {
        Bundle state = in == null ? null : in.getBundle(STATE);
        if (state == null) return;
        ArrayList<Integer> ids = state.getIntegerArrayList("draft");
        if (ids != null) draft.addAll(ids);
        active.addAll(draft);
        int id = state.getInt("pending");
        if (!draft.contains(id)) return;
        pending = id;
        stage = state.getInt("stage");
        expected = state.getString("provider");
        accept = callback;
        if (stage == LIST) list();
    }

    void close() {
        closed = true;
        stop();
        if (chooser != null) chooser.dismiss();
        // A stopped editor can also be destroyed while a provider's configuration
        // activity is in front. Its instance state still owns these IDs until restored.
        if (ui.isFinishing() || !stateSaved) {
            if (pending > 0) discard(pending);
            active.removeAll(draft);
        }
        reset();
        draft.clear();
    }

    static void cleanup(Context context, HomeLayout current, HomeLayout undo) {
        Set<Integer> keep = new HashSet<>(active);
        if (current != null) for (HomeLayout.Widget widget : current.widgets) keep.add(widget.widgetId);
        if (undo != null) for (HomeLayout.Widget widget : undo.widgets) keep.add(widget.widgetId);
        try {
            AppWidgetHost owner = new AppWidgetHost(context.getApplicationContext(), HOST);
            for (int id : owner.getAppWidgetIds()) {
                if (id > 0 && !keep.contains(id)) owner.deleteAppWidgetId(id);
            }
        } catch (RuntimeException unavailable) { /* Service unavailable. Retry next time. */ }
    }

    // The system accepts one listener per host ID. Returning from a preview must reconnect
    // the previous launcher and fetch fresh RemoteViews even if its grid did not change.
    private static final ArrayList<HomeWidgets> started = new ArrayList<>();
    private final Set<Slot> slots = new HashSet<>();
    private final Set<Integer> mounted = new HashSet<>();
    private boolean listening, prunePosted;

    private static final class Host extends AppWidgetHost {
        Host(Context context) { super(context, HOST); }
        void release() { clearViews(); }

        @Override protected AppWidgetHostView onCreateView(Context context, int id, AppWidgetProviderInfo provider) {
            AppWidgetHostView view = new AppWidgetHostView(context);
            view.setExecutor(ForkJoinPool.commonPool());
            return view;
        }
    }

    private static HomeWidgets foreground() {
        return started.isEmpty() ? null : started.get(started.size() - 1);
    }

    void start() {
        if (!live() || started.contains(this)) return;
        HomeWidgets previous = foreground();
        if (previous != null) previous.disconnect();
        started.add(this);
        connect();
    }

    void stop() {
        boolean top = this == foreground();
        if (!started.remove(this)) return;
        disconnect();
        if (top && foreground() != null) foreground().connect();
    }

    private void connect() {
        if (!live() || slots.isEmpty()) return;
        listen();
        for (Slot slot : slots) slot.mount();
    }

    private void listen() {
        if (listening) return;
        try {
            host.startListening();
            listening = true;
        } catch (RuntimeException unavailable) { /* Still try loading the last available state. */ }
    }

    private void disconnect() {
        if (listening) {
            try { host.stopListening(); }
            catch (RuntimeException unavailable) { /* Already disconnected. */ }
        }
        listening = false;
        host.release();
        mounted.clear();
    }

    View create(HomeLayout.Widget widget, int widthPx, int heightPx) {
        return new Slot(widget, widthPx, heightPx);
    }

    void updateSize(View tile, int widthPx, int heightPx) {
        if (tile instanceof Slot slot) slot.setBounds(widthPx,heightPx);
    }

    private final class Slot extends FrameLayout {
        final HomeLayout.Widget widget;
        int width, height;

        Slot(HomeLayout.Widget widget, int widthPx, int heightPx) {
            super(ui);
            this.widget = widget;
            setBounds(widthPx,heightPx);
            setSaveFromParentEnabled(false);
        }

        void setBounds(int widthPx, int heightPx) {
            float density = getResources().getDisplayMetrics().density;
            int w = Math.max(1, Math.round(widthPx / density));
            int h = Math.max(1, Math.round(heightPx / density));
            if (width==w && height==h) return;
            width=w;
            height=h;
            if (getChildAt(0) instanceof AppWidgetHostView hostView) {
                try { resize(hostView); }
                catch (RuntimeException unsupported) { /* Provider can keep its original layout. */ }
            }
        }

        @Override protected void onAttachedToWindow() {
            super.onAttachedToWindow();
            slots.add(this);
            if (foreground() == HomeWidgets.this) {
                listen();
                mount();
            }
        }

        @Override protected void onDetachedFromWindow() {
            slots.remove(this);
            if (slots.isEmpty()) {
                host.release();
                mounted.clear();
            } else if (!prunePosted && mounted.contains(widget.widgetId)) {
                // A page may be removed independently. Wait for replacement tiles before
                // pruning the host, which only offers clearViews() for the entire mapping.
                prunePosted = ui.getWindow().getDecorView().post(HomeWidgets.this::prune);
            }
            super.onDetachedFromWindow();
        }

        void mount() {
            removeAllViews();
            int id = widget.widgetId;
            AppWidgetProviderInfo info = lookup(id, widget.provider);
            if (info != null) {
                try {
                    AppWidgetHostView view = host.createView(ui, id, info);
                    mounted.add(id);
                    addView(view, -1, -1);
                    try { resize(view); }
                    catch (RuntimeException unsupported) { /* Keep the provider's default size. */ }
                    return;
                } catch (RuntimeException unavailable) {
                    removeAllViews();
                }
            }
            Skin skin = Skin.current(ui);
            TextView hint = new TextView(ui);
            hint.setText("组件暂不可用\n可在编辑布局中重新添加");
            hint.setTextSize(13);
            hint.setGravity(Gravity.CENTER);
            hint.setTextColor(skin.ink);
            hint.setBackgroundColor(skin.card);
            addView(hint, -1, -1);
        }

        @SuppressWarnings("deprecation")
        private void resize(AppWidgetHostView view) {
            Bundle options = new Bundle();
            options.putInt(OPTION_APPWIDGET_HOST_CATEGORY, WIDGET_CATEGORY_HOME_SCREEN);
            if (Build.VERSION.SDK_INT >= 31)
                view.updateAppWidgetSize(options, Collections.singletonList(new SizeF(width, height)));
            else view.updateAppWidgetSize(options, width, height, width, height);
        }
    }

    private void prune() {
        prunePosted = false;
        if (this != foreground() || mounted.isEmpty()) return;
        Set<Integer> stale = new HashSet<>(mounted);
        for (Slot slot : slots) stale.remove(slot.widget.widgetId);
        if (stale.isEmpty()) return;
        host.release();
        mounted.clear();
        for (Slot slot : slots) slot.mount();
    }
}
