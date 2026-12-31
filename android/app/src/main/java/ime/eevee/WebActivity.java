package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.function.Consumer;

/** A local working set. A system share or an imported document never triggers a network request. */
public final class WebActivity extends Page {
    private static final String PAGES = "sources", QUERY = "topic", PICKED = "picked";
    private static final class Session {
        final LinkedHashMap<String, WebPage> selected = new LinkedHashMap<>();
        List<WebPage> results = new ArrayList<>();
        String lookup = "", draft = "", status = "";
        int batch = -1;
    }
    private Session session;
    private EditText input;
    private LinearLayout cards;
    private TextView status, counter, notice;
    private Button search, next, clear, stitch, generate;
    private Thread request;

    static Intent intent(Context context, String query, List<WebPage> pages, boolean selected) {
        ArrayList<WebPage> copy = new ArrayList<>();
        for (WebPage p : pages) {
            if (copy.size() >= WebTools.MAX_SELECTED + 8) break;
            if (WebUrls.clean(p.url) != null) copy.add(new WebPage(p.title, p.url, p.excerpt));
        }
        return new Intent(context, WebActivity.class).putExtra(QUERY, WebPage.limit(query, ChatActivity.MAX_QUESTION))
                .putExtra(PAGES, copy).putExtra(PICKED, selected ? WebTools.MAX_SELECTED : 0);
    }

    static Intent fromKeyboard(Context context, String topic, WebKeys keys) {
        return intent(context, topic, keys.forCentre(), false).putExtra(PICKED, keys.checked.size());
    }

    static Intent browserSearch(Context context, String query) {
        return intent(context, query, Collections.emptyList(), false).putExtra("openSearch", true);
    }

    static void collect(Context context, List<WebPage> pages) {
        Intent take = intent(context, "", pages, false);
        if (context instanceof WebViewerActivity || context instanceof WebLibraryActivity) {
            take.addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        }
        context.startActivity(take);
    }

    @Override protected void onNewIntent(Intent incoming) {
        super.onNewIntent(incoming);
        setIntent(incoming);
        Session added = initial();
        if (!added.results.isEmpty()) {
            session.results = WebTools.merge(added.results, session.results);
            session.status = added.status;
            refresh();
        }
    }

    @SuppressWarnings("deprecation")
    private Session initial() {
        Session value = new Session();
        value.draft = WebPage.limit(getIntent().getStringExtra(QUERY), ChatActivity.MAX_QUESTION);
        Object extras = getIntent().getSerializableExtra(PAGES);
        if (extras instanceof List<?> items) {
            for (Object item : items) if (item instanceof WebPage p && WebUrls.clean(p.url) != null) {
                value.results.add(p);
                if (value.selected.size() < Math.min(WebTools.MAX_SELECTED, getIntent().getIntExtra(PICKED, 0))) {
                    value.selected.put(p.url, p);
                }
            }
        }
        if (!value.results.isEmpty()) value.status = "已带入 " + value.results.size() + " 个公开网址，可选择要使用的来源。";
        return value;
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        session = (Session) getLastNonConfigurationInstance();
        if (session == null) session = initial();
        LinearLayout top = header("网页中心");
        top.addView(button("资料库", CLAY, WASH, v -> WebLibraryActivity.open(this, null)));
        top.addView(button("记忆", CLAY, PAPER, v -> memory()));
        LinearLayout hero = column();
        hero.setPadding(dp(12), dp(14), dp(12), dp(12));
        hero.setBackground(round(WASH, 18));
        TextView title = text("想查点什么？", 18, INK, true);
        title.setCompoundDrawablesRelative(icon(R.drawable.home_web, CLAY, 22), null, null, null);
        title.setCompoundDrawablePadding(dp(8));
        add(hero, title, 0);
        input = editor("搜索主题，或粘贴公开 HTTPS 网址", 1, 3, false);
        input.setId(R.id.web_search);
        input.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        input.setText(session.draft);
        add(hero, input, 10);
        LinearLayout actions = row();
        flex(actions, button("添加网址", CLAY, CARD, v -> addLink()), 0);
        search = button("搜索", ON_ACCENT, CLAY, v -> {
            if (request != null) cancel();
            else lookup(false);
        });
        flex(actions, search, 8);
        add(hero, actions, 8);
        notice = text("", 12, MUTED, false);
        add(hero, notice, 9);
        add(page, hero, 14);
        LinearLayout produce = row();
        generate = button("AI 生成网页", ON_ACCENT, CLAY, v -> research());
        stitch = button("拼接原网页", CLAY, SAND, v -> stitch());
        flex(produce, generate, 0);
        flex(produce, stitch, 8);
        add(page, produce, 12);
        status = text("", 13, CLAY, false);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        add(page, status, 9);
        LinearLayout caption = row();
        counter = text("", 16, INK, true);
        flex(caption, counter, 0);
        clear = button("清空勾选", MUTED, PAPER, v -> {
            session.selected.clear();
            refresh();
        });
        next = button("换一批", CLAY, WASH, v -> lookup(true));
        caption.addView(clear);
        caption.addView(next);
        add(page, caption, 4);
        cards = column();
        add(page, cards, 0);
        page.requestFocus();
        if (state == null && getIntent().getBooleanExtra("focusWebSearch",false)) {
            input.requestFocus();
            input.selectAll();
            input.post(() -> getSystemService(InputMethodManager.class).showSoftInput(input,InputMethodManager.SHOW_IMPLICIT));
        }
        if (state == null && getIntent().getBooleanExtra("openSearch", false)) {
            getIntent().removeExtra("openSearch");
            browse(query());
        }
    }

