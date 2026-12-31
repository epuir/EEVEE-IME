package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.net.Uri;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.webkit.CookieManager;
import android.webkit.PermissionRequest;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.WebChromeClient;
import android.webkit.WebMessage;
import android.webkit.WebMessagePort;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.UUID;
import java.util.function.Consumer;

/** Local HTML app host. No JavaScript interfaces, intent dispatch, URL loader or Android permission proxy. */
@SuppressLint("ViewConstructor")
final class CodeView extends FrameLayout {
    private static final int STARTUP_MS = 12000, RESPONSE_MS = 5000, PULSE_MS = 1250;
    // Only the bundled, immutable shell is shared. Origins, code, ports and state are per view.
    private static String plainHost, physicsHost;
    private int desktopPixels;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Consumer<String> onError, save;
    private WebView browser;
    private WebMessagePort channel;
    private boolean ready, closed, waiting, cameraBusy, sensorsBusy;
    private String latestCamera, latestSensors;
    private long deadline;
    private String windowId = "", latestMusic;
    private boolean musicBusy;
    private boolean widget;
    private boolean widgetAudible;
    private long tap;
    private Consumer<JSONObject> commands;
    private Consumer<String> desktopReply;
    private Runnable connected;
    private SynthBus sound;
    private boolean soundPaused;
    private String workId;
    private EeveeRuntime runtime;
    private Consumer<String> trial;

    void trial(boolean desktop,Consumer<String> observer) {
        if (browser!=null || observer==null) throw new IllegalStateException("not an empty host");
        trial=observer;
        if (desktop) {
            desktopReply=observer;
            desktopPixels=260000;
        }
    }

    void work(String id) { workId = id; }
    void resumeLinks() { if (runtime!=null) runtime.resume(); }
    void manageLinks() { if (runtime!=null) runtime.manageDevices(); }
    void disconnectLinks() { if (runtime!=null) runtime.disconnect(); }
    boolean linkPermission(int code,String[] names,int[] grants) {
        return runtime!=null && runtime.permission(code,names,grants);
    }
    boolean picking() { return runtime != null && runtime.picking(); }
    boolean toolResult(int request, int result, android.content.Intent data) {
        return runtime != null && runtime.result(request, result, data);
    }

    void point(float x, float y, boolean down) {
        if (runtime != null) runtime.point(x, y, down);
    }

    // Startup code can issue a request before DOMContentLoaded. The private port is already bound.
    void runtimeEvent(char kind, String json) {
        if (runtime != null && !closed) send(kind + json);
    }

    void pauseSound(boolean paused) {
        soundPaused = paused;
        if (paused && runtime != null) runtime.pause();
        if (sound != null) sound.pause(paused || !isShown() || getWindowVisibility() != VISIBLE);
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        if (runtime!=null) runtime.visibility(visible && !soundPaused);
        if (sound != null) sound.pause(!visible || soundPaused);
    }

    static int pixelBudget(Context c) {
        android.app.ActivityManager am=c.getSystemService(android.app.ActivityManager.class);
        android.util.DisplayMetrics metrics=c.getResources().getDisplayMetrics();
        int limit=am==null || am.isLowRamDevice()?1_100_000:am.getMemoryClass()>=256?4_500_000:2_500_000;
        return (int)Math.min(limit,Math.max(1_100_000L,(long)metrics.widthPixels*metrics.heightPixels));
    }

    void showFinder() {
        setBackgroundColor(android.graphics.Color.BLACK);
    }

    void bindDesktop(Consumer<String> reply, Runnable ready) {
        bindDesktop(reply, ready, false, false);
    }

    void bindDesktop(Consumer<String> reply, Runnable ready, boolean shared, boolean layer) {
        // Canvas backing-store budget, not the viewport or the native icon/hit grid.
        int pixels=pixelBudget(getContext());
        desktopPixels = shared ? (layer ? Math.max(480_000,pixels/3) : Math.max(750_000,pixels/2)) : pixels;
        desktopReply = reply;
        connected = ready;
        setDescendantFocusability(FOCUS_BLOCK_DESCENDANTS);
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
    }

