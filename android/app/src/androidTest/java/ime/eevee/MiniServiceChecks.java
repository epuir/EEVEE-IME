package ime.eevee;

import java.time.ZoneId;
import java.time.ZonedDateTime;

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

    private static void check(boolean valid, String reason) {
        if (!valid) throw new AssertionError("Mini automation: " + reason);
    }
}
