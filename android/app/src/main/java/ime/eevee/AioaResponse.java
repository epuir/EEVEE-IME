package ime.eevee;

import android.util.JsonReader;
import android.util.JsonToken;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.InterruptedIOException;
import java.io.StringReader;
import java.nio.charset.CharacterCodingException;
import java.nio.charset.StandardCharsets;
import java.util.TreeMap;
import java.util.function.Consumer;

/** A validated AIOA receipt or completed answer. Progress is for display only. */
final class AioaResponse {
    final String answer, summary, pending;

    private AioaResponse(String answer, String summary, String pending) {
        this.answer = answer;
        this.summary = summary;
        this.pending = pending;
    }

    private static final int LIMIT = 1024 * 1024;

    static AioaResponse read(InputStream input, boolean events, boolean accepted, int answerLimit,
                             boolean includeSummary) throws IOException {
        return read(input, events, accepted, answerLimit, includeSummary, null);
    }

    static AioaResponse read(InputStream input, boolean events, boolean accepted, int answerLimit,
                             boolean includeSummary, Consumer<String> progress) throws IOException {
        return read(input, events, accepted, answerLimit, includeSummary, progress, null);
    }

    static AioaResponse read(InputStream input, boolean events, boolean accepted, int answerLimit,
                             boolean includeSummary, Consumer<String> progress, Consumer<Integer> codeChars) throws IOException {
        Parser parser = new Parser(answerLimit, includeSummary, progress, codeChars);
        // The owner closes the HTTP stream. Bound even a single line with no line break.
        InputStreamReader reader = new InputStreamReader(input, StandardCharsets.UTF_8.newDecoder());
        StringBuilder row = new StringBuilder();
        char[] buffer = new char[4096];
        boolean json = accepted || !events, first = true, cr = false;
        int total = 0;
        try {
            while (true) {
                if (Thread.currentThread().isInterrupted()) throw new InterruptedIOException("已取消 AIOA 请求");
                int count = reader.read(buffer);
                if (count < 0) break;
                if ((total += count) > LIMIT * 16) throw tooLong();
                for (int i = 0; i < count; i++) {
                    char c = buffer[i];
                    if (first) {
                        if ((total == count && i == 0 && c == '\ufeff') || Character.isWhitespace(c)) continue;
                        first = false;
                        if (c == '{') json = true; // Some proxies return JSON for a streaming request.
                    }
                    if (!json) {
                        if (cr && c == '\n') { cr = false; continue; }
                        cr = c == '\r';
                        if (cr || c == '\n') {
                            if (parser.line(row)) return parser.finish();
                            row.setLength(0);
                            continue;
                        }
                    }
                    if (row.length() >= LIMIT) throw tooLong();
                    row.append(c);
                }
            }
        } catch (CharacterCodingException e) {
            throw new Invalid("AIOA 返回了无效的 UTF-8 数据。");
        }
        if (json) {
            JSONObject obj = decode(row.toString());
            String status = str(obj, "status");
            if (accepted && "in_progress".equals(status) && obj.isNull("error") && obj.isNull("incomplete_details")) {
                String id = str(obj, "id");
                if (id == null || !id.matches("resp_[0-9a-f]{32}")) throw invalid();
                return new AioaResponse("", "", id);
            }
            if (!"completed".equals(status)) throw failed();
            parser.complete(obj);
        } else if (!parser.line(row) && !parser.dispatch()) {
            throw new Invalid("AIOA 流式响应中断，未采用部分结果。");
        }
        return parser.finish();
    }

    static final class Invalid extends IOException {
        Invalid(String message) { super(message); }
    }

    private static Invalid failed() {
        return new Invalid("AIOA 请求失败或输出不完整，请检查所选服务的权限并重试。");
    }

    private static Invalid tooLong() {
        return new Invalid("AIOA 响应过长，请缩小查询范围。");
    }

    private static Invalid invalid() {
        return new Invalid("AIOA 响应格式有误，未采用部分结果。");
    }

    // Android's JSONObject(String) accepts non-JSON syntax and unbounded recursion.
    static JSONObject decode(String json) throws IOException {
        if (json.length() > LIMIT) throw tooLong();
        try (JsonReader reader = new JsonReader(new StringReader(json))) {
            Object obj = value(reader, 0);
            if (obj instanceof JSONObject result && reader.peek() == JsonToken.END_DOCUMENT) return result;
        } catch (JSONException | IOException | RuntimeException ignored) {
            // The parser exception can include server text. Never surface it.
        }
        throw invalid();
    }

    private static Object value(JsonReader reader, int depth) throws IOException, JSONException {
        if (depth > 48) throw invalid();
        switch (reader.peek()) {
            case BEGIN_OBJECT:
                JSONObject obj = new JSONObject();
                reader.beginObject();
                while (reader.hasNext()) {
                    String key = reader.nextName();
                    if (obj.has(key) || obj.length() >= 4096) throw invalid();
                    obj.put(key, value(reader, depth + 1));
                }
                reader.endObject();
                return obj;
            case BEGIN_ARRAY:
                JSONArray array = new JSONArray();
                reader.beginArray();
                while (reader.hasNext()) {
                    if (array.length() >= 16384) throw invalid();
                    array.put(value(reader, depth + 1));
                }
                reader.endArray();
                return array;
            case STRING: return reader.nextString();
            case BOOLEAN: return reader.nextBoolean();
            case NUMBER: return reader.nextDouble();
            case NULL: reader.nextNull(); return JSONObject.NULL;
            default: throw invalid();
        }
    }

