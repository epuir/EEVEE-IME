package ime.eevee;

import android.content.Context;
import android.os.Looper;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;

import java.net.URI;

/** One-shot, local classification of the site hosting a recognized in-page search field. */
final class SearchSite {
    private SearchSite() {}

    static String currentHost(Context context, EditorInfo info) {
        if (Looper.myLooper() != Looper.getMainLooper() || !eligible(info) || !WebMemory.enabled(context)) return "";
        try {
            if (context.getPackageName().equals(info.packageName)) return WebViewerActivity.searchHost();
            if (PageObserverService.supported(info.packageName) && WebMemory.observing(context)) {
                return PageObserverService.searchHost(info.packageName);
            }
        } catch (RuntimeException staleWindow) {
            // A tab switch or renderer shutdown can invalidate a window during inspection.
        }
        return "";
    }

    static boolean eligible(EditorInfo info) {
        if (info == null || info.packageName == null || (info.imeOptions & EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING) != 0
                || (info.inputType & InputType.TYPE_MASK_CLASS) != InputType.TYPE_CLASS_TEXT) return false;
        return switch (info.inputType & InputType.TYPE_MASK_VARIATION) {
            case InputType.TYPE_TEXT_VARIATION_NORMAL, InputType.TYPE_TEXT_VARIATION_FILTER,
                    InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT -> true;
            default -> false;
        };
    }

    // Require a complete public HTTPS URL. Never infer a site from a previous tab, hint, or page body.
    static String host(String url, CharSequence title, String exclusions) {
        if (url == null || url.contains("…") || url.contains("...") || title == null || title.length() > 512) return "";
        String label = title.toString().trim();
        if (label.isEmpty() || WebMemory.sensitiveTitle(label)) return "";
        String allowed = WebMemory.publicUrl(url, exclusions);
        return allowed == null ? "" : URI.create(allowed).getHost();
    }
}