    @Override protected void onResume() {
        super.onResume();
        notice.setText(WebSearch.browser(this) ? "官网直达在本机匹配。搜索词发给必应，点进目标网页后可点「取网址」。"
                : getString(R.string.web_provider, WebSearch.provider(this)));
        refresh();
    }

    @Override public Object onRetainNonConfigurationInstance() {
        session.draft = input.getText().toString();
        if (request != null) session.status = "页面已切换，请重新发起请求。";
        return session;
    }

    @Override protected void onDestroy() {
        if (request != null) request.interrupt();
        request = null;
        super.onDestroy();
    }

    private void memory() { startActivity(new Intent(this, WebMemoryActivity.class)); }
    private String query() { return input.getText().toString().trim(); }
    private void toast(String message) { Toast.makeText(this, message, Toast.LENGTH_SHORT).show(); }
    private void message(String message) {
        if (message == null) message = "暂时无法完成，请重试";
        session.status = message;
        status.setText(message);
        status.setVisibility(message.isEmpty() ? View.GONE : View.VISIBLE);
    }

    private void refresh() {
        boolean idle = request == null;
        int count = session.selected.size();
        input.setEnabled(idle);
        search.setText(idle ? "搜索" : "停止");
        next.setVisibility(session.lookup.isEmpty() ? View.GONE : View.VISIBLE);
        next.setEnabled(idle);
        clear.setVisibility(count == 0 ? View.GONE : View.VISIBLE);
        clear.setEnabled(idle);
        stitch.setAlpha(count < 2 || count > WebDocuments.MAX_PANES ? 0.65f : 1f);
        generate.setEnabled(idle);
        stitch.setEnabled(idle);
        message(session.status);
        cards.removeAllViews();
        List<WebPage> visible = WebTools.merge(chosen(), session.results);
        LinearLayout links = row();
        flex(links, button("最近网站", CLAY, WASH, v -> recent()), 0);
        flex(links, button("官网直达", CLAY, WASH, v -> sites()), 8);
        add(cards, links, 6);
        if (visible.isEmpty()) {
            counter.setText("从这里开始");
            add(cards, text("勾选 1–" + WebTools.MAX_SELECTED + " 个来源制作资料页，或选 2–" + WebDocuments.MAX_PANES + " 个原站分栏浏览。资料库可打开已保存的网页和导入 HTML。", 14, MUTED, false), 12);
        } else {
            counter.setText(getString(R.string.web_count, count, WebTools.MAX_SELECTED));
            for (WebPage p : visible) source(p, idle);
        }
    }

