package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.Arrays;
import java.util.Collections;

import static java.nio.charset.StandardCharsets.UTF_8;

final class AioaIntegrationChecks {
    private static final String KEY = "synthetic-aioa-integration";
    private static final String ENDPOINT = "https://api-aioa.tuyoo.com/v1/responses";
    private static final String ID = "resp_1234567890abcdef1234567890abcdef";

    private static void check(boolean value, String title) {
        if (!value) throw new AssertionError("AIOA integration: " + title);
    }

    private static final class Fake implements AioaCatalog.Opener {
        int requests, sent, closed, status = 202;
        boolean changeId, streaming;
        @Override public HttpURLConnection open(URL address) {
            boolean first = requests++ == 0;
            check(requests <= 2 && address.toString().equals(first ? ENDPOINT : ENDPOINT + "/" + ID), "fixed route");
            return new HttpURLConnection(address) {
                @Override public void connect() {}
                @Override public boolean usingProxy() { return false; }
                @Override public void disconnect() { closed++; }
                @Override public OutputStream getOutputStream() {
                    check(first && ++sent == 1, "no replay");
                    return new ByteArrayOutputStream();
                }
                @Override public String getContentType() { return streaming ? "text/event-stream" : "application/json"; }
                @Override public int getResponseCode() {
                    check(!getInstanceFollowRedirects() && !getUseCaches(), "no redirects or cache");
                    check((first ? "POST" : "GET").equals(getRequestMethod()), "poll without POST");
                    check(("Bearer " + KEY).equals(getRequestProperty("Authorization")), "auth");
                    check(getContentType().equals(getRequestProperty("Accept")), "negotiated response type");
                    return first || changeId ? status : 200;
                }
                @Override public InputStream getInputStream() {
                    if (streaming) return new ByteArrayInputStream("""
                            data: {"type":"response.reasoning_summary_text.delta","delta":"不应显示"}

                            data: {"type":"response.output_text.delta","delta":"<html>"}

                            data: {"type":"response.completed","response":{"status":"completed","output_text":"<html></html>"}}

                            """.getBytes(UTF_8));
                    check(status == 202, "no private error");
                    String reply = first || changeId ? "{\"id\":\"" + (first ? ID : ID.replace('1','2'))
                            + "\",\"status\":\"in_progress\"}"
                            : "{\"status\":\"completed\",\"output_text\":\"你好\"}";
                    return new ByteArrayInputStream(reply.getBytes(UTF_8));
                }
            };
        }
    }

    static void run(Context context) throws Exception {
        String expert = "expert_1234567890abcdef1234567890abcdef";
        AiProfile profile = new AiProfile(new AioaConfig("gpt-test", expert, Arrays.asList("ga", "files"), false, true), "");
        AiProfile.Turn prior = new AiProfile.Turn("上一轮", "回答", "不应发出");
        String request = profile.request("本轮", Collections.singletonList(prior));
        JSONObject body = new JSONObject(request);
        check(!body.getBoolean("stream") && body.getBoolean("include_events")
                && body.getString("expert").equals(expert) && body.getJSONArray("connectors").length() == 2
                && body.getString("model").equals("gpt-test"), "selection");
        check(body.getString("input").contains("上一轮") && request.contains("回答")
                && !request.contains(prior.summary) && !body.has("messages"), "prior answer only");
        Fake success = new Fake();
        byte[] bytes = request.getBytes(UTF_8);
        check("你好".equals(AioaTransport.send(profile, KEY, bytes, false, AiProfile.Purpose.TEXT, null, () -> true, success, 0, android.os.SystemClock::elapsedRealtime))
                && success.requests == 2 && success.sent == 1 && success.closed == 2, "safe 202 poll");
        Fake sse = new Fake();
        sse.streaming = true;
        sse.status = 200;
        AiProfile live = new AiProfile(new AioaConfig("gpt-test", expert, Collections.emptyList(), true, true), "");
        java.util.List<Integer> received = new java.util.ArrayList<>();
        AioaTransport.Display counts = new AioaTransport.Display(null, received::add);
        String code = AioaTransport.send(live, KEY, live.request("本轮").getBytes(UTF_8), false, AiProfile.Purpose.TEXT, counts,
                () -> true, sse, 0, android.os.SystemClock::elapsedRealtime);
        check("<html></html>".equals(code) && received.equals(Collections.singletonList(6))
                && counts.summary.isEmpty() && sse.requests == 1 && sse.sent == 1 && sse.closed == 1,
                "single streaming request with code character counts only");
        for (int status : new int[]{202, 302, 401, 403, 429, 500}) {
            Fake failure = new Fake();
            failure.status = status;
            failure.changeId = status == 202;
            try {
                AioaTransport.send(profile, KEY, bytes, false, AiProfile.Purpose.TEXT, null, () -> true, failure, 0, android.os.SystemClock::elapsedRealtime);
                throw new AssertionError("invalid poll or HTTP error");
            } catch (IOException safe) {
                check(!safe.getMessage().contains(KEY) && failure.requests == (status == 202 ? 2 : 1)
                        && failure.sent == 1 && failure.closed == failure.requests, "redaction and release");
            }
        }
        Fake switched = new Fake();
        try {
            AioaTransport.send(profile, KEY, bytes, false, AiProfile.Purpose.TEXT, null, () -> switched.closed == 0, switched, 0, android.os.SystemClock::elapsedRealtime);
            throw new AssertionError("continued with changed service");
        } catch (IOException stopped) { check(switched.requests == 1, "configuration changed"); }

        // Separate disposable preferences. Never touch an installed user's AI settings.
        String name = "aioa-checks-" + java.util.UUID.randomUUID();
        SharedPreferences prefs = context.getSharedPreferences(name, 0);
        Context sandbox = new ContextWrapper(context) {
            @Override public SharedPreferences getSharedPreferences(String ignored, int mode) { return prefs; }
        };
        try {
            AiProfile deep = new AiProfile(AiProfile.Service.DEEPSEEK, "deepseek-test", "");
            AiClient.save(sandbox, deep, "synthetic-deepseek");
            AiProfile first = AiClient.current(sandbox);
            check(!first.credentialId.isEmpty(), "non-AIOA credential identity");
            AiClient.save(sandbox, deep, "");
            check(first.sameModel(AiClient.current(sandbox)), "blank password preserves credential identity");
            AiClient.save(sandbox, deep, "synthetic-deepseek-new");
            check(!first.sameModel(AiClient.current(sandbox)), "non-AIOA key rotation");
            prefs.edit().remove("useAioa").remove("credential").commit();
            check(deep.sameModel(AiClient.current(sandbox)), "legacy upgrade");
            AiClient.save(sandbox, profile, KEY);
            AiProfile saved = AiClient.current(sandbox);
            check(profile.aioa.same(saved.aioa) && !prefs.getAll().toString().contains(KEY), "encrypted AIOA slot");
            check(WebSearch.browser(sandbox) && !saved.service.hostedSearch(), "no native web search calls");
            AiClient.save(sandbox, deep, "");
            check(deep.sameModel(AiClient.current(sandbox)) && saved.sameModel(AiClient.saved(sandbox, true)), "old slot retained");
            AiClient.save(sandbox, saved, "");
            check(saved.sameModel(AiClient.current(sandbox)), "saved AIOA key reused");
            AiClient.save(sandbox, profile, KEY + "-new");
            check(!saved.sameModel(AiClient.current(sandbox)), "clear history on key replacement");
            check(!saved.sameModel(new AiProfile(AioaConfig.defaults("gpt-test"), saved.credentialId)), "option change");
        } finally {
            context.deleteSharedPreferences(name);
        }
    }
}
