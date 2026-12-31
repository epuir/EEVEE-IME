package ime.eevee;

import java.io.ByteArrayInputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/** Offline fixtures only. No account, files or network required. */
final class AioaResponseChecks {
    private static final String END = "data: [DONE]\n\n";
    private static final String DELTA = "event: response.output_text.delta\r\ndata: {\"delta\":\"答案\"}\r\n\r\n";
    private static final String TEXT = "data: {\"type\":\"response.output_text.done\",\"text\":\"答案\"}\n\n";
    private static final String RECEIPT = "resp_0123456789abcdef0123456789abcdef";

    private static void check(boolean ok, String subject) {
        if (!ok) throw new AssertionError("AIOA response: " + subject);
    }

    private static ByteArrayInputStream stream(String data) {
        return new ByteArrayInputStream(data.getBytes(StandardCharsets.UTF_8));
    }

    private static AioaResponse read(String data, boolean events, boolean accepted) throws Exception {
        return AioaResponse.read(stream(data), events, accepted, 16000, true);
    }

    private static void reject(String data, boolean events, boolean accepted) throws Exception {
        try {
            read(data, events, accepted);
            throw new AssertionError("AIOA accepted malformed or unfinished response");
        } catch (AioaResponse.Invalid expected) {
            check(!expected.getMessage().contains("私有内容") && expected.getCause() == null, "safe diagnostics");
        }
    }

