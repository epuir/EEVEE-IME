package ime.eevee;

import android.app.Activity;
import android.os.Handler;
import android.os.Looper;
import android.view.Choreographer;
import android.view.View;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.function.Consumer;

/** One isolated guest in a desktop session. App launch handles never cross the rendering boundary. */
final class DesktopEngine implements AutoCloseable, Choreographer.FrameCallback {
    private static final long TIMEOUT_NS = 5_000_000_000L;
    private static final String OFF = "{\"status\":\"off\",\"level\":0,\"bass\":0,\"mid\":0,\"treble\":0,\"beat\":0}";
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Choreographer clock = Choreographer.getInstance();
    private final Activity activity;
    private final FrameLayout host;
    private final LauncherGrid grid;
    private final Consumer<String> error;
    private final ArrayList<View> targets = new ArrayList<>();
    private final StringBuilder packet = new StringBuilder(1024);
    private final DesktopPacket rows = new DesktopPacket();
    private final ArrayDeque<Event> gestures = new ArrayDeque<>();
    private Event sent;
    private View menuTarget;
    private boolean hold, doubleTap, multi, overlay, interact, searchHold;
    private String holdSlot = "", doubleTapSlot = "";
    private final int[] origin = new int[2], parent = new int[2];
    private final float density;
    private float tiltX, tiltY;
    private String music = OFF, sensors = "{}", touches = "[]";
    private final DesktopStage stage;
    private final boolean layer, shared;
    private DesktopSensors stream;
    private boolean capture;
    boolean allowArt, immersive, absolute, painted, labels = true;
    private boolean requestingPaint;
    private long paintTicket;

    private void handover(boolean requested) {
        if (!requested) {
            if (requestingPaint) paintTicket++;
            requestingPaint=painted=false;
        } else if (!painted && !requestingPaint) {
            requestingPaint=true;
            long ticket=++paintTicket;
            view.afterPaint(()->{
                if (closed || failed || ticket!=paintTicket) return;
                requestingPaint=false;
                if (allowArt && !grid.paging() && generation==grid.generation() && revision==artSent) {
                    painted=true;
                    stage.changed();
                }
            });
        }
    }
    String musicMode = DesktopTask.OFF;
    private DesktopStage.Pose[] poses = new DesktopStage.Pose[0];
    private int revision, artSent;
    private long changedAt;
    private CodeView view;
    private String awaiting;
    private int serial, generation = -1;
    private String sentAnchors, decodedAnchors, lastResult;
    private int lastOffset;
    private int left, top, areaHeight;
    private long started, lastFrame;
    private boolean closed, failed;
    private boolean idle;
    private final RenderBudget budget = new RenderBudget();
    private float quality=1;
    private String renderer="";

    String graphicsInfo() {
        StringBuilder line=new StringBuilder();
        if (shader!=null && shader.visibleBackground())
            line.append(!shader.vulkan() ? "AGSL 背景" : shader.programmable() ? "Vulkan 像素程序" : "Vulkan 背景");
        if (shader!=null && shader.page()) {
            if (line.length()>0) line.append(" + ");
            line.append("AGSL 页面");
        }
        if (line.length()==0)
            line.append(switch(renderer) {
                case "webgl2" -> "WebGL 2";
                case "canvas" -> "Canvas 2D";
                default -> "桌面程序";
            });
        return line.append(" · ").append(Math.round(quality*100)).append("%").toString();
    }
    boolean pagerSubscribed, pagerDrawn;
    LauncherPageTransform pageTransform;
    LauncherPageTransform.Live live;
    DesktopShaders shader;
    Consumer<String> shaderWarning = ignored -> {};
    private int sentTurn;
    private String plainShader;
    private boolean lastPager;

    DesktopEngine(Activity activity, FrameLayout canvasHost, LauncherGrid grid, Consumer<String> error) {
        this(activity, canvasHost, grid, error, new DesktopStage(grid), false, false);
    }

    DesktopEngine(Activity activity, FrameLayout canvasHost, LauncherGrid grid, Consumer<String> error,
                  DesktopStage stage, boolean layer, boolean shared) {
        this.stage = stage;
        this.layer = layer;
        this.shared = shared;
        stage.attach(this);
        this.activity = activity;
        this.host = canvasHost;
        this.grid = grid;
        this.error = error;
        density = activity.getResources().getDisplayMetrics().density;
    }

    void start(String source, String data, Consumer<String> save) {
        start(source, data, save, null);
    }