    void bind(String name, Consumer<JSONObject> commands, Runnable connected) {
        if (!name.isEmpty() && !ProgramWindows.valid(name)) throw new IllegalArgumentException("无效窗口名称");
        windowId = name;
        this.commands = commands;
        this.connected = connected;
    }

    void bindWidget(String name, Consumer<JSONObject> commands, Runnable connected) {
        bind(name, commands, connected);
        widget = true;
        desktopPixels = Math.max(360_000,pixelBudget(getContext())/3);
    }

    void widgetSound(boolean enabled) {
        if (!widget) return;
        widgetAudible=enabled;
        if (sound!=null) sound.widgetSound(enabled);
    }

    private JSONObject descriptor() throws JSONException {
        if (runtime == null) return null;
        JSONObject info = runtime.descriptor();
        if (!widget) return info;
        // These are supported interfaces. Only the native sheet starts a stream.
        JSONArray caps = info.getJSONArray("capabilities");
        JSONArray local = new JSONArray();
        for (int i = 0; i < caps.length(); i++) {
            switch (caps.getString(i)) {
                case "physics", "filter", "effect", "state", "events", "window", "music", "sound", "speech", "media", "notifications", "system", "haptics" -> local.put(caps.getString(i));
            }
        }
        JSONArray signals=new JSONArray();
        for (Signal s:DesktopSensors.inputs(getContext(),-1)) signals.put(s.available.replace("Available",""));
        if (signals.length()>0) local.put("sensors");
        if ("main".equals(windowId) && getContext().getPackageManager().hasSystemFeature(
                android.content.pm.PackageManager.FEATURE_CAMERA_ANY)) local.put("camera");
        return info.put("capabilities",local).put("signals",signals);
    }

    @Override public boolean dispatchTouchEvent(android.view.MotionEvent event) {
        if (desktopReply != null) return false;
        if (runtime != null) runtime.touch(event);
        int blocked = android.view.MotionEvent.FLAG_WINDOW_IS_OBSCURED;
        if (runtime != null && android.os.Build.VERSION.SDK_INT >= 29)
            blocked |= android.view.MotionEvent.FLAG_WINDOW_IS_PARTIALLY_OBSCURED;
        if (event.getActionMasked() == android.view.MotionEvent.ACTION_UP && (event.getFlags() & blocked) == 0)
            tap = SystemClock.uptimeMillis();
        else tap = 0;
        return super.dispatchTouchEvent(event);
    }

    boolean audible() {
        return sound!=null && sound.enabled() && !soundPaused && isShown() && getWindowVisibility()==VISIBLE;
    }

    boolean takeTap() {
        boolean recent = tap != 0 && SystemClock.uptimeMillis() - tap <= 850;
        tap = 0;
        return recent;
    }

    // A JS reply can arrive before Chromium has composited its first painted frame.
    void afterPaint(Runnable ready) {
        WebView active=browser;
        if (active==null) return;
        active.postVisualStateCallback(0,new WebView.VisualStateCallback() {
            @Override public void onComplete(long id) {
                if (browser==active) ready.run();
            }
        });
    }

    void event(char kind, String json) {
        if (ready && !closed) send(kind + json);
    }

    void music(String json) {
        if (closed || browser == null) return;
        latestMusic = json;
        drain();
    }

