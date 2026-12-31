package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import org.json.JSONObject;
import java.util.Collections;
import java.util.UUID;

/** Exercise a separate preferences file and serialized requests without using a real provider. */
final class PersonaChecks {
    static void run(Context context) throws Exception {
        String key = "test-persona-" + UUID.randomUUID();
        SharedPreferences prefs = context.getSharedPreferences(key, Context.MODE_PRIVATE);
        try {
            PersonaBook book = new PersonaBook(prefs);
            Skin moon = Skin.ALL[5], water = Skin.ALL[1];
            check(book.active(moon) == null && book.all().size() == Skin.ALL.length);
            book.select(PersonaBook.FOLLOW);
            for (Skin skin : Skin.ALL) {
                PersonaBook.Role role = book.active(skin);
                check(role.name.equals(skin.name) && role.icon == skin.id && role.preset);
            }
            PersonaBook.Role first = book.active(moon);
            book.save(first, first.name, "只用短句", first.icon, moon.id);
            check(book.active(water).name.equals(water.name) && "只用短句".equals(book.active(moon).style));
            book.resetOrDelete(first);
            check(first.style.equals(book.active(moon).style));
            book.select(first.id);
            check(book.active(water).name.equals(moon.name));

            PersonaBook.Role custom = book.save(null, "私人名称", "温和地说「好的」", 3, moon.id);
            book = new PersonaBook(prefs);
            check(book.active(moon).id.equals(custom.id) && book.active(water).icon == 3);
            for (String invalid : new String[]{"", "  ", moon.name, custom.name, "12345678901234567"}) {
                try {
                    book.save(null, invalid, "测试", 0, moon.id);
                    throw new AssertionError("Accepted invalid or duplicate name");
                } catch (IllegalArgumentException expected) { /* retain prior selection */ }
            }
            check(book.mode().equals(custom.id));
            PersonaBook.Role edited = book.save(custom, "名字不外发", "句尾加一颗星星", 2, water.id);
            check(edited.id.equals(custom.id) && book.all().size() == Skin.ALL.length + 1);
            for (String prompt : new String[]{"帮我回复", "改写这句", "帮我评论", "润色一下这段话"})
                check(book.forWriting(moon, InputScene.GENERAL, prompt) == edited);
            check(book.forWriting(moon, InputScene.CHAT, "另约时间") == edited);
            check(book.forWriting(moon, InputScene.GENERAL, "计算三加二") == null);
            for (InputScene scene : InputScene.values()) {
                if (scene.search()) check(book.forWriting(moon, scene, "帮我回复") == null);
                for (String prompt : new String[]{"翻译一下这段回复", "回复原样", "帮我写代码", "联网查一下", "回复不用人设"})
                    check(book.forWriting(moon, scene, prompt) == null);
            }
            String prompt = edited.prompt("帮我回复");
            check(prompt.endsWith("帮我回复") && !prompt.contains(edited.name));
            AiProfile profile = new AiProfile(AiProfile.Service.OPENAI, "sample", "https://example.org/v1");
            JSONObject body = new JSONObject(profile.request(prompt, null, null, AiProfile.Purpose.TEXT, InputScene.CHAT));
            check(body.getString("input").contains(edited.style) && !body.getString("instructions").contains(edited.style));
            JSONObject image = new JSONObject(profile.requestParts(prompt, null, Collections.singletonList("test-image"),
                    AiProfile.Purpose.TEXT, InputScene.CHAT, null));
            check(image.getJSONArray("input").toString().contains(edited.style) && !image.toString().contains(edited.name));
            book.resetOrDelete(edited);
            book = new PersonaBook(prefs);
            check(book.active(moon) == null && book.find(edited.id) == null);
            check(book.forWriting(moon, InputScene.CHAT, "帮我回复") == null);
        } finally {
            context.deleteSharedPreferences(key);
        }
    }

    private static void check(boolean condition) {
        if (!condition) throw new AssertionError("Unexpected keyboard persona behavior");
    }
}
