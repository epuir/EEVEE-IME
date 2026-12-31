package ime.eevee;

import android.content.Context;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.graphics.Point;
import android.graphics.drawable.GradientDrawable;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.Display;
import android.view.Gravity;
import android.view.WindowManager;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.EnumSet;
import java.util.LinkedHashMap;
import java.util.function.Consumer;
import java.util.regex.Pattern;

import static android.view.WindowManager.LayoutParams;

/** One saved document, rendered in independently sized application windows. Main thread only. */
final class ProgramWindows {
    static final int MAX_WINDOWS = 6;
    private static final Pattern NAME = Pattern.compile("[a-zA-Z][a-zA-Z0-9_-]{0,23}");
    private static final Pattern API = Pattern.compile("(?i)\\bee\\s*\\.\\s*(?:window|floating|createWindow|onMusic|onApps|launch|closeWindow)|eevee-window");
    static boolean windowApi(String code) { return code != null && API.matcher(code).find(); }
    static boolean uses(String code) { return windowApi(code) || EeveeRuntime.uses(code); }
    static boolean valid(String name) { return name != null && NAME.matcher(name).matches(); }

    static final class Bounds {
        private final boolean embedded;
        private String anchor = "center";
        private int width = 260, height = 320, x, y, radius = 18;
        int left, top, w, h, corner;

        Bounds() { this(false); }

        private Bounds(boolean embedded) {
            this.embedded = embedded;
            if (embedded) {
                width = height = Integer.MAX_VALUE;
                radius = 0;
            }
        }

        private static int value(JSONObject options, String key, int fallback, int min, int max) {
            if (options == null || !(options.opt(key) instanceof Number)) return fallback;
            double raw = options.optDouble(key, fallback);
            return Double.isFinite(raw) ? (int)Math.round(Math.max(min, Math.min(max, raw))) : fallback;
        }

        // A widget owns the area reserved for it by LauncherGrid. Its virtual
        // windows may fill that area, but never create a WindowManager window.
        static Bounds widget() { return new Bounds(true); }

        void apply(JSONObject options, int sw, int sh) {
            if (options != null) {
                String side = options.optString("anchor", "");
                if (side.matches("center|left|right|top|bottom|top-left|top-right|bottom-left|bottom-right")) anchor = side;
                width = value(options, "width", width, 20, 1500);
                height = value(options, "height", height, 20, 1500);
                radius = value(options, "radius", radius, 0, 750);
                x = value(options, "x", x, -4096, 4096);
                y = value(options, "y", y, -4096, 4096);
            }
            // Preserve the touchable-area limit for all real overlays.
            w = Math.max(1, Math.min(width, embedded ? sw : sw - 8));
            h = Math.max(1, Math.min(height, embedded ? sh : sh - 8));
            if (!embedded && (long)w * h > sw * sh * .54) h = Math.max(1, (int)(sw * sh * .54 / w));
            corner = Math.min(radius, Math.min(w,h)/2);
            int ox = anchor.endsWith("left") ? 0 : anchor.endsWith("right") ? sw - w : (sw - w) / 2;
            int oy = anchor.startsWith("top") ? 0 : anchor.startsWith("bottom") ? sh - h : (sh - h) / 2;
            left = Math.max(0, Math.min(sw-w, ox+x));
            top = Math.max(0, Math.min(sh-h, oy+y));
        }

        String json(int sw, int sh) {
            return "{\"left\":"+left+",\"top\":"+top+",\"width\":"+w+",\"height\":"+h
                    +",\"screenWidth\":"+sw+",\"screenHeight\":"+sh+",\"radius\":"+corner+"}";
        }
    }

    private final Context app;
    final String id, title;
    private final String code;
    final boolean music, runtime;
    private final EnumSet<Signal> signals = EnumSet.noneOf(Signal.class);
    private final LinkedHashMap<String,Panel> panels = new LinkedHashMap<>();
    private final ArrayDeque<String> log = new ArrayDeque<>();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Consumer<String> finish;
    private final Runnable changed;
    private final ArrayDeque<Long> births = new ArrayDeque<>();
    private Context ui;
    private WindowManager manager;
    private ProgramApps apps;
    private int sw, sh;
    private float density;
    private SensorFeed sensors;
    private String data, appList, musicState = "{\"status\":\"off\"}";
    private boolean pendingStop;
    boolean paused;

