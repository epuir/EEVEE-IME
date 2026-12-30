package ime.eevee;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.net.InetAddress;
import java.nio.charset.Charset;
import java.util.List;

/** Offline receipts and parser cases. No live accounts, public queries or DNS required. */
final class WebSearchChecks {
    static void run() throws Exception {
        for (String raw : new String[]{"", "http://example.org", "https://localhost", "https://office.local",
                "https://127.0.0.1", "https://[::1]", "https://a.example.com:8000/", "https://secret@example.org",
                "https://example.org/\\test", "https://example.org/%0a", "https://example.org/?%74oken=private",
                "https://example.org/#access_token=private", "https://example.org/login", "https://test.nip.io/",
                "javascript:alert(1)", "file:///tmp/notes", "https://example.org/%250a"}) {
            check(WebUrls.clean(raw) == null);
        }
        check("https://example.org/".equals(WebUrls.clean("HTTPS://EXAMPLE.ORG:443")));
        check("https://example.org/abc?a=1&b=2".equals(WebUrls.clean("https://example.org/abc?a=1&b=2")));
        check("https://example.org/%E4%B8%AD".equals(WebUrls.clean("https://example.org/中")));
        for (String ip : new String[]{"127.0.0.1", "169.254.169.254", "192.168.0.1", "172.16.0.2", "100.65.1.1",
                "10.0.0.1", "0.0.0.0", "::1", "fd00::1", "fe80::1"}) {
            check(!WebFetch.isPublic(InetAddress.getByName(ip)));
        }
        check(WebFetch.isPublic(InetAddress.getByName("8.8.8.8")));
        for (String query : new String[]{"", "手机 12345678901", "用户名@example.org", "密码=123", "token: abc",
                "https://private.internal", "不要联网查询天气", "xyz\nlog", "sk-0123456789abcde"}) {
            try {
                WebSearch.validate(query);
                throw new AssertionError("Non-public search");
            } catch (IOException expected) {
                check(!expected.getMessage().isEmpty());
            }
        }
        check(WebSearch.validate("  杭州 旅游攻略  ").equals("杭州 旅游攻略"));
        String url = "https://example.org/story";
        String html = "<html><head><title>A &amp; B</title><style>bad</style></head><body><nav>bad</nav>"
                + "<main>你好<script>bad()</script>  这里是<b>原文</b></main><footer>bad</footer></body></html>";
        WebPage article = WebFetch.page(url, html, false);
        check(article.title.equals("A & B") && article.excerpt.contains("原文") && !article.excerpt.contains("bad"));
        check(WebFetch.page(url, "正文<script>bad", false).excerpt.equals("正文"));
        check(WebFetch.decode("中文".getBytes(Charset.forName("GBK")), "text/html;charset=gb2312").equals("中文"));

        String search = WebSearch.browserUrl("杭州 & C++");
        check(search.equals("https://cn.bing.com/search?q=%E6%9D%AD%E5%B7%9E+%26+C%2B%2B"));
        check(search.equals(WebUrls.clean(search)));
        try {
            WebSearch.browserUrl("access_token=secret");
            throw new AssertionError("Unexpected private Bing query");
        } catch (IOException expected) {
            check(!expected.getMessage().isEmpty());
        }

        AiProfile deep = new AiProfile(AiProfile.Service.DEEPSEEK, "deepseek-flash", "");
        JSONObject request = WebSearch.request(deep, "杭州", 1);
        check(request.getString("query").equals("杭州") && request.getInt("count") == 16 && !request.has("messages"));
        JSONArray items = new JSONArray().put(new JSONObject().put("url", "file:///local"));
        for (int i = 0; i < 10; i++) {
            items.put(new JSONObject().put("title", "标题").put("url", url + i).put("snippet", "摘要"));
        }
        JSONObject raw = new JSONObject().put("type", "text").put("results", items);
        List<WebPage> links = WebSearch.sources(deep.service, raw, 1);
        check(links.size() == 2 && links.get(0).url.equals(url + "8") && links.get(0).excerpt.equals("摘要"));

        AiProfile open = new AiProfile(AiProfile.Service.OPENAI, "gpt-5.4-mini", "");
        JSONObject openRequest = WebSearch.request(open, "杭州", 0);
        check(!openRequest.getBoolean("store") && openRequest.getString("input").equals("杭州")
                && openRequest.getJSONArray("tools").getJSONObject(0).getString("type").equals("web_search"));
        JSONObject response = new JSONObject("""
                {"status":"completed","output":[
                  {"type":"web_search_call","status":"completed","action":{"type":"search","sources":[
                    {"type":"url","url":"https://example.org/story"},{"type":"url","url":"https://example.org/next"}]}},
                  {"type":"message","content":[{"type":"output_text","text":"https://fake.example.org/",
                    "annotations":[{"type":"url_citation","title":"引用","url":"https://example.org/story"}]}]}]}
                """);
        links = WebSearch.sources(open.service, response, 0);
        check(links.size() == 2 && links.get(0).title.equals("引用") && links.get(0).url.equals(url));
        response.getJSONArray("output").remove(0);
        try {
            WebSearch.sources(open.service, response, 0);
            throw new AssertionError("Accepted unverified links");
        } catch (JSONException expected) {
            check(!expected.getMessage().isEmpty());
        }
    }

    private static void check(boolean valid) {
        if (!valid) throw new AssertionError("Web search check failed");
    }
}
