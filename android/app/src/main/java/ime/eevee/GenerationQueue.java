package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.os.Handler;
import android.os.Looper;
import android.util.LruCache;

import java.io.IOException;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.function.Consumer;

import ime.eevee.GenerationStore.Row;
import ime.eevee.GenerationStore.State;

/** Process-wide scheduler. The main thread owns admission, cancellation and the service lifetime.
 * A serial writer commits the queue before dispatch and the final preview before releasing the service. */
final class GenerationQueue {
    static final int PARALLEL = 3;
    private static final int CAPACITY = 15;
    @android.annotation.SuppressLint("StaticFieldLeak") // Only the application context, never an Activity.
    private static GenerationQueue instance;
    private final Context app;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final ExecutorService workers = Executors.newFixedThreadPool(PARALLEL);
    private final GenerationStore store;
    private final LinkedHashMap<String, Job> jobs = new LinkedHashMap<>();
    private final LinkedHashSet<Runnable> listeners = new LinkedHashSet<>();
    // The original discussion's service scope is only needed to return a result to that caller.
    private final LruCache<String, GenerationResult> revisions = new LruCache<>(8);
    private GenerationService service;
    private boolean launching;
    private boolean initialized; // IO thread only
    private String issue = "";

    int progress(Row row) {
        Job job = jobs.get(row.id);
        return job == null ? row.chars : job.received.get();
    }

    interface Work {
        GenerationResult generate(Consumer<String> phase, Consumer<Integer> received) throws IOException;
    }

    private static final class Job {
        final String id = UUID.randomUUID().toString();
        final long created = System.currentTimeMillis();
        final String command, owner;
        final Work work;
        final AtomicInteger received = new AtomicInteger();
        State state = State.QUEUED;
        String phase = "排队中", title = "", problem = "";
        long started, ended;
        int savedChars;
        boolean recorded;
        Future<?> future;

        Job(String command, String owner, Work work) {
            this.command = command;
            this.owner = owner;
            this.work = work;
        }

        Row snapshot() {
            return new Row(id, command, owner, phase, title, problem, created, started, ended,
                    received.get(), owner != null, state);
        }
    }

    static GenerationQueue get(Context context) {
        if (instance == null) instance = new GenerationQueue(context.getApplicationContext());
        return instance;
    }

    private GenerationQueue(Context app) {
        this.app = app;
        store = new GenerationStore(app);
    }

    private void initialize() {
        if (!initialized) {
            store.interruptActive(System.currentTimeMillis());
            initialized = true;
        }
    }

    void watch(Runnable listener) { listeners.add(listener); }
    void unwatch(Runnable listener) { listeners.remove(listener); }
    private void changed() { for (Runnable r : new ArrayList<>(listeners)) r.run(); }
    String issue() { return issue; }

    void list(int limit, String owner, Consumer<List<Row>> receive) {
        io.execute(() -> {
            try {
                initialize();
                List<Row> rows = store.list(limit, owner);
                main.post(() -> receive.accept(rows));
            } catch (RuntimeException unavailable) {
                main.post(() -> {
                    issue = "无法读取生成记录，请检查手机存储空间。";
                    receive.accept(new ArrayList<>());
                });
            }
        });
    }

    void remove(String id) {
        if (jobs.containsKey(id)) return;
        io.execute(() -> {
            try {
                store.remove(id);
                main.post(() -> { revisions.remove(id); changed(); });
            } catch (RuntimeException unavailable) {
                main.post(() -> { issue = "未能删除记录，请检查手机存储空间。"; changed(); });
            }
        });
    }

    void read(String id, Consumer<GenerationResult> receive) {
        io.execute(() -> {
            GenerationResult result = null;
            try {
                String data = store.result(id);
                if (data != null) {
                    result = revisions.get(id);
                    if (result == null) result = GenerationResult.decode(data);
                }
            } catch (RuntimeException | IOException invalid) { /* Report through the preview UI. */ }
            GenerationResult loaded = result;
            main.post(() -> receive.accept(loaded));
        });
    }

    // Never close over an Activity. Original source, history, model and credentials are not journaled.
    void submit(String command, String owner, TerminalCompose edit, AiProfile profile,
                TerminalPlanner.Target direct) throws IOException {
        enqueue(command, owner, (phase, chars) -> {
            if (profile != null && !profile.sameModel(AiClient.current(app)))
                throw new IOException("AI 服务或模型已更改，请核对后重新提交。");
            if (edit == null) return TerminalPlanner.generate(app, command, profile, direct, phase, chars);
            phase.accept("正在修改");
            return GenerationResult.revision(edit, edit.generate(app, command, profile, chars));
        });
    }

