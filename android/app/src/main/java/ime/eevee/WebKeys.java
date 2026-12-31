package ime.eevee;

import android.content.Context;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.LinkedHashMap;

/** Lives only while the originating input connection is active. */
final class WebKeys {
    String query = "", status = "";
    InputScene searchScene;
    boolean editing, recent, confirmSearch, answerAfterSearch, confirmWriting;
    boolean savedLinks, previousOnly;
    int selected, batch = -1;
    List<WebPage> pages = Collections.emptyList();
    final LinkedHashMap<String, WebPage> checked = new LinkedHashMap<>();
    final List<String> citations = new ArrayList<>();

    boolean check(WebPage page, boolean enabled) {
        if (recent || !pages.contains(page)) return false;
        if (!enabled) checked.remove(page.url);
        else if (checked.size() < WebTools.MAX_SELECTED) checked.put(page.url, page);
        else return false;
        return true;
    }

    void changeBatch(List<WebPage> incoming, int next) {
        citations.clear();
        pages = WebTools.merge(new ArrayList<>(checked.values()), incoming);
        selected = 0;
        batch = next;
    }

    List<WebPage> sources() {
        if (recent) return choice() == null ? Collections.emptyList() : Collections.singletonList(choice());
        return new ArrayList<>(checked.isEmpty() ? pages : checked.values());
    }

    WebPage choice() {
        return selected >= 0 && selected < pages.size() ? pages.get(selected) : null;
    }

    void recent(Context context, String question) {
        recent = true;
        editing = false;
        query = question;
        pages = WebMemory.recent(context);
        String skipped = WebMemory.skipped(context);
        previousOnly = !skipped.isEmpty();
        if (!skipped.isEmpty() && !question.isEmpty()) {
            pages = Collections.emptyList();
            status = skipped + "。可手动查看之前的记录。";
            return;
        }
        selected = WebTools.previous(question) ? 1 : 0;
        if (selected >= pages.size()) {
            pages = Collections.emptyList();
            status = !WebMemory.enabled(context) ? "短期记忆未开启。点「设置」选择记忆方式。"
                    : selected == 1 ? "没有可用的上一页。"
                    : skipped.isEmpty() ? "暂无最近网页。在伊布打开公开网页，或分享链接后点「记住」。" : skipped;
        } else {
            status = skipped.isEmpty() ? "最近网页 · 仅在本机保留 10 分钟" : skipped + "。请选择之前的网页。";
            confirmWriting = !question.isEmpty() && !WebTools.linkOnly(question);
        }
    }

    // Only a deliberate tap can show saved links. Never infer a "last page" from disk.
    void saved(Context context) {
        recent = savedLinks = true;
        pages = RecentSites.list(context);
        status = RecentSites.unreadable() ? "本机记录无法读取，请前往设置。"
                : pages.isEmpty() ? "暂无本机记录。可在伊布打开或记住公开网页。"
                : "最近网站 · 本机记录，仅标题和网址";
    }

    boolean valid(Context context) {
        if (!recent || pages.isEmpty()) return true;
        List<WebPage> now = savedLinks ? RecentSites.list(context) : WebMemory.recent(context);
        if (!query.isEmpty() && (!WebMemory.skipped(context).isEmpty() || now.size() <= selected
                || now.get(selected) != choice())) return false;
        for (WebPage page : pages) {
            boolean present = false;
            for (WebPage p : now) if (page.url.equals(p.url) && page.title.equals(p.title)
                    && page.excerpt.equals(p.excerpt)) present = true;
            if (!present) return false;
        }
        return true;
    }

    void prepare(Context context, String question, boolean answer) {
        editing = false;
        query = question;
        answerAfterSearch = answer;
        List<WebPage> pasted = WebTools.links(question);
        WebPage direct = SiteBook.lookup(context, question);
        if (!pasted.isEmpty() || direct != null) {
            pages = pasted.isEmpty() ? Collections.singletonList(direct) : pasted;
            status = pasted.isEmpty() ? "官网直达 · 本机匹配" : "公开链接 · 尚未访问";
        } else if (WebTools.noSearch(query) || query.contains("://")) {
            status = "没有合适的本机网址。可修改要求或提供公开 HTTPS 链接。";
        } else {
            confirmSearch = true;
            status = "将搜索词发送给" + WebSearch.provider(context) + "，不附截图和对话。";
        }
    }

    List<WebPage> forCentre() {
        return recent ? sources() : WebTools.merge(new ArrayList<>(checked.values()), pages);
    }

    String instruction() {
        return query.isEmpty() || (recent && WebTools.linkOnly(query))
                ? "帮我向朋友推荐这页，简短自然，附上链接" : query;
    }

    // Keep this route distinct from a web answer or a URL meant for the address bar.
    void prepareCandidates(Context context, InputScene scope, String command) throws IOException {
        command = WebSearch.validate(command);
        if (!scope.search() || command.contains("联系人") || "联系人".equals(SearchIntent.target(scope, command))) {
            throw new IOException("请勿联网查找私人联系人");
        }
        if (command.matches("(?is).*(?:验证码|动态口令|密码|密钥|口令|身份证|银行卡|passcode|otp)\\s*[:：=]?\\s*\\S+.*")) {
            throw new IOException("请移除私密信息后再查找公开内容");
        }
        String prefix = switch (scope) {
            case UP_SEARCH, BILI_SEARCH -> "B站";
            case SEARCH, VIDEO_SEARCH, SHOPPING, MUSIC, CODE, BOOKS, PLACES -> "";
            case WECHAT_SEARCH -> "微信";
            default -> scope.title;
        };
        query = WebSearch.validate((prefix.isEmpty() || command.contains(prefix) ? "" : prefix + " ") + command);
        searchScene = scope;
        confirmSearch = true;
        status = "将公开关键词发给" + WebSearch.provider(context) + "，不附截图或聊天记录。";
    }

    static List<WebPage> candidateSources(List<WebPage> sources) {
        List<WebPage> excerpts = new ArrayList<>();
        for (WebPage page : sources) {
            if (excerpts.size() == WebTools.MAX_SELECTED) break;
            excerpts.add(new WebPage(page.title, page.url, WebPage.limit(page.excerpt, 650)));
        }
        return excerpts;
    }

    static String candidatePrompt(String command, List<WebPage> excerpts) throws IOException {
        String prompt = command + SearchIntent.SOURCE_MARKER + WebTools.forPrompt(excerpts);
        if (prompt.length() > ChatActivity.MAX_QUESTION) throw new IOException("资料太长，请减少勾选的来源");
        return prompt;
    }
}
