package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.View;
import android.view.MotionEvent;
import android.webkit.WebView;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;

import java.util.ArrayList;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;

import ime.eevee.TaskBook.Entry;

/** Opt-in checks on a test device. No AI, screen sharing or changes to installed wallpaper. */
final class CreativeUiChecks {
    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError(what);
    }

    static void run(Instrumentation test) throws Exception {
        TerminalActivity terminal = (TerminalActivity) test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        FrameLayout host = new FrameLayout(terminal);
        try {
            test.waitForIdleSync();
            test.runOnMainSync(() -> SignalChoiceChecks.run(terminal));
            intercept(test, terminal, "打开下载文件夹", Intent.ACTION_OPEN_DOCUMENT);
            intercept(test, terminal, "打开设置", Intent.ACTION_MAIN);
            test.runOnMainSync(() -> terminal.setContentView(host));
            for (CreativeExample example : CreativeExample.values()) {
                Entry sample = example.open(terminal);
                render(test, host, sample, false, null);
            }
            Entry interactive = TaskBook.creative(CreativeProgram.parse("""
                    function draw(f){
                      if(typeof document!=='undefined' || typeof fetch!=='undefined' ||
                         typeof XMLHttpRequest!=='undefined' || typeof Worker!=='undefined' ||
                         typeof indexedDB!=='undefined' || typeof postMessage!=='undefined' ||
                         typeof WebSocket!=='undefined') throw Error("unexpected API");
                      if(f.tap && f.down && f.x < f.w/2 && f.wind===0.5) throw Error("touch-ok");
                      f.ctx.fillRect(0,0,20,20);
                    }
                    """));
            render(test, host, interactive, true, "touch-ok");
            render(test, host, TaskBook.creative(CreativeProgram.parse(
                    "function draw(f){ if(f.t>.09){while(true){}} }")), false, "绘制超时");
            render(test, host, TaskBook.creative(CreativeProgram.parse(
                    "function draw(f){ throw Error('安全退出'); } // </script>")), false, "安全退出");
            wallpaper(test, terminal);
        } finally { test.runOnMainSync(terminal::finish); }
        continuousPlay(test);
    }

    /** A single gesture has a corner in the coalesced motion history. Fullscreen must keep the same world. */
    private static void continuousPlay(Instrumentation test) throws Exception {
        Entry task = TaskBook.creative(CreativeProgram.parse("""
                let scene = 0, corners = [], tilted = false;
                function draw(f) {
                  if (f.tiltAvailable && f.tiltX === 0.65 && f.lux === 220 && f.near === true &&
                      f.gyroZ === -0.4 && f.lightAvailable && !f.micAvailable && f.bass === 0) tilted = true;
                  for (const p of f.stroke) {
                    corners.push(p.phase + Math.round(10*p.x/f.w));
                    if (p.phase === 'end') {
                      if (corners.join(',') !== 'start1,move4,move6,end9') throw Error(corners.join(','));
                      scene = 1;
                    }
                  }
                  if (scene === 1 && f.h > f.w) scene = 2;
                  if (scene === 2 && f.w > f.h) throw Error(tilted ? 'round-preserved' : 'lost-tilt');
                }
                """));
        Intent intent = new Intent(test.getTargetContext(), TaskDetailActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("task", task.encode());
        TaskDetailActivity ui = (TaskDetailActivity)test.startActivitySync(intent);
        AtomicReference<CreativeView> ref = new AtomicReference<>();
        try {
            test.runOnMainSync(() -> {
                for (int i = 0; i < ui.page.getChildCount(); i++) {
                    if (ui.page.getChildAt(i) instanceof FrameLayout slot
                            && slot.getChildAt(0) instanceof CreativeView view) ref.set(view);
                }
            });
            CreativeView view = ref.get();
            check(view != null, "task preview mounted");
            await(test, () -> view.ready() && view.getWidth() > view.getHeight(), "landscape preview");
            test.runOnMainSync(() -> {
                view.enableSensors(java.util.Collections.emptySet());
                view.reading(Signal.TILT, .65f, 0f);
                view.reading(Signal.LIGHT, 220f);
                view.reading(Signal.NEAR, 1f);
                view.reading(Signal.GYRO, 0, 0, -.4f);
                long now = SystemClock.uptimeMillis();
                float w = view.getWidth(), h = view.getHeight();
                for (int action : new int[]{MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP}) {
                    float x = action == MotionEvent.ACTION_DOWN ? .1f : action == MotionEvent.ACTION_MOVE ? .4f : .9f;
                    MotionEvent e = MotionEvent.obtain(now, now + (int)(x*100), action, w*x, h*x, 0);
                    if (action == MotionEvent.ACTION_MOVE) e.addBatch(now + 60, w*.6f, h*.2f, 1f, 1f, 0);
                    view.dispatchTouchEvent(e);
                    e.recycle();
                }
            });
            SystemClock.sleep(250);
            test.runOnMainSync(() -> click(ui.page, "全屏"));
            await(test, () -> view.getWidth() < view.getHeight() && view.isShown(), "enter fullscreen");
            SystemClock.sleep(550);
            test.runOnMainSync(() -> click(view.getRootView(), "收起"));
            await(test, () -> view.error() != null, "resume game");
            check("round-preserved".equals(view.error()), "stroke / resize " + view.error());
        } finally { test.runOnMainSync(ui::finish); }
    }

    private static void click(View root, String label) {
        ArrayList<View> matches = new ArrayList<>();
        root.findViewsWithText(matches, label, View.FIND_VIEWS_WITH_TEXT);
        for (View view : matches) if (view instanceof Button b && label.contentEquals(b.getText())) {
            b.performClick();
            return;
        }
    }

    private static void await(Instrumentation test, java.util.function.BooleanSupplier predicate,
                              String description) {
        boolean[] ok = {false};
        for (int i = 0; i < 120; i++) {
            test.runOnMainSync(() -> ok[0] = predicate.getAsBoolean());
            if (ok[0]) return;
            SystemClock.sleep(60);
        }
        throw new AssertionError(description);
    }

    // Stop the external intent at the test boundary instead of opening any installed user app.
    private static void intercept(Instrumentation test, TerminalActivity ui, String command, String action)
            throws Exception {
        IntentFilter filter = new IntentFilter(action);
        filter.addCategory(Intent.CATEGORY_LAUNCHER);
        filter.addCategory(Intent.CATEGORY_OPENABLE);
        if (action.equals(Intent.ACTION_OPEN_DOCUMENT)) filter.addDataType("*/*");
        Instrumentation.ActivityMonitor monitor = test.addMonitor(filter, null, true);
        try {
            test.runOnMainSync(() -> {
                for (View view : ui.page.getFocusables(View.FOCUS_FORWARD)) {
                    if (view instanceof EditText field) field.setText(command);
                }
                ArrayList<View> matches = new ArrayList<>();
                ui.page.findViewsWithText(matches, "打开", View.FIND_VIEWS_WITH_TEXT);
                ui.page.findViewsWithText(matches, "生成", View.FIND_VIEWS_WITH_TEXT);
                for (View view : matches) {
                    if (view instanceof Button b && ("生成".contentEquals(b.getText())
                            || "打开".contentEquals(b.getText()))) { b.performClick(); break; }
                }
            });
            for (int n = 0; n < 40 && monitor.getHits() == 0; n++) SystemClock.sleep(80);
            check(monitor.getHits() == 1, command + " not dispatched");
        } finally { test.removeMonitor(monitor); }
    }

    private static void render(Instrumentation test, FrameLayout host, Entry task, boolean touch,
                               String expected) {
        AtomicReference<CreativeView> holder = new AtomicReference<>();
        test.runOnMainSync(() -> {
            CreativeView view = new CreativeView(host.getContext(), task, false, reason -> {});
            holder.set(view);
            host.addView(view, -1, -1);
        });
        CreativeView view = holder.get();
        boolean[] ready = {false};
        String[] error = {null};
        try {
            for (int i = 0; i < 160; i++) {
                SystemClock.sleep(80);
                test.runOnMainSync(() -> {
                    error[0] = view.error();
                    if (!ready[0] && view.ready()) {
                        ready[0] = true;
                        WebView web = (WebView) view.getChildAt(0);
                        if (web.getSettings().getAllowContentAccess() || web.getSettings().getAllowFileAccess()
                                || !web.getSettings().getBlockNetworkLoads()) error[0] = "Web permissions";
                        if (touch) {
                            view.setPaused(true);
                            view.tune(task.tune(1f, 1f, .5f));
                            view.setPaused(false);
                            view.touch(.2f, .6f, true, true);
                        }
                    }
                });
                if (error[0] != null || (ready[0] && expected == null)) break;
            }
            check(expected == null ? ready[0] && error[0] == null
                    : error[0] != null && error[0].contains(expected), task.title + " expected "
                    + expected + ", got " + error[0]);
        } finally {
            test.runOnMainSync(() -> { view.release(); host.removeView(view); });
        }
    }

    private static void wallpaper(Instrumentation test, TerminalActivity terminal) throws Exception {
        Entry solid = TaskBook.creative(CreativeProgram.parse(
                "function draw(f){ f.ctx.fillStyle='#00ff00'; f.ctx.fillRect(0,0,f.w,f.h); }"));
        CountDownLatch seen = new CountDownLatch(1);
        CreativeWallpaper[] engine = new CreativeWallpaper[1];
        Bitmap result = Bitmap.createBitmap(120, 160, Bitmap.Config.ARGB_8888);
        test.runOnMainSync(() -> {
            engine[0] = new CreativeWallpaper(terminal.getApplicationContext(),
                    new Handler(Looper.getMainLooper()), solid, () -> {
                        if (engine[0].draw(new Canvas(result)) && result.getPixel(60, 80) == 0xff00ff00) seen.countDown();
                    });
            engine[0].start(240, 320);
        });
        try { check(seen.await(10, TimeUnit.SECONDS), "wallpaper produced no color"); }
        finally { test.runOnMainSync(engine[0]::release); }
    }
}
