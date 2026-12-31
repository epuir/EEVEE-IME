package ime.eevee.linkpreview;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.webkit.CookieManager;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.ProgressBar;
import android.widget.Toast;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.Collections;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public class LinkActivity extends Activity {
    // Private activity. The host page remains intact when returning from a guest room.
    public static final class Guest extends LinkActivity {}
    private static final int PICK = 1, SAVE = 2;
    private static final String APK = "application/vnd.android.package-archive";
    private Uri sharedApk;
    private boolean panelLoaded;
    private static final ExecutorService CONTROL = Executors.newSingleThreadExecutor();
    private static long nextId;
    private final long id = ++nextId;
    private WebView web;
    private ProgressBar progress;
    private ValueCallback<Uri[]> chooser;
    private PanelLinks.Download pending;
    private Thread saving;
    private AlertDialog dialog;

    static { System.loadLibrary("eeveelink"); }
    private static native String openPanel(long id, String addresses, boolean guest);
    private static native void waitPanel(long id);
    private static native void closePanel(long id);

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        final Uri room = this instanceof Guest ? getIntent().getData() : null;
        if (this instanceof Guest && (room == null || !PanelLinks.isRoom(room.toString()))) {
            finish();
            return;
        }
        acceptShare(getIntent());
        FrameLayout root = new FrameLayout(this);
        if (Build.VERSION.SDK_INT >= 35) {
            root.setOnApplyWindowInsetsListener((view, insets) -> {
                android.graphics.Insets bars = insets.getInsets(WindowInsets.Type.systemBars()
                        | WindowInsets.Type.ime() | WindowInsets.Type.displayCutout());
                view.setPadding(bars.left, bars.top, bars.right, bars.bottom);
                return WindowInsets.CONSUMED;
            });
        }
        if (Build.VERSION.SDK_INT >= 33) {
            setRecentsScreenshotEnabled(false);
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(0, this::confirmExit);
        }
        try {
            web = new WebView(this);
        } catch (RuntimeException unavailable) {
            failed("请启用或更新系统 WebView 后重试。");
            return;
        }
        web.setBackgroundColor(Color.rgb(248, 247, 243));
        web.setSaveEnabled(false);
        web.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        root.addView(web);
        progress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progress.setIndeterminate(true);
        root.addView(progress, new FrameLayout.LayoutParams(-1, -2, Gravity.TOP));
        setContentView(root);
        CONTROL.execute(() -> {
            String address = room == null ? LocalAddresses.read(getApplicationContext()) : room.getAuthority();
            String url = openPanel(id, address, room != null);
            String invite = room != null && room.getFragment() != null ? "&" + room.getFragment() : "";
            runOnUiThread(() -> showPanel(url == null ? null : url + invite));
        });
    }

    private boolean active() {
        return !isFinishing() && !isDestroyed();
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        acceptShare(intent);
    }

    // Handle exactly the single read-granted content URI used by the keyboard's
    // APK exporter. No path, intent extras or file bytes are injected into JS.
    @SuppressWarnings("deprecation")
    private void acceptShare(Intent intent) {
        if (!Intent.ACTION_SEND.equals(intent.getAction())) return;
        try {
            Uri file = intent.getParcelableExtra(Intent.EXTRA_STREAM);
            int read = Intent.FLAG_GRANT_READ_URI_PERMISSION;
            if (APK.equals(intent.getType()) && document(file) && (intent.getFlags() & read) != 0
                    && checkUriPermission(file, android.os.Process.myPid(), android.os.Process.myUid(), read)
                    == PackageManager.PERMISSION_GRANTED) {
                sharedApk = file;
                announceShare();
                return;
            }
        } catch (RuntimeException ignored) {
            // Some document providers cannot hand off a temporary URI grant.
        }
        toast("无法读取分享的作品，请在房间里手动选择文件");
    }

    private void announceShare() {
        if (sharedApk != null && web != null && panelLoaded)
            web.evaluateJavascript("window.dispatchEvent(new Event('link-apk-ready'))", null);
    }

    private void showPanel(String url) {
        if (!active()) return;
        if (url == null) {
            failed("本机服务未能启动，请重试。");
            return;
        }
        final PanelLinks links;
        try {
            links = new PanelLinks(url);
        } catch (IllegalArgumentException badUrl) {
            failed("本机服务地址无效，请重试。");
            return;
        }
        new Thread(() -> {
            waitPanel(id);
            runOnUiThread(() -> { if (active()) finish(); });
        }, "eevee-link-watch").start();

        WebSettings settings = web.getSettings();
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setGeolocationEnabled(false);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        settings.setCacheMode(WebSettings.LOAD_NO_CACHE);
        settings.setDomStorageEnabled(true);
        settings.setJavaScriptEnabled(true);
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, false);
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback,
                                                        FileChooserParams params) {
                for (String type : params.getAcceptTypes()) {
                    if (APK.equals(type)) {
                        Uri file = sharedApk;
                        sharedApk = null;
                        callback.onReceiveValue(file == null ? null : new Uri[]{file});
                        return true;
                    }
                }
                pick(callback, params.getMode() == FileChooserParams.MODE_OPEN_MULTIPLE);
                return true;
            }
        });
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                String target = request.getUrl().toString();
                if (!request.isForMainFrame() || !"GET".equals(request.getMethod())) return true;
                if (links.isReturnPath(target)) {
                    if (LinkActivity.this instanceof Guest && request.hasGesture()) finish();
                    return true;
                }
                if (links.isReceivePath(target)) {
                    PanelLinks.Download file = links.download(target);
                    if (file != null && request.hasGesture()) chooseDestination(file);
                    else toast("请点按文件的保存按钮");
                    return true;
                }
                if (links.isLocal(target)) return false;
                if (!(LinkActivity.this instanceof Guest) && request.hasGesture() && PanelLinks.isRoom(target)) {
                    try {
                        startActivity(new Intent(LinkActivity.this, Guest.class).setData(request.getUrl()));
                    } catch (ActivityNotFoundException | SecurityException unavailable) {
                        toast("无法打开访客页，请在浏览器中输入对方的地址");
                    }
                }
                return true;
            }

            @Override public WebResourceResponse shouldInterceptRequest(WebView view,
                                                                         WebResourceRequest request) {
                String target = request.getUrl().toString();
                // Never let a prefetch or a renderer consume a one-use file URL.
                if (links.isLocal(target) && !links.isReceivePath(target)) return null;
                return new WebResourceResponse("text/plain", "utf-8", 403, "Forbidden",
                        Collections.emptyMap(), new ByteArrayInputStream(new byte[0]));
            }

            @Override public void onPageFinished(WebView view, String current) {
                if (saving == null) progress.setVisibility(View.GONE);
                panelLoaded = links.isLocal(current);
                announceShare();
            }

            @Override public void onReceivedError(WebView view, WebResourceRequest request,
                                                   WebResourceError error) {
                if (request.isForMainFrame() && active()) failed("连接本机服务失败，请重试。");
            }

            @Override public boolean onRenderProcessGone(WebView view, RenderProcessGoneDetail detail) {
                disposeWebView();
                if (active()) failed("页面已停止运行，请重新打开互联。");
                return true;
            }
        });
        web.setDownloadListener((a, b, c, d, e) -> toast("请使用房间中的保存按钮"));
        web.loadUrl(url);
    }

    private void pick(ValueCallback<Uri[]> callback, boolean multiple) {
        if (chooser != null || pending != null || !active()) {
            callback.onReceiveValue(null);
            return;
        }
        chooser = callback;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, multiple);
        if (!launch(intent, PICK)) completePick(null);
    }

    private void completePick(Uri[] result) {
        ValueCallback<Uri[]> response = chooser;
        chooser = null;
        if (response != null) response.onReceiveValue(result);
    }

    private void chooseDestination(PanelLinks.Download file) {
        if (pending != null || saving != null || chooser != null) {
            toast("请先完成当前文件操作");
            return;
        }
        pending = file;
        Intent intent = new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("application/octet-stream").putExtra(Intent.EXTRA_TITLE, file.name);
        if (!launch(intent, SAVE)) pending = null;
    }

    private boolean launch(Intent intent, int request) {
        try {
            startActivityForResult(intent, request);
            return true;
        } catch (ActivityNotFoundException | SecurityException unavailable) {
            toast("无法打开系统文件选择器");
            return false;
        }
    }

    private static boolean document(Uri uri) {
        return uri != null && "content".equals(uri.getScheme()) && uri.getAuthority() != null;
    }

    private static Uri[] picked(Intent data) {
        if (data == null) return null;
        ClipData clips = data.getClipData();
        if (clips == null) return document(data.getData()) ? new Uri[]{data.getData()} : null;
        Uri[] uris = new Uri[clips.getItemCount()];
        for (int i = 0; i < uris.length; i++) {
            uris[i] = clips.getItemAt(i).getUri();
            if (!document(uris[i])) return null;
        }
        return uris;
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request == PICK) completePick(result == RESULT_OK ? picked(data) : null);
        if (request == SAVE && pending != null) {
            PanelLinks.Download file = pending;
            pending = null;
            if (result == RESULT_OK && data != null && document(data.getData()))
                save(file, data.getData());
        }
    }

    private void save(PanelLinks.Download file, Uri destination) {
        progress.setVisibility(View.VISIBLE);
        saving = new Thread(() -> {
            boolean success = false;
            try (OutputStream out = getContentResolver().openOutputStream(destination, "wt")) {
                Transfers.receive(file, out);
                success = true;
            } catch (IOException | RuntimeException failed) {
                success = false;
            }
            String message = success ? "已保存文件" : "保存失败，文件可能不完整，请重新发送";
            runOnUiThread(() -> {
                if (!active()) return;
                saving = null;
                progress.setVisibility(View.GONE);
                toast(message);
            });
        }, "eevee-link-save");
        saving.start();
    }

    private void toast(String text) {
        Toast.makeText(this, text, Toast.LENGTH_SHORT).show();
    }

    private void failed(String message) {
        if (dialog != null) dialog.dismiss();
        dialog = new AlertDialog.Builder(this).setTitle("暂时无法打开伊布互联")
                .setMessage(message)
                .setPositiveButton("重试", (d, which) -> recreate())
                .setNegativeButton("退出", (d, which) -> finish()).setCancelable(false).show();
    }

    private void confirmExit() {
        if (dialog != null && dialog.isShowing()) return;
        if (web != null && web.canGoBack()) {
            web.goBack();
            return;
        }
        boolean guest = this instanceof Guest;
        dialog = new AlertDialog.Builder(this).setTitle(guest ? "返回伊布互联？" : "退出伊布互联？")
                .setMessage(saving == null ? (guest ? "返回将断开与房主的连接。" : "退出将关闭本机房间并断开当前连接。") : "文件正在保存，退出会中断传输。")
                .setNegativeButton("继续使用", null)
                .setPositiveButton(guest ? "返回" : "退出", (d, which) -> finish()).show();
    }

    @SuppressWarnings("deprecation") // Android 8–12
    @Override public void onBackPressed() { confirmExit(); }

    @Override protected void onPause() {
        if (web != null) web.onPause();
        super.onPause();
    }

    @Override protected void onResume() {
        super.onResume();
        if (web != null) web.onResume();
    }

    private void disposeWebView() {
        if (web == null) return;
        if (web.getParent() instanceof FrameLayout) ((FrameLayout) web.getParent()).removeView(web);
        web.destroy();
        web = null;
    }

    @Override protected void onDestroy() {
        if (dialog != null) dialog.dismiss();
        if (saving != null) saving.interrupt();
        completePick(null);
        CONTROL.execute(() -> closePanel(id));
        disposeWebView();
        super.onDestroy();
    }
}
