package ime.eevee;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.util.Arrays;
import java.util.Collections;
import java.util.concurrent.atomic.AtomicLong;
import java.util.function.BooleanSupplier;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Uses the real transport and parser with deterministic elapsed time and no external requests. */
final class AioaWaitChecks {
    private static final String ID = "resp_1234567890abcdef1234567890abcdef";
    private static final String PENDING = "{\"id\":\"" + ID + "\",\"status\":\"in_progress\"}";
    private static final String CREATED = "data: {\"type\":\"response.created\",\"response\":" + PENDING + "}\n\n";
    private static final String DONE = "data: [DONE]\n\n";
    private static final String RESULT = "{\"id\":\"" + ID + "\",\"status\":\"completed\",\"output_text\":\"完整结果\"}";
    private static final AiProfile PROFILE = new AiProfile(AioaConfig.defaults("gpt-test"), "");

    private static String delta(String text) { return "data: {\"delta\":\"" + text + "\"}\n\n"; }

    private static void check(boolean ok, String test) {
        if (!ok) throw new AssertionError("AIOA wait: " + test);
    }

    private static final class Server implements AioaCatalog.Opener {
        final AtomicLong clock = new AtomicLong();
        final String[] frames;
        String[] replies = {};
        int posts, requests, closed;
        long interval = 1_000;
        BooleanSupplier current = () -> true;
        AiProfile profile = PROFILE;
        boolean jsonHeader;

        Server(String... frames) { this.frames = frames; }

        String send(AiProfile.Purpose purpose) throws IOException {
            return AioaTransport.send(profile, "synthetic-aioa-integration", "{}".getBytes(UTF_8),
                    false, purpose, null, current, this, 0, clock::get);
        }

        void fails(AiProfile.Purpose purpose, String reason, int expected) {
            try {
                send(purpose);
                throw new AssertionError("accepted " + reason);
            } catch (IOException e) {
                check(e.getMessage().contains(reason), reason + " / " + e.getMessage());
                check(posts == 1 && requests == expected && closed == requests, "no replay or leak");
            }
        }

        @Override public HttpURLConnection open(URL address) {
            int n = requests++;
            check(n <= replies.length && address.toString().equals(profile.endpoint + (n == 0 ? "" : "/" + ID)),
                    "only query this receipt on original endpoint");
            return new HttpURLConnection(address) {
                @Override public void connect() {}
                @Override public boolean usingProxy() { return false; }
                @Override public void disconnect() { closed++; }
                @Override public OutputStream getOutputStream() {
                    check(n == 0 && ++posts == 1, "single generation");
                    return new ByteArrayOutputStream();
                }
                @Override public int getResponseCode() throws IOException {
                    check((n == 0 ? "POST" : "GET").equals(getRequestMethod()), "method");
                    check(!getInstanceFollowRedirects() && !getUseCaches(), "redirect/cache");
                    if (n == 0) return 200;
                    if (replies[n - 1] == null) throw new SocketTimeoutException();
                    return PENDING.equals(replies[n - 1]) ? 202 : 200;
                }
                @Override public String getContentType() { return n == 0 && !jsonHeader ? "text/event-stream" : "application/json"; }
                @Override public InputStream getInputStream() {
                    if (n > 0) return new ByteArrayInputStream(replies[n - 1].getBytes(UTF_8));
                    return new InputStream() {
                        int index;
                        @Override public int read() { throw new AssertionError("expected buffered reader"); }
                        @Override public int read(byte[] dest, int offset, int len) throws IOException {
                            if (index == frames.length) return -1;
                            clock.addAndGet(interval);
                            String frame = frames[index++];
                            if (frame == null) throw new IOException("simulated loss");
                            byte[] data = frame.getBytes(UTF_8);
                            check(data.length <= len, "fixture too large");
                            System.arraycopy(data, 0, dest, offset, data.length);
                            return data.length;
                        }
                    };
                }
            };
        }
    }

