package ime.eevee;

import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.concurrent.ArrayBlockingQueue;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;

/** Main-thread transport. Parse on a bounded worker, then commit only the latest revision. */
final class StudioSession implements AutoCloseable {
    static final int LIMIT = StudioScore.MAX_BYTES;
    private static final ThreadPoolExecutor workers = new ThreadPoolExecutor(0, 2, 15, TimeUnit.SECONDS,
            new ArrayBlockingQueue<>(6), task -> new Thread(task, "EEVEE-Score"));
    interface MediaRequest { void run(String op, String slot, StudioScore score); }
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Consumer<String> listener;
    private final Runnable tick = this::report;
    private record Fader(float gain, float pan, boolean mute) {}
    private final Map<String,Fader> faders = new LinkedHashMap<>();
    // The same saved work can be installed on the desktop and in several windows. Share its
    // immutable clips until the last such renderer closes, never grant the recording/file UI here.
    private static final Map<String,Library> libraries = new LinkedHashMap<>();
    private static final class Library {
        final java.util.Set<StudioSession> readers = new java.util.LinkedHashSet<>();
        Map<String,StudioSample> clips;
    }
    private String libraryId;

    void listenToWork(android.content.Context context, String workId) {
        if (closed || workId == null || libraryId != null) return;
        libraryId = workId;
        Library library = libraries.computeIfAbsent(workId, k -> new Library());
        library.readers.add(this);
        if (library.clips != null) {
            media(library.clips, StudioMedia.metadata(library.clips), "");
        } else if (library.readers.size() == 1) {
            StudioFiles files = new StudioFiles(context, workId);
            new Thread(() -> {
                Map<String,StudioSample> loaded = files.load();
                main.post(() -> {
                    if (libraries.get(workId) == library && library.clips == null) publish(workId,loaded);
                });
            }, "EEVEE-Studio-Read").start();
        }
    }

    static void publish(String workId, Map<String,StudioSample> clips) {
        Library library = libraries.get(workId);
        if (library == null) return;
        library.clips = clips;
        JSONArray metadata = StudioMedia.metadata(clips);
        for (StudioSession session : new java.util.ArrayList<>(library.readers)) session.media(clips,metadata,"");
    }

    private StudioScore score;
    private StudioPlayer player;
    private Map<String,StudioSample> samples = Collections.emptyMap();
    private JSONArray metadata = new JSONArray();
    private boolean enabled, loading, preparing, play, closed;
    private volatile int revision, transport;
    private double cursor;
    private float gain;
    private long lastRequest, lastBytes;
    private double credits = 20, bytes = LIMIT * 2.;
    private String message = "";
    private MediaRequest export;

    StudioSession(Consumer<String> listener) { this.listener = listener; }

    void sync(boolean enabled, int level) {
        this.enabled = enabled;
        gain = Math.max(0, Math.min(100, level)) * .0075f;
        if (!enabled) pause();
        else if (player != null) player.gain = gain;
        report();
    }

    void media(Map<String,StudioSample> next, JSONArray list, String note) {
        if (closed) return;
        boolean changed = !samples.equals(next);
        samples = next;
        metadata = list;
        if (note != null) message = note;
        if (changed && play && !loading) restart(position());
        report();
    }

    private double position() { return player == null ? cursor : player.beat; }
    private void pause() {
        transport++;
        preparing = play = false;
        if (player != null) {
            cursor = player.beat;
            player.cancel();
            player = null;
        }
    }

    void stop() {
        pause();
        cursor = 0;
        report();
    }

    // '=' is the complete score. All other requests are flat and much smaller.
    void accept(String cmd, java.util.function.Supplier<MediaRequest> request) {
        if (closed || cmd.isEmpty() || cmd.length() > LIMIT + 1) return;
        long now = SystemClock.elapsedRealtime();
        credits = Math.min(20, credits + (now - lastRequest) * .06);
        lastRequest = now;
        if (credits < 1) return;
        credits--;
        if (cmd.charAt(0) == '=') {
            bytes = Math.min(LIMIT * 2., bytes + (now - lastBytes) * (LIMIT / 1000.));
            lastBytes = now;
            if (cmd.length() > bytes) {
                invalidate();
                message = "编曲更新太频繁，请稍后重试";
                report();
                return;
            }
            bytes -= cmd.length();
            load(cmd.substring(1));
            return;
        }
        if (cmd.length() > 1024 || !SynthBus.shape(cmd)) return;
        try {
            JSONObject arg = new JSONObject(cmd);
            String op = arg.optString("op", "");
            switch (op) {
                case "state" -> { }
                case "start", "seek" -> {
                    double at = arg.optDouble("beat", 0);
                    if (!Double.isFinite(at)) return;
                    if (("start".equals(op) && enabled) || ("seek".equals(op) && play)) restart(at);
                    else {
                        cursor = Math.max(0, at);
                        if ("start".equals(op)) message = "请在顶部「声音」里开启本作品";
                    }
                }
                case "pause" -> pause();
                case "stop" -> { stop(); return; }
                case "control" -> {
                    String id = arg.optString("id", "");
                    float volume = (float)arg.optDouble("gain", .7);
                    float pan = (float)arg.optDouble("pan", 0);
                    if (id.isEmpty() || id.length() > 64 || !(volume >= 0 && volume <= 2 && pan >= -1 && pan <= 1)
                            || faders.size() >= 24 && !faders.containsKey(id)) return;
                    boolean mute = arg.optBoolean("mute", false);
                    faders.put(id, new Fader(volume, pan, mute));
                    if (player != null) player.control(id, volume, pan, mute);
                    return;
                }
                case "record", "import", "delete", "export" -> {
                    String slot = arg.optString("slot","s1");
                    if (!slot.matches("s[1-8]")) return;
                    MediaRequest media = request == null ? null : request.get();
                    if (media == null) message = "请在作品主窗口点按录音、选取或导出按钮";
                    else if ("export".equals(op) && loading) export = media;
                    else if ("export".equals(op) && score == null) message = "请先载入有效的编曲";
                    else {
                        if ("record".equals(op)) pause();
                        media.run(op,slot,score);
                    }
                }
                default -> { return; }
            }
            report();
        } catch (JSONException ignored) { /* malformed sandbox message */ }
    }

