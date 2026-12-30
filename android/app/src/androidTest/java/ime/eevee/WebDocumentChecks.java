package ime.eevee;

import android.content.Context;

import java.io.File;
import java.io.IOException;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Offline document checks. Only the temporary HTML created here is removed. */
final class WebDocumentChecks {
    static void run(Context context) throws Exception {
        WebPage one = new WebPage("网站 <一>", "https://example.org/one?a=1&b=2", "每月提供三个选项");
        WebPage two = new WebPage("网站 '二'", "https://example.com/two", "每月提供五个选项");
        List<WebPage> pages = Arrays.asList(one, two);
        String id = WebDocuments.stitch(context, pages);
        File file = WebDocuments.file(context, id);
        try {
            String html = new String(Files.readAllBytes(file.toPath()), UTF_8);
            check(html.contains("<title>网页拼接 · EEVEE</title>") && !html.contains("网站 <一>"));
            check(html.contains("sandbox=") && html.contains("no-referrer") && !html.contains(one.excerpt));
            check(WebDocuments.links(html).size() == 2 && WebDocuments.links(html).get(0).url.equals(one.url));
            check(WebDocuments.list(context).contains(file));
        } finally {
            Files.deleteIfExists(file.toPath());
        }
        File snapshot = WebDocuments.file(context, WebDocuments.snapshot(context, one));
        try {
            String text = new String(Files.readAllBytes(snapshot.toPath()), UTF_8);
            check(WebDocuments.title(text).equals(one.title) && text.contains(one.excerpt) && !text.contains("网站 <一>"));
            check(WebDocuments.links(text).size() == 1 && WebDocuments.links(text).get(0).url.equals(one.url));
        } finally {
            Files.deleteIfExists(snapshot.toPath());
        }
        check(WebDocuments.links("<iframe src='https://example.org/'>").isEmpty());
        check(WebDocuments.links("<title>网页拼接 · EEVEE</title><iframe src='https://localhost/'>").isEmpty());
        check(WebDocuments.links("<title>标题 · EEVEE</title><footer id='sources'><a href='https://example.com/' rel='noopener noreferrer' target='_blank'>").size() == 1);
        check(WebDocuments.pages(Arrays.asList(one, one)).size() == 1);
        try {
            WebDocuments.stitch(context, Collections.singletonList(one));
            throw new AssertionError("Stitch needs multiple sources");
        } catch (IOException expected) { }
        try {
            WebDocuments.file(context, "../" + id);
            throw new AssertionError("Accepted invalid file ID");
        } catch (IOException expected) { }

        String question = WebResearch.prompt("请对比", pages);
        check(question.contains(one.excerpt) && question.contains(two.excerpt));
        String response = """
                {"title":"方案对照","summary":[{"text":"<script>alert('a')</script>","refs":[2]}],
                "columns":["名称","数量"],"rows":[{"cells":["甲","三"],"refs":[1]},
                {"cells":["乙","五"],"refs":[2]},{"cells":["禁止引用","九"],"refs":[1,7]}],
                "sections":[{"heading":"提示","text":"无来源回答","refs":[]}]}
                """;
        String document = WebResearch.render(response, pages, 0);
        check(!document.contains("<script>alert") && document.contains("&lt;script&gt;"));
        check(!document.contains("禁止引用") && !document.contains("无来源回答"));
        check(document.contains("筛选表格") && document.contains("href='#s2'"));
        check(WebDocuments.links(document).get(1).url.equals(two.url));
        check(WebDocuments.title(document).equals("方案对照"));
        for (String invalid : new String[]{"{}", "not JSON", "{\"title\":\"示例\",\"summary\":[{\"text\":\"猜测\",\"refs\":[0]}]}"}) {
            try {
                WebResearch.render(invalid, pages, 0);
                throw new AssertionError("Unverified research accepted");
            } catch (IOException expected) { }
        }
    }

    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Web document check failed");
    }
}
