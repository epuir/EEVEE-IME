package ime.eevee;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.PorterDuff;
import android.os.Binder;
import android.os.IBinder;
import android.os.Process;
import android.os.RemoteException;
import android.os.SystemClock;
import android.view.Surface;

/** Shizuku UserService, never an Android app component. Nothing from an AI task,
 * user script, keyboard or network runs in this process. The host supplies only
 * the visible output surface and monitor geometry, and receives health codes. */
public final class IceRenderer extends IIceTrial.Stub {
    private final int owner;
    private volatile long lastCheck = SystemClock.elapsedRealtime();
    private volatile boolean paused = true, closed;
    private volatile int error;
    private long end;
    private volatile boolean attached;

    public IceRenderer(Context context) {
        owner = context.getApplicationInfo().uid;
        // Also expire when a bind is abandoned before the surface exists.
        new Thread(() -> {
            while (!closed && SystemClock.elapsedRealtime() - lastCheck < 3500) SystemClock.sleep(250);
            System.exit(0);
        }, "Ice deadline").start();
    }

    private static native int prepareIce();
    private static native int positionIce(Matrix transform, int width, int height, int rotation, int left, int top);
    private static native void closeIce();

    @Override public synchronized int attach(Surface display, IBinder lifetime, int width, int height,
                                              int rotation, int left, int top) throws RemoteException {
        if (Process.myUid() != 2000 || Binder.getCallingUid() != owner || attached || closed
                || lifetime == null || display == null || !display.isValid()
                || width <= 0 || height <= 0 || rotation < 0 || rotation > 3) return 1;
        attached = true;
        lifetime.linkToDeath(this::destroy, 0);
        try {
            System.loadLibrary("eeveeice");
            int code = prepareIce();
            if (code != 0) return code;
        } catch (SecurityException | UnsatisfiedLinkError failed) { return 4; }
        lastCheck = SystemClock.elapsedRealtime();
        end = lastCheck + 60000;
        new Thread(() -> paint(display, width, height, rotation, left, top), "Ice canvas").start();
        return 0;
    }

    @Override public int heartbeat(boolean pause) {
        if (Binder.getCallingUid() != owner || closed || !attached) return 1;
        lastCheck = SystemClock.elapsedRealtime();
        paused = pause;
        return error;
    }

    @Override public void destroy() { closed = true; }

    private void paint(Surface surface, int width, int height, int rotation, int left, int top) {
        try {
            // Use the bundled immutable design. No IPC for changing what it draws.
            EffectPainter ice = new EffectPainter(EffectDesigns.example(0).program, true, false);
            ice.waitForPulse();
            ice.resize(320, 320);
            Matrix placement = new Matrix();
            float unit = Math.min(width, height) / 360f;
            boolean pressed = false, cleared = false;
            long previous = 0, fadingUntil = 0;
            while (!closed && surface.isValid()) {
                long now = SystemClock.elapsedRealtime();
                if (now >= end || now - lastCheck > 2200) break;
                int phase = paused ? 0 : positionIce(placement, width, height, rotation, left, top);
                if (phase < 0) { error = 3; break; }
                if (phase != 0) {
                    if (!pressed || phase == 1) {
                        ice.touch(160, 160, true);
                        previous = now;
                    }
                    pressed = true;
                } else if (pressed) {
                    ice.release();
                    pressed = false;
                    fadingUntil = now + 340;
                }
                if (paused) fadingUntil = 0;
                // The host updates the badge. Keep the texture idle after clearing it once.
                if (!pressed && cleared) {
                    SystemClock.sleep(paused ? 70 : 10);
                    continue;
                }
                Canvas c = surface.lockCanvas(null);
                try {
                    c.drawColor(Color.TRANSPARENT, PorterDuff.Mode.CLEAR);
                    if (pressed || now < fadingUntil) {
                        cleared = false;
                        int save = c.save();
                        c.concat(placement);
                        c.scale(unit, unit);
                        c.translate(-160, -160);
                        float dt = Math.min(.05f, (now - previous) * .001f);
                        ice.draw(c, pressed ? dt : dt * 7, 1, 0);
                        previous = now;
                        c.restoreToCount(save);
                    } else {
                        placement.reset();
                        fadingUntil = 0;
                        cleared = true;
                    }
                } finally { surface.unlockCanvasAndPost(c); }
                SystemClock.sleep(Math.max(1, 16 - (SystemClock.elapsedRealtime() - now)));
            }
            if (!closed && error == 0) error = 5;
        } catch (RuntimeException | LinkageError unavailable) { error = 5; }
        finally {
            closeIce();
            surface.release();
        }
    }
}