    CodeView(Context context, Consumer<String> error, Consumer<String> save) {
        super(context);
        onError = error;
        this.save = save;
        setImportantForAutofill(IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
    }

    private String asset(String name) throws IOException {
        try (InputStream stream = getContext().getAssets().open("code/" + name);
             ByteArrayOutputStream bytes = new ByteArrayOutputStream()) {
            byte[] data = new byte[4096];
            for (int n; (n = stream.read(data)) != -1;) bytes.write(data, 0, n);
            return bytes.toString("UTF-8");
        }
    }

    private String host(boolean physics) throws IOException {
        if (plainHost == null) plainHost = asset("host.html");
        if (!physics) return plainHost;
        if (physicsHost == null) physicsHost = plainHost.replace("/* desktop library */", asset("physics.js"));
        return physicsHost;
    }

    @SuppressLint("SetJavaScriptEnabled")
    void load(String source, String savedJson) {
        if (closed) return;
        release();
        try {
            boolean unified = EeveeRuntime.uses(source);
            String shell = host(desktopReply != null || unified);
            if (trial==null && SynthBus.uses(source)) {
                sound = widget ? SynthBus.widget(getContext(),source,CodeBook.title(source))
                        : new SynthBus(getContext(), source, CodeBook.title(source));
                if (widget) sound.widgetSound(widgetAudible);
                sound.listen(active -> {
                    if (!active && runtime!=null) runtime.stopSpeech();
                    event('V', String.valueOf(active));
                });
                pauseSound(soundPaused);
            }
            // Exact target for postWebMessage, fresh per run. The URL is a base only, never fetched.
            String origin = "https://" + UUID.randomUUID() + ".invalid/";
            String initial = savedJson == null || savedJson.trim().isEmpty() ? "{}" : savedJson;
            if (unified && trial==null) runtime = new EeveeRuntime(this, source, workId, initial, windowId, desktopReply != null, save);
            JSONObject info=descriptor();
            if (trial!=null && unified) info=new JSONObject().put("host",desktopReply==null?"app":"desktop")
                    .put("capabilities",new JSONArray().put("physics").put("state")).put("signals",new JSONArray());
            String payload = new JSONObject().put("source", source).put("saved", runtime!=null ? runtime.state() : initial)
                    .put("trial",trial!=null).put("runtime",info).put("widget", widget)
                    .put("canvasHost",(trial!=null || getContext() instanceof CodeRunActivity) && !widget && desktopReply==null && windowId.isEmpty())
                    .put("cameraHost",getContext() instanceof CodeRunActivity && source.contains("camera"))
                    .put("audible", sound != null && sound.enabled())
                    .put("desktopPixels", desktopPixels)
                    .put("windowId", windowId).put("desktop", desktopReply != null).toString();
            WebView view = new WebView(getContext());
            if (desktopReply != null) {
                view.setFocusableInTouchMode(false);
                view.setFocusable(false);
                view.setVerticalScrollBarEnabled(false);
                view.setHorizontalScrollBarEnabled(false);
            }
            if (!windowId.isEmpty() || desktopReply != null || getContext() instanceof CodeRunActivity) {
                view.setBackgroundColor(android.graphics.Color.TRANSPARENT);
                view.setOverScrollMode(OVER_SCROLL_NEVER);
            }
            browser = view;
            view.setSaveEnabled(false);
            view.setImportantForAutofill(IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
            view.setFilterTouchesWhenObscured(true);
            view.setLongClickable(false);
            view.setOnLongClickListener(v -> true);
            view.setDownloadListener((url, agent, disposition, type, size) -> { });
            WebSettings settings = view.getSettings();
            settings.setBlockNetworkLoads(true);
            settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
            settings.setAllowFileAccess(false);
            settings.setAllowContentAccess(false);
            settings.setCacheMode(WebSettings.LOAD_NO_CACHE);
            settings.setDomStorageEnabled(false);
            settings.setGeolocationEnabled(false);
            settings.setJavaScriptCanOpenWindowsAutomatically(false);
            settings.setSupportMultipleWindows(true); // ChromeClient denies all window creation.
            settings.setMediaPlaybackRequiresUserGesture(true);
            settings.setJavaScriptEnabled(true);
            CookieManager.getInstance().setAcceptThirdPartyCookies(view, false);
            view.setWebChromeClient(new WebChromeClient() {
                @Override public void onPermissionRequest(PermissionRequest request) { request.deny(); }
            });
            view.setWebViewClient(new WebViewClient() {
                @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest req) {
                    return true;
                }

                @Override public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest req) {
                    return new WebResourceResponse("text/plain", "UTF-8", new ByteArrayInputStream(new byte[0]));
                }

                @Override public void onPageFinished(WebView v, String url) {
                    if (v != browser || channel != null || !origin.equals(url)) return;
                    try {
                        WebMessagePort[] pair = v.createWebMessageChannel();
                        channel = pair[0];
                        channel.setWebMessageCallback(new WebMessagePort.WebMessageCallback() {
                            @Override public void onMessage(WebMessagePort port, WebMessage packet) {
                                if (port == channel && browser == v) receive(packet.getData());
                            }
                        });
                        v.postWebMessage(new WebMessage(payload, new WebMessagePort[]{pair[1]}), Uri.parse(origin));
                    } catch (RuntimeException unsupported) {
                        fail("当前系统 WebView 无法建立离线通信，请更新后重试");
                    }
                }

                @Override public boolean onRenderProcessGone(WebView v, RenderProcessGoneDetail detail) {
                    if (browser == v) fail("系统已回收小应用画面，请重新运行");
                    return true;
                }
            });
            addView(view, new LayoutParams(-1, -1));
            view.loadDataWithBaseURL(origin, shell, "text/html", "utf-8", null);
            deadline = SystemClock.uptimeMillis() + STARTUP_MS;
            main.postDelayed(watchdog, PULSE_MS);
        } catch (IOException | JSONException | RuntimeException unavailable) {
            fail("无法启动小应用，请检查系统 WebView");
        }
    }

