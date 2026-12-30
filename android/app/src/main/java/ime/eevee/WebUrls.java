package ime.eevee;

import java.net.IDN;
import java.net.URI;
import java.net.URISyntaxException;
import java.util.Locale;
import java.util.regex.Pattern;

/** Local validation only. Network clients must also check DNS before fetching each hop. */
final class WebUrls {
    private static final Pattern HOST = Pattern.compile("(?:[a-z0-9-]{1,63}\\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})");
    private static final Pattern PRIVATE = Pattern.compile(
            "(?:^|\\.)(?:local|localhost|localdomain|lan|home|corp|intra|internal|private|test|invalid|onion|arpa|"
                    + "localtest\\.me|lvh\\.me|nip\\.io|sslip\\.io|xip\\.io)$");
    private static final Pattern UNSAFE = Pattern.compile("[\\p{Cc}\\p{Cf}\\\\<>\"]|%[a-fA-F0-9]{2}");
    private static final Pattern RESTRICTED = Pattern.compile(
            "(?:^|[/?&#.;])(?:signin|sign-in|login|logout|oauth2?|checkout|payment|inbox|reset-password)(?:[/?&#.;=]|$)"
                    + "|(?:^|[?&#;/])(?:access[-_]?token|refresh[-_]?token|id[-_]?token|api[-_]?key|secret|auth|"
                    + "password|passwd|passcode|session(?:id)?|jsessionid|sid|code|token|signature|sig|ticket|"
                    + "x-amz-signature|x-goog-signature|private[-_]?key|key)\\s*[=/]", Pattern.CASE_INSENSITIVE);

    static String clean(String raw) {
        if (raw == null || raw.length() > 2048) return null;
        try {
            String value = raw.trim();
            URI uri = new URI(value);
            String authority = uri.getRawAuthority();
            if (!"https".equalsIgnoreCase(uri.getScheme()) || authority == null || uri.getRawUserInfo() != null
                    || authority.contains("%") || authority.contains("@")) return null;
            if (authority.endsWith(":443")) authority = authority.substring(0, authority.length() - 4);
            String host = IDN.toASCII(authority, IDN.USE_STD3_ASCII_RULES).toLowerCase(Locale.ROOT);
            if (host.length() > 253 || !HOST.matcher(host).matches() || PRIVATE.matcher(host).find()) return null;
            String decoded = uri.getPath() + (uri.getRawQuery() == null ? "" : "?" + uri.getQuery())
                    + (uri.getRawFragment() == null ? "" : "#" + uri.getFragment());
            if (UNSAFE.matcher(decoded).find() || RESTRICTED.matcher(decoded).find()) return null;
            String url = "https://" + host + (uri.getRawPath().isEmpty() ? "/" : uri.getRawPath())
                    + (uri.getRawQuery() == null ? "" : "?" + uri.getRawQuery())
                    + (uri.getRawFragment() == null ? "" : "#" + uri.getRawFragment());
            url = new URI(url).toASCIIString();
            return url.length() <= 2048 ? url : null;
        } catch (IllegalArgumentException | URISyntaxException malformed) {
            return null;
        }
    }
}
