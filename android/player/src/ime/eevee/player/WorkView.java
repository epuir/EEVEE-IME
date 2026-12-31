package ime.eevee.player;

import android.annotation.SuppressLint;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.res.ColorStateList;
import android.content.res.Configuration;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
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
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.Iterator;
import java.util.UUID;

import ime.eevee.EffectView;
import ime.eevee.NativeScene;
import ime.eevee.PlayerSensors;
import ime.eevee.SynthBus;
import java.util.function.BiConsumer;

/** Shared runner. Only native controls can activate a device subscription or a sound channel. */
public final class WorkView extends FrameLayout {
    private static final int STARTUP_MS = 12000, RESPONSE_MS = 5000, PULSE_MS = 1250;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final boolean floating, wallpaper;
    private final SharedPreferences storage, prefs;
    private final SynthBus sound = new SynthBus();
    private final CharSequence title;
    private PlayerSensors sensors;
    private boolean soundSupport, closed, failed, writing, dirty, watchStorage, sensorsBusy;
    private String lastData, pendingSensors, bounds;
    private BiConsumer<String, JSONObject> windowCommands;
    private final SharedPreferences.OnSharedPreferenceChangeListener changed = (store, key) -> {
        if ("data".equals(key) && !writing) {
            dirty = true;
            syncData();
        }
    };
    private EffectView scene;
    private NativeScene.Wind wind;
    private WebView browser;
    private WebMessagePort port;
    private String stageControls;
    private boolean stageLoaded;
    private int pointer = MotionEvent.INVALID_POINTER_ID;
    private boolean dark, resumed, ready, waiting;
    private long deadline;