    boolean ready() { return ready; }

    private void receive(String msg) {
        if (msg == null || msg.isEmpty()) return;
        // No persistent state, Android bridges, permissions, actions or real input in the trial host.
        if (trial!=null) {
            if ("R".equals(msg)) ready=true;
            if ("P".equals(msg)) { waiting=false; return; }
            if (msg.length()<=32768) trial.accept(msg);
            return;
        }
        switch (msg.charAt(0)) {
            case 'R' -> {
                if (ready) return;
                ready = true;
                if (runtime != null) runtime.ready();
                if (sound != null) { event('V', String.valueOf(sound.enabled())); sound.studioReady(); }
                if (connected != null) connected.run();
                drain();
            }
            case 'I' -> {
                if (desktopReply != null && msg.length() <= 32768) desktopReply.accept(msg.substring(1));
            }
            case 'Z' -> {
                if (sound == null || msg.length() < 2 || msg.length() > StudioSession.LIMIT + 2 || soundPaused) return;
                StudioSession session = sound.studio(data -> event('Z', data));
                if (!widget && desktopReply == null && windowId.isEmpty() && getContext() instanceof CodeRunActivity page) {
                    page.connectStudio(this, session);
                    session.accept(msg.substring(1), () -> {
                        if (!page.active(this) || !takeTap()) return null;
                        long tapped = SystemClock.uptimeMillis();
                        return (kind, slot, score) -> {
                            if (page.active(this) && SystemClock.uptimeMillis() - tapped < 4500)
                                page.studioAction(kind, slot, score);
                        };
                    });
                } else {
                    session.listenToWork(getContext(), workId);
                    session.accept(msg.substring(1), null);
                }
            }
            case 'X' -> {
                if (!widget && desktopReply == null && windowId.isEmpty() &&
                        getContext() instanceof CodeRunActivity page) page.receiveCanvas(this,msg);
            }
            case 'Y' -> {
                if (sound != null && msg.length() <= 4097) sound.send(msg.substring(1));
            }
            case 'W' -> {
                if (commands != null && msg.length() <= 2049) {
                    try { commands.accept(new JSONObject(msg.substring(1))); }
                    catch (JSONException invalid) { /* Ignore malformed window operations. */ }
                }
            }
            case 'M' -> { musicBusy = false; drain(); }
            case 'P' -> waiting = false;
            case 'C' -> { cameraBusy = false; framePending=latestCamera!=null; drain(); }
            case 'S' -> { sensorsBusy = false; drain(); }
            case 'J', 'K', 'N' -> {
                if (runtime == null || msg.length() > (msg.charAt(0)=='K'?CodeBook.STATE_BYTES+3:262145)) return;
                try {
                    JSONObject obj = new JSONObject(msg.substring(1));
                    if (msg.charAt(0) == 'J') runtime.call(obj);
                    else if (msg.charAt(0) == 'K') runtime.patch(obj);
                    else if (msg.length() <= 4097) runtime.emit(obj);
                } catch (JSONException invalid) {
                    fail(msg.charAt(0) == 'K' ? "请检查存档格式，所有窗口合计最多 256 KiB" : "运行请求格式有误");
                }
            }
            case 'D' -> {
                if (runtime != null) return;
                String raw = msg.substring(1);
                if (save != null && raw.startsWith("{") && CodeBook.validState(raw))
                    save.accept(raw);
            }
            case 'E' -> fail(msg.substring(1, Math.min(msg.length(), 241))
                    .replaceAll("[\\p{Cntrl}\\u202A-\\u202E\\u2066-\\u2069]", " ").trim());
        }
    }

