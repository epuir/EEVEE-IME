package ime.eevee;

import java.io.Serializable;

/** One source. URLs must come from the user, a browser, a known site or a verified search result. */
final class WebPage implements Serializable {
    private static final long serialVersionUID = 1L;
    static final int MAX_EXCERPT = 12_000;
    final String title, url, excerpt;

    WebPage(String title, String url, String excerpt) {
        this.title = limit(title, 240);
        this.url = url == null ? "" : url.trim();
        this.excerpt = limit(excerpt, MAX_EXCERPT);
    }

    static String limit(String value, int max) {
        if (value == null || max <= 0) return "";
        value = value.trim();
        if (value.length() <= max) return value;
        return value.substring(0, Character.isHighSurrogate(value.charAt(max - 1)) ? max - 1 : max);
    }
}
