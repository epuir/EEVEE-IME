package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ResolveInfo;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/** Offline routing and handoff checks. The optional UI check is scoped to this package. */
final class WebFlowChecks {
    static void run(Context context) throws Exception {
        check(WebTools.mentionsPage("给我刚才网页的链接") && WebTools.linkOnly("给我刚才网页的链接"), "local link");
        check(WebTools.mentionsPage("安利上一页") && WebTools.previous("安利上一页"), "previous");
        check(!WebTools.mentionsPage("刚才我说了什么") && !WebTools.mentionsPage("请不要引用刚才的网页"), "no implicit memory");
        check(!WebTools.linkOnly("推荐刚才看的网页，不要带链接"), "writing");
        check(WebTools.needsCity("今天天气怎么样？") && !WebTools.needsCity("杭州今天会下雨吗"), "weather city");
        check(WebTools.wantsSearch("查一下今天的天气") && !WebTools.wantsSearch("不用联网查天气")
                && !WebTools.wantsSearch("离线回答最新消息"), "offline");
        String url = "https://example.com/";
        List<WebPage> links = WebTools.links("这是我的私聊 https://example.com，" + url
                + " https://localhost/ https://example.org/?token=hidden https://www.example.org/path。");
        check(links.size() == 2 && url.equals(links.get(0).url) && links.get(0).excerpt.isEmpty()
                && "example.com".equals(links.get(0).title), "share only links");
        WebKeys direct = new WebKeys();
        direct.prepare(context, "我想看 B 站了", false);
        check(!direct.confirmSearch && direct.choice() != null && "https://www.bilibili.com/".equals(direct.choice().url),
                "direct navigation");
        WebKeys results = new WebKeys();
        List<WebPage> pages = new ArrayList<>();
        for (int i = 0; i < 6; i++) pages.add(new WebPage("A" + i, url + i, "正文"));
        results.changeBatch(pages, 0);
        results.selected = 1;
        for (int i : new int[]{3, 0, 1, 2, 4}) check(results.check(pages.get(i), true), "check");
        check(results.check(pages.get(5), true) && results.choice() == pages.get(1), "sixth source, selection independent");
        check(results.check(pages.get(5), false), "uncheck sixth");
        check(results.check(pages.get(1), false), "uncheck");
        results.changeBatch(Arrays.asList(pages.get(3), pages.get(5)), 1);
        check(results.sources().size() == 4 && results.forCentre().size() == 5
                && results.choice() == pages.get(3) && results.pages.get(4) == pages.get(5), "batch order");
        check(WebTools.evidence(results.sources()).get(0) == pages.get(3), "number checked sources in order");
        Intent centre = WebActivity.fromKeyboard(context, "测试", results);
        check(centre.getIntExtra("picked", -1) == 4, "transfer choices");
        check(!WebTools.forPrompt(Collections.singletonList(pages.get(0))).contains("https:"), "prompt omits URL");
        List<WebPage> articles = new ArrayList<>();
        String body = String.join("", Collections.nCopies(WebPage.MAX_EXCERPT, "字"));
        for (int i = 0; i <= WebTools.MAX_SELECTED; i++)
            articles.add(new WebPage("test " + i, url + i, i == 0 ? "摘要" : body));
        WebKeys many = new WebKeys();
        many.changeBatch(articles, 0);
        for (int i = 0; i < WebTools.MAX_SELECTED; i++) check(many.check(articles.get(i), true), "article selection");
        check(!many.check(articles.get(WebTools.MAX_SELECTED), true), "source guard");
        int[] sizes = WebTools.excerptLengths(many.sources());
        int sum = 0;
        for (int n : sizes) sum += n;
        check(sum == WebTools.EXCERPT_BUDGET && sizes[0] == 2 && sizes[1] > sum / sizes.length,
                "redistribute unused source budget");
        check(new org.json.JSONArray(WebTools.forPrompt(many.sources())).length() == WebTools.MAX_SELECTED,
                "all sources in model request");
        check(WebTools.excerptLengths(Collections.singletonList(articles.get(1)))[0] == WebPage.MAX_EXCERPT,
                "long single source");
        ResolveInfo handler = context.getPackageManager().resolveActivity(sample(context), 0);
        check(handler != null && WebShareActivity.class.getName().equals(handler.activityInfo.name)
                && handler.activityInfo.exported, "share receiver");
    }

