package ime.eevee;

import android.app.usage.UsageEvents;
import android.app.usage.UsageEvents.Event;
import android.app.usage.UsageEventsQuery;
import android.app.usage.UsageStats;
import android.app.usage.UsageStatsManager;
import android.content.Context;
import android.os.Build;
import android.os.UserManager;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.time.Instant;
import java.time.ZoneId;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

/** One local-time window. No event, timestamp or package identifier leaves the accumulator. */
final class SystemToolsUsage {
    private static final int LIMIT=50;
    private static final long DAY_MS=86_400_000L;
    private final long from,until;
    private final Map<String,App> apps=new HashMap<>();
    private App previous;
    private boolean atStart=true;

    SystemToolsUsage(long from,long until) {
        this.from=from;
        this.until=until;
    }

    static long start(long now,int days,ZoneId zone) {
        return Instant.ofEpochMilli(now).atZone(zone).toLocalDate().minusDays(days-1L)
                .atStartOfDay(zone).toInstant().toEpochMilli();
    }

    static JSONObject read(Context c,UsageStatsManager service,int days) throws Exception {
        UserManager user=c.getSystemService(UserManager.class);
        if (user!=null && !user.isUserUnlocked()) throw new IOException("请先解锁设备");
        long now=System.currentTimeMillis(),begin=start(now,days,ZoneId.systemDefault());
        SystemToolsUsage totals=new SystemToolsUsage(begin,now);
        if (begin==now) return totals.result(days);
        for (LocalOpen.App app:LocalOpen.launchers(c)) totals.launcher(app.component.getPackageName(),app.label);

        // A single daily query avoids counting the same expanded bucket on consecutive days.
        List<UsageStats> daily=service.queryUsageStats(UsageStatsManager.INTERVAL_DAILY,begin,now);
        if (daily!=null) for (UsageStats stat:daily)
            totals.bucket(stat.getPackageName(),stat.getFirstTimeStamp(),stat.getLastTimeStamp(),
                    stat.getTotalTimeInForeground());

        // Events can expire sooner than daily aggregates. Bound each parcel and stream it once.
        Event event=new Event();
        for (long part=begin;part<now;part+=DAY_MS) {
            if (Thread.currentThread().isInterrupted()) throw new InterruptedException();
            long end=Math.min(now,part+DAY_MS);
            UsageEvents events=Build.VERSION.SDK_INT>=35
                    ? service.queryEvents(new UsageEventsQuery.Builder(part,end).setEventTypes(
                            Event.ACTIVITY_RESUMED,Event.ACTIVITY_PAUSED,Event.DEVICE_SHUTDOWN,
                            Event.DEVICE_STARTUP,Event.SCREEN_NON_INTERACTIVE).build())
                    : service.queryEvents(part,end);
            if (events==null) continue;
            while (events.getNextEvent(event)) {
                if (Thread.currentThread().isInterrupted()) throw new InterruptedException();
                totals.event(event.getPackageName(),event.getEventType(),event.getTimeStamp());
            }
        }
        return totals.result(days);
    }

    void launcher(String pkg,String label) {
        if (label.equals(pkg) || label.isEmpty()) label="未命名应用";
        if (label.codePointCount(0,label.length())>64) label=label.substring(0,label.offsetByCodePoints(0,64));
        apps.putIfAbsent(pkg,new App(label));
    }

    void bucket(String pkg,long first,long last,long foreground) {
        App app=apps.get(pkg);
        // A daily interval can start before local midnight. Never prorate its usage.
        if (app==null || first<from || last>until || first>=last || foreground<=0 || foreground>last-first) return;
        app.coveredFrom=Math.min(app.coveredFrom,first);
        app.coveredUntil=Math.max(app.coveredUntil,last);
        app.duration+=foreground;
    }

    void event(String pkg,int type,long time) {
        if (time<from || time>=until) return;
        if (type==Event.DEVICE_SHUTDOWN || type==Event.SCREEN_NON_INTERACTIVE || type==Event.DEVICE_STARTUP) {
            for (App app:apps.values()) {
                if (type==Event.DEVICE_STARTUP) app.active=-1; // Unmatched session before a restart.
                else app.pause(time);
            }
            previous=null;
            atStart=false;
            return;
        }
        App app=apps.get(pkg);
        if (type==Event.ACTIVITY_RESUMED) {
            if (app!=null && app.active<0) {
                // Moving between activities in one package usually emits a fast pause/resume pair.
                if (app!=previous || time-app.paused>1000) app.opens++;
                app.active=time;
            }
            previous=app;
        } else if (type==Event.ACTIVITY_PAUSED) {
            if (app!=null) {
                // An activity already foreground at midnight has no resume in this window.
                if (atStart && time-from<DAY_MS) app.active=from;
                app.pause(time);
            }
        } else return;
        atStart=false;
    }

    private static final class App {
        final String label;
        long duration,coveredFrom=Long.MAX_VALUE,coveredUntil;
        long active=-1,paused;
        int opens;

        App(String label) { this.label=label; }

        void pause(long time) {
            if (active<0) return;
            // Only fill the edges outside the complete daily aggregates, including a live tail.
            long covered=Math.max(0,Math.min(time,coveredUntil)-Math.max(active,coveredFrom));
            duration+=Math.max(0,time-active-covered);
            paused=time;
            active=-1;
        }
    }

    JSONObject result(int days) throws JSONException {
        List<App> ranked=new ArrayList<>();
        for (App app:apps.values()) {
            app.pause(until);
            if (app.duration>0 || app.opens>0) ranked.add(app);
        }
        ranked.sort(Comparator.comparingLong((App a)->a.duration).reversed().thenComparing(a->a.label));
        JSONArray rows=new JSONArray();
        for (App app:ranked) {
            if (rows.length()==LIMIT) break;
            rows.put(new JSONObject().put("label",app.label).put("foregroundMs",Math.min(until-from,app.duration))
                    .put("opens",app.opens));
        }
        return new JSONObject().put("days",days).put("apps",rows).put("truncated",ranked.size()>LIMIT);
    }
}
