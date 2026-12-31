package ime.eevee;

import android.app.Activity;
import android.content.Intent;

import java.io.IOException;
import java.util.List;
import java.util.regex.Pattern;

import ime.eevee.LocalOpen.App;

/** Desktop typing and the return key stay local. Only the dedicated web button can open a page. */
final class LauncherSearch {
    private static final Pattern ADDRESS = Pattern.compile(
            "^(?:[A-Za-z][A-Za-z0-9+.-]*:|//|[^\\s./?#]+\\.[^\\s/?#]+(?:[/?#]|$))");

    static void openCentre(Activity owner) {
        owner.startActivity(new Intent(owner, WebActivity.class).putExtra("focusWebSearch", true));
    }

    static App localResult(String query, List<App> matches) {
        String key = query.trim();
        if (key.isEmpty()) return null;
        if (matches.size() == 1) return matches.get(0);
        App only = null;
        for (App app : matches) if (app.exact(key)) {
            if (only != null) return null;
            only = app;
        }
        return only;
    }

    static boolean address(String key, List<App> matches) {
        if (!ADDRESS.matcher(key).find()) return false;
        // Do not mistake an installed Android package for a domain.
        for (App app : matches) if (key.equalsIgnoreCase(app.component.getPackageName())) return false;
        return true;
    }

    static WebPage page(String key, List<App> matches) throws IOException {
        if (!address(key, matches)) return new WebPage("必应搜索", WebSearch.browserUrl(key), "");
        String url = WebUrls.clean(key.contains("://") ? key : "https://" + key);
        if (url == null) throw new IOException("请使用公开的 HTTPS 网址");
        return new WebPage(url, url, "");
    }
}