    private void recent() {
        if (request != null) return;
        List<WebPage> temporary = WebMemory.recent(this);
        List<WebPage> items = WebTools.merge(temporary, RecentSites.list(this));
        if (items.isEmpty()) {
            startActivity(new Intent(this, RecentSitesActivity.class));
            return;
        }
        // Only transfer one explicitly chosen page into the working set.
        String[] labels = new String[items.size()];
        for (int i = 0; i < labels.length; i++) labels[i] = WebTools.name(items.get(i)) + "\n"
                + (i < temporary.size() ? "短期 · " : "本机 · ") + WebTools.host(items.get(i).url);
        new Prompt.Builder(this).setTitle("从最近网站添加来源").setItems(labels, (d, i) -> {
            List<WebPage> current = WebTools.merge(WebMemory.recent(this), RecentSites.list(this));
            for (WebPage item : current) if (items.get(i).url.equals(item.url)) {
                include(item);
                return;
            }
            toast("该网页已过期");
        }).setNeutralButton("管理记录", (d, w) -> startActivity(new Intent(this, RecentSitesActivity.class)))
                .setNegativeButton("取消", null).show();
    }

    private void sites() {
        if (request != null) return;
        List<WebPage> sites = new ArrayList<>(SiteBook.available(this));
        for (String word : new String[]{"哔哩哔哩", "百度", "知乎", "GitHub", "豆瓣", "淘宝"}) {
            WebPage site = SiteBook.lookup(this, word);
            if (site != null) sites.add(site);
        }
        session.results = WebTools.merge(Collections.emptyList(), sites);
        message("输入站名查找官网，点「打开」在伊布中查看。");
        refresh();
    }

    private List<WebPage> chosen() { return new ArrayList<>(session.selected.values()); }
    private void include(WebPage page) {
        if (!session.selected.containsKey(page.url) && session.selected.size() >= WebTools.MAX_SELECTED) {
            toast("最多勾选 " + WebTools.MAX_SELECTED + " 个，请先取消一项");
            return;
        }
        session.selected.put(page.url, page);
        session.results = WebTools.merge(Collections.singletonList(page), session.results);
        refresh();
    }

    private void source(WebPage p, boolean idle) {
        LinearLayout box = column();
        card(box);
        box.setPadding(dp(10), dp(6), dp(10), dp(6));
        CheckBox check = new CheckBox(this);
        check.setButtonTintList(ColorStateList.valueOf(CLAY));
        check.setText(WebTools.name(p));
        check.setTextColor(INK);
        check.setTextSize(16);
        check.setMaxLines(2);
        check.setEllipsize(TextUtils.TruncateAt.END);
        check.setChecked(session.selected.containsKey(p.url));
        check.setMinHeight(dp(42));
        check.setEnabled(idle);
        check.setOnClickListener(v -> {
            if (check.isChecked()) {
                if (session.selected.size() == WebTools.MAX_SELECTED) {
                    check.setChecked(false);
                    toast("最多勾选 " + WebTools.MAX_SELECTED + " 个");
                    return;
                }
                session.selected.put(p.url, p);
            } else session.selected.remove(p.url);
            refresh();
        });
        add(box, check, 0);
        TextView url = text(p.url, 13, CLAY, false);
        url.setTextIsSelectable(true);
        url.setMaxLines(2);
        url.setEllipsize(TextUtils.TruncateAt.END);
        add(box, url, 1);
        if (!p.excerpt.isEmpty()) {
            TextView preview = text(WebPage.limit(p.excerpt, 220), 13, MUTED, false);
            preview.setMaxLines(3);
            preview.setEllipsize(TextUtils.TruncateAt.END);
            add(box, preview, 5);
        }
        LinearLayout row = row();
        flex(row, button("打开", CLAY, WASH, v -> {
            SiteBook.confirm(this, p);
            WebViewerActivity.open(this, Collections.singletonList(p));
        }), 0);
        flex(row, button("复制", CLAY, CARD, v -> ChatActivity.copyReply(this, p.url)), 0);
        flex(row, button("读取", CLAY, CARD, v -> read(p)), 0);
        flex(row, button("记住", CLAY, CARD, v -> remember(p)), 0);
        add(box, row, 4);
        add(cards, box, 8);
    }

