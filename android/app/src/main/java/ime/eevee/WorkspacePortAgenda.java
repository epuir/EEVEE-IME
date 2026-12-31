package ime.eevee;

import android.Manifest;
import android.content.ContentResolver;
import android.content.ContentUris;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.database.ContentObserver;
import android.database.Cursor;
import android.net.Uri;
import android.os.CancellationSignal;
import android.os.Handler;
import android.os.Looper;
import android.provider.CalendarContract;
import android.provider.CalendarContract.Instances;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.concurrent.TimeUnit;

/** Foreground-only calendar window. No notes, attendees, locations or account identifiers. */
final class WorkspacePortAgenda {
    private static final String[] FIELDS={Instances.TITLE,Instances.BEGIN,Instances.END,Instances.ALL_DAY};
    private final Context app;
    private final DeviceChannel.Events events;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final int days;
    private CancellationSignal refresh;
    private boolean active;
    private final Runnable update=this::changed;
    private final ContentObserver observer=new ContentObserver(main) {
        @Override public void onChange(boolean selfChange) {
            if (!active) return;
            main.removeCallbacks(update);
            main.postDelayed(update,400);
        }
    };

    WorkspacePortAgenda(Context context,int days,DeviceChannel.Events events) {
        this.app=context.getApplicationContext();
        this.days=days;
        this.events=events;
    }

    boolean granted() {
        return app.checkSelfPermission(Manifest.permission.READ_CALENDAR)==PackageManager.PERMISSION_GRANTED;
    }

    static int window(JSONObject args,int fallback) {
        int value=args.optInt("days",fallback);
        if (value<1 || value>30) throw new IllegalArgumentException("请指定 1 至 30 天的日程");
        return value;
    }

    static Intent editor(JSONObject args) {
        String title=RuntimeTools.text(args,"title").trim();
        long start=args.optLong("start",-1),end=args.optLong("end",-1);
        if (title.isEmpty() || title.length()>200 || title.matches("(?s).*[\\p{Cc}\\p{Cf}].*")
                || start<0 || end<=start || end-start>TimeUnit.DAYS.toMillis(365))
            throw new IllegalArgumentException("请检查日程名称和起止时间（毫秒）");
        return new Intent(Intent.ACTION_INSERT,CalendarContract.Events.CONTENT_URI)
                .putExtra(CalendarContract.Events.TITLE,title)
                .putExtra(CalendarContract.EXTRA_EVENT_BEGIN_TIME,start)
                .putExtra(CalendarContract.EXTRA_EVENT_END_TIME,end);
    }

    int range(JSONObject args) {
        int requested=window(args,days);
        if (requested>days) throw new IllegalArgumentException("超过已授权天数，请重新选择日程范围");
        return requested;
    }

    JSONObject query(int range,CancellationSignal signal) throws IOException,JSONException {
        return read(app.getContentResolver(),range,signal);
    }

    static JSONObject read(ContentResolver resolver,int range,CancellationSignal signal) throws IOException,JSONException {
        long from=System.currentTimeMillis();
        Uri.Builder uri=Instances.CONTENT_URI.buildUpon();
        ContentUris.appendId(uri,from);
        ContentUris.appendId(uri,from+TimeUnit.DAYS.toMillis(range));
        JSONArray items=new JSONArray();
        try (Cursor cursor=resolver.query(uri.build(),FIELDS,
                Instances.VISIBLE+"=1 AND ("+Instances.STATUS+" IS NULL OR "+Instances.STATUS+"<>?)",
                new String[]{String.valueOf(Instances.STATUS_CANCELED)},Instances.BEGIN+" ASC",signal)) {
            if (cursor==null) throw new IOException();
            while (items.length()<100 && cursor.moveToNext()) {
                signal.throwIfCanceled();
                String title=cursor.getString(0);
                if (title==null) title="";
                if (title.length()>256) title=title.substring(0,256);
                items.put(new JSONObject().put("title",title).put("start",cursor.getLong(1))
                        .put("end",cursor.getLong(2)).put("allDay",cursor.getInt(3)!=0));
            }
        }
        return new JSONObject().put("days",range).put("items",items);
    }

    void start(JSONObject initial) {
        if (active || !granted()) return;
        app.getContentResolver().registerContentObserver(CalendarContract.CONTENT_URI,true,observer);
        active=true;
        if (initial!=null) schedule(initial);
        else changed();
    }

    private void changed() {
        if (!active) return;
        if (!granted()) {stop();return;}
        events.emit("calendar",message("changed"));
        if (refresh!=null) refresh.cancel();
        CancellationSignal signal=refresh=new CancellationSignal();
        new Thread(()->{
            try {
                JSONObject latest=query(days,signal);
                main.post(()->{
                    if (active && signal==refresh) {refresh=null;schedule(latest);}
                });
            } catch (Exception failed) {
                main.post(()->{
                    if (active && signal==refresh) {
                        refresh=null;
                        stop();
                        events.emit("calendar",message("unavailable"));
                    }
                });
            }
        },"eevee-agenda-refresh").start();
    }

    private static JSONObject message(String action) {
        try {return new JSONObject().put("action",action);}
        catch (JSONException impossible) {throw new AssertionError(impossible);}
    }

    private final Object reminders=new Object();
    private void schedule(JSONObject snapshot) {
        main.removeCallbacksAndMessages(reminders);
        JSONArray items=snapshot.optJSONArray("items");
        long now=System.currentTimeMillis();
        for (int i=0;i<items.length();i++) {
            JSONObject event=items.optJSONObject(i);
            long when=event.optLong("start");
            if (when<=now) continue;
            main.postAtTime(()->{
                if (!active || !granted()) return;
                long late=System.currentTimeMillis()-when;
                if (late<0 || late>60000) {changed();return;}
                try {events.emit("calendar",new JSONObject(event.toString()).put("action","start"));}
                catch (JSONException ignored) { }
            },reminders,android.os.SystemClock.uptimeMillis()+when-now);
        }
    }

    void stop() {
        if (active) {
            active=false;
            try {app.getContentResolver().unregisterContentObserver(observer);}
            catch (RuntimeException ignored) { }
        }
        if (refresh!=null) refresh.cancel();
        refresh=null;
        main.removeCallbacksAndMessages(null);
    }
}
