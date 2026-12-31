package ime.eevee;

import android.os.PowerManager;
import android.view.View;

import java.util.ArrayList;
import java.util.List;

/** The sole writer of grid transforms. Each sandbox publishes poses relative to the same native cells. */
final class DesktopStage implements AutoCloseable {
    private static final long SAVE_STEP_NS = 32_000_000L;
    static final class Pose {
        float dx, dy, rz, rx, ry, depth, scale = 1, alpha = 1;
    }

    // View setters cross into RenderNode. Remember what was actually written, rather
    // than assuming a freshly promoted neighbour starts with identity transforms.
    private static final class Published {
        float dx, dy, rz, rx, ry, z, scale, alpha;
        boolean names;
        int generation = -1;

        void write(View icon, int page, boolean labels, float x, float y, float rotation,
                   float pitch, float yaw, float depth, float size, float opacity) {
            boolean first = generation != page;
            if (first || names != labels) DesktopEngine.name(icon, names = labels);
            if (first || dx != x) icon.setTranslationX(dx = x);
            if (first || dy != y) icon.setTranslationY(dy = y);
            if (first || rz != rotation) icon.setRotation(rz = rotation);
            if (first || rx != pitch) icon.setRotationX(rx = pitch);
            if (first || ry != yaw) icon.setRotationY(ry = yaw);
            if (first || z != depth) icon.setTranslationZ(z = depth);
            if (first || scale != size) {
                icon.setScaleX(size);
                icon.setScaleY(size);
                scale = size;
            }
            if (first || alpha != opacity) icon.setAlpha(alpha = opacity);
            generation = page;
        }
    }

    private final LauncherGrid grid;
    private final List<DesktopEngine> programs = new ArrayList<>();
    private final ArrayList<Published> published = new ArrayList<>();
    private final Runnable draw = this::drawFrame;
    private Runnable sampleBeat, showBeat;
    private boolean scheduled, hidden, closing, deferred, posesDirty, meterDirty;
    private final PowerManager power;
    private long tick, dispatched, checkPowerAt;
    private boolean conserving, hot;

    boolean hot() { return hot; }
    boolean conserving() { return conserving; }

    DesktopStage(LauncherGrid grid) {
        this.grid = grid;
        power = grid.getContext().getSystemService(PowerManager.class);
    }

    String graphicsInfo() {
        StringBuilder details=new StringBuilder();
        for (DesktopEngine p:programs) {
            if (details.length()>0) details.append('\n');
            details.append(p.graphicsInfo());
        }
        if (hot) details.append("\n设备温度较高，已减少绘制。");
        else if (conserving) details.append("\n省电模式已开启。");
        return details.toString();
    }

    void attach(DesktopEngine program) { programs.add(program); }

    DesktopEngine pagerOwner() {
        for (int i=programs.size()-1; i>=0; i--) {
            DesktopEngine candidate = programs.get(i);
            if (candidate.pagerSubscribed) return candidate;
        }
        return null;
    }

    void rhythm(Runnable sample, Runnable display) {
        sampleBeat = sample;
        showBeat = display;
    }

    // Choreographer supplies the same timestamp to all callbacks in a vsync. Decide once,
    // before any guest consumes a queued gesture. A late or newly loaded layer joins the
    // next shared tick instead of drawing on alternate display frames indefinitely.
    boolean dispatch(long now) {
        if (now >= checkPowerAt) {
            conserving = power != null && power.isPowerSaveMode();
            if (android.os.Build.VERSION.SDK_INT >= 29 && power != null) {
                try { hot = power.getCurrentThermalStatus() >= PowerManager.THERMAL_STATUS_MODERATE; }
                catch (RuntimeException unknown) { hot = false; }
            }
            checkPowerAt = now + 2_000_000_000L;
        }
        return dispatch(now, conserving || hot);
    }

