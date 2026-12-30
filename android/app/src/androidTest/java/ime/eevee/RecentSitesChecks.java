package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;
import android.util.Base64;

import org.json.JSONArray;

import java.nio.charset.StandardCharsets;
import java.security.KeyStore;
import java.util.List;

import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;

/** Offline checks. Keep both preferences files and the key separate from user data. */
final class RecentSitesChecks {
    static Context isolated(Context target) {
        return new ContextWrapper(target) {
            @Override public String getPackageName() { return super.getPackageName() + ".recent_sites_checks"; }
            @Override public SharedPreferences getSharedPreferences(String key, int flags) {
                return super.getSharedPreferences("recent_sites_checks_" + key, flags);
            }
        };
    }

    static void run(Context target) throws Exception {
        Context app = isolated(target);
        SharedPreferences prefs = app.getSharedPreferences("recent_sites", Context.MODE_PRIVATE);
        SharedPreferences web = WebMemory.settings(app);
        KeyStore keys = KeyStore.getInstance("AndroidKeyStore");
        keys.load(null);
        String alias = app.getPackageName() + ".ime.eevee.recent_sites.v1";
        prefs.edit().clear().apply();
        web.edit().clear().apply();
        try {
            String url = "https://news.example.com/p?id=1";
            WebPage article = new WebPage("测试文章", url + "&utm_source=test#fragment", "仅供临时阅读的正文");
            check(!RecentSites.enabled(app) && !RecentSites.remember(app, article)
                    && prefs.getAll().isEmpty(), "off by default");
            check(RecentSites.enable(app, true) && !WebMemory.enabled(app), "independent opt-in");
            check(WebMemory.visited(app, article) && WebMemory.recent(app).isEmpty(), "link-only mode");
            List<WebPage> pages = RecentSites.list(app);
            check(pages.size() == 1 && pages.get(0).url.equals(url)
                    && pages.get(0).excerpt.isEmpty(), "clean URL without excerpt");
            String stored = prefs.getAll().toString();
            check(!stored.contains(article.title) && !stored.contains("example.com")
                    && !stored.contains(article.excerpt), "no plaintext");
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.DECRYPT_MODE, keys.getKey(alias, null),
                    new GCMParameterSpec(128, Base64.decode(prefs.getString("iv", ""), Base64.NO_WRAP)));
            byte[] plain = cipher.doFinal(Base64.decode(prefs.getString("data", ""), Base64.NO_WRAP));
            JSONArray row = new JSONArray(new String(plain, StandardCharsets.UTF_8)).getJSONArray(0);
            check(row.length() == 2 && row.getString(0).equals(article.title)
                    && row.getString(1).equals(url), "only title and clean URL in payload");

            check(!RecentSites.remember(app, new WebPage("登录", url, "")), "sensitive title");
            for (String unsafe : new String[]{"http://example.com/", "https://example.com/login",
                    "https://example.com/?q=topic", "https://example.com/?token=secret"}) {
                check(!RecentSites.remember(app, new WebPage("测试", unsafe, "")), "private URL");
            }
            WebPage other = new WebPage("另一篇", "https://example.org/other", "");
            WebMemory.enable(app, true);
            check(WebMemory.remember(app, other) && RecentSites.list(app).size() == 1, "observer stays ephemeral");
            check(WebMemory.visited(app, article) && WebMemory.recent(app).get(0).excerpt.equals(article.excerpt)
                    && RecentSites.list(app).get(0).excerpt.isEmpty(), "separate excerpt retention");
            check(!WebMemory.visited(app, new WebPage("敏感内容", other.url, "验证码 3232"))
                    && RecentSites.list(app).size() == 1, "protected content");
            WebMemory.enable(app, false);
            check(WebMemory.recent(app).isEmpty() && RecentSites.list(app).size() == 1, "independent deletion");
            WebKeys auto = new WebKeys(), manual = new WebKeys();
            auto.recent(app, "推荐刚才的网页");
            manual.saved(app);
            check(auto.choice() == null && manual.valid(app) && manual.savedLinks && !manual.confirmWriting
                    && manual.choice().url.equals(url) && manual.forCentre().size() == 1, "explicit keyboard recall only");
            check(RecentSites.remember(app, other)
                    && RecentSites.remember(app, new WebPage("更新标题", url, "")), "revisit");
            pages = RecentSites.list(app);
            check(pages.size() == 2 && pages.get(0).title.equals("更新标题")
                    && pages.get(1).url.equals(other.url), "dedup and order");
            WebMemory.exclude(app, "example.com");
            check(!manual.valid(app), "closed after exclusion");
            check(RecentSites.list(app).size() == 1 && !RecentSites.remember(app, article), "blocked domain");
            web.edit().remove("blocked").apply();
            pages = RecentSites.list(app);
            check(pages.size() == 1 && pages.get(0).url.equals(other.url), "no revival after unblock");

            String base = "https://example.org/page";
            for (int i = 0; i <= 20; i++) {
                check(RecentSites.remember(app, new WebPage("文章 " + i, base + i, "")), "append");
            }
            pages = RecentSites.list(app);
            check(pages.size() == 20 && pages.get(0).url.equals(base + 20)
                    && pages.get(19).url.equals(base + 1), "keep 20 newest");
            check(RecentSites.forget(app, base + "20#fragment")
                    && RecentSites.list(app).size() == 19 && RecentSites.list(app).get(0).url.equals(base + 19),
                    "forget one");
            prefs.edit().putString("data", "broken").apply();
            check(RecentSites.list(app).isEmpty() && RecentSites.unreadable()
                    && !RecentSites.remember(app, article)
                    && "broken".equals(prefs.getString("data", "")), "preserve unreadable history");
            check(RecentSites.clear(app) && RecentSites.enabled(app) && !RecentSites.unreadable()
                    && !prefs.contains("data") && !keys.containsAlias(alias), "clear without disabling");
            check(RecentSites.remember(app, article) && RecentSites.enable(app, false)
                    && !RecentSites.enabled(app) && prefs.getAll().isEmpty() && !keys.containsAlias(alias),
                    "disable erases history");
            check(RecentSites.enable(app, true) && RecentSites.list(app).isEmpty(), "empty after re-enable");
        } finally {
            prefs.edit().clear().apply();
            web.edit().clear().apply();
            keys.deleteEntry(alias);
        }
    }

    private static void check(boolean value, String name) {
        if (!value) throw new AssertionError("Recent sites: " + name);
    }
}
