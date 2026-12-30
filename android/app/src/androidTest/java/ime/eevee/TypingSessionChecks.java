package ime.eevee;

import android.content.Context;
import android.text.InputType;
import android.view.inputmethod.EditorInfo;

import java.io.File;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.UUID;
import java.util.concurrent.TimeUnit;

/** Exercise the actual ranking chain with an isolated learner and settings. */
final class TypingSessionChecks {
    private static void check(boolean ok, String error) { if (!ok) throw new AssertionError(error); }

    static void run(Context context) throws Exception {
        privacy();
        check(Pinyin.prepare(context), "pinyin not ready");
        File temp = Files.createTempDirectory(context.getCacheDir().toPath(), "typing-check-").toFile();
        String name = "typing-check-" + UUID.randomUUID();
        TypingPrefs prefs = new TypingPrefs(context.getSharedPreferences(name, Context.MODE_PRIVATE));
        TypingMemory data = new TypingMemory(new File(temp, "personal"));
        try {
            TypingSession session = new TypingSession(prefs, data);
            session.lexicon = ChatLexicon.load(context);
            String[] base = Pinyin.candidates("baobao");
            String[] before = session.rank("baobao", base, true);
            check(before[0].equals("宝宝") && Arrays.asList(before).contains("抱抱"), "default order");
            for (int i = 0; i < 3; i++) {
                session.committed("baobao", "抱抱", 0);
                session.boundary();
            }
            check("抱抱".equals(session.rank("baobao", base, true)[0]), "personalized choice");
            check("宝宝".equals(session.rank("baobao", base, false)[0]), "private input");
            session.forget("抱抱");
            check("宝宝".equals(session.rank("baobao", base, true)[0]), "forget");
            session.committed("mingtian", "明天", 0);
            check(!session.moved(2, 2) && session.predictions().length > 0, "editor acknowledgment");
            String next = session.predictions()[0];
            session.committed("", next, 2);
            check(session.moved(0, 0) && session.predictions().length == 0, "selection change must end context");
            session.committed("yi", "伊", 0);
            session.committed("bu", "布", 1);
            session.committed("shurufa", "输入法", 2);
            check(!session.moved(5, 5) && session.learned("伊布输入法"), "multi-pick compound");
            session.boundary();
            prefs.set("prediction", false);
            session.committed("mingtian", "明天", 0);
            check(session.predictions().length == 0, "disabled prediction");
            session.boundary();
            // Left edge of P borders O. Keep an exact candidate and raw spelling selectable.
            session.touches.touch(4, .98f, .5f);
            String[] valid = session.rank("nihai", Pinyin.candidates("nihai"), true);
            check("你还".equals(valid[0]) && "你好".equals(valid[1]), "keep valid input " + Arrays.toString(valid));
            String typo = "nihap";
            session.touches.touch(4, .02f, .52f);
            String[] corrected = session.rank(typo, Pinyin.candidates(typo), true);
            check(session.corrected("你好") && Arrays.asList(corrected).indexOf("你好") < 2,
                    "edge correction " + Arrays.toString(corrected));
            session.committed(typo, "你好", 0);
            check(data.rank(typo, new String[0], "").length == 0, "typo learned as a valid spelling");
            session.rank("niha", Pinyin.candidates("niha"), true);
            check(session.touches.find(typo, session.lexicon) == null, "stale tap after backspace");
            session.touches.touch(4, .5f, .5f);
            check(session.touches.find("nihai", session.lexicon) == null, "valid centre tap");
            String[] center = session.rank(typo, new String[]{"原候选"}, true);
            check(center[0].equals("原候选") && center[1].equals("你好"), "unique low-confidence neighbour");
            prefs.set("correction", false);
            session.touches.touch(4, 0, .5f);
            session.rank(typo, Pinyin.candidates(typo), true);
            check(!session.corrected("你好"), "disabled correction");
        } finally {
            data.clear();
            data.flush().get(5, TimeUnit.SECONDS);
            temp.delete();
            context.deleteSharedPreferences(name);
        }
    }

    private static void privacy() {
        EditorInfo info = new EditorInfo();
        info.inputType = InputType.TYPE_CLASS_TEXT;
        check(TypingPrefs.allowsTypingHistory(info), "ordinary typing");
        for (int flag : new int[]{EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING, EditorInfo.IME_FLAG_FORCE_ASCII}) {
            info.imeOptions = flag;
            check(!TypingPrefs.allowsTypingHistory(info), "private IME options");
        }
        info.imeOptions = 0;
        for (int type : new int[]{InputType.TYPE_TEXT_VARIATION_PASSWORD, InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD,
                InputType.TYPE_TEXT_VARIATION_WEB_PASSWORD, InputType.TYPE_TEXT_VARIATION_URI,
                InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS, InputType.TYPE_TEXT_VARIATION_WEB_EMAIL_ADDRESS,
                InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS}) {
            info.inputType = InputType.TYPE_CLASS_TEXT | type;
            check(!TypingPrefs.allowsTypingHistory(info), "sensitive input");
        }
        info.inputType = InputType.TYPE_CLASS_PHONE;
        check(!TypingPrefs.allowsTypingHistory(info), "phone");
    }
}