    ProgramWindows(Context app, String id, String code, int mask, boolean music,
                   Consumer<String> finish, Runnable changed) {
        this.app = app;
        this.id = id;
        this.code = code;
        runtime = EeveeRuntime.uses(code);
        title = CodeBook.title(code);
        this.music = music;
        this.finish = finish;
        this.changed = changed;
        for (Signal s : Signal.values())
            if (!s.sensitive() && (mask & (1 << s.ordinal())) != 0 && s.supported(app)) signals.add(s);
    }

    String logs() { return String.join("\n", log); }
    int count() { return panels.size(); }
    boolean visible() { return !panels.isEmpty() && !paused && !pendingStop; }

    private void record(String message) {
        if (log.size() == 32) log.removeFirst();
        log.addLast(android.text.format.DateFormat.format("HH:mm:ss", System.currentTimeMillis())
                + "   " + message.substring(0, Math.min(160, message.length())).replaceAll("[\\p{Cntrl}\\u202A-\\u202E\\u2066-\\u2069]", " "));
    }

    @SuppressWarnings("deprecation")
    void show() {
        if (paused || pendingStop || !panels.isEmpty()) return;
        Display display = app.getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
        ui = Build.VERSION.SDK_INT >= 30
                ? app.createDisplayContext(display).createWindowContext(LayoutParams.TYPE_APPLICATION_OVERLAY, null) : app;
        manager = ui.getSystemService(WindowManager.class);
        density = ui.getResources().getDisplayMetrics().density;
        Point size = new Point();
        if (Build.VERSION.SDK_INT >= 30) {
            android.view.WindowMetrics metrics = manager.getCurrentWindowMetrics();
            android.graphics.Insets bars = metrics.getWindowInsets().getInsetsIgnoringVisibility(
                    android.view.WindowInsets.Type.systemBars() | android.view.WindowInsets.Type.displayCutout());
            size.set(metrics.getBounds().width() - bars.left - bars.right,
                    metrics.getBounds().height() - bars.top - bars.bottom);
        } else {
            display.getSize(size);
            size.y -= dp(24);
        }
        sw = Math.round(size.x / density);
        sh = Math.round(size.y / density);
        if (sw < 100 || sh < 100) throw new IllegalStateException("屏幕空间不足");
        apps = new ProgramApps(ui, id);
        appList = apps.json();
        data = CodeBook.data(app, id);
        create("main", null);
        if (!signals.isEmpty()) {
            SensorFrame frame = new SensorFrame();
            Panel owner = panels.get("main");
            class Delivery implements Runnable {
                boolean queued;
                @Override public void run() {
                    queued = false;
                    if (panels.get("main") != owner || !visible()) return;
                    String sample = frame.json();
                    for (Panel p : panels.values()) p.view.sensors(sample);
                }
            }
            Delivery send = new Delivery();
            sensors = new SensorFeed(owner.view, (s,v) -> {
                frame.sample(s, v);
                if (!send.queued) {
                    send.queued = true;
                    owner.view.postOnAnimation(send);
                }
            });
            sensors.start(signals);
        }
    }

    void music(String json) {
        if (!visible() || !music) return;
        musicState = json;
        for (Panel p : panels.values()) p.view.music(json);
    }

    void refreshApps() {
        if (apps == null) return;
        apps.close();
        apps = new ProgramApps(ui, id);
        appList = apps.json();
        for (Panel p : panels.values()) p.view.event('A', appList);
    }

    void hide() {
        if (sensors != null) sensors.stop();
        sensors = null;
        if (apps != null) apps.close();
        apps = null;
        appList = null;
        for (Panel panel : new ArrayList<>(panels.values())) panel.remove();
        panels.clear();
        births.clear();
        handler.removeCallbacksAndMessages(null);
        ui = null;
        manager = null;
        musicState = "{\"status\":\"off\"}";
    }

    void conceal(boolean hidden) {
        for (Panel panel : panels.values()) {
            panel.view.setVisibility(hidden ? android.view.View.INVISIBLE : android.view.View.VISIBLE);
        }
    }

    void pause(boolean value) {
        paused = value;
        if (value) hide();
        record(value ? "已暂停，释放窗口和感应" : "从本机存档启动");
    }

    private void end(String error) {
        if (pendingStop) return;
        pendingStop = true;
        // Never destroy a WebView from inside its own WebMessagePort callback.
        new Handler(Looper.getMainLooper()).post(() -> {
            if (MiniService.program(id) == this) finish.accept(error);
        });
    }

    private int dp(int n) { return Math.round(n * density); }

