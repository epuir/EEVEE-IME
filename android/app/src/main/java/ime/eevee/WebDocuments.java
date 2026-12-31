package ime.eevee;

import android.content.Context;
import android.text.Html;
import android.util.Base64;

import java.io.File;
import java.io.IOException;
import java.net.URI;
import java.nio.file.Files;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.UUID;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Local, standalone pages. Only our templates ever become executable documents. */
final class WebDocuments {
    // Native split view retains a live WebView for each page. AI excerpts are text only.
    static final int MAX_PANES = 5;
    static final int MAX_BYTES = 2 * 1024 * 1024;
    private static final Pattern ID = Pattern.compile("(?:read|split|note)-[a-f0-9-]{36}\\.html");
    private static final String FOOTER = "<footer id='sources'>";
    private static final String STITCH = "<title>网页拼接 · EEVEE</title>";
    // Also recognized by the desktop StitchPicker. Never load imported HTML into a WebView.
    private static final Pattern REF = Pattern.compile("<a href='(https://[^'<>]{1,8192})' rel='noopener noreferrer'");
    private static final Pattern FRAME = Pattern.compile("<iframe src='(https://[^'<>]{1,8192})'");
    private static final Pattern TITLE = Pattern.compile("<title>([^<>]{1,1024}) · EEVEE</title>");

    static List<WebPage> pages(List<WebPage> input) {
        LinkedHashMap<String, WebPage> clean = new LinkedHashMap<>();
        for (WebPage candidate : input) {
            if (candidate == null || candidate.url == null) continue;
            String url = WebUrls.clean(candidate.url);
            if (url == null || clean.containsKey(url)) continue;
            String title = limit(candidate.title, 100);
            if (title.isEmpty() || title.contains("://")) title = URI.create(url).getHost();
            clean.put(url, new WebPage(title, url, limit(candidate.excerpt, WebPage.MAX_EXCERPT)));
            if (clean.size() == WebTools.MAX_SELECTED) break;
        }
        return new ArrayList<>(clean.values());
    }

    static String limit(String text, int max) {
        if (text == null) return "";
        text = text.replaceAll("[\\s\\p{Cntrl}\\u202a-\\u202e\\u2066-\\u2069]+", " ").trim();
        return WebPage.limit(text, max);
    }

    static String stitch(Context context, List<WebPage> sources) throws IOException {
        List<WebPage> selected = pages(sources);
        if (selected.size() < 2 || selected.size() > MAX_PANES || selected.size() != sources.size())
            throw new IOException("分栏浏览请选择 2 到 " + MAX_PANES + " 个不同的公开网址");
        return save(context, "split", stitchHtml(selected));
    }

    static String snapshot(Context context, WebPage page) throws IOException {
        String url = WebUrls.clean(page.url);
        if (url == null || page.excerpt.isEmpty()) throw new IOException("没有可保存的公开正文");
        String link = escape(url);
        String title = WebTools.name(page);
        String body = "<main><header>EEVEE　·　网页摘录<time>" + java.time.LocalDate.now()
                + "</time></header><article><h1>" + escape(title) + "</h1></article><section>"
                + escape(page.excerpt).replace("\n", "<br>") + "</section>" + FOOTER + "<a href='"
                + link + "' rel='noopener noreferrer'>查看原文 ↗<small>" + link + "</small></a></footer></main>";
        return save(context, "note", template(title, WebResearch.CSS, body, "", false));
    }

    static String research(Context context, AiProfile expected, String topic, List<WebPage> sources) throws IOException {
        if (expected == null) throw new IOException("请先设置 AI 服务");
        List<WebPage> selected = pages(sources);
        if (selected.isEmpty() || selected.size() != sources.size()) throw new IOException("请选择 1 到 " + WebTools.MAX_SELECTED + " 个不同的公开网址");
        List<WebPage> usable = new ArrayList<>();
        for (WebPage page : selected) {
            if (Thread.currentThread().isInterrupted()) throw new IOException("已取消");
            if (page.excerpt.isEmpty() || page.excerpt.endsWith("官网直达")) {
                try {
                    WebPage fetched = WebFetch.read(page.url);
                    // Keep the selected URL even if the original site redirects.
                    page = new WebPage(page.title, page.url, limit(fetched.excerpt, WebPage.MAX_EXCERPT));
                } catch (IOException ignored) {
                    continue;
                }
            }
            if (!page.excerpt.isEmpty()) usable.add(page);
        }
        if (usable.isEmpty()) throw new IOException("没有读到可引用的正文或检索摘要，请更换来源");
        if (Thread.currentThread().isInterrupted()) throw new IOException("已取消");
        String reply = AiClient.discuss(context, WebResearch.prompt(topic, usable), expected, Collections.emptyList());
        return save(context, "read", WebResearch.render(reply, usable, selected.size() - usable.size()));
    }

    private static File directory(Context context) {
        return new File(context.getFilesDir(), "WebPages");
    }

    private static String save(Context context, String kind, String html) throws IOException {
        if (Thread.currentThread().isInterrupted()) throw new IOException("已取消");
        File dir = directory(context);
        if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("无法创建网页目录");
        String id = kind + "-" + UUID.randomUUID() + ".html";
        File pending = new File(dir, id + ".tmp");
        try {
            Files.write(pending.toPath(), html.getBytes(UTF_8));
            if (Thread.currentThread().isInterrupted()) throw new IOException("已取消");
            Files.move(pending.toPath(), new File(dir, id).toPath());
        } catch (IOException failed) {
            Files.deleteIfExists(pending.toPath());
            throw new IOException("未能将网页保存到本机");
        }
        return id;
    }

