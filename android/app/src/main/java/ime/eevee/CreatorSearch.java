package ime.eevee;

import java.text.Normalizer;
import java.util.List;
import java.util.Locale;
import java.util.regex.Pattern;

/** Distinguish an account to search for from a video mentioning that account. */
final class CreatorSearch {
    private CreatorSearch() {}

    static final String GUIDE = """
            找人时，返回你有把握在 B 站真实存在、符合条件的 UP 主账号昵称。
            找人的格式为 {"scene":"creator","options":[{"label":"内容方向","text":"完整账号昵称"}]}。
            默认推荐三位不同的人，用户明确数量时按要求。label 概括该作者做什么，限 10 字。text 只写准确昵称，
            保留大小写和昵称中的符号，不加 @、序号、UID、介绍、链接。用户已给出作者时，优先保留指定昵称。
            “好看的 up”指找具体作者，可跨不同内容方向选人；不追问，不把“宝藏UP主”“UP主推荐”一类搜索词当人名。
            按用户明确的题材或条件筛选，不编造账号，不声称已实时查询。不确定时少给，完全没有把握时返回空 options。
            """;

    private static final Pattern SEPARATORS = Pattern.compile("[\\s。!?.,，、]+");
    private static final Pattern UP = Pattern.compile("(?<![a-z])up(?![a-z])|up\\s*主|阿婆主|阿普主");
    private static final Pattern AUTHOR = Pattern.compile("博主|创作者|作者|账号|播主|主播|达人|值得关注的|想关注|关注谁|谁在做");
    private static final Pattern WORK = Pattern.compile(
            "(?:怎么|如何)(?:当|做|成为)|(?:up主?|博主|创作者|作者|账号)(?:推荐|分享|拍|做|发|讲|剪辑)的"
            + "|(?:视频|教程|合集|作品|混剪|番剧|投稿|录播|攻略|剪辑|测评|评测|纪录片|vlog)(?:推荐|有哪些|在哪|吗|吧|呢|啊)?$");
    private static final Pattern BROAD = Pattern.compile(
            "(?:请|帮我|给我|我想要?|来|找|搜(?:索)?|推荐|看|一下|几[个位]|一些|[一二两三123][个位]|b站|"
            + "有什么|有哪些|有没有|好看|有趣|优质|宝藏|高质量|值得关注|的|up主?|阿婆主|阿普主|博主|创作者|吧|呢|啊|呀|吗)+");
    private static final Pattern GENERIC = Pattern.compile(
            "(?i)up主|(?<![a-z])up(?![a-z])|博主|创作者|推荐|合集|搜索|宝藏|值得关注|账号|高质量|排行榜|"
            + "好看的|优质|请补充|不知道|不确定|无法|没有找到|以下是|试试|昵称|暂无|^用户$|^uid\\s*\\d+$|"
            + "你可以|我觉得|你想|请问|建议搜|看看|为你|可以看|没找到|^没有$|^无$|^null$|"
            + "热门|高颜值|人气榜|^第?[0-9]+[. ]|^内容方向$|^(?:颜值|舞蹈|摄影|科技|游戏|美食|生活|搞笑|影视)区?$");

    private static String normalized(String input) {
        return Normalizer.normalize(input, Normalizer.Form.NFKC).toLowerCase(Locale.ROOT);
    }

    static InputScene target(InputScene field, String instruction) {
        if (instruction.isEmpty() || instruction.length() > 240) return field;
        String words = normalized(instruction);
        boolean up = UP.matcher(words).find();
        String text = SEPARATORS.matcher(words).replaceAll("");
        boolean bili = field == InputScene.BILI_SEARCH || text.contains("b站") || text.contains("哔哩哔哩");
        if (!up && !bili) return field;
        if (WORK.matcher(text).find()) return InputScene.VIDEO_SEARCH;
        if (up || AUTHOR.matcher(text).find()) return InputScene.UP_SEARCH;
        return field;
    }

    static String nickname(String value) {
        String name = value.replaceFirst("(?i)^(?:UP\\s*主|昵称|账号)[：:]\\s*", "")
                .replaceFirst("^[@＠]", "").trim();
        if (name.isEmpty() || name.length() > 32 || GENERIC.matcher(name).find()
                || !name.matches("[\\p{L}\\p{M}\\p{N}_·. =-]+") || !name.matches(".*\\p{L}.*")) return "";
        return name;
    }

    // Only backstop an unconstrained request. Never substitute unrelated accounts for a niche.
    static void addDefaults(String instruction, List<KeyboardReply.Option> names) {
        if (instruction.length() > 60) return;
        String text = SEPARATORS.matcher(normalized(instruction)).replaceAll("");
        if (!BROAD.matcher(text).matches()) return;
        names.add(new KeyboardReply.Option("影视摄影 · 预置", "影视飓风"));
        names.add(new KeyboardReply.Option("风光旅行 · 预置", "Linksphotograph"));
        names.add(new KeyboardReply.Option("宅舞 · 预置", "=咬人猫="));
    }
}
