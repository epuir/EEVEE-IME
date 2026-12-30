package ime.eevee;

import android.content.Context;

import java.util.Arrays;
import java.util.HashSet;
import java.util.List;

final class ChatLexiconChecks {
    static void run(Context context) throws Exception {
        if (!Pinyin.prepare(context)) throw new AssertionError("Dictionary unavailable");
        ChatLexicon lexicon = ChatLexicon.load(context);
        for (String[] pair : new String[][]{
                {"nihao", "你好"}, {"xiexie", "谢谢"}, {"mingtian", "明天"},
                {"zaijian", "再见"}, {"wuyu", "无语"}, {"shenzhen", "深圳"},
                {"woxiang", "我想"}, {"qidai", "期待"}, {"baobao", "宝宝"},
                {"yinyue", "音乐"}, {"yinhang", "银行"}, {"lvxing", "旅行"}
        }) {
            if (!pair[1].equals(lexicon.exact(pair[0]))) throw new AssertionError("Missing exact " + pair[0]);
        }
        if (!lexicon.shortcut("jtwsyqcfm") || !lexicon.exact("jtwsyqcfm").isEmpty()
                || !lexicon.exact("w''o").isEmpty() || lexicon.predict("").length != 0)
            throw new AssertionError("Shortcut, invalid spelling or empty context leaked into predictions");

        for (String[] pair : new String[][]{
                {"nizaigm", "你在干嘛"}, {"xiabanlm", "下班了吗"}, {"xswl", "笑死我了"},
                {"woxiangchihg", "我想吃火锅"}, {"mingtianwsyqcfm", "明天晚上一起吃饭吗"},
                {"mingtianshangwukh", "明天上午开会"}, {"yibusrf", "伊布输入法"},
                {"xi'an", "西安"}, {"nihaosj", "你好世界"}, {"woxiangquly", "我想去旅游"},
                {"nihaoshijiewoxiangquly", "你好世界我想去旅游"}, {"srf", "输入法"},
                {"jtwsyqcfm", "今天晚上一起吃饭吗？"}, {"wuyu", "无语"}, {"qidai", "期待"}
        }) checkRank(lexicon, pair[0], "", pair[1]);

        String[] babies = checkRank(lexicon, "baobao", "", "宝宝");
        if (babies.length < 2 || !"抱抱".equals(babies[1])) throw new AssertionError("Expected 宝宝 then 抱抱");
        checkRank(lexicon, "baobao", "那就给你一个", "抱抱");
        checkRank(lexicon, "baobao", "今天买了", "包包");
        checkRank(lexicon, "zai", "下次", "再");
        checkRank(lexicon, "zai", "我", "在");
        checkRank(lexicon, "yibu", "往前", "一步");
        checkRank(lexicon, "yibu", "看了", "一部");
        checkRank(lexicon, "yibu", "", "伊布");
        checkRank(lexicon, "wx", "你", "微信");

        for (String[] pair : new String[][]{
                {"明天", "晚上"}, {"下班", "了"}, {"你在", "干嘛"}, {"晚上", "吃什么"},
                {"我想", "去"}, {"哈哈哈", "笑死我了"}, {"深圳", "北站"}, {"伊布", "输入法"},
                {"不如明天晚上", "一起"}, {"不如明天晚上一起", "吃饭"},
                {"不如明天晚上一起吃饭", "吗"}, {"我们在深圳市", "南山区"},
                {"今天早点", "睡觉"}, {"伊布输入法", "词库"}, {"聊天", "记录"},
                {"出门注意", "安全"}, {"语音", "输入"}
        }) {
            List<String> page = Arrays.asList(lexicon.predict(pair[0]));
            if (!page.contains(pair[1]) || page.size() > 8 || page.size() != new HashSet<>(page).size())
                throw new AssertionError("Wrong predictions after " + pair[0] + " " + page);
            for (String word : page) {
                if (lexicon.code(word).isEmpty()) throw new AssertionError("Missing pronunciation for " + word);
            }
        }
        if (!"shuijiao".equals(lexicon.code("睡觉")) || !"shurufa".equals(lexicon.code("输入法"))
                || !lexicon.code("☀").isEmpty()) throw new AssertionError("Wrong prediction spelling");
    }

    private static String[] checkRank(ChatLexicon lexicon, String spelling, String context, String first) {
        String[] base = Pinyin.candidates(spelling);
        String[] ranked = lexicon.rank(spelling, base.clone(), context);
        List<String> words = Arrays.asList(ranked);
        if (words.isEmpty() || !first.equals(ranked[0]) || !words.containsAll(Arrays.asList(base))
                || new HashSet<>(words).size() != words.size())
            throw new AssertionError("Wrong candidates for " + context + " + " + spelling + " " + words);
        return ranked;
    }
}
