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
    @android.annotation.SuppressLint("StaticFieldLeak") // Only the application context, never an Activity.
    private static GenerationQueue instance;
    private final Context app;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final ExecutorService workers = Executors.newFixedThreadPool(EngineSettings.MAX_PARALLEL);
    private final GenerationStore store;
    private final LinkedHashMap<String, Job> jobs = new LinkedHashMap<>();
    // A cancelled worker may still be atomically flushing its last received characters.
    private final java.util.Set<String> writing = java.util.concurrent.ConcurrentHashMap.newKeySet();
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

    long idleSeconds(Row row) {
        Job job = jobs.get(row.id);
        long last = job == null ? 0 : job.lastOutput;
        return last == 0 ? 0 : Math.max(0, android.os.SystemClock.elapsedRealtime() - last) / 1000;
    }

    interface Work {
        GenerationResult generate(Consumer<String> phase, Consumer<Integer> received) throws IOException;
    }

    private static final class Job {
        final String id;
        final long created = System.currentTimeMillis();
        final String command, owner;
        final Work work;
        final EngineSettings settings;
        final AtomicInteger received = new AtomicInteger();
        volatile long lastOutput;
        volatile String report = "";
        String baseId,original;
        State state = State.QUEUED;
        String phase = "排队中", title = "", problem = "";
        long started, ended;
        int savedChars;
        boolean recorded;
        Future<?> future;
        String lastAnnounced;
        boolean checkDraft, stale; // serial I/O worker only

        Job(String command, String owner, Work work, EngineSettings settings, Row resume) {
            id = resume == null ? UUID.randomUUID().toString() : resume.id;
            checkDraft = resume != null;
            if (resume != null) received.set(resume.chars);
            this.settings = settings;
            this.command = command;
            this.owner = owner;
            this.work = work;
        }

        void receive(int chars) {
            if (chars > received.get()) lastOutput = android.os.SystemClock.elapsedRealtime();
            received.set(chars);
        }

        Row snapshot() {
            Row row = new Row(id, command, owner, phase, title, problem, created, started, ended,
                    received.get(), owner != null, state);
            row.report = report;
            row.baseId = baseId;
            return row;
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
                for (Row row : rows) if (!row.state.active() && row.state != State.DONE)
                    row.resumable = GenerationDraft.exists(app,row.id);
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
        if (writing.contains(id)) {
            issue = "正在保存最后的进度，请稍后再删除。";
            changed();
            return;
        }
        io.execute(() -> {
            try {
                store.remove(id);
                GenerationDraft.clear(app,id);
                main.post(() -> { revisions.remove(id); changed(); });
            } catch (RuntimeException unavailable) {
                main.post(() -> { issue = "未能删除记录，请检查手机存储空间。"; changed(); });
            }
        });
    }

    void read(String id, Consumer<GenerationResult> receive) {
        read(id,false,receive);
    }

    void read(String id,boolean before,Consumer<GenerationResult> receive) {
        io.execute(() -> {
            GenerationResult result = null;
            try {
                String data = before ? store.original(id) : store.result(id);
                if (data != null) {
                    result = before ? GenerationResult.previous(data) : revisions.get(id);
                    if (result == null) result = GenerationResult.decode(data);
                }
            } catch (RuntimeException | IOException invalid) { /* Report through the preview UI. */ }
            GenerationResult loaded = result;
            main.post(() -> receive.accept(loaded));
        });
    }

    // The worker captures no Activity. Edit checkpoints can contain source but never chat history or keys.
    void submit(String command, String owner, TerminalCompose edit, AiProfile profile,
                TerminalPlanner.Target direct, EngineSettings approved) throws IOException {
        enqueue(command, owner, (phase, chars) -> {
            if (profile != null && !profile.sameModel(AiClient.current(app)))
                throw new IOException("AI 服务或模型已更改，请核对后重新提交。");
            if (edit == null) return TerminalPlanner.generate(app, command, profile, direct, phase, chars);
            phase.accept("正在修改");
            return GenerationResult.revision(edit, edit.generate(app, command, profile, chars));
        },null,approved,edit==null ? null : edit.baseId);
    }

    void resume(Row row,AiProfile profile,EngineSettings approved) throws IOException {
        if (!row.resumable || row.state.active() || row.state == State.DONE || profile == null)
            throw new IOException("请检查草稿和当前 AI 服务。");
        if (jobs.containsKey(row.id)) throw new IOException("这条草稿已在续写。");
        if (writing.contains(row.id)) throw new IOException("正在保存最后的进度，请稍后再继续。");
        enqueue(row.command,row.owner,(phase,chars) -> {
            if (!profile.sameModel(AiClient.current(app))) throw new IOException("AI 服务或模型已更改");
            phase.accept("正在读取本机草稿");
            GenerationResult result = ProjectEngine.resume(app,row.id,profile);
            return row.revision ? result.forDiscussion(profile) : result;
        },row,approved,row.baseId);
    }

    String enqueue(String command, String owner, Work work) throws IOException {
        return enqueue(command,owner,work,null,EngineSettings.get(app),null);
    }

    private String enqueue(String command, String owner, Work work, Row resume,EngineSettings settings,String baseId) throws IOException {
        if (jobs.size() >= settings.capacity) throw new IOException("未完成任务已达 " + settings.capacity + " 个，可在生成设置中调整。");
        if (service == null && !launching) {
            try {
                app.startForegroundService(new Intent(app, GenerationService.class));
                launching = true;
            } catch (RuntimeException denied) {
                throw new IOException("系统未允许后台生成，请在伊布前台重试。");
            }
        }
        Job job = new Job(command, owner, work, settings,resume);
        job.baseId = baseId;
        if (resume!=null) job.report = resume.report;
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
        int slots = Math.max(0,EngineSettings.get(app).parallel - running());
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
        // These threads are dedicated to generation. Leave the UI and render thread first pick of the CPU.
        android.os.Process.setThreadPriority(4);
        writing.add(job.id);
        Consumer<String> update = phase -> main.post(() -> {
                if (job.state != State.RUNNING || phase.equals(job.phase)) return;
                job.phase = phase;
                write(job, null, null);
            });
        EngineSettings.enter(job.settings);
        try {
            if (Thread.currentThread().isInterrupted()) return;
            GenerationDraft.attach(app,job.id,update,job::receive,summary -> job.report=summary);
            GenerationResult result = job.work.generate(update, job::receive);
            if (job.owner!=null) job.original=GenerationDraft.original();
            main.post(() -> end(job, State.DONE, result, ""));
        } catch (IOException | RuntimeException failed) {
            String message = failed instanceof IOException && failed.getMessage() != null
                    ? failed.getMessage() : "未能生成，请检查 AI 设置。";
            main.post(() -> end(job, State.FAILED, null, message));
        } finally {
            GenerationDraft.detach();
            EngineSettings.leave();
            writing.remove(job.id);
            // Cancellation can post the final DB row before the worker flushes its last bytes.
            if (Thread.currentThread().isInterrupted()) main.post(this::changed);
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
                if (job.stale) return;
                if (job.checkDraft) {
                    job.checkDraft = false;
                    // A second confirmation may outlive the original draft or its deletion.
                    if (!GenerationDraft.exists(app,row.id) || store.result(row.id) != null) {
                        job.stale = true;
                        main.post(() -> {
                            issue = "草稿已处理或已删除，请查看最新记录。";
                            jobs.remove(row.id);
                            schedule();
                            changed();
                        });
                        return;
                    }
                }
                store.put(row, result == null ? null : result.encode(),result==null ? null : job.original);
                if (result != null) GenerationDraft.clear(app,row.id);
                main.post(() -> {
                    if (after != null && job.state == row.state) after.run();
                    if (after != null || row.chars == 0 || !row.phase.equals(job.lastAnnounced)) changed();
                    job.lastAnnounced = row.phase;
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