    private void remember(WebPage p) {
        if (!WebMemory.enabled(this) && !RecentSites.enabled(this)) {
            new Prompt.Builder(this).setTitle("开启网页短期记忆？")
                    .setMessage("记住这页和之后在伊布打开的公开网页。最近两页的链接、标题和摘录只在内存中保留 10 分钟，可在其他应用的伊布键盘里引用。")
                    .setNegativeButton("取消", null).setNeutralButton("设置", (d, w) -> memory())
                    .setPositiveButton("开启并记住", (d, w) -> {
                        WebMemory.enable(this, true);
                        remember(p);
                    }).show();
            return;
        }
        if (WebMemory.visited(this, p)) {
            if (!WebMemory.enabled(this)) toast("已保存到「最近网站」的本机记录");
            else toast(p.excerpt.isEmpty() ? "已记住链接，可点「读取」获取正文摘录" : "已记到最近网站，可切到其他应用引用");
        } else toast("该网址或内容不适合记忆，请检查排除网站和隐私限制");
    }

    private void read(WebPage p) {
        int revision = WebMemory.revision();
        work("正在读取公开正文…", () -> WebFetch.read(p.url), result -> {
            if (revision == WebMemory.revision()) WebMemory.visited(this, result);
            session.results = WebTools.merge(Collections.singletonList(result), session.results);
            if (session.selected.containsKey(p.url)) {
                session.selected.remove(p.url);
                session.selected.put(result.url, result);
            }
            message("已读取正文，可勾选后生成资料页。");
            new Prompt.Builder(this).setTitle(WebTools.name(result))
                    .setMessage(result.url + "\n\n" + result.excerpt)
                    .setNegativeButton("存资料库", (d, w) ->
                            work("正在保存本机摘录…", () -> WebDocuments.snapshot(this, result), id -> {
                                message("当前摘录已保存，可在资料库中离线查看。");
                                WebLibraryActivity.open(this, id);
                            }))
                    .setNeutralButton("复制正文", (d, w) -> ChatActivity.copyReply(this, result.excerpt))
                    .setPositiveButton("记到最近", (d, w) -> remember(result)).show();
        });
    }

