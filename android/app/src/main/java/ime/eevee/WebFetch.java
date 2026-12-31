package ime.eevee;

import android.text.Html;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.InetAddress;
import java.net.URI;
import java.net.URL;
import java.nio.charset.Charset;
import java.nio.charset.StandardCharsets;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.zip.GZIPInputStream;

import javax.net.ssl.HttpsURLConnection;

/** Public, read-only HTTPS requests. Never bridge the browser's login state or execute page code. */
final class WebFetch {
    private static final int MAX_BYTES = 1024 * 1024;
    private static final Pattern CHARSET = Pattern.compile("(?i)charset\\s*=\\s*['\"]?([A-Za-z0-9._-]{1,48})");
    private static final Pattern TITLE = Pattern.compile("(?is)<title\\b[^>]{0,512}>([^<]{1,1024})</title\\s*>");
    private static final Pattern MAIN = Pattern.compile("(?i)<(article|main)\\b[^>]{0,1024}>");
    private static final Pattern SKIP = Pattern.compile("(?i)<(script|style|svg|template|noscript|form|nav|footer)\\b");
    private static final Pattern TAG = Pattern.compile("<[^<>]*>");
    private static final Pattern SPACE = Pattern.compile("[\\s\\p{Z}\\p{Cc}\\p{Cf}]+");

    static WebPage read(String url) throws IOException {
        String safe = WebUrls.clean(url);
        if (safe == null) throw new IOException("请填写公开的 HTTPS 网址");
        return get(safe);
    }

    static boolean isPublic(InetAddress address) {
        if (address.isAnyLocalAddress() || address.isLinkLocalAddress() || address.isLoopbackAddress()
                || address.isMulticastAddress() || address.isSiteLocalAddress()) return false;
        byte[] raw = address.getAddress();
        int a = raw[0] & 255, b = raw[1] & 255, c = raw[2] & 255;
        if (raw.length == 16) {
            // IPv6 global unicast only. Exclude transition and documentation networks.
            return (a & 0xe0) == 0x20 && !(a == 0x20 && (b == 2
                    || (b == 1 && ((c == 0 && raw[3] == 0) || (c == 13 && (raw[3] & 255) == 184)))));
        }
        return raw.length == 4 && a != 0 && a < 224 && !(a == 100 && b >= 64 && b < 128)
                && !(a == 192 && (b == 0 || (b == 88 && c == 99)))
                && !(a == 198 && (b == 18 || b == 19 || (b == 51 && c == 100)))
                && !(a == 203 && b == 0 && c == 113);
    }

