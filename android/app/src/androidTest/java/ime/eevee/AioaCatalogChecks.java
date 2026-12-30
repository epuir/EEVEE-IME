package ime.eevee;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.List;

/** Exercises the real catalog reader without touching the network or saved account. */
final class AioaCatalogChecks {
    private static final String KEY = "synthetic-aioa-catalog";
    private static final String TEAM = "team-mcp:12345678-1234-1234-1234-123456789012";

    private static void check(boolean ok, String subject) {
        if (!ok) throw new AssertionError("AIOA catalog: " + subject);
    }

    private static final class Mock implements AioaCatalog.Opener {
        int calls, closed, status = 200;
        byte[] body;
        String kind;

        void respond(String value) { body = value.getBytes(StandardCharsets.UTF_8); }

        @Override public HttpURLConnection open(URL target) {
            calls++;
            check(target.toString().equals("https://api-aioa.tuyoo.com/v1/" + kind), "fixed destination");
            return new HttpURLConnection(target) {
                @Override public int getResponseCode() {
                    check("GET".equals(getRequestMethod()) && !getDoOutput(), "GET only");
                    check(!getInstanceFollowRedirects() && !getUseCaches(), "reject redirects and caches");
                    check(getConnectTimeout() > 0 && getReadTimeout() > 0, "timeouts");
                    check(("Bearer " + KEY).equals(getRequestProperty("Authorization")), "authorization");
                    check("application/json".equals(getRequestProperty("Accept")), "accept JSON");
                    return status;
                }
                @Override public long getContentLengthLong() { return -1; }
                @Override public InputStream getInputStream() {
                    check(status == 200, "never read private error body");
                    return new ByteArrayInputStream(body);
                }
                @Override public boolean usingProxy() { return false; }
                @Override public void connect() {}
                @Override public void disconnect() { closed++; }
            };
        }

        List<AioaCatalog.Option> list(String name) throws IOException {
            kind = name;
            return AioaCatalog.load(KEY, kind, this);
        }

        void reject(String key, String name, boolean attempted) {
            int before = calls;
            kind = name;
            try {
                AioaCatalog.load(key, name, this);
                throw new AssertionError("Invalid AIOA catalog accepted");
            } catch (IOException safe) {
                check(!safe.getMessage().contains(KEY) && !safe.getMessage().contains("private-response"), "redaction");
                check(calls == before + (attempted ? 1 : 0) && calls == closed, "request count and cleanup");
            }
        }
    }

    static void run() throws Exception {
        Mock mock = new Mock();
        mock.respond("{\"object\":\"list\",\"data\":[{\"id\":\"gpt-demo\",\"object\":\"model\"}]}");
        List<AioaCatalog.Option> models = mock.list("models");
        check(models.size() == 1 && models.get(0).name.equals("gpt-demo"), "one model");
        mock.respond("{\"data\":[{\"id\":\"ga\",\"enabled\":false},{\"id\":\"" + TEAM
                + "\",\"name\":\"团队工具\",\"enabled\":true}]}");
        List<AioaCatalog.Option> connectors = mock.list("connectors");
        check(connectors.size() == 2 && connectors.get(0).id.equals("ga") && !connectors.get(0).enabled
                && connectors.get(1).id.equals(TEAM) && connectors.get(1).enabled, "exact connector options");
        mock.respond("{\"data\":[{\"id\":\"expert_0b7e3f4a11114c2d9e8f000000000001\",\"name\":\"小智\","
                + "\"title\":\"分析师\",\"description\":\" 数据分析 \"}]}");
        AioaCatalog.Option expert = mock.list("experts").get(0);
        check(expert.toString().equals("小智 · 分析师") && expert.description.equals("数据分析"), "expert title");
        mock.respond("{\"data\":[]}");
        check(mock.list("connectors").isEmpty() && mock.closed == 4, "empty success");
        mock.reject(KEY, "../keys", false);
        for (String key : new String[]{"", "Bearer example", "$AIOA_API_KEY", "AIOA_API_KEY", "%KEY%", "bad\nkey"})
            mock.reject(key, "models", false);
        for (String bad : new String[]{"private-response", "{}", "{\"error\":null,\"data\":[]}",
                "{\"data\":[{}]}", "{\"data\":[{\"id\":\"a\"},{\"id\":\"a\"}]}",
                "{\"data\":[{\"id\":\"a\",\"id\":\"b\"}]}", "{\"data\":[{\"id\":123}]}",
                "{\"data\":[{\"id\":\"a\",\"enabled\":\"false\"}]}",
                "{\"data\":[{\"id\":\"" + KEY + "\"}]}", "{\"data\":[{\"id\":\"a\",\"description\":\"x" + KEY + "\"}]}"}) {
            mock.respond(bad);
            mock.reject(KEY, "models", true);
        }
        mock.respond("{\"data\":[{\"id\":\"INVALID\"}]}");
        mock.reject(KEY, "connectors", true);
        mock.reject(KEY, "experts", true);
        mock.body = new byte[1024 * 1024 + 1];
        mock.reject(KEY, "models", true);
        for (int status : new int[]{302, 401, 403, 429}) {
            mock.status = status;
            mock.reject(KEY, "experts", true);
        }
        try {
            Thread.currentThread().interrupt();
            mock.reject(KEY, "models", false);
            check(Thread.currentThread().isInterrupted(), "interrupted before request");
        } finally {
            Thread.interrupted();
        }
    }
}
