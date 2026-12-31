package ime.eevee;

import android.os.SystemClock;

import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.util.Locale;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;
import java.util.function.BooleanSupplier;
import java.util.function.Consumer;

/** Shared transport for Responses and Chat Completions. Only AIOA supports polling a receipt,
 * and only via a GET on its original fixed endpoint. Never replay a generation POST. */
final class AioaTransport {
    static final class Display {
        final Consumer<String> progress;
        final Consumer<Integer> codeChars;
        final Consumer<String> delta;
        final boolean segment;
        String summary = "";
        Display(Consumer<String> progress) { this(progress, null); }
        Display(Consumer<String> progress, Consumer<Integer> codeChars) {
            this.progress = progress;
            this.codeChars = codeChars;
            this.delta = null;
            this.segment = false;
        }
        Display(Consumer<String> delta, boolean segment) {
            this.progress = null;
            this.codeChars = null;
            this.delta = delta;
            this.segment = segment;
        }
    }

    static String send(AiProfile profile, String key, byte[] data, boolean image, AiProfile.Purpose purpose,
                       Display display, BooleanSupplier current, EngineSettings settings) throws IOException {
        return send(profile, key, data, image, purpose, display, current,
                url -> (HttpURLConnection) url.openConnection(), 2000, SystemClock::elapsedRealtime,
                settings.stream, settings.idleMinutes, settings.waitMinutes);
    }

    static String send(AiProfile profile, String key, byte[] data, boolean image, AiProfile.Purpose purpose,
                       Display display, BooleanSupplier current, AioaCatalog.Opener opener, int pollDelay,
                       java.util.function.LongSupplier clock) throws IOException {
        return send(profile, key, data, image, purpose, display, current, opener, pollDelay, clock, true, 5, 30);
    }

    static String send(AiProfile profile, String key, byte[] data, boolean image, AiProfile.Purpose purpose,
                       Display display, BooleanSupplier current, AioaCatalog.Opener opener, int pollDelay,
                       java.util.function.LongSupplier clock, boolean stream, int idleMinutes, int waitMinutes)
            throws IOException {
        if (key.isEmpty()) throw new IOException("请先填写 API 密钥");
        String issue = profile.keyIssue(key, null);
        if (issue != null) throw new IOException(issue);
        boolean generation = purpose != AiProfile.Purpose.TEXT;
        boolean live = profile.aioa != null ? profile.aioa.stream : stream;
        AioaWait wait = new AioaWait(generation, live, clock, idleMinutes, waitMinutes);
        int retries = 0;
        // An interrupt alone does not unblock an Android socket read.
        Thread worker = Thread.currentThread();
        ScheduledExecutorService watcher = Executors.newSingleThreadScheduledExecutor();
        try {
            while (true) {
                check(current, wait);
                boolean post = wait.pending() == null;
                AioaResponse result;
                try {
                    if (!post && profile.aioa == null) throw new Failure("服务未提供可用的结果查询接口。");
                    String address = post ? profile.endpoint : profile.endpoint + "/" + wait.pending();
                    HttpURLConnection conn = opener.open(new URL(address));
                    java.util.concurrent.ScheduledFuture<?> timeout = watcher.scheduleWithFixedDelay(() -> {
                        if (worker.isInterrupted() || wait.expired()) conn.disconnect();
                    }, 500, 500, TimeUnit.MILLISECONDS);
                    try {
                        result = exchange(conn, profile, live, key, data, image, purpose.responseChars, display, current, wait);
                    } finally {
                        timeout.cancel(false);
                        conn.disconnect();
                    }
                    // A final event with no new text can race the idle watchdog.
                    if (wait.expired()) throw new SocketTimeoutException();
                } catch (Failure failure) {
                    throw failure;
                } catch (IOException interrupted) {
                    // Expiry of the stream's idle timer permits receipt recovery. Cancellation,
                    // a changed profile, the total cap and explicit rejections never do.
                    checkActive(current, wait);
                    if (interrupted instanceof GenerationCut cut) throw cut;
                    if (interrupted instanceof AioaResponse.Invalid invalid && !invalid.interrupted) throw invalid;
                    if (post && profile.aioa != null && wait.recoverStream()) {
                        // Only a safe GET is permitted. Never append to the old partial answer.
                        Thread.sleep(pollDelay);
                        continue;
                    }
                    if (wait.expired()) throw new Failure(wait.timeoutMessage());
                    if (!post && generation && !(interrupted instanceof AioaResponse.Invalid) && retries < 2) {
                        Thread.sleep((long) pollDelay * ++retries);
                        continue;
                    }
                    if (interrupted instanceof AioaResponse.Invalid invalid) throw invalid;
                    if (interrupted instanceof SocketTimeoutException) throw new Failure(wait.timeoutMessage());
                    throw new Failure("AIOA 连接中断，请检查网络。未自动重发请求");
                }
                check(current, wait);
                if (result.pending == null) {
                    if (display != null) display.summary = result.summary;
                    return result.answer;
                }
                wait.accepted(result.pending);
                Thread.sleep(pollDelay);
            }
        } catch (Failure | AioaResponse.Invalid safe) {
            if (profile.aioa != null) throw safe;
            // These messages originate only in the parser and transport, never in a server body.
            throw new IOException(safe.getMessage().replace("AIOA", profile.service.label));
        } catch (InterruptedException stopped) {
            worker.interrupt();
            throw new IOException("已停止等待 " + profile.service.label);
        } catch (RuntimeException problem) {
            if (worker.isInterrupted()) throw new IOException("已停止等待 " + profile.service.label);
            if (wait.expired()) throw new IOException(wait.timeoutMessage().replace("AIOA", profile.service.label));
            throw new IOException(profile.service.label + " 连接中断，请检查网络。未自动重发请求");
        } finally {
            watcher.shutdownNow();
        }
    }

