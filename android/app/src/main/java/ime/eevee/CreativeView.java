package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.util.Base64;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.webkit.CookieManager;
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
import android.widget.TextView;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.EnumSet;
import java.util.Set;
import java.util.UUID;
import java.util.function.Consumer;

import ime.eevee.TaskBook.Entry;

/** The host owns a static, offline document. Only its dedicated Worker sees the drawing program. */
@SuppressLint("ViewConstructor")
final class CreativeView extends FrameLayout {
    private final boolean overlay;
    private final int pixelBudget;
    private final Consumer<String> onError;
    private final TextView message;
    private final Runnable startup = () -> fail("画布没有响应，请更新系统 WebView 或简化特效");
    private Entry task;
    private WebView browser;
    private SynthBus sound;
    private WebMessagePort soundPort;
    private boolean soundForeground = true, soundActive;
    private boolean widget, widgetSound, trial;
    private String pendingMusic;
    private int soundEpoch;
    private boolean released, loaded, paused, ready;
    private int pointer = MotionEvent.INVALID_POINTER_ID;
    private SensorFeed feed;
    private final SensorFrame frame = new SensorFrame();
    private final EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
    private boolean pendingFrame, sendingFrame;
    private final Runnable publish = this::sendFrame;
    private java.util.function.BiConsumer<Signal, Boolean> sensorStatus;

    void onSensorStatus(java.util.function.BiConsumer<Signal, Boolean> listener) {
        sensorStatus = listener;
    }
    private String error;

    CreativeView(Context context, Entry task, boolean overlay, Consumer<String> onError) {
        super(context);
        this.task = task;
        this.overlay = overlay;
        pixelBudget = CodeView.pixelBudget(context);
        this.onError = onError;
        setContentDescription(task.hint());
        message = new TextView(context);
        message.setGravity(Gravity.CENTER);
        message.setTextColor(Color.WHITE);
        message.setTextSize(14);
        message.setPadding(24, 8, 24, 8);
        message.setText("正在创建画布…");
        message.setVisibility(overlay ? GONE : VISIBLE);
        addView(message, new LayoutParams(-1, -1));
        if (!overlay) setBackgroundColor(0xff090f20);
    }

    static String asset(Context context, String name) throws IOException {
        try (InputStream stream = context.getAssets().open("effects/" + name);
             ByteArrayOutputStream bytes = new ByteArrayOutputStream()) {
            byte[] data = new byte[4096];
            for (int n; (n = stream.read(data)) != -1;) bytes.write(data, 0, n);
            return bytes.toString("UTF-8");
        }
    }

    private static String base64(String value) {
        return Base64.encodeToString(value.getBytes(StandardCharsets.UTF_8), Base64.NO_WRAP);
    }

    // Mark the host before creating any bridge. A new tile starts visual-only,
    // even if its original full-screen task has previously been authorized.
    void asWidget() { widget = true; }
    void asTrial() { trial = true; }

    void widgetInputs(int mask, boolean allowSound) {
        if (!widget || released) return;
        widgetSound = allowSound;
        if (sound != null) sound.widgetSound(widgetSound);
        EnumSet<Signal> inputs = DesktopSensors.inputs(getContext(),mask);
        inputs.retainAll(task.creative.signals);
        if (enabled.equals(inputs)) return;
        enabled.clear();
        enabled.addAll(inputs);
        updateSensors();
    }