    private static String str(JSONObject obj, String key) {
        return obj != null && obj.opt(key) instanceof String s ? s : null;
    }

    private static boolean badText(String s) {
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (Character.isISOControl(c) && c != '\t' && c != '\n' && c != '\r') return true;
        }
        return false;
    }

    private static final class Parser {
        final int limit;
        final Summary summary;
        final Consumer<String> progress;
        final Consumer<Integer> codeChars;
        final StringBuilder frame = new StringBuilder(), text = new StringBuilder();
        String event = "", previous;
        long lastUpdate;
        int partStart;

        Parser(int limit, boolean show, Consumer<String> progress, Consumer<Integer> codeChars) {
            this.limit = limit;
            this.summary = show ? new Summary() : null;
            this.progress = progress;
            this.codeChars = codeChars;
        }

        boolean line(StringBuilder row) throws IOException {
            if (row.length() == 0) return dispatch();
            if (row.charAt(0) == 'e' && row.indexOf("event:") == 0) {
                if (frame.length() > 0 && dispatch()) return true;
                event = row.substring(6).trim();
            } else if (row.charAt(0) == 'd' && row.indexOf("data:") == 0) {
                // Trim in place so each token doesn't allocate a row, substring and trimmed payload.
                int start = 5, end = row.length();
                while (start < end && row.charAt(start) <= ' ') start++;
                while (end > start && row.charAt(end - 1) <= ' ') end--;
                // AIOA gateways can omit blank separators between complete data rows.
                if (frame.length() > 0 && frame.charAt(frame.length() - 1) == '}' && start < end
                        && (row.charAt(start) == '{' || end - start == 6 && row.indexOf("[DONE]", start) == start)
                        && dispatch()) return true;
                if (frame.length() > 0) frame.append('\n');
                if (frame.length() + (end - start) > LIMIT) throw tooLong();
                frame.append(row, start, end);
            }
            return false;
        }

        boolean dispatch() throws IOException {
            String kind = event;
            event = "";
            if (kind.equals("error") || kind.equals("response.failed") || kind.equals("response.incomplete")
                    || kind.equals("response.cancelled") || kind.startsWith("response.refusal.")) throw failed();
            if (frame.length() == 0) return false;
            String data = frame.toString();
            frame.setLength(0);
            if (data.equals("[DONE]")) return true;
            JSONObject obj = decode(data);
            String type = str(obj, "type");
            String status = str(obj, "status");
            if (!obj.isNull("error") || "failed".equals(status) || "incomplete".equals(status)
                    || "cancelled".equals(status)) throw failed();
            if (kind.isEmpty() || kind.equals("message")) kind = type == null ? "" : type;
            else if (type != null && !type.equals(kind)) throw invalid();
            switch (kind) {
                case "error", "response.failed", "response.incomplete", "response.cancelled",
                        "response.refusal.delta", "response.refusal.done" -> throw failed();
                case "response.output_text.delta", "text_delta", "delta" -> {
                    String delta = str(obj, "delta");
                    if (delta == null) delta = str(obj, "text");
                    if (delta == null) delta = str(obj.optJSONObject("delta"), "content");
                    append(delta);
                }
                case "response.output_text.done" -> {
                    if (obj.has("text")) {
                        text.setLength(partStart);
                        append(str(obj, "text"));
                    }
                    partStart = text.length();
                }
                case "response.completed" -> {
                    complete(obj.has("response") ? obj.optJSONObject("response") : obj);
                    return true;
                }
                case "response.reasoning_summary_part.added", "response.reasoning_summary_part.done",
                        "response.reasoning_summary_text.delta", "response.reasoning_summary_text.done",
                        "response.output_item.done" -> {
                    if (summary != null) summary.event(kind, obj);
                }
                case "" -> {
                    if (obj.has("role") && !"assistant".equals(str(obj, "role"))) return false;
                    if (str(obj, "delta") != null) append(str(obj, "delta"));
                    else if (obj.optJSONArray("choices") != null) {
                        JSONObject first = obj.optJSONArray("choices").optJSONObject(0);
                        if (first == null) return false;
                        if (!first.isNull("finish_reason") && !"stop".equals(str(first, "finish_reason"))) throw failed();
                        String content = str(first.optJSONObject("delta"), "content");
                        if (content != null) append(content);
                    }
                }
                // Ignore tool arguments, raw reasoning and annotations.
            }
            return false;
        }

        void complete(JSONObject obj) throws IOException {
            if (obj == null) throw invalid();
            if (!obj.isNull("error") || !obj.isNull("incomplete_details")
                    || obj.has("status") && !"completed".equals(str(obj, "status"))) throw failed();
            String flat = str(obj, "output_text");
            JSONArray items = obj.optJSONArray("output");
            StringBuilder body = new StringBuilder();
            if (items != null) for (int i = 0; i < items.length(); i++) {
                JSONObject item = items.optJSONObject(i);
                if (summary != null) summary.item(i, item);
                if (!"message".equals(str(item, "type"))
                        || item.has("role") && !"assistant".equals(str(item, "role"))) continue;
                if (item.has("status") && !"completed".equals(str(item, "status"))) throw failed();
                JSONArray parts = item.optJSONArray("content");
                if (parts == null) throw invalid();
                for (int p = 0; p < parts.length(); p++) {
                    JSONObject part = parts.optJSONObject(p);
                    if ("refusal".equals(str(part, "type"))) throw failed();
                    if ("output_text".equals(str(part, "type"))) {
                        String value = str(part, "text");
                        if (value == null) throw invalid();
                        body.append(value);
                    }
                }
            }
            // Terminal snapshots replace their deltas. Status-only events retain them.
            if (flat != null || body.length() > 0) {
                text.setLength(0);
                text.append(flat != null ? flat : body.toString());
            }
        }

        void append(String delta) throws IOException {
            if (delta == null) throw invalid();
            if (text.length() + delta.length() > LIMIT) throw tooLong();
            text.append(delta);
            if ((progress == null && codeChars == null) || text.length() > limit || text.length() == 0) return;
            long now = System.nanoTime();
            if (lastUpdate != 0 && now - lastUpdate < (codeChars != null ? 500_000_000L : 85_000_000L)) return;
            lastUpdate = now;
            if (codeChars != null) {
                codeChars.accept(text.length());
                return;
            }
            String visible = text.toString().trim();
            if (visible.isEmpty() || visible.startsWith("[") || visible.startsWith("<")
                    || visible.contains("<think>") || badText(visible) || visible.equals(previous)) return;
            previous = visible;
            progress.accept(visible);
        }

        AioaResponse finish() throws IOException {
            // Some compatible backends embed a private block in otherwise ordinary text.
            StringBuilder body = new StringBuilder();
            int offset = 0, start;
            while ((start = text.indexOf("<think>", offset)) >= 0) {
                body.append(text, offset, start);
                int end = text.indexOf("</think>", start + 7);
                offset = end < 0 ? text.length() : end + 8;
            }
            String answer = body.append(text, offset, text.length()).toString().trim();
            if (answer.isEmpty()) throw new Invalid("AIOA 没有返回可用文字，请检查权限或调整查询。");
            if (answer.length() > limit) throw tooLong();
            if (badText(answer)) throw invalid();
            return new AioaResponse(answer, summary == null ? "" : summary.finish(), null);
        }
    }

    /** A summary can arrive as deltas, an entire part, an item and a final snapshot. */
    private static final class Summary {
        private static final int MAX_PARTS = 512;
        final TreeMap<Long, StringBuilder> parts = new TreeMap<>();
        int total;

        void set(int item, int part, String value, boolean add) {
            if (value == null || value.isEmpty()) return;
            long key = ((long) item << 32) | (long) part;
            StringBuilder slot = parts.get(key);
            if (slot == null) {
                if (parts.size() >= MAX_PARTS) return;
                parts.put(key, slot = new StringBuilder());
            }
            if (!add) {
                total -= slot.length();
                slot.setLength(0);
            }
            int count = Math.min(128 * 1024 - total, value.length());
            if (count > 0 && Character.isHighSurrogate(value.charAt(count - 1))) count--;
            slot.append(value, 0, count);
            total += count;
        }

        private static String summaryText(JSONObject part) {
            return "summary_text".equals(str(part, "type")) ? str(part, "text") : null;
        }

        void item(int index, JSONObject item) {
            if (!"reasoning".equals(str(item, "type"))) return;
            JSONArray values = item.optJSONArray("summary");
            if (values == null) return;
            for (int i = 0; i < Math.min(MAX_PARTS, values.length()); i++)
                set(index, i, summaryText(values.optJSONObject(i)), false);
        }

        void event(String kind, JSONObject obj) {
            int item = Math.max(0, obj.optInt("output_index"));
            int part = Math.max(0, obj.optInt("summary_index"));
            switch (kind) {
                case "response.output_item.done" -> item(item, obj.optJSONObject("item"));
                case "response.reasoning_summary_text.delta" -> set(item, part, str(obj, "delta"), true);
                case "response.reasoning_summary_text.done" -> set(item, part, str(obj, "text"), false);
                default -> set(item, part, summaryText(obj.optJSONObject("part")), false);
            }
        }

        String finish() {
            StringBuilder result = new StringBuilder();
            for (StringBuilder part : parts.values()) {
                if (part.length() == 0) continue;
                if (result.length() > 0) result.append("\n\n");
                result.append(part);
            }
            String summary = result.toString().trim();
            return summary.contains("<think>") || badText(summary) ? "" : summary;
        }
    }
}
