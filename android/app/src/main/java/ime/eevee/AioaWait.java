package ime.eevee;

import java.util.function.LongSupplier;

/** One monotonic time budget per provider request, including any AIOA recovery GETs. */
final class AioaWait implements AioaResponse.Activity {
    private static final long MINUTE = 60_000L;
    private final LongSupplier clock;
    private final boolean generation, streaming;
    private final long cap, idle, total;
    private volatile long deadline; // The socket watchdog reads this on another thread.
    private String receipt, pending;
    private boolean received, recovering;

    AioaWait(boolean generation, boolean streaming, LongSupplier clock) {
        this(generation, streaming, clock, 5, 30);
    }

    AioaWait(boolean generation, boolean streaming, LongSupplier clock, int idleMinutes, int waitMinutes) {
        this.generation = generation;
        this.streaming = streaming;
        this.clock = clock;
        long start = clock.getAsLong();
        total = Math.max(1, waitMinutes) * MINUTE;
        idle = Math.min(total, Math.max(1, idleMinutes) * MINUTE);
        cap = start + total;
        deadline = streaming ? start + idle : cap;
    }

    boolean expired() { return clock.getAsLong() >= deadline; }
    boolean atCap() { return clock.getAsLong() >= cap; }

    int socketTimeout() {
        // HttpURLConnection applies this to individual blocking reads. Do not freeze the
        // remaining initial deadline here: the parser can extend it while the socket is open.
        long remaining = cap - clock.getAsLong();
        if (pending != null && generation) remaining = Math.min(30_000, remaining);
        if (pending == null && streaming) remaining = Math.min(idle, remaining);
        return (int) Math.max(1, Math.min(Integer.MAX_VALUE, remaining));
    }

    String timeoutMessage() {
        if (clock.getAsLong() >= cap) return "AIOA 已等待 " + total / MINUTE + " 分钟，建议拆分需求。云端可能仍在运行";
        if (pending != null) return "查询 AIOA 原任务超时，云端可能仍在运行。未重复提交";
        if (streaming && expired()) return received
                ? "AIOA 连续 " + idle / MINUTE + " 分钟没有新增内容，未采用不完整结果。云端可能仍在运行"
                : "AIOA 等待 " + idle / MINUTE + " 分钟仍未收到正文，云端可能仍在运行";
        return "AIOA 网络连接超时，未重复提交。云端可能仍在运行";
    }

    @Override public void advanced() throws AioaResponse.Invalid {
        if (!streaming || pending != null) return;
        long now = clock.getAsLong();
        if (now >= deadline) throw new AioaResponse.Invalid(timeoutMessage(), true);
        received = true;
        deadline = Math.min(cap, now + idle);
    }

    @Override public void receipt(String id) throws AioaResponse.Invalid {
        if (!generation || !streaming || pending != null) return;
        if (receipt != null && !receipt.equals(id)) throw mismatch();
        receipt = id; // Only the parser can supply a validated resp_... from a response event.
    }

    String pending() { return pending; }
    boolean recovering() { return recovering; }

    void accepted(String id) throws AioaResponse.Invalid {
        if (pending != null && !pending.equals(id)) throw mismatch();
        pending = id;
        // A 202 response provides no token stream. Repeated receipts never extend the cap.
        deadline = cap;
    }

    boolean recoverStream() throws AioaResponse.Invalid {
        // An idle stream can still have a live server job. Poll only until the original cap.
        if (receipt == null || pending != null || atCap()) return false;
        recovering = true;
        accepted(receipt);
        return true;
    }

    @Override public void completed(String id) throws AioaResponse.Invalid {
        // A recovered stream needs a matching full snapshot. Some regular 202 GETs omit id.
        String expected = pending != null ? pending : receipt;
        if (expected != null && (id != null || recovering) && !expected.equals(id)) throw mismatch();
    }

    private static AioaResponse.Invalid mismatch() {
        return new AioaResponse.Invalid("AIOA 查询标识已变化，已停止等待");
    }
}
