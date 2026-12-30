package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import java.net.IDN;
import java.net.URI;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Pattern;

/** Short-term page excerpts never go into preferences, the address book or saved instance state. */
final class WebMemory {
    static final long TTL = 10 * 60 * 1000L;
    private static final Pattern PRIVATE = Pattern.compile(
            "无痕|無痕|隐身|隱身|(?:隐私|隱私|私人|私密)(?:浏览|瀏覽|模式|标签|標籤)|incognito|inprivate|private[ -]?(?:mode|browsing|tab|window)",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern BLOCK = Pattern.compile(
            "(?:^|[./_=-])(?:login|logout|sign[-_]?(?:in|up|out)|register|auth(?:enticate|entication)?|oauth2?|sso|passport|"
                    + "accounts?|identity|password|passwd|reset|tokens?|secret|sessions?|callback|authorize|verify|private|profile|"
                    + "settings|security|admin|dashboard|intranet|vpn|e?mail|webmail|outlook|gmail|inbox|compose|"
                    + "messages?|chats?|chatgpt|drive|onedrive|dropbox|wallet|pay|payments?|paypal|alipay|checkout|billing|"
                    + "bank(?:ing)?|orders?|cart|transactions?)(?:$|[./_=-])|登录|登陆|注册|支付|付款|账单|收银|银行|钱包|订单|个人中心|邮箱|邮件|私信|网盘",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern UNSAFE_TEXT = Pattern.compile(
            "验证码|驗證碼|一次性密码|身份证号|银行卡号|重置密码|动态口令|one.time.password|verification code|"
                    + "(?<![0-9])1[3-9][0-9]{9}(?![0-9])|\\S{1,64}@[\\w.-]+\\.[a-z]{2,}|(?:sk-|Bearer )[a-z0-9_-]{12,}",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern TRACKING = Pattern.compile(
            "(?:utm_[a-z0-9_]+|spm(?:_id_from)?|vd_source|share_source|share_medium|share_from|share_platform|from|source|ref|ref_src|referrer|fbclid|gclid|msclkid|igshid|si|feature|tracking|track_id)",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern PUBLIC_PARAM = Pattern.compile(
            "(?:id|aid|article_id|articleid|bvid|cid|vid|v|p|page|pageindex|index|list|t|start|lang|locale|hl|city|category|item|itemid|post|postid|chapter|episode|season|part|version)=[a-z0-9_.~-]{1,39}",
            Pattern.CASE_INSENSITIVE);

    static final class History {
        private final List<WebPage> pages = new ArrayList<>(2);
        private final List<Long> times = new ArrayList<>(2);

        void remember(WebPage page, long now) {
            expire(now);
            forget(page.url);
            if (pages.size() == 2) remove(1);
            pages.add(0, page);
            times.add(0, now);
        }

        List<WebPage> recent(long now) {
            expire(now);
            return new ArrayList<>(pages);
        }

        void forget(String url) {
            for (int i = pages.size() - 1; i >= 0; i--) {
                if (pages.get(i).url.equals(url)) remove(i);
            }
        }

        long remaining(WebPage page, long now) {
            int i = pages.indexOf(page);
            return i < 0 ? 0 : Math.max(0, times.get(i) + TTL - now);
        }

        long expire(long now) {
            while (!times.isEmpty() && now - times.get(times.size() - 1) >= TTL) remove(times.size() - 1);
            return times.isEmpty() ? 0 : times.get(times.size() - 1) + TTL - now;
        }

        private void remove(int i) {
            pages.remove(i);
            times.remove(i);
        }

        void clear() {
            pages.clear();
            times.clear();
        }
    }

    private static final History history = new History();
    private static final Handler timer = new Handler(Looper.getMainLooper());
    private static final Runnable expiry = WebMemory::scheduleExpiry;
    private static String lastSkip = "";
    private static long skipUntil;
    private static final AtomicInteger revision = new AtomicInteger();

    private static synchronized void scheduleExpiry() {
        timer.removeCallbacks(expiry);
        long delay = history.expire(SystemClock.elapsedRealtime());
        if (delay > 0) timer.postDelayed(expiry, delay);
    }

    static SharedPreferences settings(Context context) {
        return context.getSharedPreferences("web_memory", Context.MODE_PRIVATE);
    }

    static boolean enabled(Context context) {
        return settings(context).getBoolean("recent", false);
    }

    static boolean observing(Context context) {
        return enabled(context) && settings(context).getBoolean("browser", false);
    }

    static synchronized void enable(Context context, boolean value) {
        if (value && !enabled(context)) invalidatePending();
        SharedPreferences.Editor edit = settings(context).edit().putBoolean("recent", value);
        if (!value) edit.putBoolean("browser", false);
        edit.apply();
        if (!value) clear(context);
    }

    static synchronized void observe(Context context, boolean value) {
        settings(context).edit().putBoolean("browser", value && enabled(context)).apply();
        if (!value) clear(context);
    }

    static String exclusions(Context context) {
        return settings(context).getString("blocked", "");
    }

    static synchronized void exclude(Context context, String domains) {
        settings(context).edit().putString("blocked", normalizeDomains(domains)).apply();
        clear(context);
        RecentSites.purgeExcluded(context);
    }

    static String normalizeDomains(String input) {
        Set<String> domains = new LinkedHashSet<>();
        for (String raw : input.split("[\\s,，;；、]+")) {
            if (raw.isEmpty()) continue;
            String domain = IDN.toASCII(raw.replaceFirst("^\\*?\\.", ""), IDN.USE_STD3_ASCII_RULES)
                    .toLowerCase(Locale.ROOT).replaceFirst("\\.$", "");
            if (!domain.contains(".") || domain.length() > 253 || domains.size() >= 100) {
                throw new IllegalArgumentException();
            }
            domains.add(domain);
        }
        return String.join("\n", domains);
    }

    static boolean privateMode(CharSequence text) {
        return text != null && PRIVATE.matcher(text).find();
    }

    static boolean sensitiveTitle(String title) {
        return privateMode(title) || BLOCK.matcher(title).find() || UNSAFE_TEXT.matcher(title).find();
    }

    private static boolean excluded(String host, String domains) {
        for (String domain : domains.split("\n")) {
            if (!domain.isEmpty() && (host.equals(domain) || host.endsWith("." + domain))) return true;
        }
        return false;
    }

    // Apply a stricter policy than search. Never remember arbitrary search terms or signed links.
    static String publicUrl(String raw, String domains) {
        if (raw == null || raw.length() > 2048) return null;
        String clean = WebUrls.clean(raw);
        if (clean == null) return null;
        try {
            URI uri = URI.create(clean);
            String host = uri.getHost();
            String path = uri.getPath();
            if (host == null || path == null || uri.getPort() != -1 || host.endsWith(".")
                    || excluded(host, domains) || excluded(host, "docs.google.com\nwx.qq.com\nnotion.so\nfeishu.cn")
                    || BLOCK.matcher(host).find() || BLOCK.matcher(path).find() || UNSAFE_TEXT.matcher(path).find()
                    || path.matches("(?s).*(?:[\\p{Cc}\\p{Cf}\\\\?#;]|%[0-9a-fA-F]{2}|/[a-zA-Z0-9_-]{40,}(?:/|$)).*")) {
                return null;
            }
            String fragment = uri.getFragment();
            if (fragment != null && (!fragment.matches("[\\p{L}\\p{N}_.~-]{0,80}") || BLOCK.matcher(fragment).find())) return null;
            List<String> keep = new ArrayList<>();
            if (uri.getRawQuery() != null) {
                for (String pair : uri.getRawQuery().split("&")) {
                    int equal = pair.indexOf('=');
                    if (equal < 1) return null;
                    if (TRACKING.matcher(pair.substring(0, equal)).matches()) continue;
                    if (!PUBLIC_PARAM.matcher(pair).matches() || BLOCK.matcher(pair).find()
                            || UNSAFE_TEXT.matcher(pair).find()) return null;
                    keep.add(pair);
                }
            }
            return "https://" + host + uri.getRawPath() + (keep.isEmpty() ? "" : "?" + String.join("&", keep));
        } catch (IllegalArgumentException invalid) {
            return null;
        }
    }

    static boolean allowed(Context context, String url) {
        return enabled(context) && publicUrl(url, exclusions(context)) != null;
    }

    private static String excerpt(String value, int length) {
        if (value == null) return "";
        String plain = WebPage.limit(value, length * 2)
                .replaceAll("[\\p{Cc}\\p{Cf}\\s]+", " ").trim();
        return WebPage.limit(plain, length);
    }

    static int revision() { return revision.get(); }

    static void invalidatePending() { revision.incrementAndGet(); }

    // The external browser observer can only reach the two in-memory slots.
    static synchronized boolean remember(Context context, WebPage page) {
        return record(context, page, false);
    }

    static synchronized boolean visited(Context context, WebPage page) {
        return record(context, page, RecentSites.enabled(context));
    }

    private static boolean record(Context context, WebPage page, boolean keepLink) {
        boolean temporary = enabled(context);
        if (!temporary && !keepLink) return false;
        String url = page == null ? null : publicUrl(page.url, exclusions(context));
        String title = page == null ? "" : excerpt(page.title, 120);
        String body = page == null ? "" : excerpt(page.excerpt, 900);
        if (url == null || sensitiveTitle(page.title) || sensitiveTitle(title) || UNSAFE_TEXT.matcher(body).find()) {
            skip(context, "已跳过非公开、敏感或排除的网站");
            return false;
        }
        if (title.isEmpty() || title.contains("://") || (title.contains("?") && title.contains("="))) {
            title = URI.create(url).getHost();
        }
        if (temporary) {
            lastSkip = "";
            history.remember(new WebPage(title, url, body), SystemClock.elapsedRealtime());
            scheduleExpiry();
        }
        boolean saved = keepLink && RecentSites.remember(context, new WebPage(title, url, ""));
        return temporary || saved;
    }

    // Reasons are fixed local labels. Never retain the skipped URL, title or page text.
    static synchronized void skip(Context context, String reason) {
        if (!enabled(context)) return;
        lastSkip = reason;
        skipUntil = SystemClock.elapsedRealtime() + TTL;
    }

    static synchronized String skipped(Context context) {
        return enabled(context) && SystemClock.elapsedRealtime() < skipUntil ? lastSkip : "";
    }

    static synchronized long remainingMinutes(WebPage page) {
        return (history.remaining(page, SystemClock.elapsedRealtime()) + 59999) / 60000;
    }

    static synchronized void forget(Context context, String url) {
        List<WebPage> pages = recent(context);
        if (!pages.isEmpty() && pages.get(0).url.equals(url)) skip(context, "已忘记刚才的页面");
        history.forget(url);
        invalidatePending();
        scheduleExpiry();
    }

    static synchronized List<WebPage> recent(Context context) {
        if (!enabled(context)) return java.util.Collections.emptyList();
        return history.recent(SystemClock.elapsedRealtime());
    }

    static synchronized void clear(Context context) {
        invalidatePending();
        lastSkip = "";
        history.clear();
        timer.removeCallbacks(expiry);
    }
}
