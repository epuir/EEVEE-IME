package ime.eevee.player;

import android.app.KeyguardManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Canvas;
import android.graphics.Rect;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.service.wallpaper.WallpaperService;
import android.view.MotionEvent;
import android.view.Surface;
import android.view.SurfaceHolder;

import ime.eevee.EffectView;
import ime.eevee.NativeScene;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;

/** Each system preview or installed wallpaper owns only its own scene and callbacks. */
public final class LiveWallpaper extends WallpaperService {
    @Override public Engine onCreateEngine() { return new SceneEngine(); }

    private final class SceneEngine extends Engine {
        private final Handler main = new Handler(Looper.getMainLooper());
        private final Runnable frame = this::draw;
        private final BroadcastReceiver screen = new BroadcastReceiver() {
            @Override public void onReceive(Context context, Intent intent) {
                unlocked = !Intent.ACTION_SCREEN_OFF.equals(intent.getAction()) && interactive();
                refresh();
            }
        };
        private EffectView scene;
        private NativeScene.Wind wind;
        private WallpaperStage stage;
        private boolean visible, surface, unlocked, closed, down;

        private boolean interactive() {
            return getSystemService(PowerManager.class).isInteractive()
                    && !getSystemService(KeyguardManager.class).isKeyguardLocked();
        }

        private boolean playing() { return visible && surface && unlocked && !closed; }

        @Override public void onCreate(SurfaceHolder holder) {
            super.onCreate(holder);
            setOffsetNotificationsEnabled(false);
            setTouchEventsEnabled(true);
            unlocked = interactive();
            IntentFilter events = new IntentFilter(Intent.ACTION_SCREEN_OFF);
            events.addAction(Intent.ACTION_USER_PRESENT);
            events.addAction(Intent.ACTION_SCREEN_ON);
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, events, Context.RECEIVER_NOT_EXPORTED);
            else registerReceiver(screen, events);

            try (InputStream in = getAssets().open("effect.json");
                 ByteArrayOutputStream buffer = new ByteArrayOutputStream()) {
                byte[] data = new byte[8192];
                for (int n; (n = in.read(data)) != -1;) buffer.write(data, 0, n);
                JSONObject effect = new JSONObject(buffer.toString("UTF-8"));
                if ("creative".equals(effect.getString("mode"))) {
                    stage = new WallpaperStage(LiveWallpaper.this, main, this::schedule);
                } else {
                    scene = NativeScene.create(LiveWallpaper.this, effect, false, true);
                    if (effect.optBoolean("tiltWind")) wind = new NativeScene.Wind(scene, effect);
                }
            } catch (Exception invalid) {
                // A replaced or damaged package should never take down the launcher.
                setTouchEventsEnabled(false);
            }
        }

        private void schedule() {
            main.removeCallbacks(frame);
            if (surface && visible && !closed) main.post(frame);
        }

        private void refresh() {
            if (wind != null) wind.visible(playing());
            if (!playing()) {
                cancel();
                if (stage != null) stage.stop();
            }
            schedule();
        }

        @Override public void onVisibilityChanged(boolean shown) {
            visible = shown;
            unlocked = interactive();
            refresh();
        }

        @Override public void onSurfaceCreated(SurfaceHolder holder) {
            surface = true;
            refresh();
        }

        @Override public void onSurfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            cancel();
            schedule();
        }

        @Override public void onSurfaceDestroyed(SurfaceHolder holder) {
            surface = false;
            refresh();
        }

        @Override public void onSurfaceRedrawNeeded(SurfaceHolder holder) { draw(); }

        private void draw() {
            main.removeCallbacks(frame);
            if (closed || !surface) return;
            SurfaceHolder holder = getSurfaceHolder();
            if (!holder.getSurface().isValid()) return;
            boolean active = playing();
            if (stage != null && active) {
                Rect bounds = holder.getSurfaceFrame();
                stage.start(bounds.width(), bounds.height());
            }
            Canvas canvas = null;
            try {
                canvas = holder.lockCanvas();
                if (canvas != null) {
                    if (scene != null) scene.drawWallpaper(canvas, canvas.getWidth(), canvas.getHeight(),
                            SystemClock.uptimeMillis(), active);
                    else if (stage == null || !stage.draw(canvas)) canvas.drawColor(0xff101a31);
                }
            } catch (IllegalArgumentException | IllegalStateException | Surface.OutOfResourcesException lost) {
                // The surface may be replaced while a preview is being dismissed.
            } finally {
                if (canvas != null) {
                    try { holder.unlockCanvasAndPost(canvas); }
                    catch (IllegalArgumentException | IllegalStateException detached) { /* Surface replaced. */ }
                }
            }
            // The creative stage posts frames on demand. Idle touch-only scenes need no timer.
            if (scene != null && active && (down || NativeScene.needsFrame(scene))) {
                main.postDelayed(frame, down ? 16 : 33);
            }
        }

        @Override public void onTouchEvent(MotionEvent event) {
            if (!playing() || getSystemService(KeyguardManager.class).isKeyguardLocked()) return;
            int action = event.getActionMasked();
            if (action == MotionEvent.ACTION_CANCEL || event.getPointerCount() != 1) {
                cancel();
                return;
            }
            if (action == MotionEvent.ACTION_DOWN) down = true;
            if (!down) return;
            if (stage != null) {
                stage.touch(event, getSurfaceHolder().getSurfaceFrame());
            } else if (scene != null) {
                scene.wallpaperTouch(action, event.getX(), event.getY());
                if (action != MotionEvent.ACTION_MOVE) schedule();
            }
            if (action == MotionEvent.ACTION_UP) down = false;
        }

        private void cancel() {
            if (!down) return;
            down = false;
            if (scene != null) scene.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
            if (stage != null) stage.cancelTouch();
        }

        @Override public void onDestroy() {
            closed = true;
            cancel();
            unregisterReceiver(screen);
            main.removeCallbacks(frame);
            if (stage != null) stage.release();
            if (wind != null) wind.visible(false);
            wind = null;
            stage = null;
            scene = null;
            super.onDestroy();
        }
    }
}
