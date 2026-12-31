package ime.eevee;

import android.Manifest;
import android.app.Activity;
import android.app.role.RoleManager;
import android.content.*;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Bundle;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.widget.Toast;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.List;

import static ime.eevee.DesktopTask.*;

/** Optional HOME and a private preview share the exact same native grid and sandbox. */
public class LauncherActivity extends Activity {
    private static final int MUSIC = 61, HOME = 62;
    private DesktopChrome chrome;
    private DesktopStage engine;
    private BeatSpectrum spectrum;
    private boolean desktopPlayback, widgetPlayback;
    private int mask;
    private boolean combined, layer, full, installedDraft;
    private float musicLevel;
    private int running;
    private String replaceId;
    private String id, source, mode = OFF, issue = "", previewData = "{}", state = "";
    private String shaderWarning = "";
    private boolean preview, tilt, resumed, paused, requestingHome, listening;
    private float density, downX, downY, lastX, lastY;
    private boolean swipe, many, holding, accessOffered, confirmAfterMusic;
    private boolean overlayStroke, held, multiCapture, turning, moved, doubleCandidate;
    private int maxFingers, tapIndex;
    private float tapX, tapY;
    private Runnable pendingTap;
    private Prompt menu;
    private final WorkPerformance performance=new WorkPerformance();
    private final Runnable recover = this::recoverDesktop;
    private int pressed;
    private float firstX, secondX, firstY, secondY;
    private int epoch;
    private final int[] origin = new int[2];
    private final StringBuilder points = new StringBuilder(128);
    private final Runnable changed = () -> {
        if (resumed && (!preview || combined)) loadTask();
    };
    boolean combinationPreview() { return combined; }
    private final Runnable synced = () -> {
        if (resumed) chrome.grid.refresh();
    };
    private final Runnable packageCheck = () -> HomeSync.request(this,false,true,null);
    private final BroadcastReceiver packages = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent intent) {
            if (!resumed) return;
            chrome.grid.refresh();
            if ((!preview || combined) && HomeSync.enabled(c)) {
                chrome.grid.removeCallbacks(packageCheck);
                chrome.grid.postDelayed(packageCheck,900);
            }
        }
    };

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        preview = this instanceof DesktopPreviewActivity;
        combined = preview && getIntent().getBooleanExtra("combined", false);
        if (preview && !combined) {
            id = saved == null ? getIntent().getStringExtra("id") : saved.getString("id");
            source = id == null ? ProgramTransfer.get(this, getIntent(), "preview") : CodeBook.load(this, id);
            if (!DesktopTask.uses(source) || source.length() > CodeBook.LIMIT) {
                toast("桌面程序已删除或无法打开");
                finish();
                return;
            }
            replaceId = getIntent().getStringExtra("replaceId");
            if (id == null && replaceId == null && getIntent().getStringExtra(TerminalCompose.PARENT)==null) {
                for (DesktopTask installed : DesktopTask.all(this))
                    if (installed.source.equals(source)) { id = installed.id; break; }
            }
            DesktopTask task = DesktopTask.find(this, replaceId == null ? id : replaceId);
            if (replaceId != null && task == null) {
                toast("原功能已从桌面移除，请从「我的作品」重新添加");
                finish();
                return;
            }
            boolean same = task != null && source.equals(task.source);
            layer = task != null ? task.layer : getIntent().getBooleanExtra("layer", DesktopTask.defaultLayer(this,source));
            if (same && id == null) id = task.id;
            mode = same ? task.mode : DesktopAccess.usesMusic(source) ? DEMO : OFF;
            tilt = same && task.tilt;
            if (saved != null) {
                layer = saved.getBoolean("layer", layer);
                accessOffered = saved.getBoolean("offered");
                requestingHome = saved.getBoolean("choosing");
                mode = saved.getString("mode", mode);
                tilt = saved.getBoolean("tilt");
                paused = saved.getBoolean("paused");
                issue = saved.getString("issue", "");
            }
        }
        density = getResources().getDisplayMetrics().density;
        if (Build.VERSION.SDK_INT >= 30) getWindow().setDecorFitsSystemWindows(false);
        else getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
        chrome = new DesktopChrome(this);
        if (combined && saved == null) chrome.grid.pendingWork = getIntent().getStringExtra("revealWork");
        setContentView(chrome.root);
        chrome.root.setOnApplyWindowInsetsListener((v, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars = insets.getInsets(android.view.WindowInsets.Type.systemBars()
                        | android.view.WindowInsets.Type.displayCutout());
                v.setPadding(bars.left, bars.top, bars.right, bars.bottom);
            } else v.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                    insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            return insets;
        });
        chrome.root.requestApplyInsets();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        if (!preview) return;
        out.putString("id", id);
        out.putBoolean("layer", layer);
        out.putBoolean("offered", accessOffered);
        out.putBoolean("choosing", requestingHome);
        out.putString("mode", mode);
        out.putBoolean("tilt", tilt);
        out.putBoolean("paused", paused);
        out.putString("issue", issue);
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        if (engine != null && engine.overlay()) engine.gesture("back", -1, 0, 0);
        if (!preview && chrome != null) chrome.grid.firstPage();
    }

    @Override protected void onStart() {
        super.onStart();
        if (chrome != null) chrome.grid.tools.start();
    }

    @Override protected void onStop() {
        if (chrome != null) chrome.grid.tools.stop();
        super.onStop();
    }

    @Override protected void onResume() {
        super.onResume();
        if (chrome == null || isFinishing()) return;
        if (preview && requestingHome) {
            requestingHome = false;
            if (finishChoice(this, id)) { showHome(); return; }
            if (isHome(this)) { finish(); return; }
            toast("仍在预览。可在「管理 → 高级设置」切换桌面");
        }
        if (preview && id != null && CodeBook.load(this, id) == null) { finish(); return; }
        resumed = true;
        chrome.grid.tools.inputs.focus(hasWindowFocus());
        applyWallpaperTouch(wallpaperTouch());
        chrome.inherited(HomeLayout.load(this) != null);
        HomeSync.watch(synced);
        chrome.grid.refresh(!preview || combined);
        IntentFilter filter = new IntentFilter(Intent.ACTION_PACKAGE_ADDED);
        filter.addAction(Intent.ACTION_PACKAGE_REMOVED);
        filter.addAction(Intent.ACTION_PACKAGE_CHANGED);
        filter.addDataScheme("package");
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(packages, filter, RECEIVER_NOT_EXPORTED);
        else registerReceiver(packages, filter);
        listening = true;
        if (preview) {
            if (combined) DesktopTask.watch(changed);
            restart();
            boolean confirm = getIntent().getBooleanExtra("confirmApply", false);
            getIntent().removeExtra("confirmApply");
            if (!combined && !paused && !accessOffered && DesktopAccess.needsReview(this, source)) {
                accessOffered = true;
                access(confirm);
            } else if (!paused && confirm) primary();
        } else {
            if (isHome(this)) finishChoice(this, null);
            DesktopTask.watch(changed);
            loadTask();
        }
    }

    @Override protected void onPause() {
        performance.cancel();
        resumed = false;
        if (chrome!=null) chrome.grid.tools.inputs.focus(false);
        HomeSync.unwatch(synced);
        if (chrome != null) chrome.grid.removeCallbacks(packageCheck);
        DesktopTask.unwatch(changed);
        if (listening) { unregisterReceiver(packages); listening = false; }
        release();
        super.onPause();
    }

    @Override protected void onDestroy() {
        if (menu != null) menu.dismiss();
        if (chrome != null) chrome.grid.close();
        if (preview && isFinishing()) ProgramTransfer.forget(this, getIntent(), "preview");
        super.onDestroy();
    }

    @Override public void onBackPressed() {
        if (engine != null && engine.overlay()) {
            engine.gesture("back", -1, 0, 0);
            return;
        }
        if (chrome != null && chrome.grid.firstPage()) return;
        if (preview) finish();
    }

    private void loadTask() {
        restart();
    }

    private void release() {
        epoch++;
        cancelHold();
        cancelTap();
        finishTurn(true);
        swipe = many = false;
        desktopPlayback=false;
        syncPlayback();
        if (engine != null) { engine.close(); engine = null; }
    }

    private void restart() {
        release();
        if (!resumed) return;
        mask = DesktopSensors.selected(this, source, tilt);
        shaderWarning = "";
        tilt = (mask & (1 << Signal.TILT.ordinal())) != 0;
        state = "";
        musicLevel = 0;
        chrome.level(0);
        // Only the non-exported preview can run a draft or a collection without the HOME role.
        List<DesktopTask> installed = preview || isHome(this) ? DesktopTask.all(this) : java.util.Collections.emptyList();
        DesktopTask draft = source == null ? null : new DesktopTask(id, source, mode, tilt, layer);
        installedDraft = false;
        for (DesktopTask task : installed) {
            if (task.id.equals(id)) installedDraft = true;
        }
        List<DesktopTask> proposed = DesktopTask.compose(installed, draft, replaceId);
        full = draft != null && layer && runningLayers(proposed) > layerBudget(this);
        List<DesktopTask> active = full ? java.util.Collections.singletonList(draft) : proposed;
        running = active.size();
        update();
        if (paused || active.isEmpty()) return;
        int run = epoch;
        engine = new DesktopStage(chrome.grid);
        // Let the native controls and grid appear before cold WebView startup.
        // Spread additional layers across display frames, preserving stacking order.
        chrome.root.post(() -> startLayer(active, draft, run, 0));
    }

    private void startLayer(List<DesktopTask> active, DesktopTask draft, int run, int index) {
        if (run != epoch || !resumed || isFinishing() || engine == null) return;
        DesktopTask task = active.get(index);
        boolean focus = task == draft;
        DesktopEngine guest = new DesktopEngine(this, chrome.canvas, chrome.grid, reason -> {
            if (run == epoch) failure(task, focus, reason);
        }, engine, task.layer, running > 1);
        if (preview && focus) guest.shaderWarning = reason -> {
            if (run!=epoch || !resumed || isFinishing()) return;
            shaderWarning=reason;
            update();
        };
        try {
            String initial = focus && task.id == null ? previewData : CodeBook.data(this, task.id);
            guest.start(task.source, initial, json -> {
                if (run != epoch) return;
                if (!preview) CodeBook.save(this, task.id, json);
                else if (focus) previewData = json;
            }, preview ? null : task.id);
            guest.inputs(task.source, task.mode, focus ? mask : DesktopSensors.selected(this, task.source, task.tilt));
        } catch (RuntimeException failed) {
            guest.close();
            chrome.root.post(() -> {
                if (run == epoch) failure(task, focus, "无法启动，请检查系统 WebView");
            });
        }
        if (index + 1 < active.size())
            chrome.root.postOnAnimation(() -> startLayer(active, draft, run, index + 1));
        else if (run == epoch) listen();
    }

    private void failure(DesktopTask task, boolean focus, String reason) {
        toast(CodeBook.title(task.source) + " 已暂停 · " + reason);
        if (!preview) {
            task.pause(this, true, reason);
        } else if (focus) {
            issue = reason;
            paused = true;
            release();
            update();
        }
    }

    private void update() {
        String name = source == null ? "伊布桌面" : CodeBook.title(source);
        String label = source == null ? running == 0 ? "我的桌面" : running + " 项运行中"
                : !issue.isEmpty() ? "查看错误" : paused ? "已暂停" : full ? "单独试用"
                : !DesktopAccess.usesMusic(source) ? "桌面管理"
                : DEMO.equals(mode) ? "演示节拍" : OFF.equals(mode) ? "选择音乐"
                : switch (state) {
                    case "live" -> "音乐同步";
                    case "unavailable" -> "无可用频谱";
                    case "permission" -> "需要授权";
                    default -> "等待音乐";
                };
        String primary = combined ? isHome(this) ? "回到桌面" : "设为主屏"
                : full ? "管理功能" : replaceId != null || installedDraft ? "更新设置"
                : layer ? "添加功能" : "设为基础";
        String prefix = paused ? "已暂停 · " : !shaderWarning.isEmpty() ? "兼容模式 · "
                : preview && (DesktopTask.usesPageTransform(source) || DesktopTask.usesLivePage(source))
                ? chrome.grid.pages()==1 ? "单页试滑 · " : "左右滑动 · " : preview && source!=null && DesktopTask.usesPager(source)
                && chrome.grid.pages()==1 ? "单页演示 · " : preview ? full ? "单独 · " : combined ? "组合预览 · "
                : layer ? "功能 · " : "基础 · " : "";
        chrome.update(prefix + name, label,
                paused ? issue.isEmpty() ? "继续运行" : "查看错误" : primary, preview || paused);
    }

    private void listen() {
        boolean demo = engine.needs(DEMO), live = engine.needs(LIVE);
        if (demo || live) engine.rhythm(demo ? this::sampleDemo : null, () -> chrome.level(musicLevel));
        desktopPlayback=live;
        syncPlayback();
    }

    void widgetPlayback(boolean active) {
        widgetPlayback=active;
        syncPlayback();
    }

    // Android's session-zero visualizer is shared. Disabling a second analyzer
    // when a widget leaves the page could silence an active desktop program.
    private void syncPlayback() {
        if (!resumed || (!desktopPlayback && !widgetPlayback)) {
            if (spectrum != null) { spectrum.close(); spectrum=null; }
        } else if (spectrum == null) {
            spectrum = new BeatSpectrum(this, json -> {
                if (!resumed) return;
                if (widgetPlayback) chrome.grid.tools.inputs.playback(json);
                if (!desktopPlayback || engine == null || !engine.needs(LIVE)) return;
                try {
                    JSONObject sample = new JSONObject(json);
                    String next = sample.optString("status");
                    if (!next.equals(state)) { state = next; update(); }
                    musicLevel = (float)sample.optDouble("level", 0);
                    engine.music(LIVE, json);
                } catch (JSONException ignored) { /* only native samples */ }
            });
            spectrum.start();
        }
    }

    // One clock across all demo features, never mixed with opted-in live data.
    private void sampleDemo() {
        if (!resumed || engine == null || !engine.needs(DEMO)) return;
        long now=SystemClock.uptimeMillis();
        if (!desktopPlayback) musicLevel=.12f+demoBeat(now)*.88f;
        engine.music(DEMO,demoFrame(now));
    }

    private static float demoBeat(long now) {
        double t = now * 112.0 / 60000.0;
        return (float)Math.exp(-6 * (t - Math.floor(t)));
    }

    static String demoFrame(long now) {
        double t = now * 112.0 / 60000.0;
        float beat = demoBeat(now);
        float bass = .12f + beat*.88f;
        float mid = .32f + .21f*(float)Math.sin(t*3.14);
        float high = .27f + .23f*(float)Math.cos(t*12.57);
        return "{\"status\":\"demo\",\"beat\":"+beat+",\"level\":"+(.3f+bass*.63f)
                +",\"bass\":"+bass+",\"mid\":"+mid+",\"treble\":"+high+"}";
    }

    void gridChanged() {
        cancelTap();
        if (preview && source!=null && (DesktopTask.usesPager(source) || DesktopTask.usesPageTransform(source)
                || DesktopTask.usesLivePage(source))) update();
        if (engine != null) engine.gesture("page", -1, 0, 0);
    }

    void immersive(boolean value) { chrome.immersive(value); }

    void iconGesture(String type, int index) {
        if ("empty".equals(type)) { iconTap(-1, null); return; }
        if (engine != null) engine.gesture(type, index, lastX, lastY);
    }

    boolean customHold(int index) {
        if (engine == null || !engine.customHold(index) || !swipe || many) return false;
        held = true;
        cancelTap();
        engine.gesture("hold", index, lastX, lastY);
        return true;
    }

    private void cancelTap() {
        if (pendingTap != null) chrome.root.removeCallbacks(pendingTap);
        pendingTap = null;
        doubleCandidate = false;
    }

    void layoutEditor() {
        startActivity(new Intent(this, HomeImportActivity.class)
                .addFlags(preview ? 0 : Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    void blankHold() { desktopAction(chrome.grid.binding(0, HomeLayout.Action.MANAGE)); }

    void pickWidget() {
        HomeWork.choose(this,chrome.grid);
    }

    void revealWork(String key) {
        chrome.inherited(true);
        chrome.grid.reveal(key);
    }

    void pickAndroidWidget() {
        // A NEW_TASK launch may simply bring a previous editor (or another app page)
        // to the front without delivering the picker request.
        Intent editor = new Intent(this, HomeImportActivity.class).putExtra("pickWidget",true)
                .putExtra("widgetPage", chrome.grid.pageIndex());
        if (!chrome.grid.inherited()) editor.putExtra("defaultCols", chrome.grid.columns())
                .putExtra("defaultRows", chrome.grid.rows());
        startActivity(editor);
    }

    boolean handleSearchHold() {
        if (engine==null || !engine.searchHold()) return false;
        engine.gesture("searchHold",-1,lastX,lastY);
        return true;
    }

    void desktopAction(HomeLayout.Action action) {
        switch (action) {
            case FEED -> chrome.grid.tools.shortcuts();
            case EDIT -> layoutEditor();
            case MANAGE -> manage();
            case DRAWER -> chrome.grid.drawer();
            case SEARCH -> chrome.grid.search();
            case TERMINAL -> terminal();
            case CHAT -> startActivity(new Intent(this, ChatActivity.class)
                    .addFlags(preview ? 0 : Intent.FLAG_ACTIVITY_NEW_TASK));
            case FIRST -> chrome.grid.firstPage();
            case NONE -> { }
        }
    }

    void iconTap(int index, Runnable launch) {
        if (!resumed || many || held || chrome.grid.paging() || (engine != null && engine.overlay())) return;
        boolean scripted = engine != null && engine.customDoubleTap(index);
        HomeLayout.Action blank = chrome.grid.binding(3, HomeLayout.Action.NONE);
        if (!scripted && (index >= 0 || blank == HomeLayout.Action.NONE)) {
            if (engine != null) engine.gesture(index < 0 ? "empty" : "tap", index, lastX, lastY);
            if (launch != null) launch.run();
            return;
        }
        if (doubleCandidate && tapIndex == index) {
            cancelTap();
            if (scripted) engine.gesture("doubleTap", index, lastX, lastY);
            else desktopAction(blank);
            return;
        }
        cancelTap();
        tapX = lastX;
        tapY = lastY;
        tapIndex = index;
        pendingTap = () -> {
            pendingTap = null;
            if (!resumed || !hasWindowFocus() || engine == null || engine.overlay() || chrome.grid.paging()) return;
            engine.gesture(index < 0 ? "empty" : "tap", index, tapX, tapY);
            if (launch != null) launch.run();
        };
        chrome.root.postDelayed(pendingTap, android.view.ViewConfiguration.getDoubleTapTimeout());
    }

    // Closed action vocabulary. A scene cannot construct an Intent or choose an arbitrary package.
    void sceneAction(String action, View target) {
        if (!resumed || holding || engine == null || isFinishing()) return;
        switch (action) {
            case "manage" -> manage();
            case "drawer" -> chrome.grid.drawer();
            case "search" -> chrome.grid.search();
            case "shortcuts" -> chrome.grid.tools.shortcuts();
            case "terminal" -> terminal();
            case "chat" -> startActivity(new Intent(this, ChatActivity.class)
                    .addFlags(preview ? 0 : Intent.FLAG_ACTIVITY_NEW_TASK));
            case "next" -> chrome.grid.move(chrome.grid.pageIndex() + 1);
            case "previous" -> chrome.grid.move(chrome.grid.pageIndex() - 1);
            case "home" -> chrome.grid.move(0);
            case "app", "open" -> chrome.grid.sceneAction(target, action.equals("open"));
        }
    }

    private void finishTurn(boolean cancel) {
        if (turning) chrome.grid.finishPageDrag(cancel);
        turning = false;
    }

    private void cancelHold() {
        if (holding) chrome.root.removeCallbacks(recover);
        holding = false;
    }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (chrome!=null) chrome.grid.tools.inputs.focus(focused && resumed);
        if (!focused) {
            if (chrome != null) chrome.grid.cancelArrange();
            cancelHold();
            cancelTap();
            finishTurn(true);
            if (swipe && engine != null) {
                engine.clearInput();
                engine.gesture("cancel", pressed, lastX, lastY);
            }
            swipe = false;
        }
    }

    // Always native, including when a program captures dragging or is waiting on its renderer.
    private void recoverDesktop() {
        if (!holding || !resumed || !hasWindowFocus()) return;
        holding = false;
        chrome.root.performHapticFeedback(android.view.HapticFeedbackConstants.LONG_PRESS);
        if (!preview) DesktopTask.pauseAll(this);
        else if (!paused) toggle();
        manage();
    }

    private void cancelTarget(MotionEvent event) {
        MotionEvent cancel = MotionEvent.obtain(event);
        cancel.setAction(MotionEvent.ACTION_CANCEL);
        super.dispatchTouchEvent(cancel);
        cancel.recycle();
    }

    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        if (chrome == null || !resumed) return super.dispatchTouchEvent(event);
        chrome.canvas.getLocationOnScreen(origin);
        lastX = (event.getRawX() - origin[0]) / density;
        lastY = (event.getRawY() - origin[1]) / density;
        int action = event.getActionMasked(), count = event.getPointerCount();
        if (action == MotionEvent.ACTION_DOWN) {
            cancelHold();
            finishTurn(true);
            boolean second = pendingTap != null && Math.hypot(lastX - tapX, lastY - tapY) < 48;
            cancelTap();
            doubleCandidate = second;
            downX = lastX; downY = lastY;
            chrome.grid.getLocationOnScreen(origin);
            float x = event.getRawX() - origin[0], y = event.getRawY() - origin[1];
            swipe = x >= 0 && x < chrome.grid.getWidth() && y >= 0 && y < chrome.grid.contentHeight();
            overlayStroke = engine != null && engine.overlay() && y >= 0 && y < chrome.grid.getHeight();
            // A native search/widget touch belongs exclusively to the control. Never send
            // RemoteViews input to a program, even if that program captures the icon grid.
            if (!overlayStroke && chrome.grid.nativeArea(x,y)) swipe = false;
            pressed = swipe && !overlayStroke ? chrome.grid.hit(x, y) : -1;
            held = moved = many = false;
            maxFingers = 1;
        }
        maxFingers = Math.max(count, maxFingers);
        if (action == MotionEvent.ACTION_POINTER_DOWN && !many && count == 2) {
            // Recovery is native and runs even when the renderer is unresponsive or in a menu.
            cancelTap();
            cancelTarget(event);
            many = true;
            multiCapture = engine != null && engine.customMulti();
            firstX = event.getX(0); secondX = event.getX(1);
            firstY = event.getY(0); secondY = event.getY(1);
            holding = true;
            chrome.root.postDelayed(recover, 1200);
        } else if (holding && (count != 2 || action != MotionEvent.ACTION_MOVE
                || Math.hypot(event.getX(0)-firstX, event.getY(0)-firstY) > 14*density
                || Math.hypot(event.getX(1)-secondX, event.getY(1)-secondY) > 14*density)) {
            cancelHold();
        }
        if (action == MotionEvent.ACTION_CANCEL || count > 2) finishTurn(true);
        if (!many && chrome.grid.arranging() && action != MotionEvent.ACTION_DOWN) {
            if (swipe) endStroke();
            return super.dispatchTouchEvent(event);
        }
        if (swipe) {
            float dx = lastX - downX, dy = lastY - downY;
            if (Math.hypot(dx,dy) > 10) moved = true;
            boolean up = action == MotionEvent.ACTION_UP;
            if (!many && up && !held && !overlayStroke && !chrome.grid.captures() && !chrome.grid.arranging()
                    && chrome.grid.pageIndex()==0 && !chrome.grid.singlePageDemo() && dx>96 && dx>Math.abs(dy)*1.5f) {
                HomeLayout.Action first = chrome.grid.binding(5,HomeLayout.Action.NONE);
                if (first != HomeLayout.Action.NONE) {
                    cancelTarget(event);
                    endStroke();
                    desktopAction(first);
                    return true;
                }
            }
            if (many && count == 2 && maxFingers == 2 &&
                    (action == MotionEvent.ACTION_MOVE || action == MotionEvent.ACTION_POINTER_UP)) {
                if (twoFingers(event)) return true;
            }
            if (!many && up && !held && !overlayStroke && !chrome.grid.captures() && !chrome.grid.arranging()
                    && Math.abs(dy) > 80 && Math.abs(dy) > Math.abs(dx)*1.4f) {
                HomeLayout.Action vertical = dy < 0 ? chrome.grid.binding(1, HomeLayout.Action.DRAWER)
                        : chrome.grid.binding(2, HomeLayout.Action.NONE);
                if (vertical != HomeLayout.Action.NONE) {
                    cancelTarget(event);
                    endStroke();
                    desktopAction(vertical);
                    return true;
                }
            }
            if (engine != null) {
                forwardTouches(event);
                if (action != MotionEvent.ACTION_MOVE || !many || count != 2 || !multiCapture) {
                    String type = switch (action) {
                        case MotionEvent.ACTION_DOWN -> "down";
                        case MotionEvent.ACTION_UP -> "up";
                        case MotionEvent.ACTION_CANCEL -> "cancel";
                        default -> "move";
                    };
                    engine.gesture(type, pressed, lastX, lastY, dx, dy, maxFingers, 1, 0);
                }
                if (up && !many && !held) {
                    if (overlayStroke && !moved) engine.gesture("empty", -1, lastX, lastY);
                    else if (chrome.grid.captures() && Math.hypot(dx,dy) >= 42)
                        engine.gesture("swipe", pressed, lastX, lastY, dx, dy, 1, 1, 0);
                }
            }
            if (up || action == MotionEvent.ACTION_CANCEL) swipe = false;
            if (held && !many) {
                if (up || action == MotionEvent.ACTION_MOVE) cancelTarget(event);
                return true;
            }
        }
        if (many || overlayStroke) return true;
        return super.dispatchTouchEvent(event);
    }

    private void endStroke() {
        swipe = false;
        if (engine != null) {
            engine.touches("[]");
            engine.gesture("cancel", pressed, lastX, lastY);
        }
    }

    private boolean twoFingers(MotionEvent e) {
        float x1 = e.getX(0), x2 = e.getX(1), y1 = e.getY(0), y2 = e.getY(1);
        float a = x1-firstX, b = x2-secondX, v = y1-firstY, w = y2-secondY;
        float dx = (a+b)*.5f, dy = (v+w)*.5f;
        boolean done = e.getActionMasked() == MotionEvent.ACTION_POINTER_UP;
        if (multiCapture) {
            if (engine == null) return false;
            float distance = (float)Math.hypot(secondX-firstX, secondY-firstY);
            float ratio = (float)Math.hypot(x2-x1,y2-y1) / Math.max(density,distance);
            double angle = Math.atan2(y2-y1,x2-x1) - Math.atan2(secondY-firstY,secondX-firstX);
            float rotation = (float)Math.toDegrees(Math.atan2(Math.sin(angle),Math.cos(angle)));
            String type = Math.abs(rotation) > 90*Math.abs(1-ratio) ? "rotate" : "pinch";
            if (done && Math.hypot(dx,dy) >= 42*density && a*b+v*w > 0) type = "swipe";
            if (!done || "swipe".equals(type))
                engine.gesture(type, pressed, lastX+(x2-x1)/density*.5f, lastY+(y2-y1)/density*.5f,
                        dx/density, dy/density, 2, ratio, rotation);
            return false;
        }
        if (done && !turning && !overlayStroke && chrome.grid.inherited()) {
            double apart = Math.hypot(secondX-firstX, secondY-firstY);
            if (apart - Math.hypot(x2-x1,y2-y1) > Math.max(40*density, apart*.25)) {
                endStroke();
                desktopAction(chrome.grid.binding(4, HomeLayout.Action.NONE));
                return true;
            }
        }
        boolean horizontal = a*b > 0 && Math.min(Math.abs(a),Math.abs(b)) > 10*density
                && Math.abs(a) > Math.abs(v)*1.3f && Math.abs(b) > Math.abs(w)*1.3f;
        if (turning || horizontal) {
            turning = true;
            chrome.grid.dragPage(dx);
            if (done) { finishTurn(false); endStroke(); return true; }
        } else if (done && Math.min(-v,-w) > density*70 && -v > Math.abs(a)*1.3 && -w > Math.abs(b)*1.3) {
            endStroke();
            chrome.grid.drawer();
            return true;
        }
        return false;
    }

    private void forwardTouches(MotionEvent event) {
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_CANCEL || action == MotionEvent.ACTION_UP) {
            engine.touches("[]");
            return;
        }
        points.setLength(0);
        points.append('[');
        for (int i=0; i<Math.min(event.getPointerCount(),10); i++) {
            if (action == MotionEvent.ACTION_POINTER_UP && event.getActionIndex()==i) continue;
            if (points.length()>1) points.append(',');
            points.append("{\"id\":").append(event.getPointerId(i))
                    .append(",\"x\":").append(lastX+(event.getX(i)-event.getX())/density)
                    .append(",\"y\":").append(lastY+(event.getY(i)-event.getY())/density).append('}');
        }
        engine.touches(points.append(']').toString());
    }

    void terminal() {
        Intent open = new Intent(this, TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP);
        if (!preview) open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(open);
    }

    private void configure(String next, boolean gravity) {
        mode = next;
        tilt = gravity;
        if (preview) restart();
    }

    void pickMusic() {
        if (!issue.isEmpty()) { showIssue(); return; }
        if (source == null) { DesktopTask.open(this); return; }
        if (paused) { toggle(); return; }
        if (full || !DesktopAccess.usesMusic(source)) { manage(); return; }
        new Prompt.Builder(this).setTitle("律动来源")
                .setSingleChoiceItems(new String[]{"跟随手机播放的音乐", "演示节拍 · 无需权限", "关闭音乐数据"},
                        LIVE.equals(mode) ? 0 : DEMO.equals(mode) ? 1 : 2, (d, i) -> {
                            d.dismiss();
                            if (i != 0) { configure(i == 1 ? DEMO : OFF, tilt); return; }
                            new Prompt.Builder(this).setTitle("跟随播放节奏？")
                                    .setMessage("需要系统录音权限。只在伊布桌面或预览位于前台时分析播放频谱。程序只接收强度与节拍，不打开麦克风，不保存音频。部分播放器可能没有信号。")
                                    .setNegativeButton("取消", null).setPositiveButton("开启", (dialog,w) -> {
                                        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED)
                                            configure(LIVE, tilt);
                                        else requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, MUSIC);
                                    }).show();
                        }).setNegativeButton("取消",null).show();
    }

    @Override public void onRequestPermissionsResult(int request, String[] names, int[] results) {
        super.onRequestPermissionsResult(request,names,results);
        if (request==HomeInputs.PERMISSIONS && chrome!=null) {
            chrome.grid.tools.inputs.permissionResult();
            return;
        }
        if (request != MUSIC) return;
        if (results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) {
            configure(LIVE, tilt);
            if (confirmAfterMusic && preview) {
                if (resumed) primary();
                else getIntent().putExtra("confirmApply", true);
            }
        } else toast("未开启音乐联动，可以选择演示节拍");
        confirmAfterMusic = false;
    }

    private void access(boolean confirm) {
        boolean hadArt = DesktopTask.art(this, source);
        DesktopAccess.show(this, source, tilt, paused ? null : mode, next -> {
            if (!resumed) return;
            if (LIVE.equals(next) && checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                confirmAfterMusic = confirm;
                requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, MUSIC);
                return;
            }
            if (next != null && !next.equals(mode)) configure(next, tilt);
            // SynthBus propagates sound permission changes to live guests itself.
            else if (mask != DesktopSensors.selected(this, source, tilt) || hadArt != DesktopTask.art(this, source))
                restart();
            if (confirm) primary();
        });
    }

    void manage() {
        if (isFinishing() || !resumed || (menu != null && menu.isShowing())) return;
        String name = source == null ? "伊布桌面" : CodeBook.title(source) + (paused ? " · 已暂停" : "");
        LauncherPanel panel = new LauncherPanel(this, name, chrome.grid.pageIndex(), chrome.grid.pages());
        panel.main("我的桌面", R.drawable.home_house, () -> DesktopTask.open(this));
        panel.main(chrome.grid.inherited() ? "布局与手势" : "继承原桌面", R.drawable.home_tune, this::layoutEditor);
        panel.tool("小组件", R.drawable.home_desktop, this::pickWidget);
        if (chrome.grid.hasSearch()) panel.tool("AI 搜索框", R.drawable.home_ai, () -> chrome.grid.tools.extend("桌面搜索框"));
        panel.tool("所有应用", R.drawable.home_search, chrome.grid::drawer);
        panel.tool("伊布终端", R.drawable.home_terminal, this::terminal);
        panel.tool("示例与作品", R.drawable.home_folder, () -> DesktopTask.samples(this));
        panel.tool("高级设置", R.drawable.home_settings, this::advanced);
        if (source != null) {
            if (!issue.isEmpty()) panel.action("查看运行错误", this::showIssue);
            if (!shaderWarning.isEmpty()) panel.action("查看着色器提示", () ->
                    new Prompt.Builder(this).setTitle("部分着色器未启用").setMessage(shaderWarning)
                            .setNegativeButton("关闭",null).setPositiveButton("查看源码",(d,w)->edit(true))
                            .setNeutralButton("让 AI 修改",(d,w)->edit(false)).show());
            panel.action("作品权限", () -> access(false));
            if (!paused && DesktopAccess.usesMusic(source)) {
                panel.action("跟随音乐 · " + (LIVE.equals(mode) ? "手机播放" : DEMO.equals(mode) ? "演示节拍" : "关闭"), this::pickMusic);
            }
            panel.action("让 AI 修改", () -> edit(false));
        }
        if (!preview && running > 0) panel.action("暂停全部桌面功能", () -> DesktopTask.pauseAll(this));
        if (preview) {
            panel.action(paused ? "继续预览" : "暂停预览", this::toggle);
            panel.action("退出预览", this::finish);
        } else panel.action("切换系统桌面", () -> DesktopTask.settings(this));
        menu = panel.show();
    }

    private boolean wallpaperTouch() {
        return getSharedPreferences("home_workspace",MODE_PRIVATE).getBoolean("wallpaper_touch",true);
    }

    // This belongs to the launcher window, not to the selected wallpaper or
    // the embedded works. Apply before the next pointer stream starts.
    private void applyWallpaperTouch(boolean enabled) {
        if (Build.VERSION.SDK_INT < 34) return;
        android.view.WindowManager.LayoutParams attrs=getWindow().getAttributes();
        if (attrs.areWallpaperTouchEventsEnabled()==enabled) return;
        attrs.setWallpaperTouchEventsEnabled(enabled);
        getWindow().setAttributes(attrs);
    }

    private void advanced() {
        java.util.LinkedHashMap<String,Runnable> items = new java.util.LinkedHashMap<>();
        if (engine!=null) items.put("渲染与画质",()->{
            String info=engine==null ? "" : engine.graphicsInfo();
            new Prompt.Builder(this).setTitle("渲染与画质")
                    .setMessage((info.isEmpty() ? "暂无运行中的桌面作品" : info)
                            +"\n\n百分比是当前画质档位。系统会根据绘制速度、温度和省电状态自动调整特效细节，保留原生图标和文字清晰度。")
                    .setPositiveButton("知道了",null).show();
        });
        items.put("性能实测",()->performance.start(this,source==null ? null : draft->edit(false,draft)));
        if (source != null) {
            items.put("查看或编辑源码", () -> edit(true));
            items.put("声音与总音量", () -> SynthControls.show(this, source));
            if (replaceId == null && DesktopTask.find(this, id) == null) {
                items.put(layer ? "改为基础场景预览" : "改为叠加功能预览", () -> {
                    layer = !layer;
                    restart();
                });
            }
        }
        items.put("到终端添加功能", () -> {
            Intent intent = CodeStudioActivity.desktop(this, false);
            if (!preview) intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            startActivity(intent);
        });
        if (Build.VERSION.SDK_INT>=34) {
            boolean enabled=wallpaperTouch();
            items.put(enabled ? "关闭壁纸跟手" : "开启壁纸跟手", () -> {
                getSharedPreferences("home_workspace",MODE_PRIVATE).edit().putBoolean("wallpaper_touch",!enabled).apply();
                applyWallpaperTouch(!enabled);
                toast(enabled ? "已关闭壁纸跟手，桌面小组件仍可互动" : "已开启壁纸跟手");
            });
        }
        items.put("系统默认桌面设置", () -> DesktopTask.settings(this));
        menu = actions("高级设置", items).show();
    }

    private Prompt.Builder actions(String title, java.util.LinkedHashMap<String,Runnable> items) {
        return new Prompt.Builder(this).setTitle(title)
                .setItems(items.keySet().toArray(new String[0]), (d, i) ->
                        new java.util.ArrayList<>(items.values()).get(i).run())
                .setNegativeButton("关闭",null);
    }

    private void edit(boolean editor) {
        edit(editor,null);
    }

    private void edit(boolean editor,String optimization) {
        String details = editor ? "" : issue.isEmpty() ? shaderWarning : issue;
        if (optimization!=null) details="";
        Intent intent = id == null ? CodeStudioActivity.input(this, source)
                .putExtra(TerminalCompose.PARENT,getIntent().getStringExtra(TerminalCompose.PARENT))
                .putExtra("revise", !editor).putExtra("error", details)
                : CodeStudioActivity.edit(this,id,details);
        if (editor) intent.putExtra("editor", true);
        if (optimization!=null) intent.putExtra(WorkPerformance.OPTIMIZE,optimization);
        if (!preview) intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        startActivity(intent);
    }

    private void showIssue() {
        new Prompt.Builder(this).setTitle("桌面程序已暂停").setMessage(issue)
                .setNegativeButton("关闭", null).setPositiveButton("查看源码", (d, w) -> edit(true))
                .setNeutralButton("重试", (d, w) -> toggle()).show();
    }

    private void toggle() {
        paused = !paused;
        issue = "";
        restart();
    }

    void primary() {
        if (!issue.isEmpty()) { showIssue(); return; }
        if (paused) { toggle(); return; }
        if (!preview) { manage(); return; }
        boolean current = isHome(this);
        if (combined) {
            if (current) showHome();
            else DesktopTask.settings(this);
            return;
        }
        if (full) {
            toast(capacityMessage(this));
            DesktopTask.open(this);
            return;
        }
        DesktopTask previous = layer ? DesktopTask.find(this, replaceId == null ? id : replaceId) : DesktopTask.get(this);
        String changes = layer
                ? previous == null ? "叠加到当前桌面，保留基础场景和已有功能。" : "只更新「" + CodeBook.title(previous.source) + "」，保留其他功能和顺序。"
                : previous == null ? "设为基础场景，保留桌面上已添加的功能。"
                : previous.id.equals(id) ? "只更新基础场景设置，保留已有功能。"
                : "将替换基础场景「" + CodeBook.title(previous.source) + "」。原作品仍可在「我的作品」找到，其他功能保留。";
        String details = (mask != 0 ? "\n传感器 · " + DesktopSensors.summary(mask) : "")
                + (SynthBus.uses(source) && SynthBus.prefs(this).contains(SynthBus.key(source)) ? "\n声音 · 允许本机合成" : "")
                + (LIVE.equals(mode) ? "\n音乐 · 读取播放频谱" : "")
                + (DesktopTask.art(this,source) ? "\n图标自绘 · 单独运行时读取本页应用名和图标" : "");
        ActionSheet confirm = new ActionSheet(this);
        confirm.title((previous != null ? "更新" : layer ? "添加" : "应用") + "「" + CodeBook.title(source) + "」？",
                layer ? "叠加功能" : "基础场景", false);
        confirm.add(confirm.body, confirm.text(changes + details, 15, confirm.ink, false), 10);
        if (!current) confirm.add(confirm.body, confirm.text("仅保存组合可稍后预览。设为主屏后，按 Home 键会进入伊布，原桌面布局保留。",
                14, confirm.muted, false), 12);
        confirm.add(confirm.body, confirm.text("作品可自定义手势和菜单。双指静止按住 1.2 秒可暂停全部桌面程序。",
                14, confirm.muted, false), 12);
        android.widget.LinearLayout choices = confirm.row();
        choices.addView(confirm.button("取消", false, confirm::dismiss), confirm.flex(0));
        choices.addView(confirm.button(current ? "作品权限" : "仅保存组合", false, () -> {
            confirm.dismiss();
            if (current) access(true);
            else activate(false);
        }), confirm.flex(10));
        confirm.add(confirm.body, choices, 16);
        confirm.primary(current ? "确认应用" : "设为主屏", () -> {
            confirm.dismiss();
            activate(true);
        });
        confirm.show();
    }

    private void activate(boolean goHome) {
        try {
            if (id == null) {
                String parent=getIntent().getStringExtra(TerminalCompose.PARENT);
                if (parent==null) parent=replaceId;
                if (parent==null) for (String existing : CodeBook.ids(this))
                    if (source.equals(CodeBook.load(this,existing))) { id = existing; break; }
                if (id == null) id = CodeBook.create(this,source,parent);
            }
            if (!goHome || isHome(this)) {
                DesktopTask.apply(this, id, mode, tilt, layer, replaceId);
                if (goHome) showHome();
                else {
                    toast("组合已保存，可在「伊布终端 → 任务管理」中查看");
                    finish();
                }
                return;
            }
            stage(this, id, mode, tilt, layer, replaceId);
        } catch (IOException | IllegalArgumentException problem) { toast(problem.getMessage()); return; }
        requestingHome = true;
        if (Build.VERSION.SDK_INT >= 29) {
            try {
                RoleManager roles = getSystemService(RoleManager.class);
                if (roles != null && roles.isRoleAvailable(RoleManager.ROLE_HOME)) {
                    startActivityForResult(roles.createRequestRoleIntent(RoleManager.ROLE_HOME), HOME);
                    return;
                }
            } catch (RuntimeException ignored) { /* system settings below */ }
        }
        DesktopTask.settings(this);
    }

    private void showHome() {
        startActivity(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED));
        finish();
    }

    private void toast(String message) { Toast.makeText(this,message,Toast.LENGTH_LONG).show(); }
}
