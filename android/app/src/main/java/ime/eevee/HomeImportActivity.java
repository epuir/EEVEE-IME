package ime.eevee;

import android.content.ClipData;
import android.content.ComponentName;
import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import ime.eevee.HomeLayout.Cell;
import ime.eevee.HomeLayout.Widget;
import ime.eevee.LocalOpen.App;

/** A local draft editor. Screenshots are transient picker grants, never part of a saved layout. */
public final class HomeImportActivity extends Page {
    private static final int PICK = 83, CROP = 84, MAX_PAGES = 12;
    private String correction;
    private Uri correctionSource;
    private Prompt cropDialog;
    private static final String[] GESTURES = {"长按空白处", "向上滑动", "向下滑动", "双击空白处", "双指捏合", "首页向右滑"};
    private final HomeStyle detected = HomeStyle.detect();
    private final LinkedHashMap<String,App> byKey = new LinkedHashMap<>();
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private LauncherAppsStore store;
    private HomeWidgets widgets;
    private Widget moving;
    private int preferred = -1;
    private List<App> apps;
    private HomeLayout draft;
    private boolean dirty;
    private String baseline;
    private int index, revision;
    private Cell[] source;
    private int from;
    private List<Uri> selection;
    private Future<?> scan;
    private Prompt progress;
    private HomeCopyEditor copies;
    private HomeSyncEditor sync;
    private HomeSync.Origin origin;
    private boolean replacing;
    private final Runnable syncFinished = this::afterCheck;
    private LinearLayout preview, recovery;
    private TextView hint;
    private Button style, size, icons, search;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        if (state != null) draft = getLastNonConfigurationInstance() instanceof HomeLayout retained ?
                retained : HomeLayout.decode(state.getString("draft"));
        if (draft == null) load();
        else {
            dirty = state.getBoolean("dirty");
            replacing = state.getBoolean("replacing");
            origin = HomeSync.Origin.restore(state);
            index = Math.min(state.getInt("index"), draft.pages.size() - 1);
        }
        store = new LauncherAppsStore(this);
        copies = new HomeCopyEditor(this,worker);
        widgets = new HomeWidgets(this);
        LinearLayout bar = header("继承原桌面");
        bar.getChildAt(0).setOnClickListener(v -> leave());
        Button apply = button("应用布局", ON_ACCENT, CLAY, v -> confirmApply());
        apply.setFilterTouchesWhenObscured(true);
        bar.addView(apply);
        if (Build.VERSION.SDK_INT >= 33)
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
                    android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, this::leave);

        LinearLayout controls = column();
        panel(controls);
        controls.setPadding(dp(12), dp(10), dp(12), dp(12));
        LinearLayout presets = row();
        style = button("", INK, CARD, v -> styles());
        size = button("", INK, CARD, v -> gridSize());
        for (Button key : new Button[] {style, size}) {
            key.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, MUTED, 14), null);
            key.setPadding(dp(5), 0, dp(4), 0);
            key.setTextSize(13);
            flex(presets, key, 0);
        }
        add(controls, presets, 0);
        Button automatic = button(Build.VERSION.SDK_INT>=30?"ADB 一键继承":"尝试读取布局", ON_ACCENT, CLAY, v -> replaceDraft(() ->
                copies.choose(apps,draft.blank(1))));
        automatic.setFilterTouchesWhenObscured(true);
        automatic.setTextSize(15);
        automatic.setEnabled(false);
        add(controls,automatic,6);
        LinearLayout pick = row();
        Button screenshots = button("选择截图", CLAY, SELECTED, v -> replaceDraft(this::choose));
        screenshots.setEnabled(false);
        flex(pick, screenshots, 0);
        flex(pick, button("手动布局", CLAY, WASH, v -> manual()), 8);
        add(controls, pick, 5);
        add(controls, text(Build.VERSION.SDK_INT>=30 ? "优先读取布局，无法读取时自动翻页。原桌面保持不变。" :
                "尝试读取原桌面导出的布局，也可手动选择截图。", 12, MUTED, false), 8);
        sync = new HomeSyncEditor(this,copies,controls);
        add(page, controls, 12);
        LinearLayout tools = row();
        icons = button("", CLAY, WASH, v -> iconStyle());
        search = button("搜索框", CLAY, WASH, v -> searchOptions());
        Button widget = button("＋小组件", CLAY, WASH, v -> pickWidget(-1));
        for (Button key : new Button[]{widget, search, icons}) {
            key.setPadding(dp(2), 0, dp(2), 0);
            key.setTextSize(13);
            flex(tools, key, tools.getChildCount() == 0 ? 0 : 6);
        }
        add(page, tools, 10);
        preview = column();
        add(page, preview, 10);
        recovery = column();
        add(page, recovery, 14);
        draw();
        if (state != null) {
            int position = state.getInt("y");
            scroll.post(() -> scroll.scrollTo(0, position));
            preferred = state.getInt("preferred", -1);
            correction = state.getString("correction");
            widgets.restore(state, this::acceptWidget);
        }
        store.reload(list -> {
            if (list == null || list.isEmpty()) {
                selection = null;
                screenshots.setAlpha(.45f);
                hint.setText("暂时无法读取应用，请稍后重新打开此页。");
                return;
            }
            screenshots.setEnabled(true);
            automatic.setEnabled(true);
            apps = list;
            sync.loaded(list);
            for (App app : list) byKey.put(app.component.flattenToString(), app);
            if (state == null && getIntent().getBooleanExtra("pickWidget", false) && !dirty) {
                if (isFinishing() || isDestroyed()) return;
                if (baseline.isEmpty() && getIntent().hasExtra("defaultCols") && !copyDefaultGrid()) return;
                index = Math.min(draft.pages.size()-1, Math.max(0,getIntent().getIntExtra("widgetPage",0)));
                draw();
                pickWidget(-1);
                return;
            }
            drawPreview();
            if (correctionSource != null) cropIcon();
            else if (selection != null) recognize();
            else if (state != null && state.getBoolean("scanning"))
                hint.setText("识别中断，已保留原布局。请重新选择截图。");
        });
    }

    @Override public Object onRetainNonConfigurationInstance() { return draft; }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        // Large folder collections survive rotation by reference, without exceeding Binder's limit.
        String raw = draft.encode();
        if (raw.length() <= 120_000) state.putString("draft", raw);
        state.putBoolean("dirty", dirty);
        state.putBoolean("replacing",replacing);
        if (origin!=null) origin.save(state);
        state.putInt("index", index);
        state.putInt("y", scroll.getScrollY());
        state.putBoolean("scanning", scan != null || selection != null);
        state.putInt("preferred", preferred);
        state.putString("correction",correction);
        widgets.save(state);
    }

    @Override protected void onDestroy() {
        copies.close();
        if (cropDialog!=null) cropDialog.dismiss();
        cancelScan();
        worker.shutdownNow();
        store.close();
        widgets.close();
        HomeIconTheme.keep(this, "");
        if (isFinishing() && !isChangingConfigurations()) HomeLayout.cleanup(this);
        super.onDestroy();
    }

    @SuppressWarnings("deprecation")
    @Override public void onBackPressed() { leave(); }

    private void leave() {
        if (source != null || moving != null) {
            source = null;
            moving = null;
            drawPreview();
        } else if (dirty) confirm("放弃未应用的调整？", "退出后会保留之前已应用的布局。", "放弃", this::finish);
        else finish();
    }

    @Override protected void onResume() {
        super.onResume();
        HomeSync.editing(true);
        HomeSync.watch(syncFinished);
        // The combination preview can move icons or open another layout editor.
        String current = HomeLayout.saved(this);
        if (!dirty && baseline != null && !current.equals(baseline)) {
            load();
            draw();
        }
        if (!dirty || baseline == null) baseline = current;
        sync.render();
        copies.resume();
    }

    @Override protected void onPause() {
        HomeSync.unwatch(syncFinished);
        HomeSync.editing(false);
        copies.pause();
        super.onPause();
    }

    @Override public void onRequestPermissionsResult(int request,String[] permissions,int[] results) {
        super.onRequestPermissionsResult(request,permissions,results);
        if (request==HomeCopyEditor.NOTIFY) copies.permission();
    }

    boolean hasDraftChanges() { return dirty; }

    private void afterCheck() {
        sync.render();
        if (dirty || isDestroyed() || isFinishing()) return;
        load();
        draw();
        store.invalidateIcons();
        store.reload(list -> {
            if (list == null || list.isEmpty()) return;
            apps = list;
            byKey.clear();
            for (App app : list) byKey.put(app.component.flattenToString(),app);
            sync.loaded(list);
            drawPreview();
        });
    }

    void receiveCopy(ComponentName home, HomeLayout result, boolean partial, boolean mergeSync) {
        if (!mergeSync) {
            complete(++revision,result,null);
            if (count(result) > 0) origin = new HomeSync.Origin(home,result.encode(),partial);
            return;
        }
        String saved = HomeLayout.saved(this);
        if (dirty || saved.isEmpty() || count(result) == 0) {
            toast("未合并，已有草稿或未识别到图标。");
            return;
        }
        int ticket = ++revision;
        progress = new Prompt.Builder(this).setTitle("正在合并布局和图标")
                .setNegativeButton("取消",(d,w) -> cancelScan()).setOnCancelListener(d -> cancelScan()).show();
        Context app = getApplicationContext();
        scan = worker.submit(() -> {
            try {
                HomeSync.Draft merged = HomeSync.mergeScan(app,HomeLayout.decode(saved),result,home,partial);
                runOnUiThread(() -> {
                    if (ticket != revision || isFinishing() || isDestroyed()) return;
                    cancelScan();
                    if (!saved.equals(HomeLayout.saved(this)) || !HomeSync.enabled(this) || !home.equals(HomeSync.source(this))) {
                        toast("当前布局或来源已变化，请重新补扫。");
                        return;
                    }
                    replace(merged.layout);
                    replacing = false;
                    origin = merged.origin;
                    hint.setText("已合并到草稿，请检查图标后点「应用布局」。");
                });
            } catch (IOException | IllegalArgumentException failed) {
                runOnUiThread(() -> complete(ticket,null,failed.getMessage()));
            } catch (RuntimeException | OutOfMemoryError failed) {
                runOnUiThread(() -> complete(ticket,null,"合并未完成，请稍后再试。"));
            }
        });
    }

    private void load() {
        origin = null;
        replacing = false;
        baseline = HomeLayout.saved(this);
        draft = HomeLayout.decode(baseline);
        if (draft == null) draft = HomeLayout.create(detected);
        dirty = false;
        index = 0;
        source = null;
        moving = null;
    }

    private void replace(HomeLayout next) {
        origin = null;
        replacing = true;
        index = 0;
        dirty = true;
        source = null;
        moving = null;
        draft = next;
        draw();
    }

    private void replaceDraft(Runnable action) {
        if (!dirty || (count(draft) == 0 && draft.widgets.isEmpty())) { action.run(); return; }
        confirm("替换当前草稿？", "未应用的调整会被替换，已保存的布局不受影响。", "继续", action);
    }

    private void confirm(String title, String detail, String action, Runnable run) {
        Prompt dialog = new Prompt.Builder(this).setTitle(title).setMessage(detail)
                .setNegativeButton("取消", null).setPositiveButton(action, (d,w) -> run.run()).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void confirmApply() {
        if (HomeSync.running()) { toast("请等本次同步结束后再应用。"); return; }
        if (origin!=null && !replacing && (!HomeSync.enabled(this) || !origin.home.equals(HomeSync.source(this)))) {
            toast("同步设置已变化，请放弃草稿后重新补扫。");
            return;
        }
        int filled = count(draft);
        String summary = draft.style.title + " · " + draft.pages.size() + " 页 · " + filled + " 个图标";
        if (!draft.widgets.isEmpty()) summary += " · " + draft.widgets.size() + " 个小组件";
        String message = summary + "\n\n" + (filled == 0 && draft.widgets.isEmpty() && !draft.searchBar ? "当前是空白桌面。" : "")
                + "仅更新伊布桌面，保留已添加的 AI 功能。不会修改系统桌面或切换默认主屏。";
        if (replacing && HomeSync.enabled(this)) message += "\n重新继承或新建布局会关闭持续同步，可在应用后重新开启。";
        if (!HomeLayout.saved(this).equals(baseline)) message += "\n保存的布局已经变化，应用会覆盖这些变化。";
        confirm("应用这份布局？", message, "应用", () -> {
            HomeSync.applyDraft(this,draft,origin,replacing);
            origin = null;
            replacing = false;
            HomeLayout.cleanup(this);
            baseline = HomeLayout.saved(this);
            dirty = false;
            source = null;
            moving = null;
            draw();
            new Prompt.Builder(this).setTitle("布局已应用")
                    .setMessage(HomeSync.enabled(this) ? "持续同步已开启。可在伊布终端继续添加桌面功能。" :
                            "可在此页开启持续同步，或在伊布终端添加桌面功能。")
                    .setNeutralButton(HomeSync.enabled(this) ? null : "持续同步",(d,w) -> sync.open())
                    .setNegativeButton("完成", (d,w) -> finish())
                    .setPositiveButton("预览桌面", (d,w) -> startActivity(DesktopPreviewActivity.combined(this))).show();
        });
    }

    private void draw() {
        sync.render();
        HomeIconTheme.keep(this, draft.themeId);
        style.setText(draft.style.title);
        String spec = draft.cols + " × " + draft.rows + "  ·  " + (draft.dockCount > 0 ? "底栏 " + draft.dockCount : "无底栏");
        size.setText(spec);
        icons.setText(draft.themed && !draft.themeId.isEmpty() ? "截图图标" : "系统图标");
        search.setText(draft.searchBar ? (draft.searchTop ? "顶部搜索" : "底部搜索") : "＋搜索框");
        drawPreview();
        recovery.removeAllViews();
        Button gestures = button("手势设置", INK, CARD, v -> gestures());
        gestures.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        gestures.setCompoundDrawablesRelative(icon(R.drawable.home_tune, CLAY, 20), null,
                icon(R.drawable.home_next, MUTED, 16), null);
        gestures.setCompoundDrawablePadding(dp(12));
        add(recovery, gestures, 0);
        Button dots = button("通知圆点", INK, CARD, v -> HomeBadges.settings(this));
        dots.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        dots.setCompoundDrawablesRelative(icon(R.drawable.home_signal, CLAY, 20), null,
                icon(R.drawable.home_next, MUTED, 16), null);
        dots.setCompoundDrawablePadding(dp(12));
        add(recovery, dots, 6);
        LinearLayout actions = row();
        if (HomeLayout.canUndo(this))
            flex(actions, button("恢复上次布局", CLAY, WASH, v -> restore(true)), 0);
        if (!HomeLayout.saved(this).isEmpty())
            flex(actions, button("使用伊布默认布局", CLAY, WASH, v -> restore(false)), actions.getChildCount() > 0 ? 8 : 0);
        if (actions.getChildCount() > 0) add(recovery, actions, 10);
        add(recovery, text("品牌风格为可调整的预设。文件夹可多选应用组成，小组件需从系统重新添加。", 12, MUTED, false), 12);
    }

    private void restore(boolean undo) {
        confirm(undo ? "恢复上次布局？" : "使用伊布默认布局？",
                "立即替换伊布桌面布局及手势，未应用的草稿会丢弃。" +
                        (HomeSync.enabled(this) ? "持续同步会关闭，防止覆盖恢复结果。" : ""), "确认", () -> {
            if (undo) HomeLayout.undo(this);
            else HomeLayout.reset(this);
            HomeLayout.cleanup(this);
            load();
            draw();
            toast(undo ? "已恢复上次布局" : "已使用伊布默认布局");
        });
    }

    private void manual() {
        new Prompt.Builder(this).setTitle("手动布局")
                .setItems(new String[]{"按应用排列", "新建空白"}, (d, which) -> replaceDraft(() -> {
                    HomeLayout next = draft.blank(1);
                    if (!dirty && "".equals(baseline)) next.searchBar = next.searchTop = true;
                    if (which == 0) {
                        if (apps == null) { toast("应用列表尚未就绪"); return; }
                        for (App app : store.arranged(apps)) {
                            if (app == null) continue;
                            if (!next.add(new Cell(app.component.flattenToString()), 0)) break;
                        }
                    }
                    replace(next);
                    if (which == 0 && count(next) < apps.size()) hint.setText(R.string.home_full);
                    else hint.setText("点空位添加应用，多选可组成文件夹。");
                })).setNegativeButton("取消", null).show();
    }

    private void iconStyle() {
        if (draft.themeId.isEmpty()) {
            new Prompt.Builder(this).setTitle("系统图标")
                    .setMessage("选择桌面截图后，可以沿用截图中的图标外观。若主题差别太大，可先添加应用，再点它选择「从截图校正图标」。")
                    .setPositiveButton("选择截图", (d,w) -> {
                        if (apps == null) toast("应用列表尚未就绪");
                        else replaceDraft(this::choose);
                    }).setNegativeButton("取消", null).show();
            return;
        }
        new Prompt.Builder(this).setTitle("图标外观")
                .setSingleChoiceItems(new String[]{"系统图标", "截图图标"}, draft.themed ? 1 : 0, (d,w) -> {
                    d.dismiss();
                    if (draft.themed == (w == 1)) return;
                    draft.themed = w == 1;
                    dirty = true;
                    draw();
                }).setNegativeButton("取消", null).show();
    }

    private void searchOptions() {
        LinearLayout box = column();
        box.setPadding(dp(16), dp(8), dp(16), 0);
        int[] choices = {draft.searchTop ? 2 : 1, draft.search.ordinal(), draft.searchHold.ordinal()};
        String[] taps = new String[HomeLayout.Search.values().length];
        String[] holds = new String[HomeLayout.Action.values().length];
        for (HomeLayout.Search action : HomeLayout.Search.values()) taps[action.ordinal()] = action.title;
        for (HomeLayout.Action action : HomeLayout.Action.values()) holds[action.ordinal()] = action.title;
        option(box, "显示位置", choices, 0, new String[]{"隐藏", "底栏上方", "桌面顶部"});
        option(box, "轻点", choices, 1, taps);
        option(box, "长按", choices, 2, holds);
        add(box, text("搜索框在每页显示，不占用图标位置。", 13, MUTED, false), 12);
        withScroll("桌面搜索框", box, () -> {
            draft.searchBar = choices[0] != 0;
            draft.searchTop = choices[0] == 2;
            draft.search = HomeLayout.Search.values()[choices[1]];
            draft.searchHold = HomeLayout.Action.values()[choices[2]];
            dirty = true;
            draw();
        });
    }

    private void option(LinearLayout box, String label, int[] values, int key, String[] choices) {
        LinearLayout line = row();
        flex(line, text(label, 15, INK, true), 0);
        Button value = button(choices[values[key]], CLAY, WASH, null);
        value.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 14), null);
        value.setCompoundDrawablePadding(dp(6));
        value.setOnClickListener(v -> new Prompt.Builder(this).setTitle(label)
                .setSingleChoiceItems(choices, values[key], (d, i) -> {
                    values[key] = i;
                    value.setText(choices[i]);
                    d.dismiss();
                }).setNegativeButton("取消", null).show());
        line.addView(value);
        add(box, line, 8);
    }

    private void styles() {
        HomeStyle[] values = HomeStyle.values();
        String[] labels = new String[values.length];
        for (HomeStyle item : values) labels[item.ordinal()] = item.title + (item == detected ? " · 本机" : "");
        new Prompt.Builder(this).setTitle("桌面风格")
                .setSingleChoiceItems(labels, draft.style.ordinal(), (dialog, which) -> {
                    HomeStyle next = values[which];
                    dialog.dismiss();
                    if (next == draft.style) return;
                    confirm("使用 " + next.title + "？", "按预设调整网格、底栏和手势。现有图标会尽量留在原位置。",
                            "切换", () -> resize(next.cols, next.rows, next.dockCount, next));
                }).setNegativeButton("取消", null).show();
    }

    private void gridSize() {
        LinearLayout box = column();
        box.setPadding(dp(20), dp(10), dp(20), 0);
        int[] values = {draft.cols, draft.rows, draft.dockCount};
        stepper(box, "每行图标", values, 0, 4, 6);
        stepper(box, "桌面行数", values, 1, 4, 8);
        stepper(box, "底栏图标", values, 2, 0, 6);
        add(box, text("选择与原桌面一致的行列，底栏设为 0 可以隐藏。", 13, MUTED, false), 12);
        withScroll("桌面网格", box, () -> resize(values[0], values[1], values[2], null));
    }

    private void stepper(LinearLayout box, String label, int[] values, int key, int min, int max) {
        LinearLayout line = row();
        flex(line, text(label, 15, INK, true), 0);
        TextView number = text(Integer.toString(values[key]), 16, INK, true);
        number.setGravity(Gravity.CENTER);
        Button minus = button("−", CLAY, WASH, null);
        Button plus = button("+", CLAY, WASH, null);
        minus.setContentDescription("减少" + label);
        plus.setContentDescription("增加" + label);
        Runnable update = () -> {
            number.setText(java.text.NumberFormat.getIntegerInstance().format(values[key]));
            minus.setEnabled(values[key] > min);
            plus.setEnabled(values[key] < max);
            minus.setAlpha(minus.isEnabled() ? 1f : .35f);
            plus.setAlpha(plus.isEnabled() ? 1f : .35f);
        };
        minus.setOnClickListener(v -> { values[key]--; update.run(); });
        plus.setOnClickListener(v -> { values[key]++; update.run(); });
        update.run();
        line.addView(minus, dp(44), dp(44));
        line.addView(number, dp(44), dp(44));
        line.addView(plus, dp(44), dp(44));
        add(box, line, 8);
    }

    private void withScroll(String title, LinearLayout box, Runnable accept) {
        ScrollView container = new ScrollView(this);
        container.addView(box);
        new Prompt.Builder(this).setTitle(title).setView(container).setNegativeButton("取消", null)
                .setPositiveButton("完成", (d,w) -> accept.run()).show();
    }

    private void resize(int cols, int rows, int dock, HomeStyle chosen) {
        try {
            if (chosen == null && cols == draft.cols && rows == draft.rows && dock == draft.dockCount) return;
            draft = draft.resized(cols, rows, dock);
            if (chosen != null) draft.useStyle(chosen);
            index = Math.min(index, draft.pages.size() - 1);
            dirty = true;
            source = null;
            moving = null;
            draw();
        } catch (IllegalArgumentException full) {
            toast("网格空间不足，请先移动小组件或减少图标。");
        }
    }

    private void gestures() {
        ActionSheet sheet = new ActionSheet(this);
        sheet.title("手势设置", "应用布局后生效", false);
        LinearLayout group = sheet.group();
        HomeLayout.Action[] actions = HomeLayout.Action.values();
        String[] names = new String[actions.length];
        for (HomeLayout.Action action : actions) names[action.ordinal()] = action.title;
        for (int i = 0; i < GESTURES.length; i++) {
            int which = i;
            sheet.link(sheet.item(group), null, GESTURES[i], draft.gestures[i].title, () ->
                    new Prompt.Builder(this).setTitle(GESTURES[which])
                            .setSingleChoiceItems(names, draft.gestures[which].ordinal(), (d,key) -> {
                                d.dismiss();
                                if (draft.gestures[which] != actions[key]) {
                                    dirty = true;
                                    draft.gestures[which] = actions[key];
                                }
                                sheet.dismiss();
                                gestures();
                            }).setNegativeButton("取消", null).show());
        }
        sheet.note("双指静止按住 1.2 秒，随时暂停桌面程序。");
        sheet.add(sheet.body, sheet.button("恢复当前风格手势", false, () -> {
            draft.useStyle(draft.style);
            dirty = true;
            sheet.dismiss();
            gestures();
        }), 10);
        sheet.show();
    }


    private void drawPreview() {
        preview.removeAllViews();
        LinearLayout bar = row();
        Button previous = button("上一页", CLAY, WASH, v -> { index--; drawPreview(); });
        Button next = button("下一页", CLAY, WASH, v -> { index++; drawPreview(); });
        previous.setEnabled(index > 0);
        next.setEnabled(index + 1 < draft.pages.size());
        previous.setAlpha(previous.isEnabled() ? 1 : .42f);
        next.setAlpha(next.isEnabled() ? 1 : .42f);
        bar.addView(previous);
        Button pages = button((index + 1) + " / " + draft.pages.size() + " 页  ·  管理", CLAY, PAPER, v -> pages());
        pages.setContentDescription("第 " + (index + 1) + " 页，共 " + draft.pages.size() + " 页，管理页面");
        flex(bar, pages, 4);
        bar.addView(next);
        add(preview, bar, 0);
        hint = text(moving != null ? "点空格放置小组件左上角，返回取消。" :
                source == null ? "点空位添加应用，长按图标后可跨页移动。"
                : "点目标位置移动或交换，点原位取消。", 12, source == null ? MUTED : CLAY, false);
        add(preview, hint, 6);
        LinearLayout grid = column();
        panel(grid);
        grid.setPadding(dp(8), dp(5), dp(8), dp(8));
        if (draft.searchBar && draft.searchTop) searchPreview(grid);
        HomeEditorGrid cells = new HomeEditorGrid(this, draft.cols, draft.rows, 52);
        for (int y=0; y<draft.rows; y++) for (int x=0; x<draft.cols; x++) {
            Widget widget = draft.widgetAt(index, x, y);
            if (widget == null || widget == moving)
                tile(cells, draft.pages.get(index), y * draft.cols + x, "第 " + (y + 1) + " 行第 " + (x + 1) + " 列");
            else if (widget.col == x && widget.row == y) widgetTile(cells, widget);
        }
        add(grid, cells, 0);
        if (draft.searchBar && !draft.searchTop) searchPreview(grid);
        if (draft.dockCount > 0) {
            HomeEditorGrid dock = new HomeEditorGrid(this, draft.dockCount, 1, 48);
            dock.setBackground(round(WASH, 14));
            for (int x=0; x<draft.dockCount; x++) tile(dock, draft.dock, x, "底栏第 " + (x + 1) + " 格");
            add(grid, dock, 6);
        }
        add(preview, grid, 8);
    }

    private void searchPreview(LinearLayout grid) {
        Button key = button(draft.search.title, CLAY, WASH, v -> searchOptions());
        key.setCompoundDrawablesRelative(icon(R.drawable.home_search, CLAY, 17), null,
                icon(R.drawable.home_tune, CLAY, 16), null);
        add(grid, key, 4);
    }

    private void tile(HomeEditorGrid line, Cell[] slots, int pos, String position) {
        Cell item = slots[pos];
        boolean dock = slots == draft.dock;
        boolean selected = source == slots && pos == from;
        if (moving != null && !dock) selected = moving.covers(index, pos % draft.cols, pos / draft.cols);
        LinearLayout tile = column();
        tile.setGravity(Gravity.CENTER);
        int corner = draft.style.corner / 2;
        surface(tile, selected ? SELECTED : item == null ? skin.blend(CLAY, 6) : CARD, corner);
        String title;
        if (item == null) {
            title = "空位";
            TextView plus = text("+", 16, CLAY, false);
            plus.setGravity(Gravity.CENTER);
            plus.setAlpha(.6f);
            tile.addView(plus);
            if (!dock && source == null && moving == null)
                tile.setOnLongClickListener(v -> { pickWidget(pos); return true; });
        } else {
            App app = byKey.get(item.items.get(0));
            title = item.folder() ? item.title : app == null ? "未找到" : app.label;
            ImageView mark = new ImageView(this);
            if (item.folder() || app == null)
                mark.setImageDrawable(icon(item.folder() ? R.drawable.home_folder : R.drawable.home_search, CLAY, 26));
            else if (!draft.themed || !HomeIconTheme.bind(mark, draft.themeId, app, store)) store.bind(mark, app);
            tile.addView(mark, dp(28), dp(28));
            if (!dock) {
                TextView label = text(title, 10, INK, false);
                label.setSingleLine();
                label.setEllipsize(TextUtils.TruncateAt.END);
                label.setGravity(Gravity.CENTER);
                add(tile, label, 0);
            }
            if (moving == null) tile.setOnLongClickListener(v -> { beginMove(slots, pos); return true; });
        }
        tile.setContentDescription(position + "，" + title + (selected ? "，待移动" : ""));
        tile.setOnClickListener(v -> edit(slots, pos, title));
        line.place(tile, dock ? pos : pos % draft.cols, dock ? 0 : pos / draft.cols, 1, 1);
    }

    private void beginMove(Cell[] slots, int pos) {
        source = slots;
        from = pos;
        drawPreview();
    }

    private void edit(Cell[] slots, int pos, String title) {
        if (moving != null) {
            if (slots == draft.dock) toast("小组件需要放在桌面网格中");
            else placeWidget(moving, moving.moved(index, pos % draft.cols, pos / draft.cols));
        } else if (source != null) {
            if (HomeLayout.move(source, from, slots, pos, false)) dirty = true;
            source = null;
            drawPreview();
        } else if (slots[pos] == null) {
            pickApp(slots, pos);
        } else {
            Cell cell = slots[pos];
            String[] actions = {cell.folder() ? "编辑文件夹" : "更换应用或组成文件夹", "移动或交换", "从截图校正图标", "清空位置"};
            new Prompt.Builder(this).setTitle(title).setItems(actions, (dialog, action) -> {
                if (action == 0) pickApp(slots, pos);
                else if (action == 1) beginMove(slots, pos);
                else if (action == 2) {
                    if (!cell.folder()) correct(cell.items.get(0));
                    else {
                        String[] names = new String[cell.items.size()];
                        for (int i=0; i<names.length; i++) {
                            App entry = byKey.get(cell.items.get(i));
                            names[i] = entry==null ? "暂不可用" : entry.label;
                        }
                        new Prompt.Builder(this).setTitle("校正哪个应用？")
                                .setItems(names,(d,w)->correct(cell.items.get(w))).show();
                    }
                }
                else {
                    slots[pos] = null;
                    dirty = true;
                    drawPreview();
                }
            }).setNegativeButton("取消", null).show();
        }
    }

    private void pickApp(Cell[] slots, int pos) {
        if (apps == null) { toast("应用列表尚未就绪"); return; }
        new HomeEditorPicker(this, store, draft.themed ? draft.themeId : "", apps, slots[pos], value -> {
            slots[pos] = value;
            dirty = true;
            drawPreview();
        });
    }

    // Starting from the automatic grid must not leave a widget on an otherwise blank desktop.
    private boolean copyDefaultGrid() {
        HomeLayout automatic = HomeLayout.automatic(store.arranged(apps),getIntent().getIntExtra("defaultCols",4),
                getIntent().getIntExtra("defaultRows",5));
        if (automatic == null) {
            hint.setText(R.string.home_widget_capacity);
            return false;
        }
        draft = automatic;
        return true;
    }

    private void pickWidget(int cell) {
        if (source != null || moving != null) {
            source = null;
            moving = null;
            drawPreview();
        }
        preferred = cell;
        widgets.pick(this::acceptWidget);
    }

    private void acceptWidget(HomeWidgets.Selection choice) {
        int width = Math.max(1, Math.min(choice.spanX, draft.cols));
        int height = Math.max(1, Math.min(choice.spanY, draft.rows));
        Widget widget = new Widget(UUID.randomUUID().toString(), choice.widgetId, choice.provider, index,
                0, 0, width, height);
        int start = Math.max(0, preferred);
        preferred = -1;
        int capacity = draft.cols * draft.rows;
        for (int n = 0; n < draft.pages.size(); n++) {
            int pageIndex = (index + n) % draft.pages.size();
            for (int i = 0; i < capacity; i++) {
                int pos = (start + i) % capacity;
                Widget target = widget.moved(pageIndex, pos % draft.cols, pos / draft.cols);
                if (draft.fits(target)) {
                    placeWidget(null, target);
                    return;
                }
            }
            start = 0;
        }
        if (draft.pages.size() == MAX_PAGES) {
            widgets.discard(choice.widgetId);
            toast("需要 " + width + " × " + height + " 格连续空位，请整理后再添加。");
            return;
        }
        draft.insertPage(index + 1);
        placeWidget(null, widget.moved(index + 1, 0, 0));
        hint.setText("已新增一页放置小组件，点击可调整大小。");
    }

    private void syncMove() {
        if (moving == null) return;
        for (Widget widget : draft.widgets) if (moving.idKey.equals(widget.idKey)) {
            moving = widget;
            return;
        }
        moving = null;
    }

    private boolean placeWidget(Widget old, Widget next) {
        if (!draft.fits(next)) {
            toast("需要 " + next.spanX + " × " + next.spanY + " 格连续空位，不能覆盖其他内容。");
            return false;
        }
        if (old == null) draft.widgets.add(next);
        else draft.widgets.set(draft.widgets.indexOf(old), next);
        index = next.page;
        moving = null;
        dirty = true;
        drawPreview();
        if (old == null) hint.setText("已放入草稿。点小组件调整大小，应用布局后显示实时内容。");
        return true;
    }

    private void widgetTile(HomeEditorGrid grid, Widget widget) {
        String title = widgets.label(widget);
        String area = widget.spanX + " × " + widget.spanY;
        LinearLayout tile = column();
        surface(tile, SELECTED, 14);
        tile.setGravity(Gravity.CENTER);
        tile.setPadding(dp(3), 0, dp(3), 0);
        if (widget.spanY > 1) tile.addView(badge(R.drawable.home_tune, CLAY, CARD, 32, 7));
        TextView name = text(title, 13, INK, true);
        name.setSingleLine();
        name.setGravity(Gravity.CENTER);
        name.setEllipsize(TextUtils.TruncateAt.END);
        tile.addView(name);
        TextView size = text(area, 11, CLAY, false);
        size.setGravity(Gravity.CENTER);
        tile.addView(size);
        tile.setContentDescription(title + "，小组件，" + area);
        tile.setOnClickListener(v -> {
            if (source != null || moving != null) toast("这里已有小组件，请选其他位置。");
            else widgetMenu(widget, title);
        });
        if (moving == null && source == null) tile.setOnLongClickListener(v -> {
            moving = widget;
            drawPreview();
            return true;
        });
        grid.place(tile, widget.col, widget.row, widget.spanX, widget.spanY);
    }

    private void widgetMenu(Widget widget, String title) {
        String[] choices = {"移动位置", "调整大小与位置", "移除小组件"};
        new Prompt.Builder(this).setTitle(title).setItems(choices, (d, i) -> {
            if (i == 0) {
                moving = widget;
                drawPreview();
            } else if (i == 1) resizeWidget(widget);
            else confirm("移除小组件？", "只从伊布桌面草稿中移除「" + title + "」。", "移除", () -> {
                draft.widgets.remove(widget);
                dirty = true;
                drawPreview();
            });
        }).setNegativeButton("取消", null).show();
    }

    private void resizeWidget(Widget widget) {
        int[] values = {widget.spanX, widget.spanY, widget.page + 1, widget.col + 1, widget.row + 1};
        LinearLayout box = column();
        box.setPadding(dp(16), dp(8), dp(16), 0);
        stepper(box, "宽度", values, 0, 1, draft.cols);
        stepper(box, "高度", values, 1, 1, draft.rows);
        stepper(box, "页码", values, 2, 1, draft.pages.size());
        stepper(box, "起始列", values, 3, 1, draft.cols);
        stepper(box, "起始行", values, 4, 1, draft.rows);
        add(box, text("以网格为单位。小组件内容是否随尺寸变化取决于提供它的应用。", 12, MUTED, false), 10);
        ScrollView scroll = new ScrollView(this);
        scroll.addView(box);
        Prompt dialog = new Prompt.Builder(this).setTitle("调整小组件").setView(scroll)
                .setNegativeButton("取消", null).setPositiveButton("完成", null).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            Widget next = widget.moved(values[2] - 1, values[3] - 1, values[4] - 1).resized(values[0], values[1]);
            if (placeWidget(widget, next)) dialog.dismiss();
        });
    }

    private void pages() {
        ArrayList<String> actions = new ArrayList<>();
        ArrayList<Runnable> callbacks = new ArrayList<>();
        if (draft.pages.size() < MAX_PAGES) {
            actions.add("在此页后新增空白页");
            callbacks.add(() -> {
                draft.insertPage(++index);
                syncMove();
                dirty = true;
                drawPreview();
            });
        }
        if (index > 0) {
            actions.add("将本页向前移");
            callbacks.add(() -> shift(-1));
        }
        if (index + 1 < draft.pages.size()) {
            actions.add("将本页向后移");
            callbacks.add(() -> shift(1));
        }
        if (draft.pages.size() > 1) {
            actions.add("删除本页");
            callbacks.add(() -> confirm("删除第 " + (index + 1) + " 页？", "本页图标、文件夹和小组件会从草稿中移除，保留底栏。", "删除", () -> {
                draft.removePage(index);
                index = Math.min(index, draft.pages.size() - 1);
                source = null;
                moving = null;
                dirty = true;
                drawPreview();
            }));
        }
        new Prompt.Builder(this).setTitle("管理页面")
                .setItems(actions.toArray(new String[0]), (d, i) -> callbacks.get(i).run())
                .setNegativeButton("取消", null).show();
    }

    private void shift(int step) {
        draft.swapPages(index, index + step);
        syncMove();
        index += step;
        dirty = true;
        drawPreview();
    }

    private static int count(HomeLayout layout) {
        int filled = 0;
        for (Cell[] page : layout.pages) for (Cell icon : page) if (icon != null) filled++;
        for (Cell icon : layout.dock) if (icon != null) filled++;
        return filled;
    }

    private void correct(String key) {
        if (!byKey.containsKey(key)) { toast("暂时找不到这个应用"); return; }
        correction = key;
        if (Build.VERSION.SDK_INT>=33) try {
            startActivityForResult(ScreenConsentActivity.pickerIntent(1,false),CROP);
            return;
        } catch (RuntimeException unavailable) { /* use the document picker */ }
        try { startActivityForResult(ScreenConsentActivity.pickerIntent(1,true),CROP); }
        catch (RuntimeException unavailable) { toast("无法打开相册"); }
    }

    private void cropIcon() {
        App app = byKey.get(correction);
        Uri uri = correctionSource;
        correctionSource = null;
        if (app==null || uri==null || !"content".equals(uri.getScheme())) { toast("请重新选择应用和截图"); return; }
        int ticket = ++revision;
        String old = draft.themeId;
        progress = new Prompt.Builder(this).setMessage("正在读取截图…")
                .setOnCancelListener(d -> cancelScan()).show();
        scan = worker.submit(() -> {
            try {
                android.graphics.Bitmap image = PhotoImages.read(getContentResolver(),uri);
                runOnUiThread(() -> {
                    if (!validTicket(ticket)) { image.recycle(); return; }
                    progress.dismiss();
                    progress = null;
                    cropDialog = HomeIconCrop.show(this,app.label,image,draft.cols,icon -> {
                        progress = new Prompt.Builder(this).setMessage("正在保存图标…")
                                .setOnCancelListener(d -> cancelScan()).show();
                        scan = worker.submit(() -> {
                            try {
                                String id = HomeIconTheme.override(getApplicationContext(),old,app,icon);
                                runOnUiThread(() -> {
                                    if (!validTicket(ticket)) return;
                                    cancelScan();
                                    draft.themeId=id;
                                    draft.themed=true;
                                    dirty=true;
                                    draw();
                                    hint.setText("已校正图标，应用布局后生效。");
                                });
                            } catch (IOException | RuntimeException | OutOfMemoryError failure) {
                                cropError(ticket);
                            } finally { icon.recycle(); }
                        });
                    });
                    cropDialog.setOnDismissListener(d -> { cropDialog=null; image.recycle(); });
                });
            } catch (IOException | RuntimeException | OutOfMemoryError failed) { cropError(ticket); }
        });
    }

    private boolean validTicket(int ticket) { return ticket==revision && !isFinishing() && !isDestroyed(); }
    private void cropError(int ticket) {
        runOnUiThread(() -> {
            if (!validTicket(ticket)) return;
            cancelScan();
            toast("无法校正图标，原图标已保留");
        });
    }

    private void choose() {
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                startActivityForResult(ScreenConsentActivity.pickerIntent(MAX_PAGES, false), PICK);
                return;
            } catch (RuntimeException unavailable) {
                // Fall back to the document picker on devices without a working photo picker.
            }
        }
        try { startActivityForResult(ScreenConsentActivity.pickerIntent(MAX_PAGES, true), PICK); }
        catch (RuntimeException unavailable) { toast("无法打开系统相册，请手动添加图标。"); }
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (widgets.result(code, result, data)) return;
        if (code == CROP && result==RESULT_OK && data!=null) {
            correctionSource=data.getData();
            ClipData clip = data.getClipData();
            if (correctionSource==null && clip!=null && clip.getItemCount()==1)
                correctionSource=clip.getItemAt(0).getUri();
            if (apps!=null) cropIcon();
            return;
        }
        if (code != PICK || result != RESULT_OK || data == null) return;
        List<Uri> files = new ArrayList<>();
        ClipData clip = data.getClipData();
        if (clip != null) {
            for (int i=0; i<clip.getItemCount() && files.size() <= MAX_PAGES; i++) {
                Uri uri = clip.getItemAt(i).getUri();
                if (!files.contains(uri)) files.add(uri);
            }
        }
        if (data.getData() != null && !files.contains(data.getData())) files.add(data.getData());
        if (files.isEmpty() || files.size() > MAX_PAGES) { toast("请选择 1 至 12 张桌面截图。"); return; }
        for (Uri uri : files) if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) {
            toast("无法读取截图，请重新选择。");
            return;
        }
        selection = files;
        if (apps != null) recognize();
        else hint.setText("正在读取本机应用…");
    }

    private void recognize() {
        List<Uri> files = selection;
        selection = null;
        HomeLayout template = draft.blank(1);
        // A previous bar is not evidence that this batch of screenshots contains one.
        template.searchBar = false;
        List<App> inventory = apps;
        Context app = getApplicationContext();
        int ticket = ++revision;
        progress = new Prompt.Builder(this).setTitle("正在识别 " + files.size() + " 页")
                .setMessage("正在本机比对应用图标，完成后可逐页校对。")
                .setNegativeButton("取消", (d,w) -> cancelScan()).setOnCancelListener(d -> cancelScan()).show();
        scan = worker.submit(() -> {
            try {
                HomeLayout result = HomeScan.scan(app, files, inventory, template);
                runOnUiThread(() -> complete(ticket, result, null));
            } catch (IOException error) {
                runOnUiThread(() -> complete(ticket, null, error.getMessage()));
            } catch (RuntimeException | OutOfMemoryError error) {
                runOnUiThread(() -> complete(ticket, null, "本次识别失败，请减少截图数量或改为手动添加。"));
            }
        });
    }

    private void complete(int ticket, HomeLayout result, String message) {
        if (ticket != revision || isFinishing() || isDestroyed()) return;
        cancelScan();
        if (result == null || count(result) == 0) {
            if (result != null && result.searchBar) {
                String position = result.searchTop ? "顶部" : "底部";
                confirm("只应用" + position + "搜索框？", "没有匹配到应用，现有布局和小组件会保留。请检查桌面网格，也可以手动添加应用后校正图标。", "仅更新搜索框", () -> {
                    draft.searchBar = true;
                    draft.searchTop = result.searchTop;
                    dirty = true;
                    draw();
                });
                return;
            }
            String reason = message != null ? message : "未匹配到应用。请检查桌面网格，或点空位添加应用，再点它选择「从截图校正图标」。";
            new Prompt.Builder(this).setTitle("已保留当前布局").setMessage(reason).setPositiveButton("知道了", null).show();
            return;
        }
        replace(result);
        hint.setText(getString(R.string.home_matches, count(draft)));
    }

    private void cancelScan() {
        revision++;
        if (scan != null) scan.cancel(true);
        scan = null;
        if (progress != null) progress.dismiss();
        progress = null;
    }

    private void toast(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }
}