    static File file(Context context, String id) throws IOException {
        if (id == null || !ID.matcher(id).matches()) throw new IOException("网页编号无效");
        File file = new File(directory(context), id);
        if (!file.isFile() || file.length() > MAX_BYTES) throw new IOException("此网页无法读取");
        return file;
    }

    static List<File> list(Context context) {
        File[] paths = directory(context).listFiles((dir, name) -> ID.matcher(name).matches());
        List<File> result = new ArrayList<>();
        if (paths != null) Collections.addAll(result, paths);
        result.sort((a, b) -> Long.compare(b.lastModified(), a.lastModified()));
        return result;
    }

    static String title(String html) {
        Matcher m = TITLE.matcher(html);
        return m.find() ? unescape(m.group(1)) : "伊布网页";
    }

    static List<WebPage> links(String html) {
        List<WebPage> pages = new ArrayList<>();
        if (html == null || html.length() > MAX_BYTES) return pages;
        int footer = html.indexOf(FOOTER);
        Matcher matcher;
        if (footer >= 0 && html.contains(" · EEVEE</title>")) matcher = REF.matcher(html.substring(footer));
        else if (html.contains(STITCH)) matcher = FRAME.matcher(html);
        else return pages;
        List<String> seen = new ArrayList<>();
        while (matcher.find() && pages.size() < 30) {
            String url = WebUrls.clean(unescape(matcher.group(1)));
            if (url == null || seen.contains(url)) continue;
            pages.add(new WebPage(URI.create(url).getHost(), url, ""));
            seen.add(url);
        }
        return pages;
    }

    private static String unescape(String encoded) {
        return Html.fromHtml(encoded, Html.FROM_HTML_MODE_LEGACY).toString();
    }

    static String escape(String raw) {
        return android.text.TextUtils.htmlEncode(raw);
    }

    private static String hash(String text) {
        try {
            byte[] bytes = MessageDigest.getInstance("SHA-256").digest(text.replace("\r", "").getBytes(UTF_8));
            return "'sha256-" + Base64.encodeToString(bytes, Base64.NO_WRAP) + "'";
        } catch (NoSuchAlgorithmException impossible) {
            throw new AssertionError(impossible);
        }
    }

    static String template(String title, String style, String body, String script, boolean frames) {
        String policy = "default-src 'none'; base-uri 'none'; form-action 'none'; style-src " + hash(style)
                + "; script-src " + hash(script) + (frames ? "; frame-src https:" : "");
        return "<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>"
                + "<meta http-equiv='Content-Security-Policy' content=\"" + policy + "\">"
                + "<meta name='viewport' content='width=device-width,initial-scale=1'>"
                + "<meta name='referrer' content='no-referrer'><title>" + escape(title) + " · EEVEE</title>"
                + "<style>" + style + "</style></head><body>" + body
                + "<script>" + script + "</script></body></html>";
    }

    static String stitchHtml(List<WebPage> selected) {
        StringBuilder tabs = new StringBuilder("<button aria-pressed='true'>全部</button>");
        StringBuilder sections = new StringBuilder();
        int index = 0;
        for (WebPage page : selected) {
            String url = escape(page.url);
            String name = escape(page.title);
            tabs.append("<button aria-pressed='false'>").append(++index).append("</button>");
            sections.append("<section><div><b>").append(index).append(" · ").append(name)
                    .append("</b><a href='").append(url).append("' rel='noopener noreferrer' target='_blank'>打开原站 ↗</a></div>")
                    .append("<iframe src='").append(url).append("' title='").append(name)
                    .append("' referrerpolicy='no-referrer' sandbox='allow-scripts allow-same-origin allow-forms' ")
                    .append("allow=\"camera 'none'; microphone 'none'; geolocation 'none'; display-capture 'none'; payment 'none'\"></iframe></section>");
        }
        return template("网页拼接", STITCH_CSS, "<nav><strong>EEVEE</strong>" + tabs + "</nav><main>" + sections
                + "</main><p>由原站提供内容。若页面无法嵌入，请点「打开原站」。</p>", SWITCH, true);
    }

    private static final String STITCH_CSS = """
            *{box-sizing:border-box}body{margin:0;color:#202c4c;background:#f5f6fd;font:15px/1.5 system-ui,sans-serif}
            nav,div{display:flex;gap:8px;align-items:center;background:white;padding:10px}
            nav{position:sticky;top:0;z-index:1;overflow:auto;border-bottom:1px solid #dde2f4}
            strong{margin-right:auto;letter-spacing:1px}button{flex:none;border:0;background:#eceffd;color:#414e85;min-width:38px;padding:10px;border-radius:12px}
            button[aria-pressed=true]{background:#414e85;color:white}main{padding:10px;display:grid;gap:12px;grid-template-columns:repeat(auto-fit,minmax(min(100%,450px),1fr))}
            section{border:1px solid #dfe5fa;border-radius:16px;overflow:hidden}section:only-child,main.one section{grid-column:1/-1}
            b{white-space:nowrap;overflow:hidden;text-overflow:ellipsis}a{flex:none;color:#414e85;margin-left:auto;text-decoration:none}
            iframe{display:block;border:0;width:100%;height:54vh;background:white}main.one iframe{height:calc(100vh - 133px)}p{padding:0 18px;color:#637096}
            """;
    private static final String SWITCH = """
            const tabs=document.querySelectorAll('button'),panels=document.querySelectorAll('section');
            tabs.forEach((b,i)=>b.addEventListener('click',()=>{
              tabs.forEach(t=>t.setAttribute('aria-pressed',String(t===b)));
              panels.forEach((p,n)=>p.hidden=i!==0&&i!==n+1);
              document.querySelector('main').classList.toggle('one',i!==0);window.scrollTo(0,0);
            }));
            """;
}
