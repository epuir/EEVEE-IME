package ime.eevee;

import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.Collections;
import java.util.concurrent.atomic.AtomicLong;

import ime.eevee.AiProfile.Purpose;
import ime.eevee.AiProfile.Service;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Synthetic inputs and an in-memory connection. No network access or account is required. */
final class TransportChecks {
    private static final String SECRET = "never-expose-private-reasoning";
    private static final String STOP = "data: [DONE]\n\n";

    private static void check(boolean value, String what) {
        if (!value) throw new AssertionError("Transport: " + what);
    }

    private static boolean responses(Service provider) {
        return provider == Service.OPENAI || provider == Service.AIOA;
    }

    private static String token(Service provider, String value) {
        String quoted = JSONObject.quote(value);
        return "data: " + (responses(provider)
                ? "{\"type\":\"response.output_text.delta\",\"delta\":" + quoted + "}"
                : "{\"choices\":[{\"delta\":{\"content\":" + quoted + "}}]}") + "\n\n";
    }

    private static String cut(Service provider, String content, boolean stream) {
        String quoted = JSONObject.quote(content);
        if (responses(provider)) {
            String response = "{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"},"
                    + "\"output\":[{\"type\":\"reasoning\",\"text\":\"" + SECRET + "\"},"
                    + "{\"type\":\"message\",\"status\":\"incomplete\",\"content\":[{\"type\":\"output_text\","
                    + "\"text\":" + quoted + "}]}]}";
            return stream ? "event: response.incomplete\ndata: {\"response\":" + response + "}\n\n" : response;
        }
        return (stream ? "data: " : "") + "{\"choices\":[{\"finish_reason\":\"length\",\""
                + (stream ? "delta" : "message") + "\":{\"reasoning_content\":\"" + SECRET
                + "\",\"content\":" + quoted + "}}]}" + (stream ? "\n\n" : "");
    }

    private static final class Remote implements AioaCatalog.Opener {
        final AiProfile profile;
        boolean events = true;
        final AtomicLong clock = new AtomicLong();
        int posts, requests;
        String answer;
        StringBuilder visible = new StringBuilder();

        Remote(AiProfile profile, String answer) {
            this.profile = profile;
            this.answer = answer;
        }

        @Override public HttpURLConnection open(URL url) {
            check(profile.endpoint.equals(url.toString()) && ++requests == 1, "no forwarding or replay");
            return new HttpURLConnection(url) {
                @Override public void connect() {}
                @Override public boolean usingProxy() { return false; }
                @Override public void disconnect() {}
                @Override public int getResponseCode() { return 200; }
                @Override public OutputStream getOutputStream() {
                    check(++posts == 1 && getRequestMethod().equals("POST")
                            && !getInstanceFollowRedirects() && !getUseCaches(), "single POST");
                    check(getReadTimeout() == 120_000, "configured idle");
                    return new ByteArrayOutputStream();
                }
                @Override public String getContentType() {
                    return events ? "text/event-stream; charset=utf-8" : "application/json";
                }
                @Override public InputStream getInputStream() { return new ByteArrayInputStream(answer.getBytes(UTF_8)); }
            };
        }

        String fetch() throws IOException {
            return AioaTransport.send(profile, "synthetic-offline-only", new byte[0], false, Purpose.CODE,
                    new AioaTransport.Display(visible::append, true), () -> true, this, 0, clock::get,
                    true, 2, 10);
        }
    }

    static void run() throws Exception {
        for (Service provider : Service.values()) {
            AiProfile profile = new AiProfile(provider, provider == Service.DEEPSEEK
                    ? "deepseek-flash" : "model", "https://example.org/v1");
            for (Purpose purpose : Purpose.values()) {
                if (purpose == Purpose.TEXT) continue;
                JSONObject body = new JSONObject(profile.requestParts("部分", Collections.emptyList(), null, purpose,
                        InputScene.GENERAL, null, true, true, 32_768, true));
                check(body.getBoolean("stream") && body.toString().contains("本轮约定的格式"), "segment guide " + purpose);
                if (provider == Service.AIOA) check(!body.has("max_tokens") && !body.has("max_output_tokens"), "AIOA native");
                else check(body.getInt(provider == Service.OPENAI ? "max_output_tokens" : "max_tokens") == 32_768,
                        "explicit budget " + provider);
                if (provider == Service.DEEPSEEK) check("enabled".equals(body.getJSONObject("thinking").getString("type")),
                        "deep thinking");
                else check(!body.has("thinking"), "no foreign fields");
            }

            String secret = responses(provider)
                    ? "data: {\"type\":\"response.reasoning_text.delta\",\"delta\":\"" + SECRET + "\"}\n\n"
                    : "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"" + SECRET + "\"}}]}\n\n";
            String head = "  开始\n";
            String tail = "\n下一行  ";
            String full = head + tail;
            String stream = secret + token(provider, head + "<thi") + token(provider, "nk>" + SECRET + "</t")
                    + token(provider, "hink>") + token(provider, tail);
            if (responses(provider)) stream += "data: {\"type\":\"response.output_text.done\",\"text\":"
                    + JSONObject.quote(head + "<think>" + SECRET + "</think>" + tail) + "}\n\n";
            Remote live = new Remote(profile, stream + STOP);
            check(full.equals(live.fetch()) && full.contentEquals(live.visible), "whitespace and safe deltas " + provider);

            String json = responses(provider) ? "{\"status\":\"completed\",\"output_text\":" + JSONObject.quote(full) + "}"
                    : "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + JSONObject.quote(full)
                    + "},\"finish_reason\":\"stop\"}]}";
            Remote oneShot = new Remote(profile, json);
            oneShot.events = false;
            check(full.equals(oneShot.fetch()) && oneShot.visible.length() == 0, "JSON fallback " + provider);
            for (boolean events : new boolean[]{true, false}) {
                Remote limit = new Remote(profile, cut(provider, "<think>" + SECRET + "</think>" + full, events));
                limit.events = events;
                try {
                    limit.fetch();
                    throw new AssertionError("accepted incomplete");
                } catch (GenerationCut partial) {
                    check(full.equals(partial.partial) && !partial.getMessage().contains(SECRET)
                            && !limit.visible.toString().contains(SECRET) && limit.posts == 1, "length " + provider);
                }
            }

            Remote closed = new Remote(profile, token(provider, head));
            try {
                closed.fetch();
                throw new AssertionError("accepted partial response");
            } catch (IOException disconnected) {
                check(!(disconnected instanceof GenerationCut) && head.contentEquals(closed.visible) && closed.posts == 1
                        && disconnected.getMessage().contains(provider.label), "checkpoint without retry " + provider);
            }
        }

        AiProfile open = new AiProfile(Service.OPENAI, "model", "");
        String big = String.join("", Collections.nCopies(350_000, "字"));
        Remote large = new Remote(open, "{\"status\":\"completed\",\"output_text\":\"" + big + "\"}");
        large.events = false;
        check(large.fetch().equals(big), "UTF-8 response > 1 MiB");
        AiProfile deep = new AiProfile(Service.DEEPSEEK, "deepseek-flash", "");
        JSONObject auto = new JSONObject(deep.request("生成", Collections.emptyList(), null, Purpose.CODE));
        check(auto.getInt("max_tokens") > 8192, "generation budget");
        AtomicLong now = new AtomicLong();
        AioaWait wait = new AioaWait(true, true, now::get, 2, 10);
        for (int i = 0; i < 5; i++) {
            now.addAndGet(119_000);
            wait.advanced();
        }
        check(wait.socketTimeout() == 5000, "total budget retained");
        now.addAndGet(5000);
        check(wait.expired() && wait.timeoutMessage().contains("10 分钟"), "custom cap");
    }
}