    void start(String source, String data, Consumer<String> save, String workId) {
        if (closed || view != null) return;
        // Only a single program can paint its own icons at the exact native hit targets.
        allowArt = !shared && DesktopTask.art(activity, source);
        view = new CodeView(activity, this::fail, save);
        view.work(workId);
        view.bindDesktop(this::apply, () -> clock.postFrameCallback(this), shared, layer);
        host.addView(view, new FrameLayout.LayoutParams(-1, -1));
        view.load(source, data);
    }

    void inputs(String source, String mode, int mask) {
        musicMode = mode;
        if (mask != 0) stream = new DesktopSensors(host, source, mask, this::sensors);
    }

    // The host supplies only BeatSpectrum band values or explicitly labelled demo levels.
    void music(String json) { music = json == null || json.isEmpty() ? OFF : json; }

    void sensors(String json) {
        sensors = json;
        try {
            JSONObject value = new JSONObject(json);
            tilt((float)value.optDouble("tiltX", 0), (float)value.optDouble("tiltY", 0));
        } catch (JSONException invalid) { sensors = "{}"; tilt(0,0); }
    }

    void touches(String points) { touches = points; }

    boolean claims(String type, int index) {
        if (!claims(type)) return false;
        String key = "hold".equals(type) ? holdSlot : "doubleTap".equals(type) ? doubleTapSlot : "";
        if (key.isEmpty()) return true;
        return index >= 0 && index < grid.icons().size()
                && grid.icons().get(index).getTag() instanceof HomeWorkspace.Slot slot && key.equals(slot.key);
    }

    boolean claims(String type) {
        return !closed && !failed && switch (type) {
            case "hold" -> hold;
            case "doubleTap" -> doubleTap;
            case "multi" -> multi;
            case "searchHold" -> searchHold;
            case "overlay" -> overlay;
            case "tap" -> interact;
            case "swipe" -> capture;
            default -> false;
        };
    }

    void front() {
        if (view != null && host.indexOfChild(view) != host.getChildCount()-1) view.bringToFront();
    }

    DesktopStage.Pose pose(int i, View icon) {
        return !failed && generation == grid.generation() && i < poses.length && targets.get(i) == icon ? poses[i] : null;
    }

    private static final class Event {
        final String type, json;
        final View target;
        final boolean actionable;
        final long created = android.os.SystemClock.uptimeMillis();

        Event(String type, String json, View target, boolean actionable) {
            this.type = type;
            this.json = json;
            this.target = target;
            this.actionable = actionable;
        }
    }

    void clearInput() {
        if (shader!=null) shader.pointer(-1,-1);
        gestures.clear();
        sent = null;
        touches = "[]";
        menuTarget = null;
    }

    void tilt(float x, float y) {
        tiltX = Float.isFinite(x) ? Math.max(-1, Math.min(1, x)) : 0;
        tiltY = Float.isFinite(y) ? Math.max(-1, Math.min(1, y)) : 0;
    }

    void gesture(String type, int index, float x, float y) {
        gesture(type, index, x, y, gestureJson(type, index, x, y, 0, 0, 1, 1, 0));
    }

    static String gestureJson(String type, int index, float x, float y, float dx, float dy,
                              int fingers, float scale, float rotation) {
        return "{\"type\":" + JSONObject.quote(type) + ",\"index\":" + index + ",\"x\":" + x
                + ",\"y\":" + y + ",\"dx\":" + dx + ",\"dy\":" + dy + ",\"fingers\":" + fingers
                + ",\"scale\":" + scale + ",\"rotation\":" + rotation + "}";
    }

    void gesture(String type, int index, float x, float y, String json) {
        if (closed || !Float.isFinite(x) || !Float.isFinite(y)) return;
        // Unclaimed events can be broadcast as visual feedback. A position-scoped
        // handler must not receive holds on other icons or on the empty background.
        if (("hold".equals(type) && !holdSlot.isEmpty() || "doubleTap".equals(type) && !doubleTapSlot.isEmpty())
                && !claims(type,index)) return;
        if (view != null) switch (type) {
            case "down", "move" -> view.point(x * density, y * density, true);
            case "up", "cancel", "page" -> view.point(x * density, y * density, false);
        }
        if (shader!=null) switch (type) {
            case "down", "move" -> shader.pointer(x*density/Math.max(1,host.getWidth()),y*density/Math.max(1,host.getHeight()));
            case "up", "cancel", "page" -> shader.pointer(-1,-1);
        }
        if ("page".equals(type)) clearInput();
        boolean actionable = switch (type) {
            case "hold", "tap", "doubleTap", "searchHold" -> claims(type,index);
            case "empty", "swipe" -> true;
            default -> false;
        };
        View target = index >= 0 && index < grid.icons().size() ? grid.icons().get(index) : null;
        if (("move".equals(type) || "pinch".equals(type) || "rotate".equals(type))
                && !gestures.isEmpty() && type.equals(gestures.peekLast().type)) gestures.removeLast();
        if (gestures.size() == 16) gestures.removeFirst();
        gestures.addLast(new Event(type, json, target, actionable));
    }

