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

/** One POST. Accepted queries can only be polled by response ID on the original host. */
final class AioaTransport {
    static final class Display {
        final Consumer<String> progress;
        final Consumer<Integer> codeChars;
        String summary = "";
        Display(Consumer<String> progress) { this(progress, null); }
        Display(Consumer<String> progress, Consumer<Integer> codeChars) {
            this.progress = progress;
            this.codeChars = codeChars;
        }
    }

    static String send(AiProfile profile, String key, byte[] data, boolean image, int limit, Display display,
                       BooleanSupplier current) throws IOException {
        return send(profile, key, data, image, limit, display, current,
                url -> (HttpURLConnection) url.openConnection(), 2000);
    }

    static String send(AiProfile profile, String key, byte[] data, boolean image, int limit, Display display,
                       BooleanSupplier current, AioaCatalog.Opener opener, int pollDelay) throws IOException {
        String issue = AioaCatalog.keyIssue(key);
        if (issue != null) throw new IOException(issue);
        if (profile.aioa == null) throw new IOException("请先选择 AIOA");
        AioaConfig options = profile.aioa;
        long deadline = SystemClock.elapsedRealtime() + (options.stream ? 300000 : 600000);
        String pending = null;
        // An interrupt alone does not unblock an Android socket read.
        Thread worker = Thread.currentThread();
        ScheduledExecutorService watcher = Executors.newSingleThreadScheduledExecutor();
        try {
            while (true) {
                check(current, deadline);
                boolean post = pending == null;
                String address = post ? profile.endpoint : profile.endpoint + "/" + pending;
                HttpURLConnection conn = opener.open(new URL(address));
                java.util.concurrent.ScheduledFuture<?> timeout = watcher.scheduleWithFixedDelay(() -> {
                    if (worker.isInterrupted() || SystemClock.elapsedRealtime() >= deadline) conn.disconnect();
                }, 500, 500, TimeUnit.MILLISECONDS);
                AioaResponse result;
                try {
                    conn.setInstanceFollowRedirects(false);
                    conn.setUseCaches(false);
                    conn.setConnectTimeout(12000);
                    conn.setReadTimeout((int)Math.max(1, deadline - SystemClock.elapsedRealtime()));
                    conn.setRequestMethod(post ? "POST" : "GET");
                    conn.setRequestProperty("Authorization", "Bearer " + key);
                    conn.setRequestProperty("Accept", post && options.stream ? "text/event-stream" : "application/json");
                    if (post) {
                        conn.setRequestProperty("Content-Type", "application/json; charset=utf-8");
                        conn.setDoOutput(true);
                        conn.setFixedLengthStreamingMode(data.length);
                        try (OutputStream out = conn.getOutputStream()) {
                            check(current, deadline);
                            out.write(data);
                        }
                    }
                    int code = conn.getResponseCode();
                    check(current, deadline);
                    if (code < 200 || code >= 300) throw new Failure(code, image);
                    String type = conn.getContentType();
                    type = type == null ? "" : type.toLowerCase(Locale.ROOT);
                    if (type.startsWith("text/html")) throw new Failure("AIOA 返回了网页，请检查网络和服务访问权限");
                    boolean events = type.startsWith("text/event-stream")
                            || (post && options.stream && !type.startsWith("application/json"));
                    try (InputStream in = conn.getInputStream()) {
                        boolean streamProgress = display != null && options.stream;
                        result = AioaResponse.read(in, events, code == 202, limit,
                                options.summary && display != null && display.codeChars == null,
                                streamProgress ? display.progress : null, streamProgress ? display.codeChars : null);
                    }
                } finally {
                    timeout.cancel(false);
                    conn.disconnect();
                }
                check(current, deadline);
                if (result.pending == null) {
                    if (display != null) display.summary = result.summary;
                    return result.answer;
                }
                if (pending != null && !pending.equals(result.pending))
                    throw new Failure("AIOA 查询标识已变化，已停止等待");
                pending = result.pending;
                Thread.sleep(pollDelay);
            }
        } catch (InterruptedException stopped) {
            worker.interrupt();
            throw new IOException("已停止等待 AIOA");
        } catch (Failure | AioaResponse.Invalid safe) {
            throw safe;
        } catch (SocketTimeoutException timedOut) {
            throw new IOException("AIOA 等待超时，云端可能仍在运行");
        } catch (IOException | RuntimeException problem) {
            check(current, deadline);
            throw new IOException("AIOA 连接中断，请检查网络。未自动重发请求");
        } finally {
            watcher.shutdownNow();
        }
    }

    private static void check(BooleanSupplier current, long deadline) throws Failure {
        if (Thread.currentThread().isInterrupted()) throw new Failure("已停止等待 AIOA");
        if (SystemClock.elapsedRealtime() >= deadline) throw new Failure("AIOA 等待超时，云端可能仍在运行");
        if (!current.getAsBoolean()) throw new Failure("AI 设置已更改，请重新确认");
    }

    private static final class Failure extends IOException {
        Failure(String reason) { super(reason); }
        Failure(int code, boolean image) {
            super("AIOA HTTP " + code + " · " + (code == 401 ? "请检查密钥是否正确或已过期"
                    : code == 403 ? "请检查模型、连接器或专家权限"
                    : code == 429 ? "请求过于频繁或额度不足"
                    : code >= 300 && code < 400 ? "已拒绝跳转"
                    : image && code == 413 ? "图片过大，请减少图片或缩小后重试"
                    : image && (code == 400 || code == 415 || code == 422) ? "请确认模型支持图片及当前张数"
                    : code == 400 ? "请刷新模型、连接器和专家列表并检查选择"
                    : "请求失败，请稍后重试"));
        }
    }
}
