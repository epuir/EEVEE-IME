package ime.eevee;

import android.content.Context;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;

final class StickerChecks {
    static void run(Context context) throws Exception {
        if (!Pinyin.prepare(context)) throw new AssertionError("dictionary");
        for (String spelling : new String[]{"qidai", "baobao", "wuyu", "xiexie"}) {
            String[] candidates = Pinyin.candidates(spelling);
            if (candidates.length == 0 || (StickerTopics.match(candidates) < 0 && StickerTopics.fallback(spelling) == null))
                throw new AssertionError(spelling + Arrays.toString(candidates));
        }
        if (!"无语".equals(StickerTopics.fallback("wuyu")) || StickerTopics.fallback("zhenwuyu") != null
                || StickerTopics.fallback("wu") != null) throw new AssertionError("exact pinyin fallback");
        if (StickerTopics.match(new String[]{"期待中", "哈哈"}) != 1
                || StickerTopics.match(new String[]{"一","二","三","四","五","抱抱"}) != -1
                || StickerTopics.topic("我好期待明天") != null || StickerTopics.valid("期待.jpg")
                || StickerTopics.valid(null)) throw new AssertionError("only literal top five");
        EditorInfo info = new EditorInfo();
        for (int type : new int[]{InputType.TYPE_TEXT_VARIATION_PASSWORD, InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD, InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS,
                InputType.TYPE_TEXT_VARIATION_URI}) {
            info.inputType = InputType.TYPE_CLASS_TEXT | type;
            if (StickerTopics.allowed(info)) throw new AssertionError("sensitive editor");
        }
        info.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_SHORT_MESSAGE;
        if (!StickerTopics.allowed(info)) throw new AssertionError("chat");
        info.imeOptions = EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING;
        if (StickerTopics.allowed(info)) throw new AssertionError("private");
        for (String tag : StickerTopics.ALL) {
            if (!tag.equals(StickerTopics.topic(tag)) || !StickerTopics.prompt(tag).contains(tag)
                    || StickerArt.suggestions(tag).length != 3) throw new AssertionError(tag);
        }
        try {
            StickerTopics.prompt("对话中的隐私");
            throw new AssertionError("free-form text");
        } catch (IllegalArgumentException expected) { }
        if (StickerTopics.captions("[\"好呀\",\"太好了\",\"好耶\"]").length != 3
                || StickerTopics.captions("1. 蹲一个\n2. 明天见\n3. 等不及啦").length != 3
                || StickerTopics.captions("等一下\n猫猫搓手期待.jpg\n等一下").length != 0
                || StickerTopics.captions("不合适").length != 0) throw new AssertionError("AI captions");
        List<StickerStore.Item> images = StickerSession.local("期待");
        HashSet<String> ids = new HashSet<>();
        for (StickerStore.Item item : images) ids.add(item.id);
        StickerStore.Item first = images.get(0);
        if (ids.size() != 6 || StickerSession.render(first, "", true, 0, 0) != first
                || StickerSession.render(first, "明天见", false, 1, 0xff335577).id.equals(first.id))
            throw new AssertionError("compose");
    }
}