    static void run() throws Exception {
        chatGateways();
        // Exactly 38,228 characters at 300s. Progress must renew even without a UI subscriber.
        String chunk = String.join("", Collections.nCopies(3822, "x"));
        String[] frames = new String[12];
        Arrays.fill(frames, delta(chunk));
        frames[0] = delta("12345678" + chunk);
        frames[10] = delta("最后一行");
        frames[11] = DONE;
        Server slow = new Server(frames);
        slow.interval = 30_000;
        String body = slow.send(AiProfile.Purpose.CODE);
        check(slow.clock.get() == 360_000 && body.length() == 38_232 && body.endsWith("最后一行")
                && slow.posts == 1 && slow.closed == 1, "active past five minutes");

        Server quiet = new Server(delta("partial"), ": ping\n\n", delta(""), ": ping\n\n", DONE);
        quiet.interval = 100_000;
        quiet.fails(AiProfile.Purpose.CODE, "没有新增内容", 1);
        Server text = new Server(delta("a"), delta("b"), delta("c"), DONE);
        text.interval = 100_000;
        check("abc".equals(text.send(AiProfile.Purpose.TEXT)), "live chat also renews");
        String[] endless = new String[16];
        Arrays.fill(endless, delta("x"));
        endless[0] = CREATED; // Even a valid receipt cannot override the total budget.
        Server busy = new Server(endless);
        busy.interval = 120_000;
        busy.fails(AiProfile.Purpose.CREATIVE, "30 分钟", 1);

        for (String last : new String[]{null, delta("too late"), DONE}) {
            Server idle = idleStream(last);
            idle.replies = new String[]{PENDING, RESULT};
            check("完整结果".equals(idle.send(AiProfile.Purpose.CODE)) && idle.posts == 1
                    && idle.requests == 3 && idle.closed == 3, "idle stream queries the original receipt");
        }
        idleStream("data: {\"type\":\"response.failed\"}\n\n")
                .fails(AiProfile.Purpose.CODE, "输出不完整", 1);
        Server changed = idleStream(null);
        changed.current = () -> changed.closed == 0;
        changed.fails(AiProfile.Purpose.CODE, "设置已更改", 1);

        for (boolean socketLoss : new boolean[]{false, true}) {
            Server cut = socketLoss ? new Server(CREATED, delta("partial"), null) : new Server(CREATED, delta("partial"));
            cut.replies = new String[]{null, PENDING, RESULT};
            check("完整结果".equals(cut.send(AiProfile.Purpose.CODE)) && cut.posts == 1
                    && cut.requests == 4 && cut.closed == 4, "use only the recovered snapshot");
        }
        new Server(delta("partial")).fails(AiProfile.Purpose.CODE, "流式响应中断", 1);
        new Server(CREATED.replace(ID, "../bad"), delta("partial")).fails(AiProfile.Purpose.CODE, "流式响应中断", 1);
        new Server(CREATED, "data: {\"type\":\"response.failed\"}\n\n").fails(AiProfile.Purpose.CODE, "输出不完整", 1);
        for (String malformed : new String[]{RESULT.replace(ID, ID.replace('1','2')), RESULT.replace("\"id\":\"" + ID + "\",", "")}) {
            Server wrong = new Server(CREATED, delta("partial"));
            wrong.replies = new String[]{malformed};
            wrong.fails(AiProfile.Purpose.CODE, "查询标识", 2);
        }
        Server switched = new Server(CREATED, delta("partial"));
        switched.current = () -> switched.closed == 0;
        switched.fails(AiProfile.Purpose.CODE, "设置已更改", 1);
        Server cancelled = idleStream(null);
        cancelled.current = () -> {
            // Stop right as the broken stream is closed, before the first recovery GET.
            if (cancelled.closed != 0) Thread.currentThread().interrupt();
            return true;
        };
        try {
            cancelled.fails(AiProfile.Purpose.CODE, "已停止等待", 1);
        } finally {
            check(Thread.interrupted(), "interrupt preserved");
        }
        AtomicLong elapsed = new AtomicLong();
        AioaWait poll = new AioaWait(true, true, elapsed::get);
        poll.accepted(ID);
        elapsed.set(300_001);
        check(!poll.expired() && poll.socketTimeout() == 30_000, "202 uses bounded polls");
        elapsed.set(1_799_999);
        poll.accepted(ID);
        check(poll.socketTimeout() == 1, "last read inside cap");
        elapsed.incrementAndGet();
        check(poll.expired(), "a repeated receipt cannot prolong the request");

        Server unavailable = new Server(CREATED, delta("partial"));
        unavailable.replies = new String[]{null, null, null};
        unavailable.fails(AiProfile.Purpose.CODE, "查询 AIOA 原任务超时", 4);
    }

    private static Server idleStream(String last) {
        Server idle = new Server(CREATED, delta("partial"), ": ping\n\n", ": ping\n\n", last);
        idle.interval = 100_000; // Frame 5 is exactly five minutes after the last text.
        return idle;
    }

    private static void chatGateways() throws Exception {
        for (AiProfile.Service service : new AiProfile.Service[]{AiProfile.Service.DEEPSEEK, AiProfile.Service.CUSTOM}) {
            AiProfile profile = new AiProfile(service, "model", "https://example.org/v1");
            String frame = "data: {\"choices\":[{\"delta\":{\"role\":null,\"content\":\"正文\"},\"finish_reason\":null}]}\n\n";
            Server stream = new Server(frame, DONE);
            stream.profile = profile;
            stream.jsonHeader = true;
            check("正文".equals(stream.send(AiProfile.Purpose.CODE)) && stream.posts == 1,
                    "mislabelled SSE and nullable role " + service);
            Server foreign = new Server(frame.replace("\"role\":null", "\"role\":\"user\""), DONE);
            foreign.profile = profile;
            foreign.fails(AiProfile.Purpose.CODE, service.label, 1);

            String json = "{\"choices\":[{\"message\":{\"content\":\"正文\"},\"finish_reason\":\"stop\"}]}";
            Server fallback = new Server(json);
            fallback.profile = profile;
            fallback.jsonHeader = true;
            check("正文".equals(fallback.send(AiProfile.Purpose.CODE)), "JSON fallback " + service);
            for (String status : new String[]{"failed", "cancelled", "incomplete", "in_progress", "queued"}) {
                Server stopped = new Server("{\"status\":\"" + status + "\"," + json.substring(1));
                stopped.profile = profile;
                stopped.fails(AiProfile.Purpose.CODE, service.label, 1);
            }
            Server unfinished = new Server(json.replace("\"stop\"", "null"));
            unfinished.profile = profile;
            unfinished.fails(AiProfile.Purpose.CODE, service.label, 1);
            Server cut = new Server("{\"status\":\"incomplete\"," + json.substring(1).replace("\"stop\"", "\"length\""));
            cut.profile = profile;
            try {
                cut.send(AiProfile.Purpose.CODE);
                throw new AssertionError("length-limited message accepted as complete");
            } catch (GenerationCut partial) {
                check("正文".equals(partial.partial) && cut.posts == 1, "preserve explicit length stop " + service);
            }
        }
    }
}