    boolean dispatch(long now, boolean savePower) {
        if (tick == now) return dispatched == now;
        tick = now;
        // Use the actual display callback, including variable refresh rates. Each guest
        // independently skips requests while waiting for its previous frame to return.
        if (savePower && dispatched != 0 && now - dispatched < SAVE_STEP_NS) {
            boolean urgent = grid.paging();
            for (int i=0; i<programs.size(); i++) urgent |= programs.get(i).urgentInput();
            if (!urgent) return false;
        }
        dispatched = now;
        // Give every layer the same sample. Update the native meter with the replies,
        // not via a second timer which can force a separate render between frames.
        if (sampleBeat != null) sampleBeat.run();
        meterDirty = showBeat != null;
        return true;
    }

    void detach(DesktopEngine program) {
        programs.remove(program);
        if (closing) return;
        if (programs.isEmpty()) reset();
        else render();
    }

    void changed() {
        posesDirty = true;
        schedule();
    }

    private void schedule() {
        if (scheduled || closing) return;
        if (programs.size() == 1) drawFrame();
        else {
            // Apply the newest replies at the next vsync. Don't wait for the slowest
            // guest or stall Android's own WebView compositor.
            scheduled = true;
            grid.postOnAnimation(draw);
        }
    }

    void unchanged() {
        // A transform deferred while pressing an icon must take effect after release
        // even if all sandboxes return the same transforms indefinitely.
        if (deferred) changed();
        else if (meterDirty) schedule();
    }

    private void drawFrame() {
        scheduled = false;
        if (closing) return;
        if (meterDirty) showBeat.run();
        meterDirty = false;
        if (posesDirty) render();
        posesDirty = false;
    }

    private static float clamp(float n, float limit) { return Math.max(-limit, Math.min(limit, n)); }

    private void render() {
        if (closing) return;
        boolean capture = false, interact = false, art = false, immersive = false, names = true, painted = false;
        DesktopEngine menu = owner("overlay");
        if (menu != null) menu.front();
        else if (hidden) for (DesktopEngine program : programs) program.front();
        hide(menu != null);
        LauncherPageTransform transition = null;
        LauncherPageTransform.Live live = null;
        DesktopShaders shader = null, sky = null;
        for (DesktopEngine program : programs) {
            if (program.pageTransform != null) transition = program.pageTransform;
            if (program.live != null) live=program.live;
            if (program.shader != null) {
                if (program.shader.page()) shader=program.shader;
                if (program.shader.background()) sky=program.shader;
            }
            capture |= program.claims("swipe");
            interact |= program.claims("tap");
            art |= program.allowArt;
            immersive |= program.immersive;
            names &= program.labels;
            painted |= program.painted;
        }
        grid.mode(hidden || capture, hidden || interact, art, immersive);
        for (DesktopEngine program : programs)
            if (program.shader!=null) program.shader.showSky(program.shader==sky);
        grid.pageTransform(transition,live,shader);
        DesktopEngine pager = pagerOwner();
        grid.customPager(pager != null && pager.pagerDrawn);
        List<View> icons = grid.icons();
        float w = grid.getWidth() * .5f, h = grid.contentHeight() * .5f;
        boolean transparent = painted && !grid.paging();
        int generation = grid.generation();
        deferred = false;
        while (published.size() < icons.size()) published.add(new Published());
        for (int i=0; i<icons.size(); i++) {
            View icon = icons.get(i);
            if (icon.isPressed()) { deferred = true; continue; }
            float dx=0, dy=0, rz=0, rx=0, ry=0, z=0, scale=1, alpha=1;
            boolean bounded = false;
            for (int layer=0; layer<programs.size(); layer++) {
                DesktopEngine program = programs.get(layer);
                Pose p = program.pose(i, icon);
                if (p == null) continue;
                dx += p.dx;
                dy += p.dy;
                rz += p.rz;
                rx += p.rx;
                ry += p.ry;
                z += p.depth;
                scale *= p.scale;
                alpha *= p.alpha;
                bounded |= program.absolute;
            }
            scale = Math.max(.35f, Math.min(2.5f, scale));
            if (bounded || programs.size() > 1) {
                float x = w - icon.getLeft() - icon.getWidth() * .5f;
                float y = h - icon.getTop() - icon.getHeight() * .5f;
                dx = x + clamp(dx - x, Math.max(0, w - icon.getWidth() * .5f * scale));
                dy = y + clamp(dy - y, Math.max(0, h - icon.getHeight() * .5f * scale));
            }
            published.get(i).write(icon, generation, names, dx, dy, rz % 360, rx % 360,
                    ry % 360, clamp(z, 2000), scale, transparent ? 0 : Math.max(.35f, alpha));
        }
        grid.alignNeighbour();
    }

