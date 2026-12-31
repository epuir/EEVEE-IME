package ime.eevee;

import android.app.KeyguardManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.graphics.Rect;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.service.wallpaper.WallpaperService;
import android.view.Choreographer;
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
        preview = item != null && item.visual() ? EffectPrefs.wallpaperScene(item) : null;
    }

    @Override public Engine onCreateEngine() { return new SceneEngine(); }

    // Wallpaper surfaces are CPU-backed. Reserve time for input and the foreground
    // launcher when drawing or RGBA readback takes a significant part of a vsync.
    static final class Pacer {
        private final PowerManager power;
        private long checkPowerAt, meanCost, next;
        private boolean conserving;

        Pacer(Context c) { power = c.getSystemService(PowerManager.class); }

        boolean ready(long now) { return now >= next; }

        void reset() { meanCost = next = 0; }

        long delayMillis() { return Math.max(0, next - System.nanoTime()) / 1_000_000L; }

        static long interval(long meanCost, boolean dragging, boolean conserving) {
            long delay = dragging ? meanCost + meanCost / 4 : meanCost * 2;
            return conserving && !dragging ? Math.max(delay, 32_000_000L) : delay;
        }

        void record(long start, long extraCost, boolean dragging) {
            if (start >= checkPowerAt) {
                conserving = power != null && power.isPowerSaveMode();
                checkPowerAt = start + 2_000_000_000L;
            }
            long cost = Math.min(25_000_000L, System.nanoTime() - start + extraCost);
            meanCost = meanCost == 0 ? cost : (3 * meanCost + cost) / 4;
            next = start + interval(meanCost, dragging, conserving);
        }
    }

    private final class SceneEngine extends Engine {
        private final Handler handler = new Handler(Looper.getMainLooper());
        private final Choreographer clock = Choreographer.getInstance();
        private final Choreographer.FrameCallback vsync = ignored -> render();
        private final Pacer pacer = new Pacer(EeveeWallpaper.this);
        private final Runnable frame = this::render;
        private final Runnable changed = this::configure;
        private final SharedPreferences.OnSharedPreferenceChangeListener preferences = (p, k) -> configure();
        private final BroadcastReceiver screen = new BroadcastReceiver() {
            @Override public void onReceive(Context context, Intent intent) {
                unlocked = !Intent.ACTION_SCREEN_OFF.equals(intent.getAction()) && canPlay();
                if (!unlocked) cancelGesture();
                schedule();
            }
        };
        private EffectView scene;
        private CreativeWallpaper creative;
        private boolean shown, surfaceReady, animate, reported, dragging, closed, unlocked;
        private Entry selected;

        private boolean canPlay() {
            return getSystemService(PowerManager.class).isInteractive()
                    && !getSystemService(KeyguardManager.class).isKeyguardLocked();
        }

        @Override public void onCreate(SurfaceHolder holder) {
            super.onCreate(holder);
            setOffsetNotificationsEnabled(false);
            setTouchEventsEnabled(true);
            unlocked = canPlay();
            IntentFilter events = new IntentFilter(Intent.ACTION_SCREEN_OFF);
            events.addAction(Intent.ACTION_SCREEN_ON);
            events.addAction(Intent.ACTION_USER_PRESENT);
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, events, RECEIVER_NOT_EXPORTED);
            else registerReceiver(screen, events);
            if (!isPreview()) engines++;
            TaskSession.watch(changed);
            EffectPrefs.store(EeveeWallpaper.this).registerOnSharedPreferenceChangeListener(preferences);
            configure();
        }

        private void configure() {
            if (closed) return;
            boolean live = !isPreview() && TaskSession.desktop && TaskSession.effect != null
                    && TaskSession.effect.visual();
            Entry task = live ? TaskSession.effect : isPreview() && preview != null
                    ? preview : EffectPrefs.selected(EeveeWallpaper.this);
            animate = isPreview() || (live ? !TaskSession.paused : EffectPrefs.playing(EeveeWallpaper.this));
            if (task.creative != null) {
                if (creative == null || !creative.matches(task)) {
                    clearScene();
                    creative = new CreativeWallpaper(EeveeWallpaper.this, handler, task, this::schedule);
                    // Static backdrop while the first frame loads, and on devices without this renderer.
                    scene = EffectView.wallpaper(EeveeWallpaper.this, 2);
                } else creative.tune(task);
            } else if (creative != null || selected == null || task.sample != selected.sample
                    || !java.util.Objects.equals(task.program == null ? null : task.program.source,
                            selected.program == null ? null : selected.program.source)) {
                clearScene();
                scene = new EffectView(EeveeWallpaper.this, task, false, true);
            }
            selected = task;
            scene.setSpeed(task.speed);
            scene.setIntensity(task.intensity);
            scene.setWind(task.wind);
            if (!animate) cancelGesture();
            schedule();
        }

        private void schedule() {
            handler.removeCallbacks(frame);
            clock.removeFrameCallback(vsync);
            if (creative != null && (!surfaceReady || !shown || !unlocked || !animate)) creative.stop();
            if (!closed && surfaceReady && shown) handler.post(frame);
        }

        private void clearScene() {
            cancelGesture();
            pacer.reset();
            if (creative != null) creative.release();
            creative = null;
            scene = null;
            selected = null;
        }

        private void reportVisibility() {
            boolean now = !closed && shown && surfaceReady;
            if (reported == now) return;
            reported = now;
            TaskSession.wallpaperVisible(now);
        }

        @Override public void onVisibilityChanged(boolean visible) {
            shown = visible;
            unlocked = canPlay();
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
            schedule();
        }

        private void render() {
            handler.removeCallbacks(frame);
            clock.removeFrameCallback(vsync);
            if (closed || !surfaceReady || scene == null) return;
            SurfaceHolder holder = getSurfaceHolder();
            if (!holder.getSurface().isValid()) return;
            boolean playing = animate && shown && unlocked;
            if (creative != null && playing) {
                Rect size = holder.getSurfaceFrame();
                creative.start(size.width(), size.height());
            }
            Canvas canvas = null;
            long start = System.nanoTime();
            try {
                canvas = holder.lockCanvas();
                if (canvas != null && (creative == null || !creative.draw(canvas))) {
                    scene.drawWallpaper(canvas, canvas.getWidth(), canvas.getHeight(),
                            SystemClock.uptimeMillis(), playing && creative == null);
                }
            } catch (IllegalStateException | IllegalArgumentException | Surface.OutOfResourcesException lost) {
                // A preview may be dismissed between the surface check and acquiring the canvas.
            } finally {
                if (canvas != null) {
                    try { holder.unlockCanvasAndPost(canvas); }
                    catch (IllegalArgumentException | IllegalStateException lost) { /* Surface was replaced. */ }
                }
            }
            if (creative != null) creative.presentationCost(System.nanoTime() - start);
            else if (playing && !closed && surfaceReady && shown
                    && (dragging || scene.needsWallpaperFrame())) {
                pacer.record(start, 0, dragging);
                clock.postFrameCallbackDelayed(vsync, pacer.delayMillis());
            }
        }

        @Override public void onTouchEvent(MotionEvent event) {
            if (!animate || !shown || !surfaceReady || !unlocked || closed || scene == null
                    || getSystemService(KeyguardManager.class).isKeyguardLocked()) return;
            int action = event.getActionMasked();
            if (action == MotionEvent.ACTION_POINTER_DOWN || action == MotionEvent.ACTION_CANCEL) {
                cancelGesture();
                return;
            }
            if (action == MotionEvent.ACTION_DOWN) dragging = true;
            if (!dragging || event.getPointerCount() != 1) return;
            if (creative != null) {
                Rect size = getSurfaceHolder().getSurfaceFrame();
                if (!size.isEmpty()) {
                    creative.touch(unit(event.getX() / size.width()), unit(event.getY() / size.height()),
                            action != MotionEvent.ACTION_UP, action == MotionEvent.ACTION_DOWN);
                }
            } else {
                scene.wallpaperTouch(action, event.getX(), event.getY());
                // Touch-only wallpaper has no idle frame loop. Wake it immediately.
                if (action == MotionEvent.ACTION_DOWN || action == MotionEvent.ACTION_UP) schedule();
            }
            if (action == MotionEvent.ACTION_UP) dragging = false;
        }

        private float unit(float value) { return Math.max(0, Math.min(1, value)); }

        private void cancelGesture() {
            if (dragging && creative != null) creative.touch(.5f, .5f, false, false);
            else if (dragging && scene != null) scene.wallpaperTouch(MotionEvent.ACTION_CANCEL, 0, 0);
            dragging = false;
        }

        @Override public void onDestroy() {
            closed = true;
            TaskSession.unwatch(changed);
            unregisterReceiver(screen);
            EffectPrefs.store(EeveeWallpaper.this).unregisterOnSharedPreferenceChangeListener(preferences);
            handler.removeCallbacks(frame);
            clock.removeFrameCallback(vsync);
            if (!isPreview()) engines--;
            reportVisibility();
            clearScene();
            super.onDestroy();
        }
    }
}
