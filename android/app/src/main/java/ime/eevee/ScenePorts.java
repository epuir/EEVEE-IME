package ime.eevee;

import android.app.KeyguardManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.res.Configuration;
import android.os.BatteryManager;
import android.os.Build;
import android.os.PowerManager;
import android.os.SystemClock;
import android.os.VibrationEffect;
import android.os.Vibrator;
import android.os.VibratorManager;
import android.view.View;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Set;
import java.util.WeakHashMap;

/** Main thread only. Visible surfaces of the same saved work may opt into its approved signals. */
final class ScenePorts implements DeviceChannel {
    private static final Set<ScenePorts> LIVE=Collections.newSetFromMap(new WeakHashMap<>());
    private final Context app;
    private final CodeRunActivity page;
    private final CodeView view;
    private final String id;
    private final Events events;
    private final SceneGrant grant;
    private final MusicLink music;
    private boolean watching,registered,media,notices,haptics,closed,paused;
    private static long nextPulse;
    // Only the most recent pulse can be stopped by its owner. Never retain an Activity here.
    private static long pulsing,sequence;
    private final long owner=++sequence;
    private long lastNotice;
    private final BroadcastReceiver receiver=new BroadcastReceiver() {
        @Override public void onReceive(Context c,Intent intent) {
            if (!watching || !usable()) return;
            try { events.emit("system",snapshot(app,intent.getAction())); }
            catch (JSONException | RuntimeException ignored) { }
        }
    };

    ScenePorts(Context app,CodeRunActivity page,CodeView view,String id,Events events) {
        this.app=app;
        this.page=page;
        this.id=id;
        this.view=view;
        this.events=events;
        grant=new SceneGrant(app,page,id,this::changed);
        music=new MusicLink(app,this::playback);
        LIVE.add(this);
    }

