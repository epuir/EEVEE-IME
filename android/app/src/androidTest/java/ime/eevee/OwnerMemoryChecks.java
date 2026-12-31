package ime.eevee;

import android.content.Context;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.security.KeyStore;
import java.util.UUID;

import javax.crypto.Cipher;
import javax.crypto.spec.GCMParameterSpec;

/** Uses a unique cache file and key. Never edit an existing owner's settings in a device test. */
final class OwnerMemoryChecks {
    static void run(Context context) throws Exception {
        String alias = context.getPackageName() + ".test.owner." + UUID.randomUUID();
        File path = new File(context.getCacheDir(), alias + ".dat");
        OwnerMemory memory = new OwnerMemory(path, alias);
        try {
            String cue = "帮我回复，活泼一点，简短一点";
            check(!memory.view().enabled && !memory.view().learn && memory.begin(cue) == null);
            check(!path.exists() && OwnerMemory.isQuery("伊布，你记得我什么？")
                    && OwnerMemory.isQuery("<主人记忆>") && !OwnerMemory.isQuery("解释主人记忆怎么用"));
            memory.configure(true, true, "", 0, 0);
            check(memory.view().nickname.equals("主人") && memory.view().greeting.startsWith("主人，"));
            check(memory.begin("这是密码，简短些") == null && memory.begin("看看 https://example.org") == null
                    && memory.begin("回复 a@example.org") == null && memory.begin("主人记忆") == null);
            OwnerMemory.Turn task = memory.begin(cue);
            check(task.hint.isEmpty() && memory.view().count == 0);
            task.complete();
            task.complete();
            check(memory.view().count == 1 && memory.view().effectiveTone == 1 && memory.view().effectiveDetail == 0);
            memory.begin(cue).complete();
            check(memory.view().effectiveTone == 2 && memory.view().effectiveDetail == 1);
            OwnerMemory.Turn reply = memory.begin("帮我回复朋友");
            check(reply.hint.contains("活泼") && reply.hint.contains("简短") && !reply.hint.contains("主人"));
            OwnerMemory.Turn persona = memory.begin("帮我回复朋友", true);
            check(!persona.hint.contains("活泼") && persona.hint.contains("简短"));
            check(memory.begin("正式一点，请详细说明").hint.isEmpty());
            check(memory.begin("用 Python 写函数").hint.isEmpty() && memory.begin("翻译成英语").hint.isEmpty());
            reply.complete();
            check(memory.view().favorite == 1);
            memory.begin("帮我回复「严谨一点，详细一些」").complete();
            memory.begin("不要正式，不要详细").complete();
            check(memory.view().level == 1 && memory.view().effectiveTone == 2 && memory.view().effectiveDetail == 1);

            byte[] sealed = Files.readAllBytes(path.toPath());
            check(!new String(sealed, StandardCharsets.UTF_8).contains("主人"));
            KeyStore keys = KeyStore.getInstance("AndroidKeyStore");
            keys.load(null);
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.DECRYPT_MODE, keys.getKey(alias, null), new GCMParameterSpec(128, sealed, 0, 12));
            String saved = new String(cipher.doFinal(sealed, 12, sealed.length - 12), StandardCharsets.UTF_8);
            check(saved.contains("主人") && !saved.contains("帮我") && !saved.contains("回复") && !saved.contains("活泼"));

            memory = new OwnerMemory(path, alias);
            check(memory.view().count == 5 && memory.view().effectiveTone == 2 && memory.view().nickname.equals("主人"));
            OwnerMemory.Turn stale = memory.begin(cue);
            memory.configure(true, false, "小林", 3, 2);
            stale.complete();
            memory.begin(cue).complete();
            check(!stale.current() && memory.view().count == 5 && memory.view().effectiveTone == 3 && memory.view().effectiveDetail == 2);
            String question = "帮我礼貌地回复";
            OwnerMemory.Turn fixed = memory.begin(question);
            for (AiProfile.Service service : new AiProfile.Service[]{AiProfile.Service.DEEPSEEK, AiProfile.Service.OPENAI}) {
                AiProfile profile = new AiProfile(service, service.model, "https://example.org");
                AiProfile.Purpose text = AiProfile.Purpose.TEXT;
                String keyboard = profile.request(question, null, null, text, InputScene.GENERAL, fixed);
                String chat = profile.request(question, java.util.Collections.emptyList(), null, text, InputScene.GENERAL, fixed);
                check(keyboard.contains("语气沉稳得体") && chat.contains("语气沉稳得体")
                        && !keyboard.contains("小林") && !chat.contains("小林") && !chat.contains(cue));
                check(!profile.request(question, null, null, text, InputScene.SEARCH, fixed).contains("语气沉稳得体")
                        && !profile.request(question, null, "mock", text, InputScene.GENERAL, fixed).contains("语气沉稳得体")
                        && !profile.request(question, java.util.Collections.emptyList(), null, AiProfile.Purpose.CREATIVE,
                                InputScene.GENERAL, fixed).contains("语气沉稳得体")
                        && profile.request(question, null, null, text, InputScene.GENERAL, stale).equals(profile.request(question)));
            }
            for (String bad : new String[]{"张|林", "1234567", "abc\nxyz"}) {
                try {
                    memory.configure(true, true, bad, 0, 0);
                    throw new AssertionError("Invalid nickname accepted");
                } catch (IllegalArgumentException expected) {
                    check(memory.view().nickname.equals("小林") && !memory.view().learn);
                }
            }
            memory.configure(true, true, "小林", 0, 0);
            for (int i = 0; i < 15; i++) memory.begin("解释一下，正式一点，详细一点").complete();
            check(memory.view().level == 2 && memory.view().favorite == 3 && memory.view().effectiveTone == 3
                    && memory.view().effectiveDetail == 2 && !memory.begin("请介绍").hint.contains("小林"));
            stale = memory.begin(cue);
            memory.forgetLearned();
            stale.complete();
            check(!stale.current() && memory.view().count == 0 && memory.view().enabled && memory.view().learn
                    && memory.view().nickname.equals("小林") && memory.view().effectiveTone == 1);
            for (int i = 0; i < 3; i++) memory.begin("帮我介绍一下正式上线的新产品").complete();
            check(memory.view().effectiveTone == 1);
            stale = memory.begin(cue);
            memory.configure(false, true, "小林", 0, 0);
            stale.complete();
            check(!stale.current() && memory.begin(cue) == null && memory.view().count == 3);
            memory.clear();
            check(!path.exists() && !memory.view().enabled && !keys.containsAlias(alias));
            try (FileOutputStream out = new FileOutputStream(path)) { out.write(42); }
            memory = new OwnerMemory(path, alias);
            check(!memory.view().enabled && !memory.view().problem.isEmpty());
            try {
                memory.configure(true, true, "小林", 0, 0);
                throw new AssertionError("Unreadable profile overwritten");
            } catch (IOException expected) {
                check(path.length() == 1);
            }
        } finally {
            memory.clear();
        }
    }

    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Unexpected owner preference or learning state");
    }
}
