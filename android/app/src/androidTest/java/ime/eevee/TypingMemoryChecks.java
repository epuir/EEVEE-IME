package ime.eevee;

import android.content.Context;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.concurrent.TimeUnit;

final class TypingMemoryChecks {
    private static final String[] EMPTY = new String[0];

    static void run(Context context) throws Exception {
        File dir = Files.createTempDirectory(context.getCacheDir().toPath(), "typing-check-").toFile();
        File path = new File(dir, "test.dat");
        TypingMemory memory = new TypingMemory(path);
        try {
            check(memory.enabled() && memory.count() == 0, "fresh profile");
            ranking(memory);
            for (int i = 0; i < 20; i++) memory.learn("shi", "是", "");
            memory.learn("shi", "市", "");
            memory.learn("shi", "市", "");
            memory.flush().get(5, TimeUnit.SECONDS);
            memory = new TypingMemory(path);
            check(first(memory.rank("shi", new String[]{"是", "市"}, ""), "市"),
                    "repeated new favorite beats stale homophone after restart");
            memory.clear();
            compounds(memory);
            memory.flush().get(5, TimeUnit.SECONDS);
            memory = new TypingMemory(path);
            check(first(memory.rank("ybsrf", EMPTY, ""), "伊布输入法")
                    && first(memory.predict("打开伊布"), "输入法"), "restore compounds and links");
            memory.forget("伊布");
            check(!memory.contains("伊布") && !memory.contains("伊布输入法")
                    && memory.predict("伊布").length == 0, "forget generated words and their links");
            memory.flush().get(5, TimeUnit.SECONDS);
            memory = new TypingMemory(path);
            check(memory.rank("ybsrf", EMPTY, "").length == 0
                    && memory.predict("伊布").length == 0, "forgotten entries stay gone");
            memory.clear();
            boundaries(memory);
            memory.clear();
            privacy(memory, path);
            memory = new TypingMemory(path);
            check(!memory.enabled() && !memory.contains("你好"), "disabled after reopen");
            memory.setEnabled(true);
            check(memory.contains("你好"), "pause preserves existing words");
            memory.clear();
            check(memory.count() == 0 && memory.predict("你好").length == 0, "clear is immediate");
            memory.flush().get(5, TimeUnit.SECONDS);
            check(new TypingMemory(path).count() == 0, "no delayed resurrection");
            for (int i = 0; i < 1540; i++) {
                memory.learn("zi", String.valueOf((char) (0x4e00 + i)), "");
            }
            check(memory.count() == 1536, "bounded vocabulary");
        } finally {
            memory.clear();
            memory.flush().get(5, TimeUnit.SECONDS);
            File[] files = dir.listFiles();
            if (files != null) for (File file : files) file.delete();
            dir.delete();
        }
    }

    private static void ranking(TypingMemory memory) {
        String[] base = {"是", "时", "市", "式"};
        memory.learn("shi", "市", "");
        check(memory.rank("shi", base, "")[1].equals("市"), "one pick reaches front row");
        memory.learn("shi", "市", "");
        String[] ranked = memory.rank("shi", base, "");
        check(Arrays.equals(ranked, new String[]{"市", "是", "时", "式"})
                && base[0].equals("是"), "repeat outranks static homophones without duplicates");
        memory.learn("shi", "式", "格式");
        check(first(memory.rank("shi", base, "格式"), "式"), "context breaks homophone tie");
        check(first(memory.rank("shi", base, "其他"), "市"), "context does not leak");
        memory.learn("xi'an", "西安", "");
        check(first(memory.rank("xa", EMPTY, ""), "西安"), "apostrophe initials");
        memory.learn("zaoshanghao", "早上好", "");
        check(first(memory.rank("zsh", EMPTY, ""), "早上好"), "multi-letter initial");
    }

    private static void compounds(TypingMemory memory) {
        memory.learn("yi", "伊", "");
        memory.learn("bu", "布", "伊");
        memory.learn("shurufa", "输入法", "伊布");
        check(first(memory.rank("yibushurufa", EMPTY, ""), "伊布输入法"), "continuous full spelling");
        check(first(memory.rank("ybsrf", EMPTY, ""), "伊布输入法")
                && first(memory.rank("yb", EMPTY, ""), "伊布"), "continuous initials");
        check(first(memory.predict("打开伊布"), "输入法"), "pair prediction");
        memory.learn("", "好用", "伊布输入法");
        check(first(memory.predict("输入法"), "好用"), "direct prediction needs no spelling");
        memory.clear();
        memory.learn("yibu", "伊布", "");
        memory.learn("shurufa", "输入法", "伊布");
        check(first(memory.rank("ybsrf", EMPTY, ""), "伊布输入法")
                && first(memory.rank("yb", EMPTY, ""), "伊布"), "two complete words");
    }

    private static void boundaries(TypingMemory memory) {
        memory.learn("yibu", "伊布", "");
        memory.boundary();
        memory.learn("shurufa", "输入法", "");
        check(!memory.contains("伊布输入法") && memory.predict("伊布").length == 0, "backspace or editor switch");
        memory.learn("haoyong", "好用", "另一个词");
        check(!memory.contains("输入法好用"), "mismatched preceding text");
        memory.clear();
        memory.learn("yi", "伊", "");
        memory.learn("", "!", "伊");
        memory.learn("bu", "布", "");
        check(!memory.contains("伊布"), "punctuation breaks compounds");
    }

    private static void privacy(TypingMemory memory, File path) throws Exception {
        memory.learn("zhanghao", "账号123", "");
        memory.learn("abc@example.com", "邮箱", "");
        memory.learn("changju", "这是一整段很长的句子", "");
        check(memory.count() == 0, "reject non-Han, identifiers and long sentences");
        String context = "这里是完整聊天片段不应该写入";
        memory.learn("nihao", "你好", context);
        memory.flush().get(5, TimeUnit.SECONDS);
        String data = new String(Files.readAllBytes(path.toPath()), StandardCharsets.UTF_8);
        check(!data.contains(context) && !data.contains("聊天片段"), "no editor buffer on disk");
        int count = memory.count();
        memory.setEnabled(false);
        memory.learn("zaoan", "早安", "你好");
        check(memory.count() == count && memory.predict(context).length == 0
                && memory.rank("nihao", EMPTY, "").length == 0, "disabled learning and recall");
        memory.flush().get(5, TimeUnit.SECONDS);
    }

    private static boolean first(String[] words, String expected) {
        return words.length > 0 && expected.equals(words[0]);
    }

    private static void check(boolean value, String action) {
        if (!value) throw new AssertionError("TypingMemory: " + action);
    }
}
