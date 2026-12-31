package ime.eevee;

import android.app.usage.UsageEvents.Event;
import android.content.Context;
import android.content.Intent;
import android.provider.AlarmClock;

import org.json.JSONArray;
import org.json.JSONObject;

import java.time.LocalDate;
import java.time.ZoneId;

/** Does not start a clock, emit infrared, or change system access. */
final class SystemToolsChecks {
    private static void check(boolean ok,String reason) {
        if (!ok) throw new AssertionError("system tools: "+reason);
    }

    private static void rejects(Runnable invalid) {
        try { invalid.run(); throw new AssertionError("invalid argument accepted"); }
        catch (IllegalArgumentException expected) { }
    }

    static void run(Context c) throws Exception {
        for (String op:new String[]{"usage","alarm","infrared"}) {
            JSONObject s=SystemTools.status(c,op);
            check(s.get("supported") instanceof Boolean && s.get("granted") instanceof Boolean,"status "+op);
        }
        Intent alarm=SystemTools.clockIntent(new JSONObject().put("action","alarm").put("hour",0)
                .put("minute",5).put("label"," 喝水 ").put("skipUi",true));
        check(AlarmClock.ACTION_SET_ALARM.equals(alarm.getAction()) &&
                !alarm.getBooleanExtra(AlarmClock.EXTRA_SKIP_UI,true) &&
                SystemTools.alarmSummary(alarm).contains("00:05") &&
                "喝水".equals(alarm.getStringExtra(AlarmClock.EXTRA_MESSAGE)),"alarm preview");
        Intent timer=SystemTools.clockIntent(new JSONObject().put("action","timer").put("seconds",86400));
        check(AlarmClock.ACTION_SET_TIMER.equals(timer.getAction()) &&
                !timer.getBooleanExtra(AlarmClock.EXTRA_SKIP_UI,true) &&
                timer.getIntExtra(AlarmClock.EXTRA_LENGTH,0)==86400,"timer");
        for (String bad:new String[]{"{action:'alarm',hour:24,minute:0}","{action:'alarm',hour:1}",
                "{action:'timer',seconds:0}","{action:'timer',seconds:86401}","{action:'timer',seconds:'1'}",
                "{action:'timer',seconds:0.5}","{action:'timer',seconds:1,label:'two\\nlines'}","{action:'dismiss'}"}) {
            JSONObject args=new JSONObject(bad);
            rejects(()->SystemTools.clockIntent(args));
        }
        check(SystemTools.irSummary(new JSONObject("{address:0,command:255}")).contains("255"),"NEC");
        check(SystemTools.irSummary(new JSONObject("{carrierHz:38000,pattern:[560,1690]}"))
                .contains("2250"),"raw pulse total");
        for (String bad:new String[]{"{address:-1,command:0}","{address:0,command:256}","{address:0}",
                "{carrierHz:38000,pattern:[1,0]}","{carrierHz:38000,pattern:[500000,1]}",
                "{carrierHz:38000,pattern:[1,1.2]}","{carrierHz:80000,pattern:[1,2]}",
                "{address:1,command:1,carrierHz:38000,pattern:[1,2]}"}) {
            JSONObject args=new JSONObject(bad);
            rejects(()->SystemTools.irSummary(args));
        }
        usage();
    }

    static void usage() throws Exception {
        check(SystemTools.days(new JSONObject())==1,"today default");
        for (Object bad:new Object[]{0,8,2.5,"7",4294967297L}) {
            JSONObject args=new JSONObject().put("days",bad);
            rejects(()->SystemTools.days(args));
        }
        ZoneId zone=ZoneId.of("America/New_York");
        long now=LocalDate.of(2025,3,10).atStartOfDay(zone).toInstant().toEpochMilli();
        check(now-SystemToolsUsage.start(now,2,zone)==23*3600000L,"local midnight across DST");
        SystemToolsUsage totals=new SystemToolsUsage(1000,11000);
        totals.launcher("pkg","应用");
        totals.launcher("pkg","重复入口");
        totals.bucket("gone",1000,8000,5000);
        totals.bucket("pkg",0,4000,3200);
        totals.bucket("pkg",4000,7000,2000);
        totals.bucket("pkg",7000,9000,1200);
        totals.event("gone",Event.ACTIVITY_RESUMED,900);
        totals.event("pkg",Event.ACTIVITY_PAUSED,2000);
        totals.event("pkg",Event.ACTIVITY_RESUMED,3000);
        totals.event("pkg",Event.ACTIVITY_PAUSED,5200);
        totals.event("pkg",Event.ACTIVITY_RESUMED,5250);
        totals.event("pkg",Event.ACTIVITY_PAUSED,8000);
        totals.event("pkg",Event.ACTIVITY_RESUMED,10000);
        totals.event("gone",Event.ACTIVITY_RESUMED,10500);
        JSONArray rows=totals.result(1).getJSONArray("apps");
        JSONObject item=rows.getJSONObject(0);
        check(rows.length()==1 && item.length()==3 && item.getString("label").equals("应用") &&
                item.getLong("foregroundMs")==6200 && item.getInt("opens")==2,"partial days and sessions");
        SystemToolsUsage many=new SystemToolsUsage(0,1000);
        for (int i=1;i<=51;i++) {
            many.launcher("p"+i,"应用"+i);
            many.bucket("p"+i,0,1000,i);
        }
        JSONObject limited=many.result(1);
        check(limited.getBoolean("truncated") && limited.getJSONArray("apps").length()==50 &&
                limited.getJSONArray("apps").getJSONObject(0).getLong("foregroundMs")==51,"top 50");
    }

    static void device(Context c) throws Exception {
        check(SystemTools.status(c,"usage").getBoolean("granted"),"usage access required");
        JSONObject result=SystemTools.usage(c,new JSONObject().put("days",7));
        JSONArray rows=result.getJSONArray("apps");
        check(result.getInt("days")==7 && rows.length()<=50,"device scope");
        long previous=Long.MAX_VALUE;
        for (int i=0;i<rows.length();i++) {
            JSONObject row=rows.getJSONObject(i);
            long duration=row.getLong("foregroundMs");
            check(row.length()==3 && !row.getString("label").isEmpty() && duration>=0 &&
                    duration<=previous && row.getInt("opens")>=0,"aggregate only");
            previous=duration;
        }
    }
}
