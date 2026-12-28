package ime.eevee;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import ime.eevee.AiProfile.Service;
import ime.eevee.AiProfile.Turn;

/** Deterministic, offline checks. No registered account or credentials required. */
public final class AiChecks {
    public static void main(String[] args) throws Exception {
        run();
        System.out.println("AI protocol checks passed");
    }

    public static void run() throws Exception {
        String prompt = "写一个“感谢”\n\"短句\" ☀";
        AiProfile open = new AiProfile(Service.OPENAI, "my-model", "https://wrong.example");
        check(open.endpoint.equals("https://api.openai.com/v1/responses"));
        JSONObject req = new JSONObject(open.request(prompt));
        check(req.getString("input").equals(prompt) && req.getString("model").equals("my-model"));
        check(!req.getBoolean("store") && !req.has("messages"));
        check(open.parse("{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\"},"
                + "{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"谢谢\"},"
                + "{\"type\":\"output_text\",\"text\":\"你\"}]}]}").equals("谢谢你"));
        expectInvalid(open, "{\"status\":\"incomplete\",\"output\":[]}");

        AiProfile deep = new AiProfile(Service.DEEPSEEK, Service.DEEPSEEK.model, "https://wrong.example");
        check(deep.endpoint.equals("https://api.deepseek.com/chat/completions"));
        req = new JSONObject(deep.request(prompt));
        check(req.getJSONObject("thinking").getString("type").equals("disabled"));
        check(req.getJSONArray("messages").getJSONObject(1).getString("content").equals(prompt));
        check(deep.parse("{\"choices\":[{\"message\":{\"reasoning_content\":\"x\",\"content\":\"完成\"}}]}")
                .equals("完成"));
        expectInvalid(deep, "{\"choices\":[{\"message\":{\"content\":null}}]}");
        expectInvalid(deep, "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"partial\"}}]}");

        List<Turn> recent = Turn.recent(Arrays.asList(new Turn("private", "old"), new Turn("甲", "一"),
                new Turn("乙", "二"), new Turn("丙", "三")));
        check(recent.size() == 3 && recent.get(0).question.equals("甲"));
        JSONArray messages = new JSONObject(open.request(prompt, recent)).getJSONArray("input");
        check(messages.length() == 7 && !messages.toString().contains("private"));
        check(messages.getJSONObject(0).getString("role").equals("user"));
        check(messages.getJSONObject(1).getString("role").equals("assistant"));
        check(messages.getJSONObject(5).getString("content").equals("三"));
        check(messages.getJSONObject(6).getString("content").equals(prompt));
        messages = new JSONObject(deep.request(prompt, recent)).getJSONArray("messages");
        check(messages.length() == 8 && messages.getJSONObject(0).getString("role").equals("system"));
        check(messages.getJSONObject(2).getString("content").equals("一"));
        check(new JSONObject(deep.request(prompt, Collections.emptyList())).getJSONArray("messages").length() == 2);
        Turn full = new Turn(new String(new char[8000]), new String(new char[16000]));
        check(Turn.recent(Arrays.asList(recent.get(0), full)).size() == 1);
        check(!deep.sameModel(open) && !open.sameModel(new AiProfile(Service.OPENAI, "other-model", "")));

        for (String suffix : new String[]{"", "/", "/chat/completions", "/chat/completions/"}) {
            String base = "https://dev.example:8443/tool/v1";
            AiProfile custom = new AiProfile(Service.CUSTOM, "local", base + suffix);
            check(custom.endpoint.equals(base + "/chat/completions"));
            check(!new JSONObject(custom.request(prompt)).has("thinking"));
            check(custom.keyIssue("", null) != null);
            check(custom.keyIssue("", deep) != null);
            check(custom.keyIssue("", new AiProfile(Service.CUSTOM, "other", base)) == null);
            check(custom.keyIssue("", new AiProfile(Service.CUSTOM, "local", base + "/other")) != null);
            check(custom.keyIssue("", new AiProfile(Service.CUSTOM, "local", "https://other.example")) != null);
            check(custom.keyIssue("bad\r\nheader", null) != null);
        }
        for (String invalid : new String[]{"", "http://dev.example", "https://dev.example?key=secret",
                "https://user@dev.example", "https://dev.example#user", "https://dev.example:99999",
                "https://dev.example/../admin", "https://dev.example/%2e", "https://dev.example\\@other.example"}) {
            try {
                new AiProfile(Service.CUSTOM, "model", invalid);
                throw new AssertionError("Invalid address accepted");
            } catch (IllegalArgumentException expected) {
                check(!expected.getMessage().contains("secret"));
            }
        }
    }

    private static void expectInvalid(AiProfile profile, String body) {
        try {
            profile.parse(body);
            throw new AssertionError("Malformed response accepted");
        } catch (JSONException expected) {
            // No usable complete reply.
        }
    }

    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("AI profile check failed");
    }
}