    private static AioaResponse exchange(HttpURLConnection conn, AiProfile profile, boolean live, String key, byte[] data,
                                         boolean image, int limit, Display display, BooleanSupplier current,
                                         AioaWait wait) throws IOException {
        boolean post = wait.pending() == null;
        conn.setInstanceFollowRedirects(false);
        conn.setUseCaches(false);
        conn.setConnectTimeout(30_000);
        conn.setReadTimeout(wait.socketTimeout());
        conn.setRequestMethod(post ? "POST" : "GET");
        conn.setRequestProperty("Authorization", "Bearer " + key);
        conn.setRequestProperty("Accept", post && live ? "text/event-stream" : "application/json");
        if (post) {
            conn.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            conn.setDoOutput(true);
            conn.setFixedLengthStreamingMode(data.length);
            try (OutputStream out = conn.getOutputStream()) {
                check(current, wait);
                out.write(data);
            }
        }
        int code = conn.getResponseCode();
        check(current, wait);
        if (code < 200 || code >= 300) throw new Failure(code, image, profile.aioa != null);
        String type = conn.getContentType();
        type = type == null ? "" : type.toLowerCase(Locale.ROOT);
        if (type.startsWith("text/html")) throw new Failure("AIOA 返回了网页，请检查网络和服务访问权限");
        // Some compatible gateways label SSE as JSON. On a live POST the parser can
        // distinguish both encodings from the body. Receipts and recovery GETs stay JSON.
        boolean events = type.startsWith("text/event-stream") || (post && live);
        if (events && wait.recovering()) throw new Failure("AIOA 未返回原任务的完整结果。未重复提交");
        try (InputStream in = conn.getInputStream()) {
            boolean segment = display != null && display.segment;
            boolean summary = profile.aioa != null && profile.aioa.summary && display != null
                    && !segment && display.codeChars == null;
            return AioaResponse.read(in, events, profile.aioa != null && code == 202, limit, summary,
                    live && display != null ? display.progress : null, live && display != null ? display.codeChars : null,
                    wait, profile.service, segment, segment ? display.delta : null);
        }
    }

    private static void check(BooleanSupplier current, AioaWait wait) throws Failure {
        checkActive(current, wait);
        if (wait.expired()) throw new Failure(wait.timeoutMessage());
    }

    private static void checkActive(BooleanSupplier current, AioaWait wait) throws Failure {
        if (Thread.currentThread().isInterrupted()) throw new Failure("已停止等待 AIOA");
        if (wait.atCap()) throw new Failure(wait.timeoutMessage());
        if (!current.getAsBoolean()) throw new Failure("AI 设置已更改，请重新确认");
    }

    private static final class Failure extends IOException {
        Failure(String reason) { super(reason); }
        Failure(int code, boolean image, boolean aioa) {
            super("AIOA HTTP " + code + " · " + (code == 401 ? "请检查密钥是否正确或已过期"
                    : code == 403 ? "请检查模型、连接器或专家权限"
                    : code == 429 ? "请求过于频繁或额度不足"
                    : code >= 300 && code < 400 ? "已拒绝跳转"
                    : image && code == 413 ? "图片过大，请减少图片或缩小后重试"
                    : image && (code == 400 || code == 415 || code == 422) ? "请确认模型支持图片及当前张数"
                    : code == 413 ? "请求过大，请减少上下文或分段处理"
                    : aioa && code == 400 ? "请刷新模型、连接器和专家列表并检查选择"
                    : code == 400 || code == 422 ? "请核对模型、输出预算、上下文长度和流式设置"
                    : code == 408 || code == 504 ? "服务端超时，未重复提交"
                    : code >= 500 ? "服务暂时不可用，未重复提交"
                    : "请求失败，请稍后重试"));
        }
    }
}