    boolean urgentInput() {
        return !gestures.isEmpty();
    }

    @Override public void doFrame(long now) {
        if (closed || failed || !view.ready()) return;
        clock.postFrameCallback(this);
        if (!view.isShown() || host.getWidth() <= 0 || host.getHeight() <= 0) return;
        if (!stage.dispatch(now)) return;
        if (shader!=null) shader.frame(now,tiltX,tiltY,music,quality);
        // One request in flight. A slow renderer never accumulates playback samples or frames.
        if (awaiting != null) {
            if (now - lastFrame > TIMEOUT_NS) fail("桌面程序未及时返回图标变换，请检查代码");
            return;
        }
        if (generation != grid.generation()) {
            // The former page stays mounted. Preserve its poses for a reverse swipe
            // from a partially filled last page, but never keep invisible art targets.
            for (View icon : targets) if (icon.getAlpha() == 0) icon.setAlpha(1);
            targets.clear();
            poses = new DesktopStage.Pose[0];
            handover(false);
            generation = grid.generation();
            targets.addAll(grid.icons());
            revision++;
            if (allowArt && !targets.isEmpty()) {
                int current = revision;
                grid.artwork(current, json -> {
                    if (!closed && !failed && revision == current && generation == grid.generation()) {
                        view.event('G', json);
                        artSent = current;
                    }
                });
            }
        }
        if (targets.isEmpty() && !grid.inherited()) return;
        host.getLocationInWindow(origin);
        grid.getLocationInWindow(parent);
        left = parent[0] - origin[0];
        top = parent[1] - origin[1];
        String anchors = grid.anchors(left, top);
        if (anchors == null) return;
        // Only a program explicitly at rest may skip requests. Keep a slow heartbeat for
        // asynchronous state and wake on input or layout without waiting on a timer.
        if (idle && !pagerSubscribed && anchors == decodedAnchors && gestures.isEmpty() && touches.equals("[]")
                && !grid.paging() && now - lastFrame < 500_000_000L) {
            stage.unchanged();
            return;
        }
        if (started == 0) started = now;
        float delta = lastFrame == 0 ? 0 : Math.min(0.1f, (now - lastFrame) * 1e-9f);
        quality=budget.sample(now-lastFrame, lastFrame==0 || idle, stage.conserving(),stage.hot());
        lastFrame = now;
        areaHeight = grid.contentHeight();
        awaiting = (++serial) + ":";
        sent = gestures.pollFirst();
        packet.setLength(0);
        packet.append(awaiting).append("{\"time\":").append((now - started) * 1e-9)
                .append(",\"dt\":").append(delta)
                .append(",\"quality\":").append(quality)
                .append(",\"layer\":").append(layer)
                .append(",\"combined\":").append(shared)
                .append(",\"width\":").append(host.getWidth() / density)
                .append(",\"height\":").append(host.getHeight() / density)
                .append(",\"area\":{\"x\":").append(left / density).append(",\"y\":").append(top / density)
                .append(",\"w\":").append(grid.getWidth() / density).append(",\"h\":").append(areaHeight / density).append('}')
                .append(",\"inherited\":").append(grid.inherited())
                .append(grid.controlsGeometry(left,top))
                .append(",\"dockCount\":").append(grid.dockCount())
                .append(",\"columns\":").append(grid.columns())
                .append(",\"rows\":").append(grid.rows())
                .append(",\"page\":").append(grid.pageIndex())
                .append(",\"pages\":").append(grid.pages())
                .append(",\"paging\":").append(grid.paging())
                .append(",\"pageOffset\":").append(grid.pageOffset() / density)
                .append(",\"music\":").append(music)
                .append(",\"revision\":").append(revision)
                .append(",\"sensors\":").append(sensors)
                .append(",\"touches\":").append(touches)
                .append(",\"gesture\":").append(sent == null ? "null" : sent.json)
                .append(",\"tiltX\":").append(tiltX)
                .append(",\"tiltY\":").append(tiltY);
        sentTurn=grid.appendTurn(packet);
        if (plainShader==null) plainShader=DesktopShaders.state(DesktopShaders.supported(host),false,false,"");
        packet.append(",\"shader\":").append(shader==null?plainShader:shader.status());
        if (pagerSubscribed && stage.pagerOwner() == this)
            grid.appendPager(packet,left,top,(now-started)*1e-9,activity instanceof DesktopPreviewActivity);
        // Object identity is the grid's publication token, even for equal-sized new pages.
        if (sentAnchors != anchors) {
            packet.append(",\"icons\":").append(anchors);
            sentAnchors = anchors;
        }
        view.event('I', packet.append('}').toString());
    }

