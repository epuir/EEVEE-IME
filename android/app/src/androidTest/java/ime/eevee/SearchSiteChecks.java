package ime.eevee;

import android.text.InputType;
import android.view.inputmethod.EditorInfo;

final class SearchSiteChecks {
    static void run() {
        EditorInfo info = new EditorInfo();
        info.packageName = "com.android.chrome";
        info.imeOptions = EditorInfo.IME_ACTION_SEARCH;
        for (int variation : new int[] { InputType.TYPE_TEXT_VARIATION_NORMAL, InputType.TYPE_TEXT_VARIATION_FILTER,
                InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT }) {
            info.inputType = InputType.TYPE_CLASS_TEXT | variation;
            check(SearchSite.eligible(info));
        }
        info.imeOptions |= EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING;
        check(!SearchSite.eligible(info));
        info.imeOptions = EditorInfo.IME_ACTION_SEARCH;
        for (int variation : new int[] { InputType.TYPE_TEXT_VARIATION_URI, InputType.TYPE_TEXT_VARIATION_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD, InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_EMAIL_ADDRESS }) {
            info.inputType = InputType.TYPE_CLASS_TEXT | variation;
            check(!SearchSite.eligible(info));
        }
        info.inputType = InputType.TYPE_CLASS_NUMBER;
        check(!SearchSite.eligible(info));
        check(!SearchSite.eligible(null));
        check(PageObserverService.supported("com.microsoft.emmx"));
        check(!PageObserverService.supported("com.android.chrome.other"));

        String page = "https://WWW.GitHub.COM/topics/android?utm_source=app";
        check(SearchSite.host(page, "Android", "").equals("www.github.com"));
        check(SearchSite.host(page, "Android", "github.com").isEmpty());
        check(SearchSite.host(page, "Android", "notgithub.com").equals("www.github.com"));
        for (String title : new String[] { null, " ", "无痕标签页", "InPrivate", "登录", "支付密码", "验证码" }) {
            check(SearchSite.host(page, title, "").isEmpty());
        }
        for (String url : new String[] { null, "github.com", "http://github.com", "https://github.com/…",
                "https://github.com/...", "https://github.com/login", "https://accounts.example.com",
                "https://example.com/search?q=private", "https://host.internal", "https://x@github.com/" }) {
            check(SearchSite.host(url, "Android", "").isEmpty());
        }
    }

    private static void check(boolean condition) {
        if (!condition) throw new AssertionError("Unexpected browser search scope");
    }
}
