package ime.eevee.linkpreview;

import java.io.UnsupportedEncodingException;
import java.net.URI;
import java.net.URLDecoder;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** The panel owns one exact loopback origin. All other pages stay outside the WebView. */
final class PanelLinks {
    private static final Pattern LOCAL = Pattern.compile("(http://127\\.0\\.0\\.1:([1-9][0-9]{0,4})/)(?:#.*)?");
    private static final Pattern FILE = Pattern.compile("receive/([A-Za-z0-9_-]{32})(?:\\?name=([^&#]*))?");
    private static final Pattern ROOM = Pattern.compile(
            "http://([0-9.]{7,15}):([1-9][0-9]{0,4})/(?:#(?:join=[a-zA-Z0-9_-]{32})?)?");
    private final String root;

    PanelLinks(String url) {
        Matcher match = LOCAL.matcher(url);
        if (!match.matches() || Integer.parseInt(match.group(2)) > 65535)
            throw new IllegalArgumentException("Invalid loopback panel");
        root = match.group(1);
    }

    boolean isLocal(String url) {
        return url.startsWith(root);
    }

    boolean isReceivePath(String url) {
        return url.startsWith(root + "receive/");
    }

    boolean isReturnPath(String url) {
        return url.equals(root + "return");
    }

    Download download(String url) {
        if (!isReceivePath(url)) return null;
        Matcher match = FILE.matcher(url.substring(root.length()));
        if (!match.matches()) return null;
        // The advisory name never becomes part of a network request or a filesystem path.
        return new Download(URI.create(root + "receive/" + match.group(1)), filename(match.group(2)));
    }

    static boolean isRoom(String url) {
        Matcher m = ROOM.matcher(url);
        if (!m.matches()) return false;
        int port = Integer.parseInt(m.group(2));
        if (port < 1024 || port > 65535) return false;
        String[] parts = m.group(1).split("\\.", -1);
        if (parts.length != 4) return false;
        for (String part : parts) {
            if (part.isEmpty() || part.length() > 3 || (part.length() > 1 && part.charAt(0) == '0')
                    || Integer.parseInt(part) > 255) return false;
        }
        int a = Integer.parseInt(parts[0]), b = Integer.parseInt(parts[1]);
        return a == 10 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168)
                || (a == 169 && b == 254);
    }

    private static String filename(String raw) {
        String fallback = "伊布互联-文件";
        if (raw == null) return fallback;
        try {
            String name = URLDecoder.decode(raw, "UTF-8")
                    .replaceAll("[/\\\\:*?\"<>|\\p{Cc}\\p{Cf}]", "_")
                    .replaceAll("^[.\\s]+|[.\\s]+$", "");
            if (name.isEmpty()) return fallback;
            // Preserve the extension and do not split a surrogate pair.
            int length = name.codePointCount(0, name.length());
            if (length > 60) name = name.substring(0, name.offsetByCodePoints(0, 42))
                    + "…" + name.substring(name.offsetByCodePoints(0, length - 17));
            return name;
        } catch (IllegalArgumentException | UnsupportedEncodingException malformed) {
            return fallback;
        }
    }

    static final class Download {
        final URI uri;
        final String name;

        Download(URI uri, String name) {
            this.uri = uri;
            this.name = name;
        }
    }
}
