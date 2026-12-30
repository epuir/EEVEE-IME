package ime.eevee;

import java.io.Serializable;

/** One source. URLs must come from the user, a browser, a known site or a verified search result. */
final class WebPage implements Serializable {
    private static final long serialVersionUID = 1L;
    final String title, url, excerpt;

    WebPage(String title, String url, String excerpt) {
        this.title = limit(title, 240);
        this.url = url == null ? "" : url.trim();
        this.excerpt = limit(excerpt, 12000);
    }

    static String limit(String value, int max) {
        if (value == null) return "";
        value = value.trim();
        if (value.length() <= max) return value;
        return value.substring(0, Character.isHighSurrogate(value.charAt(max - 1)) ? max - 1 : max);
    }
}
