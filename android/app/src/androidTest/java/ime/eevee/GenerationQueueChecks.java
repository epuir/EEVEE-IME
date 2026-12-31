package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

import ime.eevee.GenerationStore.Row;
import ime.eevee.GenerationStore.State;

/** Real foreground service with deterministic offline workers. No credentials or external requests. */
final class GenerationQueueChecks {
    private final Instrumentation test;
    private final List<String> ids = new ArrayList<>();
    private GenerationQueue queue;
    private final CountDownLatch first = new CountDownLatch(3), fourth = new CountDownLatch(1);
    private final CountDownLatch release = new CountDownLatch(1);
    private final AtomicBoolean skipped = new AtomicBoolean();
    private final String[] prompts = {"让桌面图标跟着音乐跳舞", "画一片飘落的枫叶", "做一盏阅读灯",
            "做一个番茄钟", "生成一份待办清单", "检查失败的任务"};

    GenerationQueueChecks(Instrumentation test) { this.test = test; }

    private TerminalActivity open() {
        return (TerminalActivity) test.startActivitySync(new Intent(test.getTargetContext(), TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    private void add(int index) {
        try {
            ids.add(queue.enqueue(prompts[index], null, (phase, chars) -> {
                if (index == 4) skipped.set(true);
                if (index == 5) throw new IOException("模拟请求失败");
                phase.accept("正在生成应用");
                chars.accept(800 + index);
                if (index < 3) first.countDown();
                if (index == 3) fourth.countDown();
                try {
                    if (!release.await(30, TimeUnit.SECONDS)) throw new IOException("等待超时");
                } catch (InterruptedException cancelled) { /* Intentionally return after cancellation. */ }
                return GenerationResult.code("<html><title>" + prompts[index] + "</title><body>完成</body></html>");
            }));
        } catch (IOException invalid) { throw new AssertionError(invalid); }
    }

    private static View find(View view, String description) {
        if (description.contentEquals(view.getContentDescription() == null ? "" : view.getContentDescription()))
            return view;
        if (view instanceof ViewGroup group) for (int i = 0; i < group.getChildCount(); ++i) {
            View found = find(group.getChildAt(i), description);
            if (found != null) return found;
        }
        return null;
    }

    private void until(BooleanSupplier condition, String reason) {
        long deadline = SystemClock.elapsedRealtime() + 6000;
        while (SystemClock.elapsedRealtime() < deadline) {
            AtomicBoolean done = new AtomicBoolean();
            test.runOnMainSync(() -> done.set(condition.getAsBoolean()));
            if (done.get()) return;
            SystemClock.sleep(40);
        }
        throw new AssertionError(reason);
    }

    private List<Row> records() throws Exception {
        CountDownLatch ready = new CountDownLatch(1);
        AtomicReference<List<Row>> latest = new AtomicReference<>();
        test.runOnMainSync(() -> queue.list(40, null, rows -> { latest.set(rows); ready.countDown(); }));
        check(ready.await(5, TimeUnit.SECONDS), "journal timeout");
        return latest.get();
    }

    private Row record(int index) throws Exception {
        for (Row r : records()) if (r.id.equals(ids.get(index))) return r;
        throw new AssertionError("missing generation " + index);
    }

    private void checkEdit() throws Exception {
        if (AiClient.isConfigured(test.getTargetContext())) return;
        android.os.Bundle history = TaskRevision.history(null, java.util.Collections.emptyList());
        history.putString("base", TaskBook.sample(0).encode());
        TerminalActivity editor = (TerminalActivity) test.startActivitySync(
                TerminalCompose.open(test.getTargetContext(), "慢一点").putExtra("revision", history)
                        .setFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            until(editor::hasWindowFocus, "revision input");
            test.runOnMainSync(() -> {
                ArrayList<View> views = new ArrayList<>();
                editor.page.findViewsWithText(views, "生成", View.FIND_VIEWS_WITH_TEXT);
                for (View v : views) if (v instanceof android.widget.Button b && "生成".contentEquals(b.getText())) {
                    b.performClick();
                    EditText request = editor.findViewById(R.id.terminal_request);
                    check(request.length() == 0 && request.isEnabled(), "submission should free the input");
                    return;
                }
                throw new AssertionError("no generate button");
            });
            until(() -> find(editor.page, "预览修改 · 慢一点") != null, "offline revision result");
            Row row = records().get(0);
            check(row.revision && row.owner != null && row.state == State.DONE
                    && "慢一点".equals(row.command), "revision journal");
            ids.add(row.id);
            test.runOnMainSync(() -> {
                check(find(editor.page, "预览" + prompts[0]) == null, "foreign job in private editor");
                find(editor.page, "预览修改 · 慢一点").performClick();
            });
            until(editor::isFinishing, "return to editor");
        } finally { test.runOnMainSync(editor::finish); }
    }

    void managedTrials() throws Exception {
        TerminalActivity terminal=open();
        android.content.Context c=test.getTargetContext();
        android.content.SharedPreferences p=c.getSharedPreferences(EngineSettings.PREF,0);
        java.util.Map<String,?> old=p.getAll();
        AiProfile ai=new AiProfile(AiProfile.Service.CUSTOM,"mock","https://example.org");
        String original="<html><title>旧版</title><body>Clock</body></html>";
        String revised=original.replace("旧版","新版");
        try {
            until(terminal::hasWindowFocus,"no foreground");
            test.runOnMainSync(()->{
                queue=GenerationQueue.get(terminal);
                for(int i=0;i<3;i++) {
                    boolean keep=i!=1;
                    p.edit().putBoolean("originals",keep).putBoolean("trial",true).putInt("parallel",3).apply();
                    try {
                        ids.add(queue.enqueue("调整字体","edit"+i,(phase,chars)->{
                            first.countDown();
                            try {
                                if (!release.await(12,TimeUnit.SECONDS)) throw new IOException("queue delay");
                            } catch (InterruptedException stopped) { throw new IOException("cancelled"); }
                            GenerationDraft d=new GenerationDraft(AiProfile.Purpose.CODE,"调整字体",original,ai);
                            return ProjectEngine.test(c,d,ai,(prompt,delta)->revised);
                        }));
                    } catch (IOException invalid) { throw new AssertionError(invalid); }
                }
            });
            check(first.await(6,TimeUnit.SECONDS),"concurrent workers");
            test.runOnMainSync(()->{ queue.cancel(ids.get(2)); terminal.finish(); });
            until(terminal::isDestroyed,"leave terminal");
            release.countDown();
            long end=SystemClock.elapsedRealtime()+30000;
            while(record(0).state.active() || record(1).state.active()) {
                if (SystemClock.elapsedRealtime()>end) throw new AssertionError("queue timeout");
                SystemClock.sleep(100);
            }
            Row a=record(0), b=record(1);
            check(a.state==State.DONE && a.report.contains("启动正常") && a.hasOriginal,
                    "missing approved original: "+a.state+" "+a.problem+" "+a.report);
            check(b.state==State.DONE && b.report.contains("启动正常") && !b.hasOriginal,"opt-out "+b.report);
            check(record(2).state==State.CANCELLED && !record(2).hasOriginal,"cancelled result");
            check(original.equals(read(a.id,true).codeSource()) && revised.equals(read(a.id,false).codeSource()),
                    "restore without modifying result");
            check(read(b.id,true)==null,"unexpected opt-out source");
            test.runOnMainSync(()->queue.remove(a.id));
            check(read(a.id,true)==null && read(a.id,false)==null,"deleted job retained source");
        } finally {
            release.countDown();
            android.content.SharedPreferences.Editor edit=p.edit();
            for (String key:new String[]{"originals","trial","parallel"}) {
                Object value=old.get(key);
                if (value instanceof Boolean b) edit.putBoolean(key,b);
                else if (value instanceof Integer i) edit.putInt(key,i);
                else edit.remove(key);
            }
            edit.commit();
            test.runOnMainSync(()->{
                terminal.finish();
                for (String id:ids) { queue.cancel(id);queue.remove(id); }
            });
        }
    }

    private GenerationResult read(String id,boolean before) throws Exception {
        CountDownLatch ready=new CountDownLatch(1);
        AtomicReference<GenerationResult> value=new AtomicReference<>();
        test.runOnMainSync(()->queue.read(id,before,loaded->{value.set(loaded);ready.countDown();}));
        check(ready.await(4,TimeUnit.SECONDS),"journal read");
        return value.get();
    }

    void run() throws Exception {
        TerminalActivity terminal = open();
        TerminalActivity reopened = null;
        try {
            until(terminal::hasWindowFocus, "no terminal focus");
            test.runOnMainSync(() -> {
                queue = GenerationQueue.get(terminal);
                for (int i = 0; i < 6; i++) add(i);
            });
            check(first.await(6, TimeUnit.SECONDS), "generation workers did not overlap");
            check(fourth.getCount() == 1 && !skipped.get(), "parallel cap");
            until(() -> find(terminal.page, "取消" + prompts[4]) != null, "queued row");
            test.runOnMainSync(() -> {
                EditText input = terminal.findViewById(R.id.terminal_request);
                check(input.isEnabled(), "composer locked");
                input.setText("下一条需求");
                find(terminal.page, "取消" + prompts[4]).performClick();
                find(terminal.page, "取消" + prompts[1]).performClick();
                terminal.finish();
            });
            until(terminal::isDestroyed, "terminal not destroyed");
            check(fourth.await(5, TimeUnit.SECONDS) && !skipped.get(), "independent cancellation");
            long wait = SystemClock.elapsedRealtime() + 5000;
            while (record(0).chars != 800 && SystemClock.elapsedRealtime() < wait) SystemClock.sleep(100);
            check(record(0).chars == 800 && record(0).state == State.RUNNING, "background checkpoint");
            release.countDown();
            until(() -> queue.running() + queue.waiting() == 0, "queue did not finish");
            check(record(0).state == State.DONE && record(2).state == State.DONE
                    && record(3).state == State.DONE, "finished after exit");
            check(record(1).state == State.CANCELLED && record(4).state == State.CANCELLED
                    && !skipped.get(), "stale completion after cancel");
            check(record(5).state == State.FAILED && record(5).problem.contains("模拟"), "failure isolation");
            TerminalActivity fresh = reopened = open();
            until(() -> fresh.hasWindowFocus() && find(fresh.page, "预览" + prompts[3]) != null, "reopen result");
            Instrumentation.ActivityMonitor preview = test.addMonitor(CodeStudioActivity.class.getName(), null, false);
            try {
                test.runOnMainSync(() -> find(fresh.page, "预览" + prompts[3]).performClick());
                android.app.Activity opened = preview.waitForActivityWithTimeout(5000);
                check(opened != null, "preview from disk");
                test.runOnMainSync(opened::finish);
            } finally { test.removeMonitor(preview); }
            test.runOnMainSync(fresh::finish);
            until(fresh::isDestroyed, "close previous terminal before independent revision");
            checkEdit();
        } finally {
            release.countDown();
            TerminalActivity last = reopened;
            test.runOnMainSync(() -> {
                if (!terminal.isFinishing()) terminal.finish();
                if (last != null) last.finish();
                for (String id : ids) { queue.cancel(id); queue.remove(id); }
            });
            test.waitForIdleSync();
        }
    }

    private static void check(boolean ok, String reason) { if (!ok) throw new AssertionError(reason); }
}
