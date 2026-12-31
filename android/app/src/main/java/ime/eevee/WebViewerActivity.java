package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.View;
import android.webkit.CookieManager;
import android.webkit.RenderProcessGoneDetail;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import org.json.JSONException;
import org.json.JSONTokener;

import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** Each original has a persistent browsing context. Switching panels never reparents a WebView. */
public final class WebViewerActivity extends Page {
    private static WeakReference<WebViewerActivity> resumed = new WeakReference<>(null);
    private final List<Pane> panes = new ArrayList<>();
    private final List<Button> tabs = new ArrayList<>();
    private int focus = -1;
    private boolean foreground;

    static void open(Context context, List<WebPage> pages) {
        // A research document may cite more sources than can safely run as live WebViews.
        // Let the reader choose the actual sites instead of silently dropping later ones.
        if (pages.size() > WebDocuments.MAX_PANES) {
            String limit = "请选择 1 至 " + WebDocuments.MAX_PANES + " 个网站";
            if (!(context instanceof android.app.Activity)) {
                Toast.makeText(context, limit, Toast.LENGTH_LONG).show();
                return;
            }
            String[] names = new String[pages.size()];
            boolean[] selected = new boolean[pages.size()];
            for (int i = 0; i < names.length; i++) {
                WebPage page = pages.get(i);
                names[i] = (i + 1) + ". " + WebTools.name(page) + "\n" + page.url;
            }
            Prompt dialog = new Prompt.Builder(context).setTitle(limit)
                    .setMultiChoiceItems(names, selected, null).setNegativeButton("取消", null)
                    .setPositiveButton("打开", null).show();
            dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
                List<WebPage> picked = new ArrayList<>();
                for (int i = 0; i < selected.length; i++) if (selected[i]) picked.add(pages.get(i));
                if (picked.isEmpty() || picked.size() > WebDocuments.MAX_PANES) {
                    Toast.makeText(context, limit, Toast.LENGTH_SHORT).show();
                    return;
                }
                dialog.dismiss();
                open(context, picked);
            });
            return;
        }
        ArrayList<String> urls = new ArrayList<>();
        for (WebPage page : WebDocuments.pages(pages)) urls.add(page.url);
        if (urls.isEmpty()) return;
        Intent intent = new Intent(context, WebViewerActivity.class).putStringArrayListExtra("urls", urls);
        if (!(context instanceof android.app.Activity)) intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        context.startActivity(intent);
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        List<String> urls = getIntent().getStringArrayListExtra("urls");
        if (urls == null || urls.isEmpty() || urls.size() > WebDocuments.MAX_PANES) { finish(); return; }
        LinearLayout heading = header(urls.size() == 1 ? "网页" : "网页拼接");
        heading.addView(button("资料库", CLAY, WASH, v -> WebLibraryActivity.open(this, null)));
        page.setPadding(dp(10), dp(6), dp(10), dp(6));
        // Header and selector stay fixed. Visible panes retain page state and scroll position.
        scroll.removeView(page);
        page.setBackgroundColor(PAPER);
        page.setFitsSystemWindows(true);
        setContentView(page);
        if (urls.size() > 1) {
            HorizontalScrollView selector = new HorizontalScrollView(this);
            selector.setHorizontalScrollBarEnabled(false);
            LinearLayout strip = row();
            for (int i = -1; i < urls.size(); i++) {
                final int index = i;
                Button tab = button(i < 0 ? "全部" : "  " + (i + 1) + "  ", CLAY, SAND, v -> display(index));
                LinearLayout.LayoutParams box = new LinearLayout.LayoutParams(-2, -2);
                box.setMarginEnd(dp(6));
                strip.addView(tab, box);
                tabs.add(tab);
            }
            selector.addView(strip);
            add(page, selector, 6);
        }
        LinearLayout content = column();
        scroll.setFitsSystemWindows(false);
        scroll.setFillViewport(true);
        scroll.addView(content, -1, -2);
        page.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1f));
        try {
            for (String raw : urls) {
                String url = WebUrls.clean(raw);
                if (url == null) { finish(); return; }
                Pane pane = new Pane(url, panes.size());
                panes.add(pane);
                add(content, pane.card, 6);
            }
            display(urls.size() == 1 ? 0 : state == null ? -1 : state.getInt("focus", -1));
            for (Pane pane : panes) pane.browser.loadUrl(pane.original);
        } catch (RuntimeException unavailable) {
            notice("无法启动系统 WebView，请在浏览器中打开原站");
            finish();
        }
    }

    private void display(int selected) {
        focus = selected;
        for (int i = 0; i < tabs.size(); i++) {
            Button tab = tabs.get(i);
            boolean active = i == selected + 1;
            tab.setSelected(active);
            tab.setTextColor(active ? ON_ACCENT : CLAY);
            surface(tab, active ? CLAY : SAND, 11);
        }
        int stackHeight = Math.max(dp(260), dp(getResources().getConfiguration().screenHeightDp / 2 - 78));
        for (Pane pane : panes) {
            boolean show = selected < 0 || pane.index == selected;
            pane.card.setVisibility(show ? View.VISIBLE : View.GONE);
            LinearLayout.LayoutParams box = (LinearLayout.LayoutParams) pane.card.getLayoutParams();
            box.height = selected < 0 ? stackHeight : 0;
            box.weight = selected < 0 ? 0 : 1;
            pane.card.setLayoutParams(box);
            if (show && foreground) pane.browser.onResume();
            else pane.browser.onPause();
        }
        scroll.scrollTo(0, 0);
        rememberActive();
    }

    private void rememberActive() {
        if (foreground && focus >= 0 && focus < panes.size()) panes.get(focus).remember();
    }

    /** Resolve the focused pane at the instant the IME requests it. Never store its URL. */
    static String searchHost() {
        WebViewerActivity viewer = resumed.get();
        if (viewer == null || !viewer.foreground || !viewer.hasWindowFocus() || viewer.isFinishing()
                || viewer.focus < 0 || viewer.focus >= viewer.panes.size() || !WebMemory.enabled(viewer)) return "";
        Pane pane = viewer.panes.get(viewer.focus);
        WebView view = pane.browser;
        if (!pane.loaded || pane.error || view == null || !view.hasFocus() || !view.isShown()) return "";
        return SearchSite.host(view.getUrl(), view.getTitle(), WebMemory.exclusions(viewer));
    }

    private void notice(String message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }

    static void external(Context context, String raw) {
        String url = WebUrls.clean(raw);
        if (url == null) return;
        try {
            context.startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)).addCategory(Intent.CATEGORY_BROWSABLE));
        } catch (RuntimeException e) {
            Toast.makeText(context, "没有可用的浏览器", Toast.LENGTH_SHORT).show();
        }
    }

    @SuppressLint("SetJavaScriptEnabled") // Web pages require JS. Never expose a Java bridge, file or content access.
    static void configure(WebView view, boolean local) {
        WebSettings settings = view.getSettings();
        settings.setAllowFileAccess(false);
        settings.setAllowContentAccess(false);
        settings.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        settings.setGeolocationEnabled(false);
        settings.setSafeBrowsingEnabled(true);
        settings.setJavaScriptCanOpenWindowsAutomatically(false);
        settings.setJavaScriptEnabled(true);
        settings.setDomStorageEnabled(!local);
        settings.setBlockNetworkLoads(local);
        settings.setBuiltInZoomControls(true);
        settings.setDisplayZoomControls(false);
        CookieManager.getInstance().setAcceptThirdPartyCookies(view, false);
        view.setSaveEnabled(false);
    }

    private final class Pane extends WebViewClient {
        final String original;
        final int index;
        final LinearLayout card;
        final TextView address;
        WebView browser;
        boolean loaded, error;

        Pane(String url, int number) {
            index = number;
            original = url;
            card = column();
            card(card);
            LinearLayout controls = row();
            controls.setPadding(dp(5), dp(3), dp(4), dp(3));
            address = text("", 13, INK, true);
            address.setSingleLine(true);
            address.setEllipsize(TextUtils.TruncateAt.END);
            address.setPadding(dp(6), 0, 0, 0);
            address.setOnClickListener(v -> display(index));
            flex(controls, address, 0);
            controls.addView(button("取网址", CLAY, SAND, v -> collect()));
            controls.addView(button("刷新", CLAY, WASH, v -> browser.reload()));
            controls.addView(button("原站 ↗", CLAY, CARD, v -> {
                String current = WebUrls.clean(browser.getUrl());
                external(WebViewerActivity.this, current == null ? original : current);
            }));
            card.addView(controls, -1, -2);
            browser = new WebView(WebViewerActivity.this);
            configure(browser, false);
            browser.setWebViewClient(this);
            card.addView(browser, new LinearLayout.LayoutParams(-1, 0, 1f));
            showAddress(url);
        }

        void showAddress(String url) {
            String host = WebTools.host(url);
            address.setText(panes.size() > 1 || index > 0 ? String.format(java.util.Locale.getDefault(),
                    "%d · %s", index + 1, host) : host);
            address.setContentDescription("查看网页 " + url);
        }

        private void collect() {
            if (!loaded || browser == null) {
                notice("请等网页加载完成");
                return;
            }
            // Explicit transfer, independent of the memory switch. Do not bring across
            // page contents, search terms, tracking parameters or a session URL.
            String url = WebMemory.publicUrl(browser.getUrl(), WebMemory.exclusions(WebViewerActivity.this));
            String title = WebPage.limit(browser.getTitle(), 120);
            if (url == null || WebMemory.sensitiveTitle(title)) {
                notice("只可提取公开网页链接，请先打开具体文章或原站");
                return;
            }
            new Prompt.Builder(WebViewerActivity.this)
                    .setTitle("带回网页中心？").setMessage(url)
                    .setNegativeButton("取消", null)
                    .setPositiveButton("取回网址", (dialog, which) -> WebActivity.collect(WebViewerActivity.this,
                            Collections.singletonList(new WebPage(WebTools.host(url), url, "")))).show();
        }

        @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
            if (!request.isForMainFrame()) return false;
            if (WebUrls.clean(request.getUrl().toString()) != null) return false;
            notice("此链接无法在伊布中打开，请到原站操作");
            return true;
        }

        @Override public void onPageStarted(WebView view, String url, android.graphics.Bitmap icon) {
            loaded = false;
            error = false;
            if (WebUrls.clean(url) == null) {
                view.stopLoading();
                address.setText("无法打开此链接");
            } else showAddress(url);
        }

        @Override public void onReceivedError(WebView view, WebResourceRequest req, WebResourceError error) {
            if (req.isForMainFrame()) failed();
        }

        @Override public void onReceivedHttpError(WebView view, WebResourceRequest req, WebResourceResponse error) {
            if (req.isForMainFrame()) failed();
        }

        void failed() {
            loaded = false;
            error = true;
            if (foreground && focus == index) WebMemory.skip(WebViewerActivity.this, "网页加载失败，未记住这一页");
            address.setText("加载失败，请重试");
        }

        @Override public void doUpdateVisitedHistory(WebView view, String url, boolean reload) {
            // A single-page site can change its URL without another onPageFinished.
            if (loaded && !reload && url != null && url.equals(view.getUrl())) {
                showAddress(url);
                view.postDelayed(() -> {
                    if (browser == view && url.equals(view.getUrl())) remember();
                }, 350);
            }
        }

        @Override public void onPageFinished(WebView view, String url) {
            if (error || WebUrls.clean(url) == null || !url.equals(view.getUrl())) return;
            loaded = true;
            showAddress(url);
            remember();
        }

        void remember() {
            if (browser == null || !foreground || !loaded || focus != index) return;
            rememberVisible(WebViewerActivity.this, browser,
                    () -> foreground && loaded && focus == index && browser != null);
        }

        @Override public boolean onRenderProcessGone(WebView view, RenderProcessGoneDetail detail) {
            destroy();
            notice("网页已停止，请重新打开");
            finish();
            return true;
        }

        void destroy() {
            if (browser == null) return;
            card.removeView(browser);
            browser.destroy();
            browser = null;
        }
    }

    static void rememberVisible(Context context, WebView browser, java.util.function.BooleanSupplier visible) {
        boolean temporary = WebMemory.enabled(context);
        if (!temporary && !RecentSites.enabled(context)) return;
        String url = browser.getUrl();
        if (WebMemory.publicUrl(url, WebMemory.exclusions(context)) == null
                || WebMemory.sensitiveTitle(WebPage.limit(browser.getTitle(), 240))) {
            WebMemory.skip(context, "已跳过非公开、敏感或排除的网站");
            return;
        }
        int revision = WebMemory.revision();
        browser.evaluateJavascript(temporary ? EXCERPT : CHECK_ONLY, encoded -> {
            if (!visible.getAsBoolean() || !url.equals(browser.getUrl())
                    || revision != WebMemory.revision()) return;
            try {
                if (encoded == null || encoded.length() > 6000 || !encoded.startsWith("\"")) {
                    WebMemory.skip(context, "页面受保护或无法读取，已跳过");
                    return;
                }
                String excerpt = (String) new JSONTokener(encoded).nextValue();
                WebMemory.visited(context, new WebPage(browser.getTitle(), url, excerpt));
            } catch (JSONException ignored) {
                WebMemory.skip(context, "无法读取该页面，已跳过");
            }
        });
    }

    private static final String CHECK_ONLY =
            "document.querySelector('input[type=password],input[autocomplete=\"one-time-code\"]')?null:''";

    // Never ask for form values, HTML, cookies or hidden text. Read only visible static text
    // in a single focused public tab, after the user has enabled recent-page memory.
    static final String EXCERPT = """
            (()=>{
              if(document.querySelector('input[type=password],input[autocomplete="one-time-code"]'))return null;
              const nodes=document.querySelectorAll('h1,h2,h3,p,article li,main li');
              let text='';
              for(let i=0;i<Math.min(nodes.length,400)&&text.length<900;i++){
                const n=nodes[i], b=n.getBoundingClientRect();
                if(b.bottom<=0||b.top>=innerHeight||b.right<=0||b.left>=innerWidth||!b.width||!b.height||
                   n.closest('form,[hidden],[aria-hidden=true],[contenteditable]')||
                   n.querySelector('input,button,select,textarea,[contenteditable]')||getComputedStyle(n).visibility!=='visible')continue;
                text+=' '+n.innerText.slice(0,900);
              }
              return text.trim().slice(0,900);
            })()
            """;

    @Override protected void onResume() {
        super.onResume();
        foreground = true;
        resumed = new WeakReference<>(this);
        for (Pane pane : panes) if (pane.browser != null && pane.card.getVisibility() == View.VISIBLE) pane.browser.onResume();
        rememberActive();
    }

    @Override protected void onPause() {
        if (resumed.get() == this) resumed.clear();
        foreground = false;
        for (Pane pane : panes) if (pane.browser != null) pane.browser.onPause();
        super.onPause();
    }

    @Override public void onBackPressed() {
        if (focus >= 0) {
            WebView active = panes.get(focus).browser;
            if (active != null && active.canGoBack()) { active.goBack(); return; }
            if (panes.size() > 1) { display(-1); return; }
        }
        super.onBackPressed();
    }

    @Override protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putInt("focus", focus);
    }

    @Override protected void onDestroy() {
        for (Pane pane : panes) pane.destroy();
        super.onDestroy();
    }
}
