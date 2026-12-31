package ime.eevee;

import android.app.Instrumentation;
import android.app.NotificationManager;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;

import java.time.ZoneId;
import java.time.ZonedDateTime;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.FutureTask;

/** Exercise local rules without changing notifications, the clock, or the device's battery. */
final class MiniServiceChecks {
    static void run() {
        MiniAutomation.Edges edges = new MiniAutomation.Edges();
        check(!edges.entered(true), "ignore initial battery snapshot");
        check(!edges.entered(true) && !edges.entered(false), "ignore steady state and exit");
        check(edges.entered(true) && !edges.entered(true), "single threshold crossing");
        check(edges.shaken(.8f, 1), "first shake");
        check(!edges.shaken(1, 5000), "still moving");
        check(!edges.shaken(.01f, 5001) && edges.shaken(.91f, 5002), "second shake");
        check(!edges.shaken(.05f, 5100) && !edges.shaken(.93f, 5200), "debounce");
        ZoneId zone = ZoneId.of("Asia/Shanghai");
        ZonedDateTime now = ZonedDateTime.of(2026, 12, 31, 12, 10, 5, 0, zone);
        ZonedDateTime next = now.withHour(18).withMinute(0).withSecond(0);
        check(MiniAutomation.nextDay(now, 18 * 60, null) == next.toInstant().toEpochMilli(), "today");
        check(MiniAutomation.nextDay(now, 18 * 60, now.toLocalDate()) ==
                next.plusDays(1).toInstant().toEpochMilli(), "no duplicate after clock rollback");
        check(MiniAutomation.nextDay(now, 0, null) == next.plusDays(1).withHour(0).toInstant().toEpochMilli(),
                "midnight rollover");
    }

    private static <T> T onMain(Instrumentation test, Callable<T> op) throws Exception {
        FutureTask<T> task = new FutureTask<>(op);
        test.runOnMainSync(task);
        return task.get();
    }

    private static void await(Instrumentation test, Callable<Boolean> ready, long timeout, String subject) throws Exception {
        long end = SystemClock.uptimeMillis() + timeout;
        while (SystemClock.uptimeMillis() < end) {
            if (onMain(test, ready)) return;
            SystemClock.sleep(100);
        }
        throw new AssertionError("Mini automation timeout: " + subject);
    }

    private static Set<String> alerts(Context c) {
        Set<String> tags = new HashSet<>();
        for (var item : c.getSystemService(NotificationManager.class).getActiveNotifications()) {
            if (item.getTag() != null) tags.add(item.getTag());
        }
        return tags;
    }

    // Disposable device only. Requires notifications enabled. Leave the UI to prove real intervals still fire.
    static void parallel(Instrumentation test) throws Exception {
        Context c = test.getTargetContext();
        check(c.getSystemService(NotificationManager.class).areNotificationsEnabled(), "allow notifications first");
        List<String> before = onMain(test, MiniService::ruleIds);
        List<String> ids = new ArrayList<>();
        var ui = (TerminalActivity)test.startActivitySync(new Intent(c, TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            onMain(test, () -> {
                for (int n = 1; n <= 3; n++) {
                    String source = MiniDesign.EXAMPLES[5].replace("起身走走", "并行测试" + n).replace("1800", "10");
                    String id = MiniStore.create(c, MiniSpec.parse(source));
                    ids.add(id);
                    MiniService.start(ui, id, true);
                }
                MiniService.start(ui, ids.get(0), true);
                return true;
            });
            String first = ids.get(0), second = ids.get(1), paused = ids.get(2);
            await(test, () -> MiniService.ruleIds().containsAll(ids), 5000, "individual starts");
            onMain(test, () -> {
                check(MiniService.ruleIds().size() == before.size() + 3, "ignore duplicate start");
                MiniService.pauseRule(paused, true);
                check(MiniService.rulePaused(paused) && !MiniService.rulePaused(second), "pause one");
                ui.finish();
                return true;
            });
            await(test, () -> {
                Set<String> shown = alerts(c);
                return shown.contains(first) && shown.contains(second);
            }, 16000, "separate reminder notifications");
            onMain(test, () -> {
                check(MiniStore.state(c, first).number("times") == 1 &&
                        MiniStore.state(c, second).number("times") == 1, "independent interval callbacks");
                check(MiniStore.state(c, paused).number("times") == 0 && !alerts(c).contains(paused), "paused job silent");
                MiniStore.delete(c, second);
                check(!MiniService.runningRule(second) && MiniService.runningRule(first), "delete second");
                MiniService.pauseRule(paused, false);
                check(MiniService.runningRule(paused) && !MiniService.rulePaused(paused), "resume");
                MiniService.stopRule(c, paused);
                check(!MiniService.runningRule(paused) && MiniService.runningRule(first), "stop third");
                return true;
            });
            await(test, () -> {
                Set<String> shown = alerts(c);
                return !shown.contains(second) && shown.contains(first);
            }, 3000, "remove only deleted reminder");
        } finally {
            onMain(test, () -> {
                for (String id : ids) MiniStore.delete(c, id);
                if (!ui.isFinishing()) ui.finish();
                return true;
            });
        }
        check(onMain(test, MiniService::ruleIds).equals(before), "restore prior running rules");
    }

    private static void check(boolean valid, String reason) {
        if (!valid) throw new AssertionError("Mini automation: " + reason);
    }
}
