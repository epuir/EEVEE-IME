package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import java.security.KeyStore;
import java.util.List;

/** Offline. Do not grant access to any browser or touch the real user's memory preferences. */
final class WebMemoryChecks {
    static void run(Context target) throws Exception {
        String block = WebMemory.normalizeDomains("*.Example.com，二级.中国;example.com");
        check(block.startsWith("example.com\nxn--") && block.split("\n").length == 2, "IDN exclusion");
        check(WebMemory.publicUrl("https://www.example.com/post", block) == null, "subdomain excluded");
        check(WebMemory.publicUrl("https://notexample.com/post", block) != null, "domain boundary");
        String article = "https://example.com/read?id=2&utm_source=test#anchor";
        check("https://example.com/read?id=2".equals(WebMemory.publicUrl(article, "")), "tracking");
        for (String url : new String[]{"http://example.com/", "https://127.0.0.1/", "https://mail.example.com/",
                "https://example.com/orders/4", "https://example.com/%6cogin", "https://example.com/?q=secret",
                "https://example.com/?id=123&token=secret", "https://example.com/#access_token=abc",
                "https://example.com/file/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"}) {
            check(WebMemory.publicUrl(url, "") == null, "private URL");
        }
        check(PageObserverService.supported("com.android.chrome")
                && !PageObserverService.supported("com.tencent.mm"), "package scope");
        check(PageObserverService.ordinaryTabs("Switch or close tabs. 2 open tabs")
                && !PageObserverService.ordinaryTabs("无痕标签页")
                && !PageObserverService.ordinaryTabs("2 open Incognito tabs")
                && !PageObserverService.ordinaryTabs("unknown"), "tab visibility");
        WebMemory.History history = new WebMemory.History();
        WebPage one = new WebPage("一", "https://example.com/a", "");
        WebPage two = new WebPage("二", "https://example.com/b", "");
        WebPage three = new WebPage("三", "https://example.com/c", "");
        history.remember(one, 0);
        history.remember(two, 10);
        history.remember(two, 20);
        history.remember(three, 30);
        List<WebPage> recent = history.recent(100);
        check(recent.size() == 2 && recent.get(0) == three && recent.get(1) == two, "two newest");
        check(history.recent(WebMemory.TTL + 20).size() == 1, "age of previous page");
        check(history.recent(WebMemory.TTL + 30).isEmpty(), "expiry");

        Context app = new ContextWrapper(target) {
            @Override public String getPackageName() { return super.getPackageName() + ".memory_checks"; }
            @Override public SharedPreferences getSharedPreferences(String key, int flags) {
                return super.getSharedPreferences("test_" + key, flags);
            }
        };
        SharedPreferences prefs = WebMemory.settings(app);
        prefs.edit().clear().commit();
        try {
            check(!WebMemory.enabled(app) && !WebMemory.observing(app), "opt-in");
            WebMemory.enable(app, true);
            check(WebMemory.remember(app, one) && WebMemory.remember(app, two), "memory enabled");
            WebKeys recentKeys = new WebKeys();
            recentKeys.recent(app, "给我刚才网页的链接");
            check(!recentKeys.confirmWriting && recentKeys.choice().url.equals(two.url)
                    && recentKeys.forCentre().size() == 1, "only selected recent URL");
            WebKeys previousKeys = new WebKeys();
            previousKeys.recent(app, "安利上一页");
            check(previousKeys.confirmWriting && previousKeys.choice().url.equals(one.url)
                    && previousKeys.sources().size() == 1, "confirm previous article");
            WebMemory.enable(app, true);
            WebMemory.observe(app, true);
            check(WebMemory.recent(app).size() == 2 && WebMemory.remainingMinutes(recentKeys.choice()) > 0,
                    "re-entering settings keeps recent pages");
            check(!WebMemory.remember(app, new WebPage("登录", "https://example.com/login", ""))
                    && WebMemory.recent(app).size() == 2 && !WebMemory.skipped(app).isEmpty()
                    && !previousKeys.valid(app) && !recentKeys.valid(app), "restricted visit keeps manual list only");
            WebKeys manual = new WebKeys(), automatic = new WebKeys();
            manual.recent(app, "");
            automatic.recent(app, "推荐刚才看的网页");
            check(manual.valid(app) && manual.pages.size() == 2 && automatic.choice() == null
                    && !automatic.confirmWriting, "no substitution when last page skipped");
            check(WebMemory.visited(app, three) && WebMemory.skipped(app).isEmpty()
                    && RecentSites.list(app).isEmpty(), "successful read resets warning without opting in");
            WebMemory.forget(app, three.url);
            check(WebMemory.recent(app).size() == 1 && WebMemory.recent(app).get(0).url.equals(two.url)
                    && !WebMemory.skipped(app).isEmpty(), "individual deletion");
            WebMemory.enable(app, false);
            check(!previousKeys.valid(app) && !recentKeys.valid(app), "invalidate displayed excerpts");
            check("https://www.bilibili.com/".equals(SiteBook.lookup(app, "我想看 B 站了").url), "built-in");
            check(SiteBook.lookup(app, "打开B站的视频教程") == null, "specific search");
            check(!SiteBook.confirm(app, two), "article");
            check(!SiteBook.confirm(app, new WebPage("例子", "https://example.com/?id=3", "")), "parameter");
            check(!SiteBook.confirm(app, new WebPage("B站", "https://example.com/", "")), "wrong domain");
            WebPage home = new WebPage("示例网 - 首页", "https://example.com/", "private note");
            check(SiteBook.confirm(app, home), "encrypted save");
            String data = prefs.getAll().toString();
            check(!data.contains("示例网") && !data.contains("example.com") && !data.contains("private note"), "plaintext");
            check("https://example.com/".equals(SiteBook.lookup(app, "打开示例网").url), "local recall");
            prefs.edit().putString("blocked", "example.com").apply();
            check(SiteBook.available(app).isEmpty() && SiteBook.lookup(app, "打开示例网") == null, "hidden after exclusion");
            prefs.edit().remove("blocked").apply();
            SiteBook.enable(app, false);
            check(SiteBook.lookup(app, "打开示例网") == null && SiteBook.available(app).isEmpty()
                    && SiteBook.list(app).size() == 1, "paused");
            SiteBook.enable(app, true);
            check(SiteBook.forget(app, home.url) && SiteBook.list(app).isEmpty(), "forgotten");
        } finally {
            prefs.edit().clear().commit();
            KeyStore store = KeyStore.getInstance("AndroidKeyStore");
            store.load(null);
            store.deleteEntry(app.getPackageName() + ".ime.eevee.sitebook.v1");
        }
    }

    private static void check(boolean value, String name) {
        if (!value) throw new AssertionError("Web memory: " + name);
    }
}