    private void apply(String reply) {
        if (closed || failed) return;
        if ("L1".equals(reply) || "L0".equals(reply)) {
            live="L1".equals(reply) ? new LauncherPageTransform.Live() : null;
            stage.changed();
            return;
        }
        if (reply.startsWith("H")) {
            if (shader==null && reply.length()<=24577) {
                shader=new DesktopShaders(host,grid,reply.substring(1),()->{
                    stage.changed();
                    if (shader!=null && !shader.warning.isEmpty()) shaderWarning.accept(shader.warning);
                });
                if (!shader.warning.isEmpty()) shaderWarning.accept(shader.warning);
                stage.changed();
            }
            return;
        }
        if (reply.startsWith("T")) {
            try {
                pageTransform = reply.equals("T0") ? null : new LauncherPageTransform(reply.substring(1));
                stage.changed();
            } catch (IllegalArgumentException invalid) {
                fail("翻页转场数据无效，请检查参数是否为有限数字");
            }
            return;
        }
        if ("Q1".equals(reply) || "Q0".equals(reply)) {
            pagerSubscribed = reply.equals("Q1");
            pagerDrawn = false;
            stage.changed();
            return;
        }
        if (awaiting == null || !reply.startsWith(awaiting)) return;
        int start = awaiting.length();
        awaiting = null;
        // Keep the trusted host's last complete packet even when the page changed in flight.
        // A repeat must still be decoded for new anchors and for a real gesture's authority.
        boolean same = reply.length() == start + 1 && reply.charAt(start) == '=';
        if (!same) {
            lastPager = reply.startsWith("!", start);
            lastResult = reply;
            lastOffset = lastPager ? start+1 : start;
        }
        if (generation != grid.generation()) return;
        if (same && lastResult == null) { fail("桌面程序缺少首帧数据"); return; }
        boolean drawn = pagerSubscribed && lastPager && stage.pagerOwner() == this;
        if (same && drawn == pagerDrawn && sent == null && decodedAnchors == sentAnchors && !grid.paging() && !allowArt) {
            stage.unchanged();
            return;
        }
        try {
            String raw=lastResult;
            int offset=lastOffset;
            if (raw.startsWith("~",offset)) {
                int separator=raw.indexOf('|',offset);
                if (separator<offset+2) throw new JSONException("invalid frame");
                JSONArray extra=new JSONArray(raw.substring(offset+1,separator));
                if (live!=null && !extra.isNull(0)) live.update(sentTurn,extra.getJSONArray(0));
                if (shader!=null && !extra.isNull(1)) shader.uniforms(extra.getJSONArray(1));
                offset=separator+1;
            }
            int count=rows.start(raw,offset,targets.size());
            boolean scene=rows.scene;
            absolute=rows.absolute;
            if (poses.length != count) {
                poses = new DesktopStage.Pose[count];
                for (int i=0; i<poses.length; i++) poses[i] = new DesktopStage.Pose();
            }
            for (int i=0; i<poses.length; i++) {
                View icon = targets.get(i);
                int fields=rows.next();
                DesktopStage.Pose p = poses[i];
                float w = icon.getWidth() * .5f, h = icon.getHeight() * .5f;
                if (absolute) {
                    // Decode to cell-relative offsets before combining. Clamp the final pose only once.
                    p.dx = rows.get(0, density, left, left + grid.getWidth()) - left - w - icon.getLeft();
                    p.dy = rows.get(1, density, top, top + areaHeight) - top - h - icon.getTop();
                } else {
                    p.dx = rows.get(0, density, -w*.5f, w*.5f);
                    p.dy = rows.get(1, density, -h*.5f, h*.5f);
                }
                p.scale = scene ? rows.get(3, 1, .35f, 2.5f) : rows.get(3, 1, .72f, 1.22f);
                p.rz = scene ? rows.get(2, 1, -360000, 360000) % 360 : rows.get(2, 1, -35, 35);
                p.rx = fields > 4 ? rows.get(4, 1, -360000, 360000) % 360 : 0;
                p.ry = fields > 5 ? rows.get(5, 1, -360000, 360000) % 360 : 0;
                p.depth = fields > 6 ? rows.get(6, 1, -2000, 2000) : 0;
                p.alpha = fields > 7 ? rows.get(7, 1, .35f, 1) : 1;
            }
            JSONObject result=rows.finish();
            boolean full = !layer && scene && result.optBoolean("immersive");
            if (full != immersive) {
                if (changedAt != 0 && lastFrame - changedAt < 350_000_000L) {
                    fail("请保持 immersive 设置稳定，避免桌面布局反复切换");
                    return;
                }
                immersive = full;
                changedAt = lastFrame;
            }
            renderer=scene ? result.optString("renderer","") : "";
            labels = !scene || result.optBoolean("labels", true);
            boolean selfDrawn = scene && !grid.paging() && allowArt && revision == artSent && result.optBoolean("painted");
            controls(result);
            idle = scene && result.optBoolean("idle") && !overlay && !allowArt;
            // A transform-only script still runs, but contributes no full-screen WebView
            // texture. Keep this independent from the visibility used by audio and input.
            pagerDrawn = drawn;
            view.setAlpha(!scene || result.optBoolean("visual", true) || selfDrawn || overlay || pagerDrawn ? 1f : 0f);
            handover(selfDrawn);
            decodedAnchors = sentAnchors;
            stage.changed();
        } catch (JSONException invalid) {
            fail("请为当前页每个图标返回有效的变换数组，scene 每项需 4 到 8 个数字");
        }
    }