    // Keep just the newest pending sample of either type when a drawing frame is slow.
    private volatile boolean framePending;
    boolean canProcessFrame() { return !framePending; }

    void camera(String frameJson) {
        framePending=frameJson!=null;
        if (closed || browser == null) return;
        latestCamera = frameJson == null ? "null" : frameJson;
        drain();
    }

    void sensors(String valuesJson) {
        if (closed || browser == null) return;
        latestSensors = valuesJson == null ? "{}" : valuesJson;
        drain();
    }

    private void drain() {
        if (!ready) return;
        if (!musicBusy && latestMusic != null) {
            musicBusy = true;
            send("M" + latestMusic);
            latestMusic = null;
        }
        if (!cameraBusy && latestCamera != null) {
            cameraBusy = true;
            send("C" + latestCamera);
            latestCamera = null;
        }
        if (!sensorsBusy && latestSensors != null) {
            sensorsBusy = true;
            send("S" + latestSensors);
            latestSensors = null;
        }
    }

    private void send(String message) {
        if (channel == null) return;
        try { channel.postMessage(new WebMessage(message)); }
        catch (RuntimeException unavailable) { fail("小应用通信已中断，请重新运行"); }
    }

    // Ping all the way into the guest event loop. Do not terminate a renderer shared by other WebViews.
    private final Runnable watchdog = new Runnable() {
        @Override public void run() {
            if (browser == null) return;
            long now = SystemClock.uptimeMillis();
            if (!isAttachedToWindow() || getWindowVisibility() != VISIBLE) {
                deadline = now + (ready ? RESPONSE_MS : STARTUP_MS);
            } else if (ready && !waiting) {
                deadline = now + RESPONSE_MS;
                waiting = true;
                send("P");
            } else if (now >= deadline) {
                fail(ready ? "代码运行超时，请检查循环或减少计算量" : "小应用启动超时，请检查代码或更新系统 WebView");
                return;
            }
            if (browser != null) main.postDelayed(this, PULSE_MS);
        }
    };

    private void fail(String reason) {
        if (closed) return;
        release();
        if (onError != null) onError.accept(reason.isEmpty() ? "小应用运行出错" : reason);
    }

    private void release() {
        main.removeCallbacks(watchdog);
        if (runtime != null) { runtime.close(); runtime = null; }
        if (sound != null) { sound.close(); sound = null; }
        ready = waiting = cameraBusy = sensorsBusy = musicBusy = false;
        latestCamera = latestSensors = latestMusic = null;
        framePending=false;
        tap = 0;
        WebMessagePort old = channel;
        channel = null;
        if (old != null) {
            try { old.close(); } catch (RuntimeException ignored) { /* Renderer gone. */ }
        }
        WebView view = browser;
        browser = null;
        if (view != null) {
            removeView(view);
            view.destroy();
        }
    }

    void close() {
        closed = true;
        release();
    }

    @Override protected void onDetachedFromWindow() {
        close();
        super.onDetachedFromWindow();
    }
}
