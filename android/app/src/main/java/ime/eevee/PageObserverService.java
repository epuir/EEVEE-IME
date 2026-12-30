package ime.eevee;

import android.accessibilityservice.AccessibilityService;
import android.content.Intent;
import android.os.Handler;
import android.os.Looper;
import android.text.InputType;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;

import java.util.Locale;

/** Optional, read-only bridge for compatible Chromium toolbar layouts. Never acts on a node. */
public final class PageObserverService extends AccessibilityService {
    private static PageObserverService connected;
    private final Handler main = new Handler(Looper.getMainLooper());
    private String pendingPackage;
    private int pendingWindow;

    static boolean connected() { return connected != null; }

    static void stopObserving() {
        if (connected != null) {
            connected.cancel();
            connected.disableSelf();
        }
    }

    @Override protected void onServiceConnected() {
        super.onServiceConnected();
        connected = this;
    }

    @Override public boolean onUnbind(Intent intent) {
        cancel();
        if (connected == this) connected = null;
        if (WebMemory.observing(this)) WebMemory.clear(this);
        return super.onUnbind(intent);
    }

    @Override public void onInterrupt() { cancel(); }

    private void cancel() {
        main.removeCallbacksAndMessages(null);
        pendingPackage = null;
    }

    static boolean supported(CharSequence pkg) {
        return pkg != null && ("com.android.chrome".contentEquals(pkg) || "com.microsoft.emmx".contentEquals(pkg));
    }

    /** Inspect browser chrome only, without walking the page or touching the memory history. */
    static String searchHost(String expectedPackage) {
        PageObserverService service = connected;
        if (service == null || !supported(expectedPackage) || !WebMemory.observing(service)) return "";
        AccessibilityNodeInfo root = service.getRootInActiveWindow();
        if (root == null || !expectedPackage.equals(label(root.getPackageName()))) return "";
        Browser browser = new Browser(expectedPackage);
        browser.toolbar(root, 0);
        if (browser.blocked || !browser.normalTabs || browser.document == null) return "";
        return SearchSite.host(browser.url, browser.document.getContentDescription(), WebMemory.exclusions(service));
    }

    @Override public void onAccessibilityEvent(AccessibilityEvent event) {
        if (!WebMemory.observing(this) || event == null || !supported(event.getPackageName())) return;
        int type = event.getEventType();
        if (type != AccessibilityEvent.TYPE_WINDOW_STATE_CHANGED && type != AccessibilityEvent.TYPE_WINDOW_CONTENT_CHANGED) return;
        // Do not examine event text. Coalesce page loads, then recheck the foreground browser.
        String pkg = event.getPackageName().toString();
        int window = event.getWindowId();
        if (pkg.equals(pendingPackage) && window == pendingWindow) return;
        cancel();
        schedule(pkg, window, false);
    }

    private void schedule(String pkg, int window, boolean retry) {
        pendingPackage = pkg;
        pendingWindow = window;
        main.postDelayed(() -> readForeground(pkg, window, retry), 550);
    }

    static boolean sameWindow(AccessibilityNodeInfo root, String pkg, int window) {
        return root != null && root.getWindowId() == window && pkg.equals(label(root.getPackageName()));
    }

    private void readForeground(String pkg, int window, boolean retry) {
        pendingPackage = null;
        if (connected != this || !WebMemory.observing(this)) return;
        try {
            AccessibilityNodeInfo root = getRootInActiveWindow();
            if (!sameWindow(root, pkg, window)) return;
            Browser browser = new Browser(pkg);
            browser.toolbar(root, 0);
            if (browser.blocked) {
                WebMemory.skip(this, "浏览器当前页面不适合记忆");
                return;
            }
            if (!browser.normalTabs || browser.document == null || browser.url == null
                    || !WebMemory.allowed(this, browser.url)) {
                // The toolbar can briefly disappear during a navigation or a tab switch.
                if (!retry) schedule(pkg, window, true);
                else WebMemory.skip(this, "未能确认普通标签页和完整的公开 HTTPS 网址，可分享链接到伊布");
                return;
            }
            String title = browser.title();
            if (title.isEmpty() || WebMemory.sensitiveTitle(title)) {
                if (title.isEmpty() && !retry) schedule(pkg, window, true);
                else WebMemory.skip(this, "无法确认公开网页标题");
                return;
            }
            browser.body(browser.document, 0);
            if (!sameWindow(getRootInActiveWindow(), pkg, window)) return;
            if (browser.blocked) WebMemory.skip(this, "页面包含受保护的控件，已跳过");
            else if (browser.text.length() == 0 && !retry) schedule(pkg, window, true);
            else if (browser.text.length() == 0 && browser.hasForm) WebMemory.skip(this, "表单页没有可记忆的公开正文");
            else WebMemory.remember(this, new WebPage(title, browser.url, browser.text.toString()));
        } catch (RuntimeException staleWindow) {
            // A closed window must not erase an earlier visit or change the status of a new app.
            if (!retry) schedule(pkg, window, true);
        }
    }