    private void addLink() {
        if (request != null) return;
        List<WebPage> pasted = WebTools.links(query());
        if (!pasted.isEmpty()) {
            addAll(pasted);
            input.setText("");
            return;
        }
        EditText link = editor("https://…", 2, 4, false);
        link.setImeOptions(EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING | EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        new Prompt.Builder(this).setTitle("添加公开网址").setView(link)
                .setPositiveButton("添加", (d, w) -> addAll(WebTools.links(link.getText().toString())))
                .setNegativeButton("取消", null).show();
    }

    private void addAll(List<WebPage> items) {
        if (items.isEmpty()) {message("请填写公开 HTTPS 网址，不能包含密码或登录凭证。"); return;}
        session.results = WebTools.merge(items, session.results);
        for (WebPage p : items) if (session.selected.size() < WebTools.MAX_SELECTED) session.selected.put(p.url, p);
        message("已加入网址。可点「读取」查看正文，或继续添加其他来源。");
        refresh();
    }

    private void browse(String q) {
        try {
            String url = WebSearch.browserUrl(q);
            message("请打开目标页面，再点「取网址」带回来源。");
            WebViewerActivity.open(this, Collections.singletonList(new WebPage("必应搜索", url, "")));
        } catch (IOException invalid) {
            message(invalid.getMessage());
        }
    }

    private void lookup(boolean again) {
        String q = again ? session.lookup : query();
        if (!again && q.contains("://")) {addLink(); return;}
        if (q.isEmpty() || q.length() > 240 || WebTools.noSearch(q)) {
            message("请填写 1 至 240 字的公开搜索词。");
            return;
        }
        if (!again) {
            session.lookup = q;
            session.batch = -1;
            WebPage direct = SiteBook.lookup(this, q);
            if (direct != null) {
                session.results = Collections.singletonList(direct);
                message("官网直达 · 本机匹配。点「换一批」可再联网搜索。");
                refresh();
                return;
            }
        }
        if (WebSearch.browser(this)) {
            session.lookup = "";
            browse(q);
            return;
        }
        int batch = session.batch + 1;
        work("正在搜索「" + q + "」…", () -> WebSearch.find(this, q, batch), found -> {
            if (found.isEmpty()) { message("未找到新的公开结果，已有选择已保留。"); return; }
            session.results = found;
            session.batch = batch;
            message("已联网 · " + WebSearch.provider(this) + " · " + found.size() + " 个来源");
        });
    }

    private void stitch() {
        List<WebPage> sources = chosen();
        if (sources.size() < 2) {message("勾选至少两个网址，或点「添加网址」。"); return;}
        if (sources.size() > WebDocuments.MAX_PANES) {message("分栏同时打开最多 " + WebDocuments.MAX_PANES + " 页。更多来源可点「制作资料页」。"); return;}
        work("正在保存拼接页…", () -> WebDocuments.stitch(this, sources), id -> {
            message("拼接页已保存到资料库");
            WebViewerActivity.open(this, sources);
        });
    }

    private void research() {
        AiProfile model = AiClient.current(this);
        if (model == null) {
            toast("请先设置 AI 服务");
            startActivity(new Intent(this, AiSettingsActivity.class));
            return;
        }
        String q = query();
        List<WebPage> sources = chosen();
        boolean lookup = sources.isEmpty();
        if (q.length() > (lookup ? 240 : ChatActivity.MAX_QUESTION) || (lookup && (q.isEmpty() || WebTools.noSearch(q) || q.contains("://")))) {
            message("请填写公开查询主题，或勾选来源。网址请先点「添加网址」。");
            return;
        }
        if (lookup && WebSearch.browser(this)) {
            message("当前模型需要先选来源。请先点「搜索」取回网址，或直接添加公开网址。");
            return;
        }
        String topic = q.isEmpty() ? "整理并比较这些网页的主要内容" : q;
        String plan = lookup ? "先将主题发送给" + WebSearch.provider(this) + "搜索，使用前 " + WebTools.MAX_SELECTED + " 个可用来源。"
                : "使用已勾选的 " + sources.size() + " 个来源，不再搜索。";
        new Prompt.Builder(this).setTitle("生成本地资料页？")
                .setMessage(plan + "缺少摘要时会访问对应网页。主题、公开网址及摘录将发给 "
                        + model.service.label + " · " + model.model + "，可能计费。文件保存在本机。")
                .setNegativeButton("取消", null).setPositiveButton("确认生成", (d, w) ->
                    work("正在核对来源并制作网页…", () -> {
                        if (!model.sameModel(AiClient.current(this))) throw new IOException("AI 服务已变化，请重新确认");
                        if (lookup) {
                            List<WebPage> found = WebSearch.find(this, topic, 0);
                            sources.addAll(found.subList(0, Math.min(found.size(), WebTools.MAX_SELECTED)));
                        }
                        if (sources.isEmpty()) throw new IOException("未找到可用来源，未生成网页");
                        return WebDocuments.research(this, model, topic, sources);
                    }, id -> {
                        message("资料页已保存到资料库");
                        WebLibraryActivity.open(this, id);
                    })).show();
    }

    private interface Work<T> { T run() throws IOException; }

    private <T> void work(String label, Work<T> action, Consumer<T> ok) {
        if (request != null) return;
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(input.getWindowToken(), 0);
        message(label);
        request = new Thread(() -> {
            Thread ticket = Thread.currentThread();
            try {
                T result = action.run();
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    ok.accept(result);
                    refresh();
                });
            } catch (IOException | RuntimeException error) {
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    message(error instanceof IOException ? error.getMessage() : "暂时无法完成，请稍后重试");
                    refresh();
                });
            }
        }, "eevee-web");
        refresh();
        request.start();
    }
    private void cancel() {
        if (request != null) request.interrupt();
        request = null;
        message("已停止等待，保留原有选择。");
        refresh();
    }
}
