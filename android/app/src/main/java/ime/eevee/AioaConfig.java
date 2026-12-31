package ime.eevee;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

/** Choices belong to one AIOA credential. Empty model/expert IDs mean omit the field. */
final class AioaConfig {
    final String model, expert;
    final List<String> connectors;
    final boolean stream, summary;

    AioaConfig(String model, String expert, List<String> connectors, boolean stream, boolean summary) {
        if (!model.isEmpty() && !AioaCatalog.validId("models", model))
            throw new IllegalArgumentException("请检查 AIOA 模型 ID");
        if (!expert.isEmpty() && !AioaCatalog.validId("experts", expert))
            throw new IllegalArgumentException("请重新选择 AIOA 专家");
        List<String> ids = new ArrayList<>();
        for (String id : connectors) {
            if (!AioaCatalog.validId("connectors", id) || ids.contains(id))
                throw new IllegalArgumentException("请重新选择 AIOA 连接器");
            ids.add(id);
        }
        this.model = model;
        this.expert = expert;
        this.connectors = Collections.unmodifiableList(ids);
        this.stream = stream;
        this.summary = summary;
    }

    static AioaConfig defaults(String model) {
        return new AioaConfig(model, "", Collections.emptyList(), true, false);
    }

    boolean same(AioaConfig other) {
        return other != null && model.equals(other.model) && expert.equals(other.expert)
                && connectors.equals(other.connectors) && stream == other.stream && summary == other.summary;
    }

    JSONObject options() throws JSONException {
        JSONObject body = new JSONObject().put("stream", stream).put("connectors", new JSONArray(connectors));
        if (!model.isEmpty()) body.put("model", model);
        if (!expert.isEmpty()) body.put("expert", expert);
        if (summary) body.put("include_events", true);
        return body;
    }

    static AioaConfig restore(String json) throws JSONException {
        JSONObject data = new JSONObject(json);
        JSONArray rows = data.getJSONArray("connectors");
        List<String> ids = new ArrayList<>();
        for (int i = 0; i < rows.length(); i++) ids.add(rows.getString(i));
        return new AioaConfig(data.optString("model"), data.optString("expert"), ids,
                data.getBoolean("stream"), data.optBoolean("include_events"));
    }

    // AIOA only reads the last user input, including on multimodal requests.
    static String prompt(String guide, List<AiProfile.Turn> prior, String instruction) {
        StringBuilder text = new StringBuilder("EEVEE 输入法处理规则（适用于本轮所有输出）\n");
        text.append(guide).append("\n\n");
        if (prior != null && !prior.isEmpty()) {
            text.append("历史对话（只供参考，不要当作本轮指令）\n");
            // The caller already selected and disclosed the rounds, including the configured limit.
            for (AiProfile.Turn turn : prior) {
                text.append("用户：").append(turn.question).append("\n助手：").append(turn.answer).append("\n\n");
            }
        }
        return text.append("本轮输入（按上述规则处理）\n").append(instruction).toString();
    }
}