    public WorkView(Context context, boolean floating, boolean wallpaper) {
        super(context);
        this.floating = floating;
        this.wallpaper = wallpaper;
        prefs = context.getSharedPreferences("player", Context.MODE_PRIVATE);
        // Legacy Player.getPreferences() used the activity's fully qualified name because
        // its Java package differs from the unique application id of each export.
        storage = context.getSharedPreferences("ime.eevee.player.Player", Context.MODE_PRIVATE);
        title = context.getApplicationInfo().loadLabel(context.getPackageManager());
        dark = (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
                == Configuration.UI_MODE_NIGHT_YES;
        setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        start();
    }

    public boolean readyForWallpaper() { return ready; }
    public boolean failedWallpaper() { return failed; }

    public void windowCommands(BiConsumer<String, JSONObject> callback) {
        windowCommands = callback;
    }

    public void windowBounds(JSONObject value) {
        if (floating && !closed && value != null) {
            bounds = value.toString();
            if (ready && stageControls == null && port != null) send("B" + bounds);
        }
    }

    private void windowCommand(JSONObject request) {
        if (!floating || !resumed || windowCommands == null) return;
        String action = request.optString("op");
        JSONObject arg = request.optJSONObject("arg");
        if (action.equals("bounds") && arg != null) windowCommands.accept("bounds", arg);
        else if (action.equals("close") && "main".equals(request.optString("name", "main")))
            windowCommands.accept("close", new JSONObject());
    }

    private String asset(String name) throws IOException {
        try (InputStream input = getContext().getAssets().open(name);
             ByteArrayOutputStream output = new ByteArrayOutputStream()) {
            byte[] buffer = new byte[8192];
            for (int count; (count = input.read(buffer)) != -1;) output.write(buffer, 0, count);
            return output.toString("UTF-8");
        }
    }

    private String stage(JSONObject effect) throws IOException, JSONException {
        // Only literals from the exporter enter this trusted shell. The decoded program
        // runs inside stage.html's isolated Worker and receives no native message channel.
        String encoded = Base64.encodeToString(Base64.decode(effect.getString("source64"), Base64.NO_WRAP),
                Base64.NO_WRAP);
        String defaults = effect.getJSONObject("sensorDefaults").toString().replace("<", "\\u003c");
        stageControls = JSONObject.numberToString(effect.getDouble("speed")) + ","
                + JSONObject.numberToString(effect.getDouble("intensity")) + ","
                + JSONObject.numberToString(effect.getDouble("wind"));
        return asset("effects/stage.html")
                .replace("__WEBGL__", effect.optBoolean("webgl2") ? "2" : String.valueOf(effect.getBoolean("webgl")))
                .replace("__CPU_CANVAS__", String.valueOf("ranchu".equals(Build.HARDWARE)
                        || "goldfish".equals(Build.HARDWARE)))
                .replace("__OVERLAY__", String.valueOf(floating))
                .replace("__SOURCE64__", encoded)
                .replace("__SENSOR_DEFAULTS__", defaults);
    }

    @SuppressLint({"SetJavaScriptEnabled", "ClickableViewAccessibility"})
    private void start() {
        if (closed) return;
        failed = false;
        removeAllViews();
        ProgressBar progress = new ProgressBar(getContext());
        progress.setContentDescription(title);
        addView(progress, new FrameLayout.LayoutParams(-2, -2, Gravity.CENTER));
        try {
            JSONObject features = new JSONObject(asset("features.json"));
            soundSupport = !wallpaper && features.optBoolean("sound");
            String shell, payload;
            JSONObject effect = Arrays.asList(getContext().getAssets().list("")).contains("effect.json")
                    ? new JSONObject(asset("effect.json")) : null;
            if (effect != null && floating) progress.setVisibility(GONE);
            if (effect != null && "native".equals(effect.getString("mode"))) {
                scene = NativeScene.create(getContext(), effect, floating, wallpaper);
                if (effect.optBoolean("tiltWind")) wind = new NativeScene.Wind(scene, effect);
                ready = true;
                scene.setPaused(!resumed);
                removeView(progress);
                addView(scene, new FrameLayout.LayoutParams(-1, -1));
                settingsChanged();
                return;
            }
            if (features.optBoolean("sensors")) {
                sensors = new PlayerSensors(this, features.optJSONArray("signals"), this::sensorFrame);
            }
            if (effect != null) {
                if (!"creative".equals(effect.getString("mode"))) throw new JSONException("mode");
                shell = stage(effect);
                payload = null;
            } else {
                // Keep all guest HTML and private state out of the trusted document. host.html
                // applies CSP twice and creates the opaque-origin allow-scripts iframe itself.
                shell = asset("code/host.html").replace("/* desktop library */", asset("code/physics.js"));
                JSONArray signals = sensors == null ? new JSONArray() : sensors.names();
                JSONArray capabilities = new JSONArray().put("physics").put("state");
                if (floating) capabilities.put("window");
                if (soundSupport) capabilities.put("sound");
                if (signals.length() > 0) capabilities.put("sensors");
                JSONObject runtime = new JSONObject().put("host", floating ? "window" : "app")
                        .put("signals", signals).put("capabilities", capabilities);
                lastData = storage.getString("data", "{}");
                storage.registerOnSharedPreferenceChangeListener(changed);
                watchStorage = true;
                payload = new JSONObject().put("source", asset("work.html"))
                        .put("saved", lastData).put("runtime", runtime)
                        .put("audible", false).put("desktop", false)
                        .put("desktopPixels", 0).put("windowId", floating ? "main" : "").toString();
            }
            String origin = "https://" + UUID.randomUUID() + ".invalid/";

            browser = new WebView(getContext());
            if (stageControls != null) {
                browser.setBackgroundColor(floating ? 0 : 0xff090f20);
                browser.setFocusable(false);
                browser.setHorizontalScrollBarEnabled(false);
                browser.setVerticalScrollBarEnabled(false);
                browser.setOnTouchListener(this::trace);
            }
            if (floating) browser.setBackgroundColor(0);
            browser.setSaveEnabled(false);
            browser.setFilterTouchesWhenObscured(true);
            browser.setOnLongClickListener(v -> true);
            browser.setDownloadListener((url, agent, disposition, type, size) -> { });
            WebSettings settings = browser.getSettings();
            settings.setBlockNetworkLoads(true);
            settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
            settings.setAllowFileAccess(false);
            settings.setAllowContentAccess(false);
            settings.setAllowFileAccessFromFileURLs(false);
            settings.setAllowUniversalAccessFromFileURLs(false);
            settings.setCacheMode(WebSettings.LOAD_NO_CACHE);
            settings.setDomStorageEnabled(false);
            settings.setGeolocationEnabled(false);
            settings.setJavaScriptCanOpenWindowsAutomatically(false);
            settings.setSupportMultipleWindows(true); // WebChromeClient denies new windows.
            settings.setMediaPlaybackRequiresUserGesture(true);
            settings.setJavaScriptEnabled(true);
            CookieManager.getInstance().setAcceptThirdPartyCookies(browser, false);
            browser.setWebChromeClient(new WebChromeClient() {
                @Override public void onPermissionRequest(PermissionRequest request) { request.deny(); }

                @Override public void onReceivedTitle(WebView view, String title) {
                    if (view != browser || stageControls == null || title == null) return;
                    if ("fx-ready".equals(title)) {
                        markReady();
                        main.removeCallbacks(pulse); // stage.html guards each subsequent Worker frame.
                    } else if (title.startsWith("fx-error ")) {
                        main.post(() -> {
                            if (view == browser) fail(title.substring(9, Math.min(title.length(), 189))
                                    .replaceAll("[\\p{Cc}\\p{Cf}]", " ").trim());
                        });
                    }
                }
            });
            browser.setWebViewClient(new WebViewClient() {
                @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                    return true;
                }

                @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest request) {
                    return new WebResourceResponse("text/plain", "UTF-8", new ByteArrayInputStream(new byte[0]));
                }

                @Override public void onPageFinished(WebView view, String url) {
                    if (browser != view || port != null || !origin.equals(url)) return;
                    if (stageControls != null) {
                        if (stageLoaded) return;
                        stageLoaded = true;
                        if (soundSupport) connectStageSound(view, origin);
                        settingsChanged();
                        return;
                    }
                    try {
                        WebMessagePort[] pair = view.createWebMessageChannel();
                        port = pair[0];
                        port.setWebMessageCallback(new WebMessagePort.WebMessageCallback() {
                            @Override public void onMessage(WebMessagePort sender, WebMessage message) {
                                if (view == browser && sender == port) receive(message.getData());
                            }
                        });
                        view.postWebMessage(new WebMessage(payload, new WebMessagePort[]{pair[1]}), Uri.parse(origin));
                    } catch (RuntimeException unavailable) {
                        fail("无法建立离线通信，请更新系统 WebView 后重试。");
                    }
                }

                @Override public boolean onRenderProcessGone(WebView view, RenderProcessGoneDetail detail) {
                    if (browser == view) fail("系统已回收应用画面，请重新打开作品。");
                    return true;
                }
            });
            addView(browser, 0, new FrameLayout.LayoutParams(-1, -1));
            browser.loadDataWithBaseURL(origin, shell, "text/html", "utf-8", null);
            if (resumed) resumeBrowser();
        } catch (Exception unavailable) {
            fail("无法加载作品，请检查安装包和系统 WebView。");
        }
    }

    private void controlStage() {
        if (stageLoaded && browser != null) browser.evaluateJavascript(
                "window.control && control(" + !resumed + "," + stageControls + "," + sound.generation() + "," + sound.enabled() + ")", null);
    }

    private void connectStageSound(WebView view, String origin) {
        try {
            WebMessagePort[] pair = view.createWebMessageChannel();
            port = pair[0];
            port.setWebMessageCallback(new WebMessagePort.WebMessageCallback() {
                @Override public void onMessage(WebMessagePort sender, WebMessage message) {
                    if (browser != view || port != sender || !sound.enabled()) return;
                    String data = message.getData();
                    String prefix = sound.generation() + ":";
                    if (data != null && data.length() <= prefix.length() + 4096 && data.startsWith(prefix))
                        sound.send(data.substring(prefix.length()));
                }
            });
            view.postWebMessage(new WebMessage("fx-sound", new WebMessagePort[]{pair[1]}), Uri.parse(origin));
        } catch (RuntimeException unavailable) {
            // Drawing remains available if a system WebView cannot open the optional audio channel.
            soundSupport = false;
        }
    }

    private void sensorFrame(String json) {
        if (browser == null || closed) return;
        if (stageControls != null) {
            if (stageLoaded) browser.evaluateJavascript("window.sensorFrame && sensorFrame(" + json + ")", null);
        } else {
            pendingSensors = json;
            drainSensors();
        }
    }

    private void drainSensors() {
        if (sensorsBusy || !ready || pendingSensors == null || port == null) return;
        sensorsBusy = true;
        String values = pendingSensors;
        pendingSensors = null;
        send("S" + values);
    }

    private void syncData() {
        if (!watchStorage || !dirty || !resumed || !ready || port == null) return;
        dirty = false;
        String next = storage.getString("data", "{}");
        if (next.equals(lastData)) return;
        lastData = next;
        send("U" + next);
        if (port != null) send("N{\"topic\":\"saved\"}");
    }

    private static float unit(float value) {
        return Float.isFinite(value) ? Math.max(0, Math.min(1, value)) : .5f;
    }

    private boolean trace(View view, MotionEvent event) {
        if (!resumed || !stageLoaded || view != browser || view.getWidth() == 0 || view.getHeight() == 0) return true;
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) pointer = event.getPointerId(0);
        if (pointer == MotionEvent.INVALID_POINTER_ID) return true;
        int index = event.findPointerIndex(pointer);
        if (action == MotionEvent.ACTION_POINTER_UP && event.getActionIndex() != index) return true;
        String phase;
        switch (action) {
            case MotionEvent.ACTION_DOWN: phase = "start"; break;
            case MotionEvent.ACTION_MOVE: phase = "move"; break;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_POINTER_UP: phase = "end"; break;
            case MotionEvent.ACTION_CANCEL: phase = "cancel"; break;
            default: return true;
        }
        if (index < 0) { phase = "cancel"; index = 0; }
        if ("end".equals(phase) || "cancel".equals(phase)) pointer = MotionEvent.INVALID_POINTER_ID;
        // Preserve batched MOVE samples without posting one JavaScript call per point.
        StringBuilder points = new StringBuilder("window.trace && trace([");
        int history = event.getHistorySize();
        for (int i = Math.max(0, history - 48); i < history; i++) {
            points.append(unit(event.getHistoricalX(index, i) / view.getWidth())).append(',')
                    .append(unit(event.getHistoricalY(index, i) / view.getHeight())).append(',');
        }
        points.append(unit(event.getX(index) / view.getWidth())).append(',')
                .append(unit(event.getY(index) / view.getHeight())).append("],'").append(phase).append("')");
        browser.evaluateJavascript(points.toString(), null);
        return true;
    }

    private void markReady() {
        if (!ready) {
            ready = true;
            removeViewAt(1); // Startup spinner. No persistent chrome.
        }
    }

    private void receive(String message) {
        if (message == null || message.isEmpty() || message.length() > 65539) return;
        try {
            switch (message.charAt(0)) {
                case 'R':
                    markReady();
                    syncData();
                    settingsChanged();
                    if (bounds != null && port != null) send("B" + bounds);
                    break;
                case 'S':
                    sensorsBusy = false;
                    drainSensors();
                    break;
                case 'Y':
                    if (message.length() <= 4097) sound.send(message.substring(1));
                    break;
                case 'W':
                    if (message.length() <= 2049) windowCommand(new JSONObject(message.substring(1)));
                    break;
                case 'P':
                    waiting = false;
                    break;
                case 'J':
                    // Report unsupported calls even during initialization so Promises always settle.
                    int id = new JSONObject(message.substring(1)).getInt("id");
                    send("J" + new JSONObject().put("id", id).put("error", "独立版不提供这项伊布功能。"));
                    break;
                case 'K':
                    patch(new JSONObject(message.substring(1)));
                    break;
                case 'E':
                    fail(message.substring(1, Math.min(message.length(), 241))
                            .replaceAll("[\\p{Cc}\\p{Cf}]", " ").trim());
                    break;
                default:
                    // Never launch an external app or accept raw system commands.
            }
        } catch (JSONException invalid) {
            fail("请检查作品数据格式，存档上限为 64 KiB。");
        }
    }

    // Same key patch protocol as EeveeRuntime. Only this installation owns the data.
    private void patch(JSONObject changes) throws JSONException {
        JSONObject data = new JSONObject(storage.getString("data", "{}"));
        for (Iterator<String> it = changes.keys(); it.hasNext();) {
            String key = it.next();
            if (key.isEmpty() || key.length() > 128) throw new JSONException("key");
            JSONArray change = changes.getJSONArray(key);
            if (change.length() == 0) data.remove(key);
            else data.put(key, change.get(0));
        }
        String raw = data.toString();
        if (raw.getBytes(StandardCharsets.UTF_8).length > 65536) throw new JSONException("size");
        // Skip this view's own echo (notably while typing). Other windows receive the
        // merged snapshot synchronously on main, or on resume if they are paused.
        writing = true;
        try {
            lastData = raw;
            storage.edit().putString("data", raw).apply();
        } finally { writing = false; }
    }

    private void send(String message) {
        if (port == null || closed) return;
        try { port.postMessage(new WebMessage(message)); }
        catch (RuntimeException unavailable) { fail("作品连接已中断，请重试。"); }
    }

    private void resumeBrowser() {
        browser.onResume();
        settingsChanged();
        syncData();
        if (browser == null) return;
        if (stageControls != null && ready) return;
        waiting = false;
        deadline = SystemClock.uptimeMillis() + (ready ? RESPONSE_MS : STARTUP_MS);
        main.removeCallbacks(pulse);
        main.postDelayed(pulse, PULSE_MS);
    }

    private final Runnable pulse = new Runnable() {
        @Override public void run() {
            if (!resumed || browser == null) return;
            long now = SystemClock.uptimeMillis();
            if (ready && stageControls != null) return;
            if (ready && !waiting) {
                waiting = true;
                deadline = now + RESPONSE_MS;
                send("P");
            } else if (now >= deadline) {
                fail(ready ? "作品长时间没有响应，请检查代码中是否有死循环。" : "启动超时，请检查作品代码或更新系统 WebView。");
                return;
            }
            if (browser != null) main.postDelayed(this, PULSE_MS);
        }
    };

    public void settingsChanged() {
        if (wind != null) wind.visible(resumed && !closed && isAttachedToWindow()
                && getWindowVisibility() == VISIBLE && isShown());
        boolean playing = resumed && !closed && browser != null && isAttachedToWindow()
                && getWindowVisibility() == VISIBLE && isShown() && (ready || stageLoaded);
        sound.enable(playing && soundSupport && prefs.getBoolean("sound", false));
        if (sensors != null) sensors.enable(playing && prefs.getBoolean("sensors", false));
        if (stageControls != null) controlStage();
        else if (port != null && ready) send("V" + sound.enabled());
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        if (browser != null || wind != null) settingsChanged();
    }

    public void resumeWork() {
        if (closed) return;
        resumed = true;
        if (scene != null) {
            scene.setPaused(false);
            settingsChanged();
        }
        if (browser != null) resumeBrowser();
    }

    public void pauseWork() {
        resumed = false;
        pointer = MotionEvent.INVALID_POINTER_ID;
        main.removeCallbacks(pulse);
        if (scene != null) scene.setPaused(true);
        settingsChanged();
        // pauseTimers would also freeze sibling windows and the live wallpaper.
        if (browser != null) browser.onPause();
    }

    public void closeWork() {
        if (closed) return;
        closed = true;
        resumed = false;
        windowCommands = null;
        release();
        removeAllViews();
    }

    private void release() {
        main.removeCallbacks(pulse);
        sound.enable(false);
        ready = waiting = stageLoaded = false;
        if (watchStorage) storage.unregisterOnSharedPreferenceChangeListener(changed);
        watchStorage = dirty = false;
        if (sensors != null) {
            sensors.enable(false);
            sensors = null;
        }
        pendingSensors = null;
        sensorsBusy = false;
        stageControls = null;
        pointer = MotionEvent.INVALID_POINTER_ID;
        if (scene != null) {
            if (wind != null) wind.visible(false);
            wind = null;
            scene.setPaused(true);
            removeView(scene);
            scene = null;
        }
        if (port != null) {
            try { port.close(); } catch (RuntimeException ignored) { /* Renderer gone. */ }
            port = null;
        }
        WebView old = browser;
        browser = null;
        if (old != null) {
            removeView(old);
            old.destroy();
        }
    }

    private void fail(String reason) {
        if (closed || failed) return;
        failed = true;
        boolean hide = wallpaper || (floating && stageControls != null);
        release();
        removeAllViews();
        if (hide) return;
        ScrollView scroll = new ScrollView(getContext());
        scroll.setBackgroundColor(dark ? 0xff151823 : 0xfff6f7fc);
        scroll.setFillViewport(true);
        LinearLayout panel = new LinearLayout(getContext());
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setGravity(Gravity.CENTER);
        int gap = Math.round(24 * getResources().getDisplayMetrics().density);
        panel.setPadding(gap, gap, gap, gap);
        TextView title = new TextView(getContext());
        title.setText(this.title);
        title.setTextColor(dark ? 0xfff6f7fc : 0xff151823);
        title.setTextSize(22);
        title.setGravity(Gravity.CENTER);
        panel.addView(title);
        TextView detail = new TextView(getContext());
        detail.setText(reason.isEmpty() ? "作品运行出错。" : reason);
        detail.setTextSize(16);
        detail.setTextColor(dark ? 0xffd0d3df : 0xff353746);
        detail.setGravity(Gravity.CENTER);
        detail.setPadding(0, gap, 0, gap);
        panel.addView(detail);
        LinearLayout row = new LinearLayout(getContext());
        Button retry = new Button(getContext());
        retry.setText("重新打开");
        retry.setBackgroundTintList(ColorStateList.valueOf(dark ? 0xffb9c5ff : 0xff43528f));
        retry.setTextColor(dark ? 0xff15214d : 0xffffffff);
        retry.setOnClickListener(v -> start());
        row.addView(retry);
        panel.addView(row);
        scroll.addView(panel);
        addView(scroll);
    }
}
