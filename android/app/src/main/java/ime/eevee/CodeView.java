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
    private long tap;
    private Consumer<JSONObject> commands;
    private Consumer<String> desktopReply;
    private Runnable connected;
    private SynthBus sound;
    private boolean soundPaused;
    private String workId;
    private EeveeRuntime runtime;

    void work(String id) { workId = id; }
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
        if (sound != null) sound.pause(!visible || soundPaused);
    }

    void bindDesktop(Consumer<String> reply, Runnable ready) {
        bindDesktop(reply, ready, false, false);
    }

    void bindDesktop(Consumer<String> reply, Runnable ready, boolean shared, boolean layer) {
        // Canvas backing-store budget, not the viewport or the native icon/hit grid.
        desktopPixels = shared ? (layer ? 480_000 : 750_000) : 1_100_000;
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

    boolean takeTap() {
        boolean recent = tap != 0 && SystemClock.uptimeMillis() - tap <= 850;
        tap = 0;
        return recent;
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
            if (SynthBus.uses(source)) {
                sound = new SynthBus(getContext(), source, CodeBook.title(source));
                sound.listen(active -> event('V', String.valueOf(active)));
                pauseSound(soundPaused);
            }
            // Exact target for postWebMessage, fresh per run. The URL is a base only, never fetched.
            String origin = "https://" + UUID.randomUUID() + ".invalid/";
            String initial = savedJson == null || savedJson.trim().isEmpty() ? "{}" : savedJson;
            if (unified) runtime = new EeveeRuntime(this, source, workId, initial, windowId, desktopReply != null, save);
            String payload = new JSONObject().put("source", source).put("saved", unified ? runtime.state() : initial)
                    .put("runtime", unified ? runtime.descriptor() : null)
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
            if (!windowId.isEmpty() || desktopReply != null) {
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
        switch (msg.charAt(0)) {
            case 'R' -> {
                if (ready) return;
                ready = true;
                if (runtime != null) runtime.ready();
                if (sound != null) event('V', String.valueOf(sound.enabled()));
                if (connected != null) connected.run();
                drain();
            }
            case 'I' -> {
                if (desktopReply != null && msg.length() <= 32768) desktopReply.accept(msg.substring(1));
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
            case 'C' -> { cameraBusy = false; drain(); }
            case 'S' -> { sensorsBusy = false; drain(); }
            case 'J', 'K', 'N' -> {
                if (runtime == null || msg.length() > 65537) return;
                try {
                    JSONObject obj = new JSONObject(msg.substring(1));
                    if (msg.charAt(0) == 'J') runtime.call(obj);
                    else if (msg.charAt(0) == 'K') runtime.patch(obj);
                    else if (msg.length() <= 4097) runtime.emit(obj);
                } catch (JSONException invalid) {
                    fail(msg.charAt(0) == 'K' ? "请检查存档格式，所有窗口合计最多 16 KiB" : "运行请求格式有误");
                }
            }
            case 'D' -> {
                if (runtime != null) return;
                String raw = msg.substring(1);
                if (save != null && raw.startsWith("{") && raw.getBytes(StandardCharsets.UTF_8).length <= 16384)
                    save.accept(raw);
            }
            case 'E' -> fail(msg.substring(1, Math.min(msg.length(), 241))
                    .replaceAll("[\\p{Cntrl}\\u202A-\\u202E\\u2066-\\u2069]", " ").trim());
        }
    }

    // Keep just the newest pending sample of either type when a drawing frame is slow.
    void camera(String frameJson) {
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