    private static Intent sample(Context context) {
        return new Intent(Intent.ACTION_SEND).setType("text/plain").setPackage(context.getPackageName())
                .putExtra(Intent.EXTRA_TEXT, "测试分享 https://example.org/").addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
    }

    @SuppressWarnings("deprecation")
    static void localShare(Instrumentation test) throws Exception {
        Context context = test.getTargetContext();
        Instrumentation.ActivityMonitor monitor = test.addMonitor(WebActivity.class.getName(), null, false);
        try {
            context.startActivity(sample(context));
            Activity centre = test.waitForMonitorWithTimeout(monitor, 6000);
            check(centre != null, "staged share");
            try {
                Intent intent = centre.getIntent();
                Object data = intent.getSerializableExtra("sources");
                check(data instanceof List<?> items && items.size() == 1 && items.get(0) instanceof WebPage item
                        && item.url.equals("https://example.org/") && item.excerpt.isEmpty()
                        && !intent.hasExtra(Intent.EXTRA_TEXT) && !intent.getBooleanExtra("openSearch", false)
                        && intent.getIntExtra("picked", -1) == 0, "share not opened or selected");
                visibleExcerpt(test, centre);
            } finally {
                test.runOnMainSync(centre::finish);
            }
        } finally {
            test.removeMonitor(monitor);
        }
    }

    private static void visibleExcerpt(Instrumentation test, Activity centre) throws Exception {
        Context isolated = RecentSitesChecks.isolated(centre);
        WebMemory.enable(isolated, true);
        check(RecentSites.enable(isolated, true), "isolated recent sites");
        CountDownLatch done = new CountDownLatch(1);
        WebView[] browser = new WebView[1];
        String[] values = new String[2];
        test.runOnMainSync(() -> {
            WebView view = browser[0] = new WebView(centre);
            WebViewerActivity.configure(view, true);
            centre.setContentView(view);
            view.setWebViewClient(new WebViewClient() {
                @Override public void onPageFinished(WebView web, String url) {
                    WebViewerActivity.rememberVisible(isolated, web, () -> true);
                    web.evaluateJavascript(WebViewerActivity.EXCERPT, text -> {
                        values[0] = text;
                        web.evaluateJavascript("document.querySelector('input').type='password'", ignored -> {
                            WebViewerActivity.rememberVisible(isolated, web, () -> true);
                            web.evaluateJavascript(WebViewerActivity.EXCERPT, hidden -> {
                                values[1] = hidden;
                                done.countDown();
                            });
                        });
                    });
                }
            });
            // Supply the history URL too. With a null history URL WebView exposes about:blank,
            // which must never be remembered. Network loads remain disabled.
            view.loadDataWithBaseURL("https://example.org/", "<title>示例阅读</title><h1>公开文章</h1><p>可见正文</p>"
                    + "<p hidden>隐藏</p><form><p>表单</p><input value='私密'></form>"
                    + "<p contenteditable>输入</p><p style='margin-top:4000px'>屏外</p>",
                    "text/html", "UTF-8", "https://example.org/");
        });
        try {
            check(done.await(10, TimeUnit.SECONDS) && "\"公开文章 可见正文\"".equals(values[0])
                    && "null".equals(values[1]), "static visible web text, no forms or password page");
            List<WebPage> temporary = WebMemory.recent(isolated), saved = RecentSites.list(isolated);
            check(temporary.size() == 1, "real WebView temporary record");
            check(temporary.get(0).excerpt.equals("公开文章 可见正文"), "WebView visible excerpt");
            check(saved.size() == 1 && saved.get(0).excerpt.isEmpty(), "WebView saved link without text");
            check(saved.get(0).url.equals("https://example.org/"), "WebView URL");
            check(!WebMemory.skipped(isolated).isEmpty(), "WebView skips a protected page without losing the article");
        } finally {
            WebMemory.enable(isolated, false);
            WebMemory.settings(isolated).edit().clear().apply();
            RecentSites.enable(isolated, false);
            test.runOnMainSync(() -> {
                centre.setContentView(new android.view.View(centre));
                browser[0].destroy();
            });
        }
    }

    private static void check(boolean value, String reason) {
        if (!value) throw new AssertionError("Web flow: " + reason);
    }
}