    private void hide(boolean value) {
        if (hidden == value) return;
        hidden = value;
        grid.setAlpha(value ? 0 : 1);
        grid.setImportantForAccessibility(value ? View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS
                : View.IMPORTANT_FOR_ACCESSIBILITY_AUTO);
    }

    private DesktopEngine owner(String control) {
        return owner(control, -1);
    }

    private DesktopEngine owner(String control, int index) {
        for (int i=programs.size()-1; i>=0; i--) {
            DesktopEngine program = programs.get(i);
            if (program.claims(control,index)) return program;
        }
        return null;
    }

    boolean customHold(int index) { return owner("hold",index) != null; }
    boolean searchHold() { return owner("searchHold")!=null; }
    boolean customDoubleTap(int index) { return owner("doubleTap",index) != null; }
    boolean customMulti() { return overlay() || owner("multi") != null; }
    boolean overlay() { return owner("overlay") != null; }

    void touches(String points) {
        DesktopEngine menu = owner("overlay");
        for (DesktopEngine p : programs) p.touches(menu == null || menu == p ? points : "[]");
    }

    void clearInput() { for (DesktopEngine p : programs) p.clearInput(); }

    void gesture(String type, int index, float x, float y) {
        gesture(type, index, x, y, 0, 0, 1, 1, 0);
    }

    void gesture(String type, int index, float x, float y, float dx, float dy,
                 int fingers, float scale, float rotation) {
        // Only one sandbox can act on a real gesture. Raw pointer feedback can animate every layer.
        DesktopEngine selected = owner("overlay");
        if ("page".equals(type) || "cancel".equals(type) || "up".equals(type)) selected = null;
        else if (selected == null) {
            selected = switch (type) {
                case "pinch", "rotate" -> owner("multi");
                case "swipe" -> owner(fingers > 1 ? "multi" : "swipe");
                case "hold", "tap", "doubleTap", "searchHold" -> owner(type,index);
                case "empty" -> owner("tap");
                default -> null;
            };
            if (selected == null && "empty".equals(type) && !programs.isEmpty()) selected = programs.get(0);
        }
        // Share the immutable pointer payload, never the guest's action authority.
        String json = DesktopEngine.gestureJson(type, index, x, y, dx, dy, fingers, scale, rotation);
        for (DesktopEngine p : programs)
            if (selected == null || selected == p) p.gesture(type, index, x, y, json);
    }

    boolean needs(String mode) {
        for (DesktopEngine p : programs) if (mode.equals(p.musicMode)) return true;
        return false;
    }

    void music(String mode, String json) {
        for (DesktopEngine p : programs) if (mode.equals(p.musicMode)) p.music(json);
    }

    private void reset() {
        grid.removeCallbacks(draw);
        scheduled = false;
        posesDirty = meterDirty = false;
        sampleBeat = showBeat = null;
        deferred = false;
        tick = dispatched = 0;
        published.clear();
        grid.cancelArtwork();
        hide(false);
        grid.mode(false, false, false, false);
        grid.customPager(false);
        grid.pageTransform(null,null,null);
        grid.restoreTiles(DesktopEngine::restore);
    }

    @Override public void close() {
        closing = true;
        for (DesktopEngine p : new ArrayList<>(programs)) p.close();
        reset();
    }
}
