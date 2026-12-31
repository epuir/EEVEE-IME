package ime.eevee;

import android.content.Context;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;
import java.io.IOException;
import java.util.Collections;
import java.util.List;

import static ime.eevee.InputScene.*;

final class SearchIntentChecks {
    static void run(Context context) throws Exception {
        checkPlatform("com.xingin.xhs", "www.xiaohongshu.com", XHS);
        checkPlatform("com.ss.android.ugc.aweme", "www.douyin.com", DOUYIN);
        checkPlatform("tv.danmaku.bili", "m.bilibili.com", BILI_SEARCH);
        checkPlatform("com.tencent.mm", "mp.weixin.qq.com", WECHAT_SEARCH);
        checkPlatform("com.taobao.taobao", "taobao.com", TAOBAO);
        checkPlatform("com.jingdong.app.mall", "item.jd.com", JD);
        checkPlatform("com.netease.cloudmusic", "music.163.com", NETEASE);
        checkPlatform("com.github.android", "github.com", GITHUB);
        checkPlatform("com.zhihu.android", "zhihu.com", ZHIHU);
        checkPlatform("com.google.android.youtube", "youtube.com", YOUTUBE);
        check(SearchIntent.site("notgithub.com", SEARCH) == SEARCH);
        check(SearchIntent.site("github.com.bad.example", SEARCH) == SEARCH);
        check(SearchIntent.site("www.github.com", COMMENT) == COMMENT);
        check(SearchIntent.site("music.youtube.com", SEARCH) == MUSIC);
        check(search("sample", "搜索小红书笔记、用户") == XHS);
        check(search("sample", "搜索歌曲、歌手、专辑") == MUSIC);
        check(search("sample", "Search repositories, code, users") == CODE);
        check(search("sample", "搜索商品、店铺") == SHOPPING);
        check(search("sample", "搜索书名或作者") == BOOKS);
        check(search("sample", "搜索地点") == PLACES);
        EditorInfo other = new EditorInfo();
        other.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT;
        other.hintText = "歌曲、歌手、专辑";
        check(InputScene.detect(other) == MUSIC);
        other.hintText = "视频、用户、直播";
        check(InputScene.detect(other) == SEARCH);
        other.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI;
        other.imeOptions = EditorInfo.IME_ACTION_SEARCH;
        check(InputScene.detect(other) == GENERAL);
        other.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_FILTER;
        other.hintText = "";
        other.imeOptions = EditorInfo.IME_ACTION_DONE;
        check(InputScene.detect(other) == SEARCH);
        check(search("sample", "今天小红书有什么新闻") == SEARCH);
        check(SEARCH.forInstruction("小红书上的美食博主") == XHS);
        check(SEARCH.forInstruction("找 GitHub 项目") == GITHUB);
        check(XHS.forInstruction("拍视频的up主") == XHS);
        check(SearchIntent.target(XHS, "拍旅行视频的博主").equals("作者"));
        check(SearchIntent.target(XHS, "博主推荐的相机").equals("商品"));
        check(SearchIntent.target(XHS, "好看的摄影").isEmpty());
        check(SearchIntent.target(XHS, "studio setup").isEmpty());
        check(SearchIntent.target(DOUYIN, "美食博主的直播").equals("直播"));
        check(SearchIntent.target(NETEASE, "周末歌单推荐").equals("歌单"));
        check(SearchIntent.target(WECHAT_SEARCH, "科技类公众号").equals("公众号"));
        check(SearchIntent.target(TAOBAO, "相机店铺").equals("店铺"));
        check(SearchIntent.target(GITHUB, "推荐几个开源项目").equals("项目"));
        check(SearchIntent.target(GITHUB, "开源项目的开发者").equals("开发者"));
        check(SearchIntent.target(SHOPPING, "推荐个品牌").equals("品牌"));
        for (AiProfile.Service provider : AiProfile.Service.values()) {
            AiProfile p = new AiProfile(provider, "test", "https://example.org/v1");
            String request = p.request("好看的摄影", null, null, AiProfile.Purpose.TEXT,
                    search("com.xingin.xhs", "搜索全站 隐私占位词"));
            check(request.contains("小红书") && request.contains("笔记") && !request.contains("com.xingin.xhs")
                    && !request.contains("隐私占位词") && !request.contains("哔哩哔哩") && !request.contains("UP 主"));
            check(p.request("听歌", null, null, AiProfile.Purpose.TEXT, NETEASE).contains("歌手、专辑"));
            org.json.JSONObject github = new org.json.JSONObject(p.request("找开发者", null, null, AiProfile.Purpose.TEXT, GITHUB));
            String guide = provider == AiProfile.Service.OPENAI ? github.getString("instructions")
                    : provider == AiProfile.Service.AIOA ? github.getString("input")
                    : github.getJSONArray("messages").getJSONObject(0).getString("content");
            check(guide.contains("owner/repo") && guide.contains("用户要找「开发者」"));
            check(p.request("附近", null, "data:image/jpeg;base64,AQID", AiProfile.Purpose.TEXT, SEARCH)
                    .contains("站点标识"));
        }
        String mixed = """
                {"scene":"search","options":[{"type":"作者","label":"风光","text":"@测试摄影师"},
                 {"type":"笔记","text":"旅行构图"},{"type":"攻略","text":"拍摄机位"},
                 {"type":"歌单","text":"无关类型"},{"type":"作者","text":"值得关注的博主"}]}
                """;
        KeyboardReply results = KeyboardReply.forEditor(XHS, "好看的摄影", mixed);
        check(results.options.size() == 3 && !results.creatorNames() && results.searchTerms);
        check(results.options.get(0).caption().equals("作者 · 风光") && results.body(0).equals("测试摄影师"));
        check(results.body(1).equals("旅行构图") && results.body(2).equals("拍摄机位"));
        KeyboardReply author = KeyboardReply.forEditor(XHS, "拍旅行视频的博主", mixed);
        check(author.creatorNames() && author.options.size() == 1 && author.body(0).equals("测试摄影师"));
        check(KeyboardReply.forEditor(GITHUB, "项目", "{\"options\":[{\"type\":\"项目\",\"text\":\"owner/repo\"}]}")
                .body(0).equals("owner/repo"));
        check(KeyboardReply.forEditor(CODE, "搜代码", "photo language:Kotlin").body(0).equals("photo language:Kotlin"));
        check(KeyboardReply.forEditor(WECHAT_SEARCH, "找联系人小张", "{\"options\":[\"小何\",\"小张\"]}")
                .body(0).equals("小张"));
        for (String query : new String[]{"联系人张三", "请不要联网搜索", "验证码 123456"}) {
            try {
                new WebKeys().prepareCandidates(context, WECHAT_SEARCH, query);
                throw new AssertionError("Privacy filter case failed: " + query.substring(0, 3));
            } catch (IOException expected) { }
        }
        WebKeys web = new WebKeys();
        web.prepareCandidates(context, XHS, "摄影博主");
        check(web.searchScene == XHS && web.confirmSearch && web.query.equals("小红书 摄影博主"));
        check(WebKeys.candidateSources(Collections.nCopies(WebTools.MAX_SELECTED + 1, new WebPage("演示","https://example.org","")))
                .size() == WebTools.MAX_SELECTED);
        List<WebPage> pages = Collections.singletonList(new WebPage("测试摄影师", "https://example.org/p", "摄影笔记"));
        String data = WebKeys.candidatePrompt("摄影博主", pages);
        check(data.contains("测试摄影师") && !data.contains("https://") && data.contains(SearchIntent.SOURCE_MARKER));
        check(SearchIntent.guide(XHS, data, false).contains("只返回该类"));
        String names = "{\"options\":[\"无来源昵称\",\"测试摄影师\"]}";
        KeyboardReply checked = KeyboardReply.forEditor(XHS, "摄影博主", names, pages);
        check(checked.options.size() == 1 && checked.body(0).equals("测试摄影师"));
        try {
            KeyboardReply.forEditor(UP_SEARCH, "好看的 up", "宝藏UP主", pages);
            throw new AssertionError("Offline presets were used as online candidates");
        } catch (IOException expected) { }
    }

    private static void checkPlatform(String pkg, String host, InputScene expected) {
        check(search(pkg, "热门占位") == expected && SearchIntent.site(host, SEARCH) == expected);
    }

    private static InputScene search(String pkg, String hint) {
        EditorInfo info = new EditorInfo();
        info.inputType = InputType.TYPE_CLASS_TEXT;
        info.packageName = pkg;
        info.hintText = hint;
        info.imeOptions = EditorInfo.IME_ACTION_SEARCH;
        return InputScene.detect(info);
    }

    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Unexpected platform, search target, or search candidate");
    }
}