    static void run() throws Exception {
        String receipt = "{\"status\":\"in_progress\",\"id\":\"" + RECEIPT + "\"}";
        AioaResponse pending = read(receipt, true, true);
        check(RECEIPT.equals(pending.pending) && pending.answer.isEmpty() && pending.summary.isEmpty(), "202 receipt");
        reject(receipt, false, false);
        for (String bad : new String[]{"", "../keys", RECEIPT + "/keys", RECEIPT + "%2f", RECEIPT + "\\n", "resp_abc"})
            reject(receipt.replace(RECEIPT, bad), true, true);
        reject(receipt.replace("{", "{\"error\":\"私有内容\","), false, true);

        String item = """
                {"type":"reasoning","text":"私有内容","summary":[{"type":"summary_text","text":"范围"},
                {"type":"summary_text","text":"结果"},{"type":"reasoning_text","text":"私有内容"}]}""";
        String body = """
                {"status":"completed","output":[{"type":"function_call","arguments":"私有内容"},%s,
                {"type":"message","role":"user","content":[{"type":"output_text","text":"私有内容"}]},
                {"type":"message","role":"assistant","content":[{"type":"output_text","text":"最终答案"}]}]}"""
                .replace("%s", item);
        String expected = "范围\n\n结果";
        AioaResponse answer = read("\ufeff" + body, false, false);
        check(answer.answer.equals("最终答案") && answer.summary.equals(expected) && answer.pending == null,
                "JSON assistant answer and indexed public summary");
        check(read(body, true, false).answer.equals("最终答案"), "fallback JSON");
        check(AioaResponse.read(stream(body), false, false, 16000, false).summary.isEmpty(), "summary off");
        check(read("{\"status\":\"completed\",\"output_text\":\"<think>私有内容</think>答案\"}", false, false)
                .answer.equals("答案"), "no private block in flat text");
        for (String status : new String[]{"failed", "incomplete", "cancelled", "", "in_progress"})
            reject(body.replace("completed", status), false, false);
        reject(body.replace("output_text", "refusal"), false, false);
        reject(body.replace("最终答案", "私有内容\\u0000正文"), false, false);
        reject(body.replace("\"status\"", "\"status\":\"failed\",\"status\""), false, false);
        reject(body + "私有内容", false, false);

        String ignored = """
                : keep-alive

                event: response.function_call_arguments.delta
                data: {"delta":"私有内容"}

                data: {"type":"response.reasoning_text.delta","delta":"私有内容"}

                """;
        String fragments = """
                data: {"type":"response.reasoning_summary_text.delta","output_index":1,"summary_index":1,"delta":"结"}
                data: {"type":"response.reasoning_summary_text.delta","output_index":1,"summary_index":1,"delta":"果"}
                data: {"type":"response.reasoning_summary_text.done","output_index":1,"summary_index":1,"text":"结果"}
                data: {"type":"response.reasoning_summary_part.done","output_index":1,"summary_index":0,"part":{"type":"summary_text","text":"范围"}}

                """;
        String items = "data: {\"type\":\"response.output_item.done\",\"output_index\":1,\"item\":"
                + item.replace("\n", "") + "}\n\n";
        String complete = "event: response.completed\ndata: {\"response\":" + body.replace("\n", "\ndata: ") + "}\n\n";
        List<String> visible = new ArrayList<>();
        AioaResponse result = AioaResponse.read(stream("\ufeff" + ignored + fragments + DELTA + TEXT + items + complete),
                true, false, 16000, true, visible::add);
        check(result.answer.equals("最终答案") && result.summary.equals(expected) && !visible.isEmpty()
                && visible.get(0).equals("答案") && !visible.toString().contains("私有内容"), "SSE commit and preview");
        check(read(fragments + TEXT + END, true, false).summary.equals(expected), "summary slots in order");
        check(read(items + TEXT + END, true, false).summary.equals(expected), "whole reasoning item");
        check(read(DELTA + TEXT + END, true, false).answer.equals("答案"), "done replaces delta");
        check(read("data: {\"delta\":\"你\"}\rdata: {\"delta\":\"好\"}\rdata: [DONE]", true, false)
                .answer.equals("你好"), "gateway deltas, bare CR and EOF");
        check(read("data: {\"choices\":[{\"delta\":{\"content\":\"答案\"}}]}\n\n" + END, true, false)
                .answer.equals("答案"), "compatible delta");
        check(read("data: \t{\"delta\": \t\r\ndata:  \"答案\"} \r\ndata: \t[DONE]  ", true, false)
                .answer.equals("答案"), "trimmed multiline data and adjacent terminator");
        reject(DELTA + "data: [DONE]x\n\n", true, false);

        // A burst of small code chunks reports only lengths, never partial source or reasoning.
        String chunk = "data: {\"type\":\"response.output_text.delta\",\"delta\":\"x();\"}\n\n";
        String codeStream = ignored + fragments + String.join("", Collections.nCopies(2048, chunk)) + END;
        List<Integer> sizes = new ArrayList<>();
        long start = System.nanoTime();
        AioaResponse code = AioaResponse.read(stream(codeStream), true, false, 16000, false, null, sizes::add);
        long elapsed = System.nanoTime() - start;
        check(!sizes.isEmpty() && sizes.get(0) == 4 && sizes.size() <= 1 + elapsed / 500_000_000L
                && code.answer.equals(String.join("", Collections.nCopies(2048, "x();")))
                && code.summary.isEmpty(), "code progress throttled independently of final validation");
        try {
            AioaResponse.read(stream(chunk), true, false, 16000, false, null, sizes::add);
            throw new AssertionError("AIOA accepted incomplete code");
        } catch (AioaResponse.Invalid expectedError) {
            check(sizes.get(sizes.size() - 1) == 4, "incomplete code provides progress only");
        }
        reject(DELTA + TEXT, true, false);
        reject(ignored + END, true, false);
        reject(DELTA + "data: {\"type\":\"response.incomplete\"}\n\n" + END, true, false);
        reject(DELTA + "event: response.failed\ndata: {\"message\":\"私有内容\"}\n\n" + END, true, false);
        reject(DELTA + "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"failed\"}}\n\n", true, false);
        reject(DELTA + "data: {私有内容}\n\n" + END, true, false);
        reject(DELTA + "data: \u0000\n\n" + END, true, false);
        reject(DELTA + "data: " + new String(new char[1024 * 1024]) + "\n\n" + END, true, false);
        reject(body.replace("最终答案", String.join("", Collections.nCopies(16001, "a"))), false, false);
        try {
            AioaResponse.read(new ByteArrayInputStream(new byte[]{(byte) 0xc0, (byte) 0x80}), false, false, 64, false);
            throw new AssertionError("AIOA accepted malformed UTF-8");
        } catch (AioaResponse.Invalid expectedError) {
            check(expectedError.getCause() == null, "invalid encoding");
        }
    }
}