    private void create(String name, JSONObject config) {
        Panel existing = panels.get(name);
        if (existing != null) { existing.layout(config); return; }
        long now = SystemClock.uptimeMillis();
        while (!births.isEmpty() && now-births.peekFirst() > 10000) births.removeFirst();
        if (!valid(name) || panels.size() >= MAX_WINDOWS || births.size() >= 8) {
            record("未创建窗口，请检查名称、数量和频率");
            return;
        }
        births.addLast(now);
        Panel panel = new Panel(name);
        panels.put(name, panel);
        panel.attach(config);
        record("启动窗口 " + name);
        if (!"main".equals(name)) changed.run();
    }

    private final class Panel {
        final String name;
        final Bounds bounds = new Bounds();
        final CodeView view;
        final LayoutParams params;
        boolean attached;
        String lastLayout = "";
        final GradientDrawable shape = new GradientDrawable();

        @android.annotation.SuppressLint("RtlHardcoded")
        Panel(String name) {
            this.name = name;
            view = new CodeView(ui, reason -> {
                if (panels.get(name) == this) end(reason);
            }, json -> {
                if (panels.get(name) == this && "main".equals(name)) {
                    data = json;
                    CodeBook.save(app, id, data);
                }
            });
            view.work(id);
            view.bind(name, this::command, () -> {
                if (panels.get(name) != this) return;
                layout(null);
                view.event('A', appList);
                view.music(musicState);
            });
            shape.setColor(Color.TRANSPARENT);
            view.setBackground(shape);
            view.setClipToOutline(true);
            params = new LayoutParams(dp(24), dp(24), LayoutParams.TYPE_APPLICATION_OVERLAY,
                    LayoutParams.FLAG_NOT_FOCUSABLE | LayoutParams.FLAG_NOT_TOUCH_MODAL
                            | LayoutParams.FLAG_HARDWARE_ACCELERATED, PixelFormat.TRANSLUCENT);
            params.gravity = Gravity.LEFT | Gravity.TOP;
            params.setTitle("EEVEE program " + name);
        }

        void attach(JSONObject config) {
            bounds.apply(config, sw, sh);
            params.x = dp(bounds.left);
            params.y = dp(bounds.top);
            manager.addView(view, params);
            attached = true;
            if (MiniService.managing()) view.setVisibility(android.view.View.INVISIBLE);
            view.load(code, data);
        }

        void layout(JSONObject config) {
            bounds.apply(config, sw, sh);
            if (!view.ready() || !attached) return;
            String spec = bounds.json(sw, sh);
            if (spec.equals(lastLayout)) return;
            lastLayout = spec;
            params.x = dp(bounds.left);
            params.y = dp(bounds.top);
            params.width = dp(bounds.w);
            params.height = dp(bounds.h);
            shape.setCornerRadius(dp(bounds.corner));
            view.invalidateOutline();
            try { manager.updateViewLayout(view, params); }
            catch (RuntimeException failure) { end("系统未允许调整窗口"); return; }
            view.event('B', spec);
        }

        void command(JSONObject message) {
            if (panels.get(name) != this || pendingStop || !attached) return;
            String target = message.optString("name", "");
            JSONObject config = message.optJSONObject("arg");
            try {
                switch (message.optString("op")) {
                    case "bounds" -> { if (config != null) layout(config); }
                    case "create" -> {
                        if (name.equals("main") && !target.equals("main")) create(target, config);
                    }
                    case "close" -> {
                        if (target.equals("main") && name.equals("main")) end("");
                        else if (!target.equals("main") && (name.equals("main") || name.equals(target))) {
                            Panel old = panels.get(target);
                            if (old != null) handler.post(() -> {
                                if (!panels.remove(target, old)) return;
                                old.remove();
                                record("关闭窗口 " + target);
                                changed.run();
                            });
                        }
                    }
                    case "launch" -> {
                        if (view.takeTap() && apps != null) apps.launch(view, message.optString("arg", ""));
                    }
                    case "log" -> record(name + " · " + message.optString("arg", ""));
                    case "post" -> {
                        Panel dest = panels.get(target);
                        if (dest != null) dest.view.event('N', new JSONObject()
                                .put("from", name).put("data", message.opt("arg")).toString());
                    }
                }
            } catch (JSONException | RuntimeException failure) {
                end("窗口请求未完成，已停止程序");
            }
        }

        void remove() {
            boolean added = attached;
            attached = false;
            view.close();
            if (added) try { manager.removeViewImmediate(view); }
            catch (RuntimeException ignored) { /* Already detached by WindowManager. */ }
        }
    }
}
