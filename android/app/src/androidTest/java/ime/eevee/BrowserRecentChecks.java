package ime.eevee;

import android.text.InputType;
import android.view.accessibility.AccessibilityNodeInfo;

import ime.eevee.PageObserverService.Browser;

/** Detached nodes only. Does not start an accessibility service or inspect the device's windows. */
final class BrowserRecentChecks {
    private static final String CHROME = "com.android.chrome";

    static void run() {
        Browser article = new Browser(CHROME);
        AccessibilityNodeInfo root = node("android.webkit.WebView", "");
        root.setContentDescription("旅行拍摄入门");
        article.toolbar(root, 0);
        check(article.document == root && article.title().equals("旅行拍摄入门"), "document");
        check(PageObserverService.sameWindow(root, CHROME, root.getWindowId()), "original window");
        check(!PageObserverService.sameWindow(root, "com.microsoft.emmx", root.getWindowId())
                && !PageObserverService.sameWindow(root, CHROME, root.getWindowId() - 1)
                && !PageObserverService.sameWindow(null, CHROME, 0), "stale window");

        AccessibilityNodeInfo address = node("android.widget.EditText", "https://example.org/guide");
        address.setViewIdResourceName(CHROME + ":id/url_bar");
        address.setEditable(true);
        article.toolbar(address, 1);
        AccessibilityNodeInfo tabs = node("android.widget.Button", "");
        tabs.setViewIdResourceName(CHROME + ":id/tab_switcher_button");
        tabs.setContentDescription("切换标签页，2 个标签页");
        article.toolbar(tabs, 1);
        check(!article.blocked && article.normalTabs && "https://example.org/guide".equals(article.url), "browser chrome");

        AccessibilityNodeInfo search = node("android.widget.EditText", "不可读取的搜索词");
        search.setEditable(true);
        search.setFocused(true);
        article.body(search, 1);
        article.body(node("android.widget.SearchView", "私密搜索"), 1);
        article.body(node("android.widget.EditText", "无编辑标记"), 1);
        AccessibilityNodeInfo draft = node("android.widget.TextView", "表单");
        draft.setInputType(InputType.TYPE_CLASS_TEXT);
        article.body(draft, 1);
        draft.setInputType(InputType.TYPE_NULL);
        draft.setCheckable(true);
        article.body(draft, 1);
        check(!article.blocked && article.hasForm && article.text.length() == 0, "ignore form values");
        article.body(node("android.widget.TextView", "旅行公开正文"), 1);
        check(!article.blocked && article.text.toString().trim().equals("旅行公开正文"), "article with search field");

        for (int type : new int[]{InputType.TYPE_NULL,
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD,
                InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD}) {
            Browser restricted = new Browser(CHROME);
            AccessibilityNodeInfo secret = node("android.widget.EditText", "私密内容");
            secret.setInputType(type);
            secret.setPassword(type == InputType.TYPE_NULL);
            restricted.body(secret, 1);
            check(restricted.blocked && restricted.text.length() == 0, "password");
        }
        Browser editing = new Browser(CHROME);
        address.setFocused(true);
        editing.toolbar(address, 0);
        check(editing.blocked && editing.url == null, "focused address");
        Browser privateTab = new Browser(CHROME);
        tabs.setContentDescription("Switch tabs, Incognito");
        privateTab.toolbar(tabs, 0);
        check(privateTab.blocked && !privateTab.normalTabs, "private tab");
    }

    @SuppressWarnings("deprecation") // Android 8 onward.
    private static AccessibilityNodeInfo node(String kind, String text) {
        AccessibilityNodeInfo node = AccessibilityNodeInfo.obtain();
        node.setVisibleToUser(true);
        node.setPackageName(CHROME);
        node.setClassName(kind);
        node.setText(text);
        return node;
    }

    private static void check(boolean ok, String step) {
        if (!ok) throw new AssertionError("Browser recent pages: " + step);
    }
}