    // Only the launcher's derived rhythm sample crosses this bridge.
    void widgetMusic(String json) {
        if (!widget || released) return;
        if (paused || json == null || json.length() > 512) json = null;
        if (!loaded || browser == null) {
            pendingMusic = json;
            return;
        }
        pendingMusic = null;
        String sample = !isAttachedToWindow() || json == null ? "null" : org.json.JSONObject.quote(json);
        browser.evaluateJavascript("window.widgetMusic && widgetMusic(" + sample + ")", null);
    }

    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        controls();
        updateSensors();
        post(this::start);
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        if (sound != null) controls();
    }

    @SuppressLint("SetJavaScriptEnabled")
    private void start() {
        if (released || !isAttachedToWindow() || browser != null || error != null || paused) return;
        try {
            String shell = asset(getContext(), "stage.html")
                    .replace("__WEBGL__", "webgl2".equals(task.creative.engine) ? "2" : String.valueOf("webgl".equals(task.creative.engine)))
                    .replace("__CPU_CANVAS__", String.valueOf(Build.HARDWARE.equals("ranchu")
                            || Build.HARDWARE.equals("goldfish")))
                    .replace("__OVERLAY__", String.valueOf(overlay))
                    .replace("__SENSOR_DEFAULTS__", SensorFrame.defaults())
                    .replace("__SOURCE64__", base64(task.creative.source));
            WebView view = new WebView(getContext());
            browser = view;
            // Unique origin for exact delivery to the trusted static page. No page is fetched.
            String origin = !trial && SynthBus.uses(task.creative.source)
                    ? "https://" + UUID.randomUUID() + ".invalid/" : null;
            view.setBackgroundColor(Color.TRANSPARENT);
            view.setFocusable(false);
            view.setSaveEnabled(false);
            view.setImportantForAutofill(IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
            view.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
            view.setHorizontalScrollBarEnabled(false);
            view.setVerticalScrollBarEnabled(false);
            WebSettings settings = view.getSettings();
            settings.setBlockNetworkLoads(true);
            settings.setAllowFileAccess(false);
            settings.setAllowContentAccess(false);
            settings.setDomStorageEnabled(false);
            settings.setGeolocationEnabled(false);
            settings.setJavaScriptCanOpenWindowsAutomatically(false);
            settings.setCacheMode(WebSettings.LOAD_NO_CACHE);
            CookieManager.getInstance().setAcceptThirdPartyCookies(view, false);
            settings.setJavaScriptEnabled(true);
            view.setWebViewClient(new WebViewClient() {
                @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest request) {
                    return true;
                }
                @Override public WebResourceResponse shouldInterceptRequest(WebView v, WebResourceRequest request) {
                    if (request.isForMainFrame() && "data".equals(request.getUrl().getScheme())) return null;
                    return new WebResourceResponse("text/plain", "utf-8", new ByteArrayInputStream(new byte[0]));
                }
                @Override public void onPageFinished(WebView v, String url) {
                    if (v != browser || loaded) return;
                    if (origin != null) {
                        if (!origin.equals(url)) return;
                        try { connectSound(v, origin); }
                        catch (RuntimeException unsupported) {
                            fail("无法连接声音引擎，请更新系统 WebView");
                            return;
                        }
                    }
                    loaded = true;
                    if (widget) widgetMusic(pendingMusic);
                    controls();
                    updateSensors();
                }
                @Override public boolean onRenderProcessGone(WebView v, RenderProcessGoneDetail reason) {
                    if (v == browser) fail("系统已回收画布，请重新打开预览");
                    return true;
                }
            });
            view.setWebChromeClient(new WebChromeClient() {
                @Override public void onReceivedTitle(WebView v, String title) {
                    if (v != browser || title == null) return;
                    if ("fx-ready".equals(title)) {
                        ready = true;
                        message.setVisibility(GONE);
                        removeCallbacks(startup);
                    } else if (title.startsWith("fx-error ")) {
                        post(() -> fail(title.substring(9, Math.min(title.length(), 189))));
                    }
                }
            });
            addView(view, 0, new LayoutParams(-1, -1));
            postDelayed(startup, 11000);
            if (origin == null) view.loadData(base64(shell), "text/html", "base64");
            else view.loadDataWithBaseURL(origin, shell, "text/html", "utf-8", null);
        } catch (IOException | RuntimeException unavailable) {
            fail("无法启动图形引擎，请检查系统 WebView");
        }
    }

    boolean ready() { return ready; }
    String error() { return error; }

    private void connectSound(WebView view, String origin) {
        WebMessagePort[] pair = view.createWebMessageChannel();
        soundPort = pair[0];
        sound = widget ? SynthBus.widget(getContext(), task.creative.source, task.title)
                : new SynthBus(getContext(), task.creative.source, task.title);
        if (widget) sound.widgetSound(widgetSound);
        soundActive = true;
        soundEpoch = 1;
        sound.listen(enabled -> {
            // A newly granted work must never play requests from a muted frame.
            soundEpoch++;
            sendControls();
        });
        soundPort.setWebMessageCallback(new WebMessagePort.WebMessageCallback() {
            @Override public void onMessage(WebMessagePort port, WebMessage message) {
                if (port != soundPort || !soundActive || !isAttachedToWindow() || widget && !sound.enabled()) return;
                String data = message.getData();
                String prefix = soundEpoch + ":";
                if (data == null || !data.startsWith(prefix)) return;
                if (data.startsWith("Z", prefix.length()) && data.length() <= prefix.length() + StudioSession.LIMIT + 2) {
                    sound.studio(state -> {
                        if (soundPort == port && soundActive) {
                            try { port.postMessage(new WebMessage(state)); }
                            catch (IllegalStateException ignored) { /* Surface detached. */ }
                        }
                    }).accept(data.substring(prefix.length()+1), null);
                } else if (data.length() <= prefix.length() + 4096) sound.send(data.substring(prefix.length()));
            }
        });
        view.postWebMessage(new WebMessage("fx-sound", new WebMessagePort[]{pair[1]}), Uri.parse(origin));
    }

    void soundForeground(boolean foreground) {
        soundForeground = foreground;
        if (sound != null) controls();
    }

    private void soundActive(boolean active) {
        if (sound == null || soundActive == active) return;
        soundActive = active;
        // Discard outstanding Worker frames and callbacks across pause, detach or fullscreen reparenting.
        soundEpoch++;
        sound.pause(!active);
    }

    private void fail(String reason) {
        if (released || error != null) return;
        error = reason;
        destroyBrowser();
        message.setText(getResources().getString(R.string.creative_stopped, reason));
        if (!overlay) message.setVisibility(VISIBLE);
        post(() -> { if (!released) onError.accept(reason); });
    }

    void tune(Entry task) {
        this.task = task;
        controls();
    }

    void setPaused(boolean pause) {
        if (paused == pause || released) return;
        paused = pause;
        if (widget && pause) widgetMusic(null);
        if (pause) pointer = MotionEvent.INVALID_POINTER_ID;
        if (!pause && browser == null) post(this::start);
        if (pause) removeCallbacks(startup);
        else if (!ready && browser != null) postDelayed(startup, 11000);
        controls();
        updateSensors();
    }

    void enableSensors(Set<Signal> selection) {
        if (widget) return;
        enabled.clear();
        for (Signal signal : task.creative.signals) {
            if (selection.contains(signal) && (!signal.sensitive() ||
                    (!overlay && getContext() instanceof TaskDetailActivity && signal.granted(getContext())))) {
                enabled.add(signal);
            }
        }
        updateSensors();
    }

    private void updateSensors() {
        if (!loaded || paused || released || !isAttachedToWindow() || enabled.isEmpty()) {
            stopSensors();
            return;
        }
        if (feed == null) feed = new SensorFeed(this, this::reading);
        frame.retain(enabled);
        feed.start(enabled);
        sendFrame();
    }

    private void stopSensors() {
        if (feed != null) feed.stop();
        frame.clear();
        sendFrame();
    }

    void reading(Signal signal, float... values) {
        if (!loaded || paused || released || !isAttachedToWindow()) return;
        if (widget && !enabled.contains(signal)) return;
        frame.sample(signal, values);
        if (sensorStatus != null && enabled.contains(signal)) sensorStatus.accept(signal, signal.valid(values));
        if (pendingFrame) return;
        pendingFrame = true;
        if (!sendingFrame) postOnAnimation(publish);
    }

    private void sendFrame() {
        removeCallbacks(publish);
        if (sendingFrame) {
            pendingFrame = true;
            return;
        }
        pendingFrame = false;
        if (!loaded || browser == null) return;
        // Keep one evaluation in flight. A stalled renderer receives the latest
        // complete snapshot rather than a queue of now-stale device readings.
        WebView target = browser;
        sendingFrame = true;
        target.evaluateJavascript("window.sensorFrame && sensorFrame(" + frame.values() + ")", ignored -> {
            if (target != browser) return;
            sendingFrame = false;
            if (pendingFrame) postOnAnimation(publish);
        });
    }

    private void controls() {
        soundActive(soundForeground && !paused && isShown() && getWindowVisibility() == VISIBLE);
        sendControls();
    }

    private void sendControls() {
        if (loaded && browser != null) browser.evaluateJavascript("window.control && control(" + paused
                + "," + task.speed + "," + task.intensity + "," + task.wind
                + "," + (soundActive ? soundEpoch : 0) + "," + (soundActive && sound.enabled())
                + "," + pixelBudget + ")", null);
    }

    void touch(float x, float y, boolean down, boolean tap) {
        if (!loaded || browser == null || paused || !Float.isFinite(x) || !Float.isFinite(y)) return;
        browser.evaluateJavascript("window.pointer && pointer(" + Math.max(0, Math.min(1, x)) + ","
                + Math.max(0, Math.min(1, y)) + "," + down + "," + tap + ")", null);
    }

    @Override public boolean onInterceptTouchEvent(MotionEvent event) { return !overlay; }

    @SuppressLint("ClickableViewAccessibility")
    @Override public boolean onTouchEvent(MotionEvent event) {
        if (overlay || !loaded || paused || browser == null || getWidth() == 0 || getHeight() == 0) return false;
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) pointer = event.getPointerId(0);
        if (pointer == MotionEvent.INVALID_POINTER_ID) return true;
        int index = event.findPointerIndex(pointer);
        if (action == MotionEvent.ACTION_POINTER_UP && event.getActionIndex() != index) return true;
        String phase = switch (action) {
            case MotionEvent.ACTION_DOWN -> "start";
            case MotionEvent.ACTION_MOVE -> "move";
            case MotionEvent.ACTION_UP, MotionEvent.ACTION_POINTER_UP -> "end";
            case MotionEvent.ACTION_CANCEL -> "cancel";
            default -> null;
        };
        if (phase == null) return true;
        if (index < 0) { phase = "cancel"; index = 0; }
        boolean drawing = phase.equals("start") || phase.equals("move");
        if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(drawing);
        if (!drawing) pointer = MotionEvent.INVALID_POINTER_ID;
        // Android can batch several points into one MOVE. Deliver them in order with one WebView call.
        StringBuilder points = new StringBuilder("window.trace && trace([");
        int history = event.getHistorySize();
        for (int i = Math.max(0, history - 48); i < history; i++) {
            points.append(unit(event.getHistoricalX(index, i) / getWidth())).append(',')
                    .append(unit(event.getHistoricalY(index, i) / getHeight())).append(',');
        }
        points.append(unit(event.getX(index) / getWidth())).append(',')
                .append(unit(event.getY(index) / getHeight())).append("],'").append(phase).append("')");
        browser.evaluateJavascript(points.toString(), null);
        return true;
    }

    private static float unit(float value) {
        return Float.isFinite(value) ? Math.max(0, Math.min(1, value)) : .5f;
    }

    private void destroyBrowser() {
        removeCallbacks(startup);
        loaded = ready = false;
        sendingFrame = false;
        soundActive = false;
        if (soundPort != null) {
            try { soundPort.close(); } catch (RuntimeException ignored) { /* Renderer gone. */ }
            soundPort = null;
        }
        if (sound != null) { sound.close(); sound = null; }
        stopSensors();
        WebView view = browser;
        browser = null;
        if (view != null) {
            removeView(view);
            view.destroy();
        }
    }

    void release() {
        released = true;
        destroyBrowser();
    }

    @Override protected void onDetachedFromWindow() {
        // A full-screen task reparents the same WebView. Its owner releases it when the task closes.
        pointer = MotionEvent.INVALID_POINTER_ID;
        soundActive(false);
        stopSensors();
        super.onDetachedFromWindow();
    }
}
