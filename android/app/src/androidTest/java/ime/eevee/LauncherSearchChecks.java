package ime.eevee;

import android.content.ComponentName;

import java.io.IOException;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import ime.eevee.LocalOpen.App;

/** Offline routing checks. Constructing a target never starts an activity or fetches a page. */
final class LauncherSearchChecks {
    static void run() throws IOException {
        App settings = new App("设置", new ComponentName("com.android.settings", "com.android.settings.Settings"));
        App helper = new App("设置助手", new ComponentName("org.example", "org.example.Helper"));
        List<App> apps = Arrays.asList(helper, settings);
        check(LauncherSearch.localResult("设置", apps) == settings, "exact local match");
        check(LauncherSearch.localResult("设", apps) == null, "ambiguous local match");
        check(LauncherSearch.localResult("助手", Collections.singletonList(helper)) == helper, "unique match");
        check(LauncherSearch.localResult("", Collections.singletonList(helper)) == null, "empty query");
        check(LauncherSearch.localResult("春日散步", Collections.emptyList()) == null, "no automatic search");
        check(!LauncherSearch.address("com.android.settings", apps), "installed package");
        check(LauncherSearch.page("春日散步", apps).url.equals(WebSearch.browserUrl("春日散步")), "explicit web search");
        check(LauncherSearch.page("example.org/guide", apps).url.equals("https://example.org/guide"), "bare host");
        check(LauncherSearch.page("https://example.org", apps).url.equals("https://example.org/"), "public HTTPS");
        for (String key : Arrays.asList("https://localhost/path", "intranet.local", "http://example.org",
                "https://example.org/?token=hello", "file:///sdcard/a.txt", "不要联网")) {
            try {
                LauncherSearch.page(key, apps);
                throw new AssertionError("Launcher search accepted " + key);
            } catch (IOException expected) {
                // Blocked inputs must never fall back to a keyword search.
            }
        }
    }

    private static void check(boolean value, String test) {
        if (!value) throw new AssertionError("Launcher search: " + test);
    }
}