    private static WebPage get(String target) throws IOException {
        for (int hop = 0; hop <= 4; hop++) {
            if (Thread.currentThread().isInterrupted()) throw new IOException("已停止读取");
            HttpsURLConnection connection = null;
            try {
                URL url = new URL(target);
                for (InetAddress address : InetAddress.getAllByName(url.getHost())) {
                    if (!isPublic(address)) throw new IOException("不读取本地或私有网络地址");
                }
                connection = (HttpsURLConnection) url.openConnection();
                connection.setInstanceFollowRedirects(false);
                connection.setUseCaches(false);
                connection.setConnectTimeout(6500);
                connection.setReadTimeout(9500);
                connection.setRequestProperty("User-Agent", "EEVEE/0.9 (Android web search)");
                connection.setRequestProperty("Accept-Encoding", "gzip");
                connection.setRequestProperty("Accept", "text/html, application/xhtml+xml, text/plain");
                int status = connection.getResponseCode();
                if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308) {
                    String location = connection.getHeaderField("Location");
                    if (location == null) break;
                    target = WebUrls.clean(URI.create(target).resolve(location).toString());
                    if (target == null) break;
                    continue;
                }
                if (status != 200) throw new IOException("网页暂不可用（HTTP " + status + "）");
                String type = connection.getContentType();
                type = type == null ? "" : type.toLowerCase(Locale.ROOT);
                boolean plain = type.startsWith("text/plain");
                if (!plain && !type.startsWith("text/html") && !type.startsWith("application/xhtml+xml")) {
                    throw new IOException("只能读取公开网页或纯文本");
                }
                try (InputStream stream = connection.getInputStream();
                     InputStream input = "gzip".equalsIgnoreCase(connection.getContentEncoding())
                             ? new GZIPInputStream(stream) : stream) {
                    return page(target, readText(input, type), plain);
                }
            } catch (java.net.UnknownHostException | java.net.SocketException | javax.net.ssl.SSLException
                     | java.net.SocketTimeoutException | IllegalArgumentException unavailable) {
                throw new IOException("暂时无法连接公开网页，请检查网络或换一个来源");
            } finally {
                if (connection != null) connection.disconnect();
            }
        }
        throw new IOException("网页跳转过多或目标不支持");
    }

    private static String readText(InputStream in, String contentType) throws IOException {
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        while (data.size() < MAX_BYTES) {
            if (Thread.currentThread().isInterrupted()) throw new IOException("已停止读取");
            int n = in.read(buffer, 0, Math.min(buffer.length, MAX_BYTES - data.size()));
            if (n == -1) break;
            data.write(buffer, 0, n);
        }
        return decode(data.toByteArray(), contentType);
    }

    static String decode(byte[] data, String contentType) {
        Charset coding = StandardCharsets.UTF_8;
        Matcher match = CHARSET.matcher(contentType + " " + new String(data, 0, Math.min(data.length, 4096),
                StandardCharsets.ISO_8859_1));
        if (match.find()) {
            try {
                String name = match.group(1);
                coding = Charset.forName("gb2312".equalsIgnoreCase(name) ? "GBK" : name);
            } catch (IllegalArgumentException ignored) {
                // Malformed charset declarations are common; keep UTF-8.
            }
        }
        return new String(data, coding);
    }

    static WebPage page(String url, String source, boolean plain) throws IOException {
        String title = URI.create(url).getHost();
        String body = source;
        if (!plain) {
            // A truncated script at the download limit must not be mistaken for article text.
            Matcher skip = SKIP.matcher(source);
            int cursor = 0;
            StringBuilder visible = new StringBuilder();
            while (skip.find(cursor)) {
                visible.append(source, cursor, skip.start()).append(' ');
                int end = endTag(source, skip.group(1), skip.end());
                if (end == -1 || (cursor = source.indexOf('>', end)) < 0) {
                    cursor = source.length();
                    break;
                }
                cursor++;
            }
            visible.append(source, cursor, source.length());
            body = visible.toString();
            Matcher heading = TITLE.matcher(body);
            if (heading.find()) {
                String text = compact(heading.group(1), 140);
                if (!text.isEmpty()) title = text;
            }
            Matcher main = MAIN.matcher(body);
            if (main.find()) {
                int end = endTag(body, main.group(1), main.end());
                body = body.substring(main.end(), end < 0 ? body.length() : end);
            } else {
                int head = endTag(body, "head", 0);
                if (head >= 0) body = body.substring(head);
            }
            body = TAG.matcher(body).replaceAll(" ");
        }
        String excerpt = compact(body, WebPage.MAX_EXCERPT);
        if (excerpt.isEmpty()) throw new IOException("未读到正文，网页可能需要登录或运行脚本");
        return new WebPage(title, url, excerpt);
    }

    private static int endTag(String source, String tag, int start) {
        for (int i = source.indexOf("</", start); i >= 0; i = source.indexOf("</", i + 2)) {
            if (source.regionMatches(true, i + 2, tag, 0, tag.length())) return i;
        }
        return -1;
    }

    static String compact(String text, int limit) {
        String result = SPACE.matcher(text).replaceAll(" ").trim();
        if (result.length() > limit * 4) result = result.substring(0, limit * 4);
        if (result.contains("&")) {
            result = Html.fromHtml(result.replace("<", "&lt;"), Html.FROM_HTML_MODE_COMPACT).toString();
            result = SPACE.matcher(result).replaceAll(" ").trim();
        }
        if (result.length() <= limit) return result;
        if (Character.isHighSurrogate(result.charAt(limit - 1))) limit--;
        return result.substring(0, limit);
    }
}