    private boolean usable() {
        if (closed || paused || !view.isShown() || view.getWindowVisibility()!=View.VISIBLE) return false;
        return app.getSystemService(PowerManager.class).isInteractive()
                && !app.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    private void changed() {
        for (ScenePorts p:new ArrayList<>(LIVE)) if (p==this || id!=null && id.equals(p.id)) {
            if (!p.grant.allowed("media")) {
                if (p.media) p.events.emit("media",DeviceHub.state("disconnected"));
                p.media=false;
                p.music.stop();
            }
            if (!p.grant.allowed("notifications")) {
                if (p.notices) p.events.emit("notifications",DeviceHub.state("disconnected"));
                p.notices=false;
            }
            if (!p.grant.allowed("haptics")) {
                p.haptics=false;
                p.silence();
            }
            if (p!=this) p.events.emit("devices",DeviceHub.state("changed"));
        }
    }
    private void playback(JSONObject data) {
        if (!media || !usable() || !grant.allowed("media")) return;
        if (!grant.access() || "disconnected".equals(data.optString("event"))) {
            media=false;
            music.stop();
            events.emit("media",DeviceHub.state("disconnected"));
            return;
        }
        try { events.emit("media",data.put("control",grant.allowed("transport"))); }
        catch (JSONException ignored) { }
    }

    static void notice(String name,boolean posted) {
        long now=SystemClock.elapsedRealtime();
        for (ScenePorts p:new ArrayList<>(LIVE)) {
            if (!p.notices || !p.grant.allowed("app:"+name) || !p.usable() || now-p.lastNotice<100) continue;
            p.lastNotice=now;
            try {
                p.events.emit("notifications",DeviceHub.state(posted?"posted":"removed").put("package",name));
            } catch (JSONException ignored) { }
        }
    }

    static JSONObject snapshot(Context c,String reason) throws JSONException {
        Intent latest=c.registerReceiver(null,new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        return snapshot(c,reason,latest);
    }
    static int percentage(Intent latest) {
        if(latest==null)return -1;
        int level=latest.getIntExtra(BatteryManager.EXTRA_LEVEL,-1);
        int scale=latest.getIntExtra(BatteryManager.EXTRA_SCALE,100);
        return scale<=0 || level<0 || level>scale?-1:(int)(100L*level/scale);
    }
    static JSONObject snapshot(Context c,String reason,Intent latest) throws JSONException {
        BatteryManager battery=c.getSystemService(BatteryManager.class);
        PowerManager power=c.getSystemService(PowerManager.class);
        int level=percentage(latest);
        if(level<0)level=battery.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY);
        int status=latest==null?-1:latest.getIntExtra(BatteryManager.EXTRA_STATUS,-1);
        boolean charging=status<0?battery.isCharging():status==BatteryManager.BATTERY_STATUS_CHARGING || status==BatteryManager.BATTERY_STATUS_FULL;
        boolean night=(c.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)==Configuration.UI_MODE_NIGHT_YES;
        JSONObject data=DeviceHub.state("change").put("reason",reason).put("time",System.currentTimeMillis())
                .put("battery",level<0||level>100?-1:level).put("charging",charging)
                .put("plugged",latest==null?charging:latest.getIntExtra(BatteryManager.EXTRA_PLUGGED,0)!=0)
                .put("powerSave",power.isPowerSaveMode()).put("dark",night);
        if (Build.VERSION.SDK_INT>=29) data.put("thermal",power.getCurrentThermalStatus());
        return data;
    }
    private void watch(boolean enabled) {
        if (registered==enabled) return;
        if (!enabled) {
            try { app.unregisterReceiver(receiver); } catch (RuntimeException ignored) { }
        } else {
            IntentFilter f=new IntentFilter();
            for (String action:new String[]{Intent.ACTION_BATTERY_CHANGED,Intent.ACTION_POWER_CONNECTED,
                    Intent.ACTION_POWER_DISCONNECTED,Intent.ACTION_TIME_TICK,Intent.ACTION_TIME_CHANGED,
                    Intent.ACTION_TIMEZONE_CHANGED,Intent.ACTION_DATE_CHANGED,Intent.ACTION_CONFIGURATION_CHANGED,
                    PowerManager.ACTION_POWER_SAVE_MODE_CHANGED,Intent.ACTION_USER_PRESENT}) f.addAction(action);
            if (Build.VERSION.SDK_INT>=33) app.registerReceiver(receiver,f,Context.RECEIVER_NOT_EXPORTED);
            else app.registerReceiver(receiver,f);
        }
        registered=enabled;
    }

    @SuppressWarnings("deprecation")
    static Vibrator motor(Context c) {
        Vibrator v;
        if (Build.VERSION.SDK_INT>=31) {
            VibratorManager manager=c.getSystemService(VibratorManager.class);
            v=manager==null?null:manager.getDefaultVibrator();
        } else v=c.getSystemService(Vibrator.class);
        return v!=null && v.hasVibrator()?v:null;
    }

    record Pulse(VibrationEffect effect,int duration) {}
    static Pulse pattern(JSONObject args) throws IOException {
        JSONArray times=args.optJSONArray("timings"), levels=args.optJSONArray("amplitudes");
        if (times==null) {
            int ms=args.optInt("ms",32),level=args.optInt("strength",130);
            if (ms<1 || ms>500 || level<1 || level>255) throw new IOException("振动应为 1–500 毫秒，力度 1–255");
            return new Pulse(VibrationEffect.createOneShot(ms,level),ms);
        }
        if (times.length()<1 || times.length()>48 || levels==null || levels.length()!=times.length())
            throw new IOException("请提供等长的时长和力度数组，最多 48 段");
        long[] durations=new long[times.length()];
        int[] amplitudes=new int[durations.length];
        int total=0,on=0;
        for (int i=0;i<durations.length;i++) {
            int ms=times.optInt(i,-1), level=levels.optInt(i,-1);
            if (ms<1 || ms>2000 || level<0 || level>255) throw new IOException("无效的振动时长或力度");
            durations[i]=ms; amplitudes[i]=level;
            total+=ms;
            if (level>0) on+=ms;
        }
        if (on==0 || on>900 || total>3000) throw new IOException("节奏最多 3 秒，其中振动总长最多 900 毫秒");
        return new Pulse(VibrationEffect.createWaveform(durations,amplitudes,-1),total);
    }

    private void pulse(JSONObject args) throws IOException {
        Vibrator v=motor(app);
        if (v==null) throw new IOException("此设备没有振动马达");
        if (!usable()) throw new IOException("仅在作品可见时振动");
        long now=SystemClock.elapsedRealtime();
        if (now<nextPulse) throw new IOException("振动请求过快");
        Pulse pattern=pattern(args);
        nextPulse=now+Math.max(100,pattern.duration()+50);
        pulsing=owner;
        v.vibrate(pattern.effect());
        view.removeCallbacks(endPulse);
        view.postDelayed(endPulse,pattern.duration()+30);
    }
    private final Runnable endPulse=()->{ if (pulsing==owner) pulsing=0; };
    private void silence() {
        view.removeCallbacks(endPulse);
        if (pulsing!=owner) return;
        pulsing=0;
        Vibrator v=motor(app);
        if (v!=null) v.cancel();
    }

    private JSONObject status(String op) throws JSONException {
        boolean ok=grant.allowed(op) && (op.equals("haptics") || grant.access());
        if (op.equals("media") && ok && media && usable())
            return music.state().put("authorized",true).put("control",grant.allowed("transport"));
        boolean active=switch(op) {
            case "haptics" -> haptics;
            case "notifications" -> notices;
            default -> false;
        };
        JSONObject state=DeviceHub.state("status").put("authorized",ok).put("connected",ok && active && usable());
        if (op.equals("haptics")) {
            Vibrator v=motor(app);
            state.put("available",v!=null).put("amplitude",v!=null && v.hasAmplitudeControl());
        } else if (op.equals("notifications") && ok) {
            JSONArray names=new JSONArray();
            for (String key:grant.values()) if (key.startsWith("app:")) names.put(key.substring(4));
            state.put("packages",names);
        }
        return state;
    }

    private void subscribe(String op,Result reply) {
        try {
            if (op.equals("media")) { media=true; if (usable()) music.start(); }
            if (op.equals("notifications")) notices=true;
            if (op.equals("haptics")) haptics=true;
            reply.finish(status(op),null);
        } catch (RuntimeException|JSONException failed) { reply.finish(null,"当前连接不可用"); }
    }

    @Override public void request(String op,JSONObject args,boolean tapped,Result reply) throws Exception {
        String action=args.optString("action","status");
        if ("system".equals(op)) {
            switch(action) {
                case "watch" -> { watching=true; if (!paused) watch(true); }
                case "stop","disconnect" -> { watching=false;watch(false); }
                case "status" -> {}
                default -> throw new IOException("不支持的系统事件操作");
            }
            reply.finish(snapshot(app,"query"),null);
            return;
        }
        if ("status".equals(action)) { reply.finish(status(op),null);return; }
        if ("disconnect".equals(action)) {
            if (op.equals("media")) { media=false; music.stop(); }
            if (op.equals("notifications")) notices=false;
            if (op.equals("haptics")) { haptics=false; silence(); }
            reply.finish(true,null);
            return;
        }
        if ("stop".equals(action)&&op.equals("haptics")) { silence();reply.finish(true,null);return; }
        boolean need=!grant.allowed(op) || !"haptics".equals(op)&&!grant.access();
        if ("connect".equals(action) || "choose".equals(action)) {
            if (op.equals("haptics") && motor(app)==null) throw new IOException("没有可用的振动马达");
            if (!need && !"choose".equals(action)) { subscribe(op,reply);return; }
            if (!tapped || page==null) throw new IOException("请先在作品主窗口点按连接并授权");
            grant.choose(op,(v,error)->{
                if (error!=null) reply.finish(null,error);
                else subscribe(op,reply);
            });
            return;
        }
        if (need || !usable()) throw new IOException("请在作品主窗口连接并授权");
        if ("haptics".equals(op) && haptics && ("pulse".equals(action)||"pattern".equals(action))) pulse(args);
        else if ("media".equals(op) && media && grant.allowed("transport"))
            music.control(action,args.optLong("position",-1));
        else throw new IOException("请先连接并允许对应的控制操作");
        reply.finish(true,null);
    }
    @Override public boolean picking() { return grant.picking(); }
    @Override public boolean result(int request,int result,Intent data) { return grant.returned(request); }

    void manage(Runnable reset,String extra,String system) {
        StringBuilder granted=new StringBuilder();
        if (grant.allowed("media")) granted.append(grant.allowed("transport")?"音乐信息与播放控制  ":"音乐信息  ");
        if (grant.allowed("notifications")) granted.append("所选应用通知  ");
        if (grant.allowed("haptics")) granted.append("振动  ");
        if (!system.isEmpty()) granted.append(system);
        String summary=granted.length()==0?"尚未授权":granted.toString().trim();
        String active=((media && grant.access() ? "音乐  ":"")+(notices && grant.access() ? "通知  ":"")
                +(haptics?"振动  ":"")+(watching?"系统事件  ":"")+extra).trim();
        new Prompt.Builder(page).setTitle("作品联动授权")
                .setMessage("当前连接\n"+(active.isEmpty()?"暂无":active)+"\n\n作品授权\n"+summary+"\n\n"+grant.duration()+"文件夹、日历与外设按前台会话授权。断开会清除作品的联动选择，保留安卓系统权限。恢复已改的设置请到「终端 → 工具 → 系统控制」。")
                .setNegativeButton("返回",null)
                .setPositiveButton("断开并清除",(d,w)->reset.run()).show();
    }

    void reset() {
        watching=false;
        watch(false);
        grant.revoke();
    }
    void visibility(boolean visible) {
        if (visible && !paused) resume();
        else { music.stop();watch(false);silence(); }
    }
    @Override public void resume() {
        if (closed) return;
        paused=false;
        if (watching) watch(true);
        if (media && grant.access() && grant.allowed("media") && usable()) music.start();
    }
    @Override public void pause() {
        paused=true;
        grant.cancel();
        music.stop();watch(false);silence();
    }
    @Override public void close() {
        closed=true; LIVE.remove(this);
        pause(); grant.close();
    }
}