    String enqueue(String command, String owner, Work work) throws IOException {
        if (jobs.size() >= CAPACITY) throw new IOException("最多同时保留 15 个未完成任务，请稍后再提交。");
        if (service == null && !launching) {
            try {
                app.startForegroundService(new Intent(app, GenerationService.class));
                launching = true;
            } catch (RuntimeException denied) {
                throw new IOException("系统未允许后台生成，请在伊布前台重试。");
            }
        }
        Job job = new Job(command, owner, work);
        jobs.put(job.id, job);
        write(job, null, () -> { job.recorded = true; schedule(); });
        return job.id;
    }

    int running() { return count(State.RUNNING); }
    int waiting() { return count(State.QUEUED); }
    private int count(State state) {
        int n = 0;
        for (Job j : jobs.values()) if (j.state == state) n++;
        return n;
    }

    void attach(GenerationService foreground) {
        launching = false;
        service = foreground;
        schedule();
    }

    void lost(GenerationService stopped, String reason) {
        if (service != stopped) return;
        launching = false;
        service = null;
        for (Job job : new ArrayList<>(jobs.values()))
            if (job.state.active()) end(job, State.INTERRUPTED, null, reason);
    }

    void cancel(String id) {
        Job job = jobs.get(id);
        if (job != null && job.state.active()) end(job, State.CANCELLED, null, "");
    }

    private void schedule() {
        if (service == null) return;
        if (jobs.isEmpty()) {
            GenerationService done = service;
            service = null;
            done.drained();
            return;
        }
        int slots = PARALLEL - running();
        for (Job job : jobs.values()) {
            if (slots == 0) break;
            if (!job.recorded || job.state != State.QUEUED) continue;
            slots--;
            job.state = State.RUNNING;
            job.started = System.currentTimeMillis();
            job.phase = job.owner == null ? "正在准备" : "正在修改";
            write(job, null, () -> {
                if (job.state != State.RUNNING) return;
                job.future = workers.submit(() -> run(job));
                main.postDelayed(() -> checkpoint(job), 1000);
            });
        }
        service.update(running(), waiting());
    }

    private void run(Job job) {
        try {
            GenerationResult result = job.work.generate(phase -> main.post(() -> {
                if (job.state != State.RUNNING || phase.equals(job.phase)) return;
                job.phase = phase;
                write(job, null, null);
            }), job.received::set);
            main.post(() -> end(job, State.DONE, result, ""));
        } catch (IOException | RuntimeException failed) {
            String message = failed instanceof IOException && failed.getMessage() != null
                    ? failed.getMessage() : "未能生成，请检查 AI 设置。";
            main.post(() -> end(job, State.FAILED, null, message));
        }
    }

    private void checkpoint(Job job) {
        if (job.state != State.RUNNING) return;
        int count = job.received.get();
        if (count != job.savedChars) {
            job.savedChars = count;
            write(job, null, null);
        }
        main.postDelayed(() -> checkpoint(job), 1000);
    }

    private void end(Job job, State state, GenerationResult result, String problem) {
        if (!job.state.active()) return; // A cancelled worker can still post a late response.
        if ((state == State.CANCELLED || state == State.INTERRUPTED) && job.future != null)
            job.future.cancel(true);
        job.state = state;
        job.problem = problem;
        job.ended = System.currentTimeMillis();
        if (result != null) job.title = result.title();
        write(job, result, () -> {
            if (job.owner != null && result != null) revisions.put(job.id, result);
            jobs.remove(job.id);
            schedule();
        });
    }

    private void write(Job job, GenerationResult result, Runnable after) {
        Row row = job.snapshot();
        io.execute(() -> {
            try {
                initialize();
                store.put(row, result == null ? null : result.encode());
                main.post(() -> {
                    if (after != null && job.state == row.state) after.run();
                    if (after != null || row.chars == 0) changed();
                });
            } catch (RuntimeException unavailable) {
                main.post(() -> {
                    if (job.state != row.state) return;
                    issue = "生成记录无法保存，请检查手机存储空间。";
                    if (job.state.active()) end(job, State.FAILED, null, issue);
                    else {
                        jobs.remove(job.id);
                        schedule();
                    }
                    changed();
                });
            }
        });
    }
}
