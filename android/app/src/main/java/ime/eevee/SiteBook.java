package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;

import org.json.JSONArray;

import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.ArrayList;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Built-ins are immutable. Only user-confirmed homepage names and roots enter the encrypted book. */
final class SiteBook {
    private static final int MAX = 128;
    private static final String ALIAS = "ime.eevee.sitebook.v1";
    private static final String STORE = "AndroidKeyStore";
    private static final String[][] SITES = {
            {"www.bilibili.com", "哔哩哔哩", "B站", "bilibili", "哔站"},
            {"www.youtube.com", "YouTube", "油管"},
            {"github.com", "GitHub"},
            {"www.douyin.com", "抖音"},
            {"www.baidu.com", "百度"},
            {"www.wikipedia.org", "维基百科", "Wikipedia"},
            {"www.douban.com", "豆瓣"},
            {"www.zhihu.com", "知乎"},
            {"www.xiaohongshu.com", "小红书"},
            {"www.taobao.com", "淘宝"},
            {"www.jd.com", "京东"},
            {"www.google.com", "谷歌", "Google"},
            {"www.bing.com", "必应", "Bing"},
            {"www.deepseek.com", "DeepSeek", "深度求索"},
            {"openai.com", "OpenAI"}
    };
    private static final Pattern NAME = Pattern.compile(
            "^(?:请)?(?:帮我|带我|我想要?|我要|想要?|我打算)?(?:去|上|到)?(?:打开|进入|访问|看一?看|看(?:一下)?|逛逛?|刷刷?|上)?"
                    + "([\\p{L}\\p{Nd}]{2,32}?)(?:的?(?:官网|首页|官方网站|主页|网站))?(?:了|吧|啦|呀|啊)?[。.!！]*$");
    private static boolean unreadable;

    static boolean enabled(Context context) {
        return WebMemory.settings(context).getBoolean("site_enabled", true);
    }

    static synchronized void enable(Context context, boolean value) {
        WebMemory.settings(context).edit().putBoolean("site_enabled", value).apply();
    }

    static synchronized boolean unreadable() {
        return unreadable;
    }

    private static String name(String query) {
        if (query == null || query.length() > 80) return null;
        Matcher match = NAME.matcher(query.replaceAll("\\s+", ""));
        return match.matches() ? match.group(1) : null;
    }

    private static WebPage direct(String name) {
        for (String[] site : SITES) {
            for (int i = 1; i < site.length; i++) {
                if (site[i].equalsIgnoreCase(name)) {
                    return new WebPage(site[1] + "官网", "https://" + site[0] + "/", "内置官网直达");
                }
            }
        }
        return null;
    }

    static WebPage lookup(Context context, String query) {
        String wanted = name(query);
        if (wanted == null) return null;
        WebPage builtin = direct(wanted);
        if (builtin != null) return builtin;
        if (!enabled(context)) return null;
        for (WebPage entry : list(context)) {
            if (entry.title.equalsIgnoreCase(wanted)
                    && WebMemory.publicUrl(entry.url, WebMemory.exclusions(context)) != null) return entry;
        }
        return null;
    }

    static List<WebPage> available(Context context) {
        if (!enabled(context)) return new ArrayList<>();
        List<WebPage> sites = list(context);
        String exclusions = WebMemory.exclusions(context);
        sites.removeIf(page -> WebMemory.publicUrl(page.url, exclusions) == null);
        return sites;
    }

    static String home(String url, String exclusions) {
        if (url == null || url.length() > 240 || !url.matches("https://[a-zA-Z0-9.-]+/?")) return null;
        return WebMemory.publicUrl(url, exclusions);
    }

    static String label(WebPage page) {
        if (WebMemory.sensitiveTitle(page.title)) return null;
        String raw = page.title.split("[｜|·—–，,：:！!]|\\s+-\\s+|\\s+_\\s+", 2)[0];
        String label = name(raw);
        if (label == null || label.matches(".*[0-9]{7,}.*") || WebMemory.privateMode(label)) return null;
        WebPage branded = direct(label);
        if (branded != null && !branded.url.equals(page.url)) return null;
        return label;
    }

    // Deliberate homepage actions only. Never called by the passive page observer.
    static synchronized boolean confirm(Context context, WebPage page) {
        if (page == null || !enabled(context)) return false;
        String url = home(page.url, WebMemory.exclusions(context));
        if (url == null) return false;
        String title = label(new WebPage(page.title, url, ""));
        if (title == null) return false;
        List<WebPage> saved = list(context);
        if (unreadable) return false;
        saved.removeIf(old -> old.title.equalsIgnoreCase(title) || old.url.equals(url));
        saved.add(0, new WebPage(title, url, ""));
        if (saved.size() > MAX) saved.remove(MAX);
        return save(context, saved);
    }

    static synchronized boolean forget(Context context, String url) {
        List<WebPage> saved = list(context);
        if (unreadable) return false;
        saved.removeIf(old -> old.url.equals(url));
        return save(context, saved);
    }

    static synchronized void clear(Context context) {
        WebMemory.settings(context).edit().remove("site_iv").remove("site_data").apply();
        unreadable = false;
    }

    static synchronized List<WebPage> list(Context context) {
        List<WebPage> entries = new ArrayList<>();
        SharedPreferences prefs = WebMemory.settings(context);
        String data = prefs.getString("site_data", "");
        unreadable = false;
        if (data.isEmpty()) return entries;
        try {
            if (data.length() > 200000) throw new IllegalArgumentException();
            byte[] iv = Base64.decode(prefs.getString("site_iv", ""), Base64.NO_WRAP);
            if (iv.length != 12) throw new IllegalArgumentException();
            byte[] plain = cipher(context, iv).doFinal(Base64.decode(data, Base64.NO_WRAP));
            JSONArray rows = new JSONArray(new String(plain, StandardCharsets.UTF_8));
            if (rows.length() > MAX) throw new IllegalArgumentException();
            for (int i = 0; i < rows.length(); i++) {
                JSONArray row = rows.getJSONArray(i);
                String title = row.getString(0), url = home(row.getString(1), "");
                if (url != null && !title.isEmpty() && title.length() <= 32) {
                    entries.add(new WebPage(title, url, "已记住的官网"));
                }
            }
        } catch (Exception invalid) {
            entries.clear();
            unreadable = true;
        }
        return entries;
    }

    private static boolean save(Context context, List<WebPage> pages) {
        try {
            JSONArray rows = new JSONArray();
            for (WebPage page : pages) rows.put(new JSONArray().put(page.title).put(page.url));
            Cipher cipher = cipher(context, null);
            byte[] encoded = cipher.doFinal(rows.toString().getBytes(StandardCharsets.UTF_8));
            WebMemory.settings(context).edit()
                    .putString("site_data", Base64.encodeToString(encoded, Base64.NO_WRAP))
                    .putString("site_iv", Base64.encodeToString(cipher.getIV(), Base64.NO_WRAP)).apply();
            return true;
        } catch (Exception failure) {
            return false;
        }
    }

    private static Cipher cipher(Context context, byte[] iv) throws Exception {
        KeyStore keys = KeyStore.getInstance(STORE);
        keys.load(null);
        String alias = context.getPackageName() + "." + ALIAS;
        SecretKey key = (SecretKey) keys.getKey(alias, null);
        if (key == null && iv == null) {
            KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
            generator.init(new KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
            key = generator.generateKey();
        }
        if (key == null) throw new GeneralSecurityException();
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        if (iv == null) cipher.init(Cipher.ENCRYPT_MODE, key);
        else cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, iv));
        return cipher;
    }
}
