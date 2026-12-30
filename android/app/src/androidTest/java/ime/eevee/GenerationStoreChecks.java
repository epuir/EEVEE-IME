package ime.eevee;

import android.content.Context;

import java.util.List;
import java.util.UUID;

import ime.eevee.GenerationStore.Row;
import ime.eevee.GenerationStore.State;

final class GenerationStoreChecks {
    private static void check(boolean condition, String label) {
        if (!condition) throw new AssertionError("GenerationStore: " + label);
    }

    private static Row row(String id, int created, State state) {
        return new Row(id, "生成相同的需求", null, "准备", "", "", created, 0,
                state.active() ? 0 : created + 1, 0, false, state);
    }

    static void run(Context context) throws Exception {
        String name = "generation_test_" + UUID.randomUUID() + ".db";
        String first = "<html><title>一号</title></html>";
        String second = "{\"name\":\"第二份结果\"}";
        try {
            try (GenerationStore store = new GenerationStore(context, name)) {
                check(store.list(10).isEmpty(), "start empty");
                store.put(row("running", 1, State.QUEUED), null);
                store.put(row("done1", 2, State.RUNNING), null);
                store.put(row("done2", 3, State.DONE), second);
                store.put(row("queued", 4, State.QUEUED), null);
                store.put(row("done1", 2, State.DONE), first);
                store.put(row("failed", 5, State.FAILED), null);
                store.put(row("cancelled", 6, State.CANCELLED), null);
                store.put(new Row("running", "修改音乐侧栏", "owner", "正在生成", "", "",
                        1, 2, 0, 1234, true, State.RUNNING), null);

                store.remove("running");
                store.remove("queued");
                List<Row> live = store.list(0);
                check(store.list(3, "owner").size() == 1 && store.list(3, "other").isEmpty(), "edit session isolation");
                check(live.size() == 2 && live.get(0).state == State.QUEUED
                        && live.get(1).state == State.RUNNING, "cannot remove live jobs");
                List<Row> mixed = store.list(2);
                check(mixed.size() == 4 && mixed.get(0).state == State.CANCELLED
                        && mixed.get(1).state == State.FAILED && mixed.get(2).id.equals("queued")
                        && mixed.get(3).id.equals("running"), "only apply history limit to finished jobs");
                check(store.list(10).size() == 6 && store.result("running") == null, "updates replace by ID");
            }
            try (GenerationStore store = new GenerationStore(context, name)) {
                store.interruptActive(50);
                store.interruptActive(100);
                List<Row> all = store.list(10);
                check(store.list(0).isEmpty() && all.size() == 6, "interrupted jobs are history");
                Row running = all.get(1);
                check(running.state == State.INTERRUPTED && running.started == 2 && running.ended == 50
                        && running.phase.equals("正在生成") && running.chars == 1234 && !running.problem.isEmpty()
                        && running.revision && running.owner.equals("owner")
                        && running.command.equals("修改音乐侧栏"), "recover last checkpoint once");
                check(all.get(0).state == State.INTERRUPTED && all.get(0).started == 0
                        && all.get(2).state == State.CANCELLED && all.get(3).state == State.FAILED,
                        "only live jobs interrupted");
                check(store.list(1).get(0).id.equals("queued"), "show most recent completion first");
                check(first.equals(store.result("done1")) && second.equals(store.result("done2")),
                        "independent results survive reopen");
                store.remove("done1");
                check(store.result("done1") == null && second.equals(store.result("done2"))
                        && store.list(10).size() == 5, "delete only the selected result");
            }
        } finally {
            context.deleteDatabase(name);
        }
    }
}