    private void invalidate() {
        stopPlaying();
        revision++;
        export = null;
        loading = false;
        score = null;
        faders.clear();
    }
    private void stopPlaying() { pause(); cursor = 0; }

    private void load(String raw) {
        invalidate();
        int token = revision;
        loading = true;
        message = "";
        try {
            workers.execute(() -> {
                try {
                    if (token != revision) return;
                    StudioScore next = StudioScore.parse(raw);
                    main.post(() -> {
                        if (token != revision || closed) return;
                        loading = false;
                        score = next;
                        cursor = Math.min(cursor, score.beats);
                        String missing = next.missing(samples);
                        if (!missing.isEmpty()) message = "缺少采样 " + missing + "，对应音轨暂时静音";
                        if (play) restart(cursor);
                        MediaRequest save = export;
                        export = null;
                        if (save != null) save.run("export", "s1", next);
                        report();
                    });
                } catch (Exception invalid) {
                    main.post(() -> {
                        if (token != revision || closed) return;
                        invalidate();
                        String reason = invalid.getMessage();
                        message = reason == null || reason.length() > 120 ? "编曲格式不正确" : reason;
                        report();
                    });
                }
            });
        } catch (RejectedExecutionException busy) {
            invalidate();
            message = "编曲处理繁忙，请稍后重试";
            report();
        }
    }

    private void restart(double at) {
        pause();
        cursor = Math.max(0, at);
        if (closed || !enabled) return;
        if (loading) { play = true; return; }
        if (score == null) { message = "请先载入编曲"; return; }
        if (cursor >= score.beats) cursor = 0;
        final int token = transport;
        final StudioScore project = score;
        final Map<String,StudioSample> clips = samples;
        final double from = cursor;
        preparing = play = true;
        String missing = project.missing(clips);
        message = missing.isEmpty() ? "" : "缺少采样 " + missing + "，对应音轨暂时静音";
        try {
            workers.execute(() -> {
                try {
                    if (token != transport) return;
                    StudioMixer next = new StudioMixer(project, StudioPlayer.RATE, clips, true);
                    if (token != transport) return;
                    next.seek(from);
                    main.post(() -> {
                        if (token != transport || !enabled || closed) return;
                        preparing = false;
                        player = new StudioPlayer(project, next, from, gain, () -> main.post(() -> {
                            if (token != transport || closed) return;
                            message = player.error;
                            stopPlaying();
                            report();
                        }));
                        faders.forEach((id, f) -> player.control(id, f.gain, f.pan, f.mute));
                        player.start();
                        report();
                    });
                } catch (Exception failure) {
                    main.post(() -> {
                        if (token != transport || closed) return;
                        pause();
                        message = "编曲无法播放，请检查音轨或采样";
                        report();
                    });
                }
            });
        } catch (RejectedExecutionException busy) {
            pause();
            message = "请稍等再定位播放";
        }
    }

    void report() {
        main.removeCallbacks(tick);
        if (closed) return;
        try {
            listener.accept(new JSONObject().put("enabled", enabled).put("playing", play)
                    .put("busy", loading || preparing).put("beat", position())
                    .put("peak", player == null ? 0 : player.peak)
                    .put("bpm", score == null ? 0 : score.bpm).put("beats", score == null ? 0 : score.beats)
                    .put("samples", metadata).put("message", message).toString());
        } catch (JSONException ignored) { /* invalid telemetry */ }
        if (player != null) main.postDelayed(tick, 66);
    }

    @Override public void close() {
        closed = true;
        if (libraryId != null) {
            Library library = libraries.get(libraryId);
            if (library != null && library.readers.remove(this) && library.readers.isEmpty())
                libraries.remove(libraryId);
        }
        main.removeCallbacks(tick);
        invalidate();
        samples = Collections.emptyMap();
    }
}