    private static String label(CharSequence value) {
        return value == null ? "" : value.subSequence(0, Math.min(240, value.length())).toString().trim();
    }

    static boolean ordinaryTabs(String description) {
        if (WebMemory.privateMode(description)) return false;
        String lower = description.toLowerCase(Locale.ROOT);
        return (lower.contains("tabs") || lower.contains(" tab") || lower.contains("标签页")
                || lower.contains("分頁")) && !lower.contains("private") && !lower.contains("隐私");
    }

    static final class Browser {
        final String pkg;
        final StringBuilder text = new StringBuilder();
        String url;
        AccessibilityNodeInfo document;
        boolean blocked, normalTabs, hasForm;
        int controls, nodes;

        Browser(String pkg) { this.pkg = pkg; }

        String title() {
            String title = label(document.getContentDescription());
            return title.isEmpty() ? label(document.getText()) : title;
        }

        private static boolean password(AccessibilityNodeInfo node) {
            return node.isPassword() || KeyboardService.isPassword(node.getInputType());
        }

        // Stop at the document boundary. Never trust a web element claiming to be browser chrome.
        void toolbar(AccessibilityNodeInfo node, int depth) {
            if (node == null || blocked || !node.isVisibleToUser()) return;
            if (++controls > 100 || depth > 20 || !pkg.equals(label(node.getPackageName())) || password(node)
                    || (node.isEditable() && node.isFocused())) {
                blocked = true;
                return;
            }
            if ("android.webkit.WebView".equals(label(node.getClassName()))) {
                if (document != null || node.isEditable() || node.isCheckable() || node.getInputType() != InputType.TYPE_NULL) {
                    blocked = true;
                }
                document = node;
                return;
            }
            String id = label(node.getViewIdResourceName());
            String description = label(node.getContentDescription());
            if (WebMemory.privateMode(description) || WebMemory.privateMode(id)) {
                blocked = true;
                return;
            }
            if (id.equals(pkg + ":id/url_bar") && !node.isFocused()) {
                CharSequence address = node.getText();
                if (url != null || address == null || address.length() > 2048
                        || address.toString().contains("…") || address.toString().contains("...")) blocked = true;
                else url = address.toString();
            }
            if (id.equals(pkg + ":id/tab_switcher_button") || id.equals(pkg + ":id/toggle_tab_switcher_button")) {
                normalTabs = ordinaryTabs(description);
            }
            if (node.getChildCount() > 100) blocked = true;
            for (int i = 0; i < node.getChildCount() && !blocked; i++) toolbar(node.getChild(i), depth + 1);
        }

        void body(AccessibilityNodeInfo node, int depth) {
            if (node == null || blocked || nodes >= 120 || depth > 20 || !node.isVisibleToUser()) return;
            nodes++;
            if (!pkg.equals(label(node.getPackageName())) || password(node)) {
                blocked = true;
                return;
            }
            // A public article may include a header search box. Skip its entire subtree
            // before requesting any text, even if Android doesn't flag it as editable.
            String kind = label(node.getClassName());
            if (node.isEditable() || node.isCheckable() || node.getInputType() != InputType.TYPE_NULL
                    || "android.widget.EditText".equals(kind) || "android.widget.SearchView".equals(kind)
                    || "android.widget.AutoCompleteTextView".equals(kind)) {
                hasForm = true;
                return;
            }
            if (text.length() < 900 && !node.isClickable() && "android.widget.TextView".equals(kind)) {
                String fragment = label(node.getText());
                if (!fragment.isEmpty()) text.append(fragment).append(' ');
            }
            for (int i = 0; i < Math.min(node.getChildCount(), 120) && nodes < 120 && !blocked; i++) {
                body(node.getChild(i), depth + 1);
            }
        }
    }
}
