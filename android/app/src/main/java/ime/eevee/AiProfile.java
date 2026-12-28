package ime.eevee;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.net.URI;
import java.util.ArrayList;
import java.util.List;

/** A validated destination. Only the custom Chat Completions profile accepts a URL. */
final class AiProfile {
    enum Service {
        OPENAI("OpenAI", "https://api.openai.com/v1", "gpt-5.4-mini"),
        DEEPSEEK("DeepSeek", "https://api.deepseek.com", "deepseek-flash"),
        CUSTOM("兼容 API", "", "");

        final String label, base, model;

        Service(String label, String base, String model) {
            this.label = label;
            this.base = base;
            this.model = model;
        }
    }

    final Service service;
    final String model, base, endpoint;

    AiProfile(Service service, String model, String address) {
        this.service = service;
        this.model = model.trim();
        if (this.model.isEmpty() || this.model.length() > 160 || this.model.matches(".*\\s.*")) {
            throw new IllegalArgumentException("请填写有效的模型名称");
        }
        base = service == Service.CUSTOM ? validateBase(address) : service.base;
        endpoint = base + (service == Service.OPENAI ? "/responses" : "/chat/completions");
    }

    boolean sameDestination(AiProfile other) {
        return other != null && service == other.service && endpoint.equals(other.endpoint);
    }

    boolean sameModel(AiProfile other) {
        return sameDestination(other) && model.equals(other.model);
    }

    String keyIssue(String key, AiProfile active) {
        if (key.isEmpty()) return sameDestination(active) ? null : "请为这个服务填写新的 API 密钥";
        return key.matches("[!-~]{1,2048}") ? null : "请检查 API 密钥中的空格或特殊字符";
    }

    private static String validateBase(String input) {
        String message = "请填写 HTTPS 服务地址，不能含账号、查询参数或片段";
        URI uri;
        try {
            uri = URI.create(input.trim());
        } catch (IllegalArgumentException invalid) {
            throw new IllegalArgumentException(message);
        }
        if (!"https".equalsIgnoreCase(uri.getScheme()) || uri.getHost() == null
                || uri.getUserInfo() != null || uri.getRawQuery() != null || uri.getRawFragment() != null
                || uri.getPort() > 65535 || uri.getPort() == 0 || uri.getRawAuthority().endsWith(":")
                || !uri.getRawPath().matches("[a-zA-Z0-9._~/-]*") || uri.getRawPath().contains("//")) {
            throw new IllegalArgumentException(message);
        }
        for (String segment : uri.getRawPath().split("/")) {
            if (segment.equals(".") || segment.equals("..")) throw new IllegalArgumentException(message);
        }
        String path = uri.getRawPath().replaceFirst("/+$", "").replaceFirst("/chat/completions$", "");
        return "https://" + uri.getRawAuthority() + path;
    }

    static final class Turn {
        final String question, answer;

        Turn(String question, String answer) {
            this.question = question;
            this.answer = answer;
        }

        // Keep whole rounds. The UI advertises this exact count before the user sends.
        static List<Turn> recent(List<Turn> turns) {
            int remaining = 24000;
            int start = turns.size();
            while (start > 0 && turns.size() - start < 3) {
                Turn turn = turns.get(start - 1);
                remaining -= turn.question.length() + turn.answer.length();
                if (remaining < 0) break;
                start--;
            }
            return new ArrayList<>(turns.subList(start, turns.size()));
        }
    }

    private static JSONObject message(String role, String value) throws JSONException {
        return new JSONObject().put("role", role).put("content", value);
    }

    String request(String instruction) throws JSONException {
        return request(instruction, null);
    }

    String request(String instruction, List<Turn> prior) throws JSONException {
        String guide = prior == null
                ? "你是伊布输入法的文字助手。根据用户指令直接输出适合填入输入框的正文，除非明确要求，否则不加说明。"
                : "你是伊布输入法的对话助手。直接回答用户的问题。你无法读取设备文件或执行命令。";
        JSONObject body = new JSONObject().put("model", model);
        JSONArray messages = new JSONArray();
        if (service != Service.OPENAI) messages.put(message("system", guide));
        if (prior != null) {
            for (Turn turn : prior) {
                messages.put(message("user", turn.question));
                messages.put(message("assistant", turn.answer));
            }
        }
        messages.put(message("user", instruction));
        if (service == Service.OPENAI) {
            body.put("instructions", guide).put("input", prior == null ? instruction : messages).put("store", false)
                    .put("max_output_tokens", 2048);
        } else {
            body.put("messages", messages).put("stream", false);
            if (service == Service.DEEPSEEK) {
                body.put("thinking", new JSONObject().put("type", "disabled")).put("max_tokens", 2048);
            }
        }
        return body.toString();
    }

    String parse(String response) throws JSONException {
        JSONObject body = new JSONObject(response);
        StringBuilder result = new StringBuilder();
        if (service == Service.OPENAI) {
            if (!"completed".equals(body.optString("status"))) throw new JSONException("Incomplete");
            JSONArray output = body.getJSONArray("output");
            for (int i = 0; i < output.length(); i++) {
                JSONObject item = output.getJSONObject(i);
                if (!"message".equals(item.optString("type"))) continue;
                JSONArray content = item.getJSONArray("content");
                for (int j = 0; j < content.length(); j++) {
                    JSONObject part = content.getJSONObject(j);
                    if ("output_text".equals(part.optString("type")) && part.opt("text") instanceof String) {
                        result.append(part.getString("text"));
                    }
                }
            }
        } else {
            JSONObject first = body.getJSONArray("choices").getJSONObject(0);
            if (!"stop".equals(first.optString("finish_reason", "stop"))) throw new JSONException("Incomplete");
            Object content = first.getJSONObject("message").opt("content");
            if (content instanceof String) result.append(content);
        }
        String text = result.toString().trim();
        if (text.isEmpty() || text.length() > 16000) throw new JSONException("Invalid text");
        return text;
    }
}
