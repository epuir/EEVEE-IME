package ime.eevee;

import android.app.KeyguardManager;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.service.wallpaper.WallpaperService;
import android.view.MotionEvent;
import android.view.Surface;
import android.view.SurfaceHolder;
import ime.eevee.TaskBook.Entry;

/** Launcher interaction comes from Android's wallpaper API, exclusively while a wallpaper is visible. */
public final class EeveeWallpaper extends WallpaperService {
    private static int engines;
    private static Entry preview;

    static boolean bound() { return engines > 0; }

    static void preview(Entry item) {
        preview = item == null || !item.visual() ? null
                : TaskBook.sample(item.sample).tune(item.speed, item.intensity, item.wind);
    }

    @Override public Engine onCreateEngine() { return new SceneEngine(); }

    private final class SceneEngine extends Engine {
        private final Handler handler = new Handler(Looper.getMainLooper());
        private final Runnable frame = this::render;
        private final Runnable changed = this::configure;
        private final SharedPreferences.OnSharedPreferenceChangeListener preferences = (p, k) -> configure();
        private EffectView scene;
        private boolean shown, surfaceReady, animate, reported, dragging, closed;
        private int sample = -1;

        @Override public void onCreate(SurfaceHolder holder) {
            super.onCreate(holder);
            setOffsetNotificationsEnabled(false);
            setTouchEventsEnabled(true);
            if (!isPreview()) engines++;
            TaskSession.watch(changed);
            EffectPrefs.store(EeveeWallpaper.this).registerOnSharedPreferenceChangeListener(preferences);
            configure();
        }

        private void configure() {
            if (closed) return;
            boolean live = !isPreview() && TaskSession.desktop && TaskSession.effect != null;
            Entry task = live ? TaskSession.effect : isPreview() && preview != null
                    ? preview : EffectPrefs.selected(EeveeWallpaper.this);
            animate = isPreview() || (live ? !TaskSession.paused : EffectPrefs.playing(EeveeWallpaper.this));
            if (sample != task.sample) {
                sample = task.sample;
                scene = EffectView.wallpaper(EeveeWallpaper.this, sample);
                dragging = false;
            }
            scene.setSpeed(task.speed);
            scene.setIntensity(task.intensity);
            scene.setWind(task.wind);
            if (!animate) cancelGesture();
            schedule();
        }

        private void schedule() {
            handler.removeCallbacks(frame);
            if (!closed && surfaceReady && shown) handler.post(frame);
        }

        private void reportVisibility() {
            boolean now = !closed && shown && surfaceReady;
            if (reported == now) return;
            reported = now;
            TaskSession.wallpaperVisible(now);
        }

        @Override public void onVisibilityChanged(boolean visible) {
            shown = visible;
            if (!visible) cancelGesture();
            reportVisibility();
            schedule();
        }

        @Override public void onSurfaceCreated(SurfaceHolder holder) {
            surfaceReady = true;
            reportVisibility();
            schedule();
        }

        @Override public void onSurfaceChanged(SurfaceHolder holder, int format, int width, int height) {
            schedule();
        }

        @Override public void onSurfaceRedrawNeeded(SurfaceHolder holder) { render(); }

        @Override public void onSurfaceDestroyed(SurfaceHolder holder) {
            surfaceReady = false;
            reportVisibility();
            cancelGesture();
            handler.removeCallbacks(frame);
        }

        private void render() {
            handler.removeCallbacks(frame);
            if (closed || !surfaceReady || scene == null) return;
            SurfaceHolder holder = getSurfaceHolder();
            if (!holder.getSurface().isValid()) return;
            boolean playing = animate && shown;
            Canvas canvas = null;
            try {
                canvas = holder.lockCanvas();
                if (canvas != null) {
                    scene.drawWallpaper(canvas, canvas.getWidth(), canvas.getHeight(),
                            SystemClock.uptimeMillis(), playing);
                }
            } catch (IllegalStateException | IllegalArgumentException | Surface.OutOfResourcesException lost) {
                // A preview may be dismissed between the surface check and acquiring the canvas.
            } finally {
                if (canvas != null) {
                    try { holder.unlockCanvasAndPost(canvas); }
                    catch (IllegalArgumentException | IllegalStateException lost) { /* Surface was replaced. */ }
                }
            }
            if (playing && !closed && surfaceReady && shown) handler.postDelayed(frame, dragging ? 16 : 33);
        }

        @Override public void onTouchEvent(MotionEvent event) {
            if (!animate || !shown || !surfaceReady || closed || scene == null
                    || getSystemService(KeyguardManager.class).isKeyguardLocked()) return;
            int action = event.getActionMasked();
            if (action == MotionEvent.ACTION_POINTER_DOWN || action == MotionEvent.ACTION_CANCEL) {
                cancelGesture();
                return;
            }
            if (action == MotionEvent.ACTION_DOWN) dragging = true;
            if (!dragging || event.getPointerCount() != 1) return;
            scene.wallpaperTouch(action, event.getX(), event.getY());
            if (action == MotionEvent.ACTION_UP) dragging = false;
        }

        private void cancelGesture() {
            if (dragging && scene != null) scene.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
            dragging = false;
        }

        @Override public void onDestroy() {
            closed = true;
            TaskSession.unwatch(changed);
            EffectPrefs.store(EeveeWallpaper.this).unregisterOnSharedPreferenceChangeListener(preferences);
            handler.removeCallbacks(frame);
            if (!isPreview()) engines--;
            reportVisibility();
            scene = null;
            super.onDestroy();
        }
    }
}
