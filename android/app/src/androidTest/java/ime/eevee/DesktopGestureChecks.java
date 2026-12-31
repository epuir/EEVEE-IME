package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.SystemClock;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;

import java.util.concurrent.atomic.AtomicReference;

/** Real native touch dispatch in the private preview. Never set a home app or request access. */
final class DesktopGestureChecks {
    private static final String SOURCE = """
            <!doctype html><html><head><meta name="eevee-desktop"><title>手势验证</title></head>
            <body><script>
            let overlay=false, turn=0;
            ee.onDesktop(f=>{
                const g=f.gesture;
                if(g && g.type==='hold') overlay=true;
                if(g && (g.type==='back'||g.type==='empty')) overlay=false;
                if(g && g.type==='doubleTap') turn=17;
                if(g && g.type==='swipe' && g.dx<0 && g.fingers===1) turn=27;
                if(g && g.type==='pinch' && g.scale>1.5) turn=37;
                return {scene:f.icons.map(a=>[a.x,a.y,turn,1]),controls:{hold:true,doubleTap:true,
                    swipe:true,multi:true,overlay},interact:true,immersive:true,action:g?'':'manage'};
            });</script></body></html>
            """;

    private static LauncherGrid grid(View v) {
        if (v instanceof LauncherGrid found) return found;
        if (v instanceof ViewGroup group) for (int i=0; i<group.getChildCount(); i++) {
            LauncherGrid child = grid(group.getChildAt(i));
            if (child != null) return child;
        }
        return null;
    }

    static void run(Instrumentation test) {
        DesktopPreviewActivity ui = (DesktopPreviewActivity)test.startActivitySync(
                DesktopPreviewActivity.preview(test.getTargetContext(), SOURCE).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            long deadline = SystemClock.uptimeMillis() + 8000;
            AtomicReference<LauncherGrid> ready = new AtomicReference<>();
            do {
                test.runOnMainSync(() -> {
                    LauncherGrid grid = grid(ui.getWindow().getDecorView());
                    if (grid != null && grid.captures() && !grid.icons().isEmpty() && ui.hasWindowFocus())
                        ready.set(grid);
                });
                if (ready.get() == null) SystemClock.sleep(50);
            } while (ready.get() == null && SystemClock.uptimeMillis() < deadline);
            LauncherGrid page = ready.get();
            if (page == null) throw new AssertionError("Preview did not capture gestures");
            for (int i=0; i<2; i++) {
                long time = SystemClock.uptimeMillis();
                test.runOnMainSync(() -> {
                    send(ui,time, MotionEvent.ACTION_DOWN,1,false);
                    send(ui,time, MotionEvent.ACTION_UP,1,false);
                });
                SystemClock.sleep(55);
            }
            await(test, () -> page.icons().get(0).getRotation()==17, "double tap");
            long drag = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                send(ui,drag,MotionEvent.ACTION_DOWN,1,false);
                send(ui,drag,MotionEvent.ACTION_MOVE,1,true);
                send(ui,drag,MotionEvent.ACTION_UP,1,true);
            });
            await(test, () -> page.icons().get(0).getRotation()==27, "script swipe");
            showMenu(test, ui, page);
            test.runOnMainSync(ui::onBackPressed);
            await(test, () -> page.getAlpha()==1, "back from script menu");
            for (boolean pinch : new boolean[]{true, false}) {
                if (!pinch) showMenu(test, ui, page);
                long time = SystemClock.uptimeMillis();
                test.runOnMainSync(() -> {
                    send(ui, time, MotionEvent.ACTION_DOWN, 1, false);
                    send(ui, time, MotionEvent.ACTION_POINTER_DOWN | 256, 2, false);
                    if (pinch) send(ui, time, MotionEvent.ACTION_MOVE, 2, true);
                });
                SystemClock.sleep(1450);
                test.runOnMainSync(() -> {
                    if (pinch && page.icons().get(0).getRotation() != 37)
                        throw new AssertionError("Pinch not delivered to script");
                    if (!pinch && page.getAlpha() != 1) throw new AssertionError("Menu obscured recovery");
                    send(ui, time, MotionEvent.ACTION_POINTER_UP | 256, 2, pinch);
                    send(ui, time, MotionEvent.ACTION_UP, 1, pinch);
                    if (pinch != page.captures() || pinch && !ui.hasWindowFocus())
                        throw new AssertionError(pinch ? "Pinch interrupted preview" : "Native pause did not release gestures");
                });
                // Grid recovery is synchronous. Android transfers focus to the dialog after drawing it.
                if (!pinch) await(test, () -> !ui.hasWindowFocus() && !page.captures() && page.getAlpha()==1,
                        "native recovery menu did not take focus");
            }
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void await(Instrumentation test, java.util.function.BooleanSupplier ready, String label) {
        java.util.concurrent.atomic.AtomicBoolean done = new java.util.concurrent.atomic.AtomicBoolean();
        for (int i=0; i<70; i++) {
            test.runOnMainSync(() -> done.set(ready.getAsBoolean()));
            if (done.get()) return;
            SystemClock.sleep(40);
        }
        throw new AssertionError("Desktop input: " + label);
    }

    private static void showMenu(Instrumentation test, DesktopPreviewActivity ui, LauncherGrid page) {
        long time = SystemClock.uptimeMillis();
        test.runOnMainSync(() -> send(ui,time,MotionEvent.ACTION_DOWN,1,false));
        await(test, () -> page.getAlpha()==0 && ui.hasWindowFocus(), "custom hold");
        test.runOnMainSync(() -> send(ui,time,MotionEvent.ACTION_UP,1,false));
    }

    private static void send(DesktopPreviewActivity ui, long start, int action, int count, boolean moved) {
        View root = ui.getWindow().getDecorView();
        // A saved widget may occupy the old 40%/40% test point. Its input is
        // intentionally private. Exercise the desktop program on a grid row.
        LauncherGrid page=grid(root);
        int[] offset=new int[2];
        page.getLocationInWindow(offset);
        float startX=root.getWidth()*.4f-offset[0], y=root.getHeight()*.4f;
        if (page.nativeArea(startX,y-offset[1])) {
            View icon=page.icons().get(0);
            y=offset[1]+icon.getTop()+icon.getHeight()*.5f;
            for (View candidate : page.icons()) {
                float middle=candidate.getTop()+candidate.getHeight()*.5f;
                if (!page.nativeArea(startX,middle)) { y=offset[1]+middle; break; }
            }
        }
        MotionEvent.PointerProperties[] props = new MotionEvent.PointerProperties[count];
        MotionEvent.PointerCoords[] coords = new MotionEvent.PointerCoords[count];
        for (int i=0; i<count; i++) {
            props[i] = new MotionEvent.PointerProperties();
            props[i].id = i;
            props[i].toolType = MotionEvent.TOOL_TYPE_FINGER;
            coords[i] = new MotionEvent.PointerCoords();
            coords[i].x = root.getWidth() * (.5f + (moved ? .3f : .1f) * (i==0 ? -1 : 1));
            coords[i].y = y;
            coords[i].pressure = 1;
        }
        MotionEvent event = MotionEvent.obtain(start, SystemClock.uptimeMillis(), action, count,
                props, coords, 0, 0, 1, 1, 0, 0, InputDevice.SOURCE_TOUCHSCREEN, 0);
        try { ui.dispatchTouchEvent(event); }
        finally { event.recycle(); }
    }
}