    private void controls(JSONObject result) {
        JSONObject c = result == null ? null : result.optJSONObject("controls");
        hold = c != null && c.optBoolean("hold");
        searchHold = c != null && c.optBoolean("searchHold");
        doubleTap = c != null && c.optBoolean("doubleTap");
        holdSlot = c == null ? "" : c.optString("holdSlot");
        doubleTapSlot = c == null ? "" : c.optString("doubleTapSlot");
        multi = c != null && c.optBoolean("multi");
        interact = result != null && result.optBoolean("interact");
        capture = result != null && result.optBoolean("capture") || c != null && c.optBoolean("swipe");
        boolean recent = sent != null && sent.actionable && !grid.paging()
                && android.os.SystemClock.uptimeMillis() - sent.created <= 1000;
        // A background layer cannot seize input by returning overlay on an idle frame.
        boolean show = c != null && c.optBoolean("overlay") && (overlay || recent);
        View target = overlay ? menuTarget : recent ? sent.target : null;
        menuTarget = show ? target : null;
        overlay = show;
        String action = result == null ? "" : result.optString("action", "");
        if (!recent || action.isEmpty() || !(activity instanceof LauncherActivity launcher)) return;
        int request = revision;
        main.post(() -> {
            if (!closed && !failed && request == revision && generation == grid.generation() && !grid.paging()
                    && launcher.hasWindowFocus()) launcher.sceneAction(action, target);
        });
    }

    static void name(View icon, boolean visible) {
        if (icon instanceof android.view.ViewGroup group && group.getChildCount() == 2)
            group.getChildAt(1).setVisibility(visible ? View.VISIBLE : View.GONE);
    }

    static float bounded(JSONArray row, int index, float factor, float low, float high) throws JSONException {
        Object number = row.get(index);
        if (!(number instanceof Number)) throw new JSONException("Invalid type");
        double value = ((Number) number).doubleValue();
        if (!Double.isFinite(value)) throw new JSONException("Invalid number");
        return (float) Math.max(low, Math.min(high, value * factor));
    }

    static void restore(View icon) {
        name(icon, true);
        icon.setAlpha(1);
        icon.setRotationX(0);
        icon.setRotationY(0);
        icon.setTranslationZ(0);
        icon.setTranslationX(0);
        icon.setTranslationY(0);
        icon.setRotation(0);
        icon.setScaleX(1);
        icon.setScaleY(1);
    }

    private void fail(String reason) {
        if (closed || failed) return;
        failed = true;
        // Don't tear down WebView during its message callback.
        main.post(() -> {
            if (closed) return;
            close();
            error.accept(reason);
        });
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        clock.removeFrameCallback(this);
        main.removeCallbacksAndMessages(null);
        if (stream != null) { stream.close(); stream = null; }
        if (shader!=null) { shader.close(); shader=null; }
        stage.detach(this);
        targets.clear();
        gestures.clear();
        if (view != null) {
            view.close();
            host.removeView(view);
            view = null;
        }
    }
}
