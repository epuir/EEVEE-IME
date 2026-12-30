package ime.eevee;

import android.text.InputType;
import android.view.inputmethod.EditorInfo;
import org.json.JSONArray;
import org.json.JSONException;
import java.util.LinkedHashSet;
import java.util.Set;

/** A search or a caption request uses only a public emotion label. */
final class StickerTopics {
    static final String[] ALL = {"期待","抱抱","无语","开心","哈哈哈","难过","谢谢","生气","晚安","收到",
            "加油","喜欢","惊讶","委屈","害羞","摸鱼","早安","再见","尴尬","好耶"};

    static boolean allowed(EditorInfo editor) {
        if (!KeyboardService.allowsAssistance(editor)
                || (editor.imeOptions & (EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                | EditorInfo.IME_FLAG_FORCE_ASCII)) != 0) return false;
        int field = editor.inputType & InputType.TYPE_MASK_VARIATION;
        return field == InputType.TYPE_TEXT_VARIATION_NORMAL || field == InputType.TYPE_TEXT_VARIATION_SHORT_MESSAGE
                || field == InputType.TYPE_TEXT_VARIATION_LONG_MESSAGE || field == InputType.TYPE_TEXT_VARIATION_WEB_EDIT_TEXT;
    }

    static boolean valid(String label) {
        for (String topic : ALL) if (topic.equals(label)) return true;
        return false;
    }

    static String topic(String word) {
        if (word == null) return null;
        switch (word) {
            case "搓手": case "等不及了": case "好期待": return "期待";
            case "安慰": case "摸摸头": case "抱一下": return "抱抱";
            case "服了": case "无语了": case "翻白眼": return "无语";
            case "高兴": case "好开心": return "开心";
            case "哈哈": case "哈哈哈哈": case "笑死": case "笑死了": return "哈哈哈";
            case "哭哭": case "呜呜": case "伤心": return "难过";
            case "谢谢你": case "多谢": case "感谢": case "辛苦了": return "谢谢";
            case "气死了": case "气死我了": return "生气";
            case "晚安啦": case "睡了": return "晚安";
            case "好的": case "好哒": case "没问题": case "知道了": case "收到啦": return "收到";
            case "冲鸭": case "加油呀": return "加油";
            case "比心": case "爱你": case "想你": case "亲亲": return "喜欢";
            case "震惊": case "哇塞": case "惊喜": return "惊讶";
            case "可怜": case "委屈巴巴": return "委屈";
            case "害羞了": case "脸红": return "害羞";
            case "困了": case "累了": return "摸鱼";
            case "早上好": case "早呀": return "早安";
            case "拜拜": case "回见": return "再见";
            case "捂脸": case "尴尬了": return "尴尬";
            case "太好了": case "撒花": case "恭喜": return "好耶";
            default: return valid(word) ? word : null;
        }
    }

    static int match(String[] words) {
        for (int i = 0; i < Math.min(5, words.length); i++) if (topic(words[i]) != null) return i;
        return -1;
    }

    // The shared dictionary may rank homophones above chat vocabulary, e.g. 乌鱼 for wuyu.
    // Never change the default conversion or treat a substring of a sentence as a query.
    static String fallback(String spelling) {
        switch (spelling) {
            case "qidai": return "期待";
            case "baobao": return "抱抱";
            case "wuyu": return "无语";
            case "kaixin": return "开心";
            case "haha": case "hahaha": return "哈哈哈";
            case "nanguo": return "难过";
            case "xiexie": return "谢谢";
            case "shengqi": return "生气";
            case "wanan": case "wan'an": return "晚安";
            case "shoudao": return "收到";
            case "jiayou": return "加油";
            case "xihuan": return "喜欢";
            case "jingya": return "惊讶";
            case "weiqu": return "委屈";
            case "haixiu": return "害羞";
            case "moyu": return "摸鱼";
            case "zaoan": case "zao'an": return "早安";
            case "zaijian": return "再见";
            case "ganga": return "尴尬";
            case "haoye": return "好耶";
            default: return null;
        }
    }

    static String prompt(String topic) {
        if (!valid(topic)) throw new IllegalArgumentException("Invalid reaction");
        return "为聊天表情「" + topic + "」写三条中文配字，分别是俏皮吐槽、可爱接话、简短反转。"
                + "口语自然，每条不超过 12 个字。只返回三个字符串组成的 JSON 数组，不加序号、说明或文件名。";
    }

    static String[] captions(String answer) {
        Set<String> lines = new LinkedHashSet<>();
        if (answer == null || answer.length() > 1024) return new String[0];
        try {
            int start = answer.indexOf('['), end = answer.lastIndexOf(']');
            if (start < 0 || end <= start) throw new JSONException("No list");
            JSONArray items = new JSONArray(answer.substring(start, end + 1));
            for (int i = 0; i < items.length() && lines.size() < 3; i++) {
                if (items.opt(i) instanceof String) add(lines, items.getString(i));
            }
        } catch (JSONException plainText) {
            for (String line : answer.split("\\r?\\n")) {
                if (lines.size() == 3) break;
                add(lines, line.replaceFirst("^\\s*(?:[1-3][.、)）]|[-*])\\s*", ""));
            }
        }
        return lines.size() == 3 ? lines.toArray(new String[0]) : new String[0];
    }

    private static void add(Set<String> lines, String raw) {
        String line = raw.trim();
        if (line.isEmpty() || line.codePointCount(0, line.length()) > 18
                || line.matches("(?is).*(?:[\\p{Cc}\\[\\]{}<>\\x60]|https?://|\\.(?:jpe?g|gif|png|webp)).*")) return;
        lines.add(line);
    }
}
