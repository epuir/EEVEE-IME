package ime.eevee;

import android.Manifest;
import android.app.*;
import android.content.*;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.os.*;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONObject;
import java.io.IOException;
import java.util.*;

/** All job state transitions happen on the main looper. Only scripts run off-process. */
public final class AutomationService extends Service {
    private static final int NOTICE=68001;
    private static final String RUN="automation_runtime",ALERTS="automation_notes",STOP="ime.eevee.STOP_AUTOMATIONS";
    private static AutomationService current;
    private static final Set<String> launching=new HashSet<>();
    private final LinkedHashMap<String,Job> jobs=new LinkedHashMap<>();
    private final LinkedHashSet<Job> ready=new LinkedHashSet<>();
    private final Handler main=new Handler(Looper.getMainLooper());
    private AutomationWorker.Client worker;
    private AutomationEvents events;
    private NotificationManager notifications;
    private MusicLink player;
    private boolean busy,foreground,monitoringWifi;
    private final Map<String,Long> writes=new HashMap<>();

    private static SharedPreferences store(Context c) { return c.getSharedPreferences("automation_states",MODE_PRIVATE); }

    private record Input(String type,Object value) {}
    private static final class Job {
        final String id,source,title;
        final AutomationSpec spec;
        final ArrayDeque<Input> pending=new ArrayDeque<>();
        final ArrayDeque<String> log=new ArrayDeque<>();
        SpeechEngine.Session speech;
        boolean paused,tile;
        long due;
        int epoch,hits,errors;
        String hint="",last="等待事件";
        JSONObject state;
        Job(Context context,String id,String html) throws Exception {
            this.id=id;source=html;title=CodeBook.title(html);
            spec=AutomationSpec.parse(html);
            state=new JSONObject(store(context).getString(id,"{}"));
            resetClock();
        }
        void resetClock(){due=SystemClock.elapsedRealtime()+spec.seconds*1000L;}
        void clear(){
            epoch++;pending.clear();
            if(speech!=null){speech.close();speech=null;}
        }
        void record(String message) {
            last=message;
            if (log.size()==12) log.removeLast();
            log.addFirst(android.text.format.DateFormat.format("HH:mm:ss",System.currentTimeMillis())+"  "+message);
        }
    }

    static void start(Context c,String id) {
        if (id==null || running(id) || !launching.add(id)) return;
        try { c.startForegroundService(new Intent(c,AutomationService.class).putExtra("id",id)); }
        catch (RuntimeException unavailable) {
            launching.remove(id);
            Toast.makeText(c,"请从伊布前台重新开启自动化",Toast.LENGTH_LONG).show();
        }
    }
    static List<String> ids(){return current==null?Collections.emptyList():new ArrayList<>(current.jobs.keySet());}
    private static Job job(String id){return current==null?null:current.jobs.get(id);}
    static boolean running(String id){return job(id)!=null;}
    static boolean paused(String id){Job j=job(id);return j!=null && j.paused;}
    static boolean tileActive(String id){Job j=job(id);return j!=null && !j.paused && j.tile;}
    static String tileText(String id){Job j=job(id);return j==null?"":j.hint;}
    static String log(String id){
        Job j=job(id);
        return j==null?"未运行":j.log.isEmpty()?"已开启，等待触发":String.join("\n",j.log);
    }
    static String summary(String id){
        Job j=job(id);
        return j==null?"":j.paused?"自动化已暂停":j.errors>0?"自动化 · 请查看日志":"自动化运行中";
    }
    static JSONObject status(Context c,String id) throws org.json.JSONException {
        Job j=job(id);
        return new JSONObject().put("saved",id!=null).put("running",j!=null).put("paused",paused(id))
                .put("hits",j==null?0:j.hits).put("last",j==null?"":j.last)
                .put("state",j!=null?j.state:id==null?new JSONObject():new JSONObject(store(c).getString(id,"{}")));
    }
    static boolean triggerTile(Context c,String id,int slot){return signal(id,"tile",slot);}
    static boolean signal(String id,String type,Object value) {
        Job j=job(id);
        return j!=null && current.offer(j,type,value);
    }
    static void pause(String id,boolean pause) {
        Job j=job(id);
        if (j==null || j.paused==pause) return;
        j.paused=pause;j.clear();j.resetClock();j.errors=0;
        j.record(pause?"已暂停":"已继续");
        current.sync();
    }
    static void stop(String id){
        launching.remove(id);
        if (current==null) return;
        Job j=current.jobs.remove(id);
        if (j==null) return;
        j.clear();current.ready.remove(j);
        current.notifications.cancel(id,NOTICE+1);
        try { EeveeRuntime.automation(id,"automation",status(current,id)); }catch(org.json.JSONException ignored){}
        current.sync();
    }
    static void stopAdjustments(Context context) {
        for (String id:ids()) if (job(id).spec.adjusts()) stop(id);
        for (String id:new ArrayList<>(launching)) {
            try { if (AutomationSpec.parse(CodeBook.load(context,id)).adjusts()) launching.remove(id); }
            catch(IOException ignored) { launching.remove(id); }
        }
    }
    static void forget(Context c,String id){
        stop(id);
        store(c).edit().remove(id).apply();
    }
    static boolean permitted(Context c){
        NotificationManager manager=c.getSystemService(NotificationManager.class);
        NotificationChannel channel=manager.getNotificationChannel(RUN);
        return manager.areNotificationsEnabled() && (channel==null || channel.getImportance()!=NotificationManager.IMPORTANCE_NONE);
    }

    @Override public IBinder onBind(Intent intent){return null;}
    @Override public void onCreate(){
        super.onCreate();
        current=this;
        worker=new AutomationWorker.Client(this);
        events=new AutomationEvents(this,type->{for(Job j:new ArrayList<>(jobs.values()))
            offer(j,type.equals("network") && j.spec.events.contains("wifi")?"wifi":type,null);});
        notifications=getSystemService(NotificationManager.class);
        NotificationChannel run=new NotificationChannel(RUN,"自动化运行状态",NotificationManager.IMPORTANCE_LOW);
        run.setShowBadge(false);notifications.createNotificationChannel(run);
        notifications.createNotificationChannel(new NotificationChannel(ALERTS,"作品事件提醒",NotificationManager.IMPORTANCE_DEFAULT));
    }
    @Override public int onStartCommand(Intent intent,int flags,int startId){
        String id=intent==null?null:intent.getStringExtra("id");
        if (intent!=null && STOP.equals(intent.getAction())) {
            launching.clear();
            for (String key:ids()) stop(key);
            if(jobs.isEmpty()) stopSelf(startId);
            return START_NOT_STICKY;
        }
        try {
            if (id!=null && launching.remove(id) && !jobs.containsKey(id)) {
                String source=CodeBook.load(this,id);
                if (!permitted(this)) throw new IOException("请先允许伊布通知并开启自动化运行状态");
                if (!EeveeRuntime.uses(source)) throw new IOException("请先保存 Runtime 自动化作品");
                Job j=new Job(this,id,source);
                jobs.put(id,j);
                sync();
                offer(j,"start",null);
            }
        } catch (Exception unavailable) {
            jobs.remove(id);
            Toast.makeText(this,unavailable instanceof IOException ? unavailable.getMessage():"系统未允许启动后台任务",Toast.LENGTH_LONG).show();
        }
        if (jobs.isEmpty()) stopSelf(startId);
        return START_NOT_STICKY;
    }

    private void sync(){
        main.removeCallbacks(clock);
        Set<String> subscriptions=new HashSet<>();
        boolean media=false;
        int active=0;
        for (Job j:jobs.values()) if(!j.paused){
            subscriptions.addAll(j.spec.events);
            media|=j.spec.actions.contains("media");active++;
        }
        boolean withWifi=subscriptions.contains("wifi")
                && checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)==PackageManager.PERMISSION_GRANTED;
        if (jobs.isEmpty()) {
            stopForeground(STOP_FOREGROUND_REMOVE);
            foreground=monitoringWifi=false;
            if (launching.isEmpty()) stopSelf();
        } else {
            Intent open=new Intent(this,TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK|Intent.FLAG_ACTIVITY_CLEAR_TOP);
            PendingIntent manage=PendingIntent.getActivity(this,NOTICE,open,PendingIntent.FLAG_IMMUTABLE);
            PendingIntent stop=PendingIntent.getService(this,NOTICE,new Intent(this,AutomationService.class).setAction(STOP),PendingIntent.FLAG_IMMUTABLE);
            Notification note=new Notification.Builder(this,RUN).setSmallIcon(R.drawable.effect_notice)
                    .setContentTitle("伊布自动化 · "+active+" 项运行中")
                    .setContentText((jobs.size()>active?(jobs.size()-active)+" 项已暂停 · ":"")+(withWifi?"监听 Wi-Fi 名称 · ":"")+"点按管理任务")
                    .setContentIntent(manage).setOnlyAlertOnce(true).setOngoing(true).setVisibility(Notification.VISIBILITY_SECRET)
                    .addAction(new Notification.Action.Builder(null,"停止这些任务",stop).build()).build();
            if (foreground && monitoringWifi==withWifi) notifications.notify(NOTICE,note);
            else if(Build.VERSION.SDK_INT>=29) {
                int type=Build.VERSION.SDK_INT>=34?ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE:0;
                // Only use while-in-use location for an explicit, visible SSID subscription.
                if(withWifi) {
                    try { startForeground(NOTICE,note,type|ServiceInfo.FOREGROUND_SERVICE_TYPE_LOCATION); }
                    catch(SecurityException denied) {
                        withWifi=false;
                        startForeground(NOTICE,note,type);
                    }
                } else startForeground(NOTICE,note,type);
            } else startForeground(NOTICE,note);
            monitoringWifi=withWifi;
            foreground=true;
        }
        events.update(subscriptions);
        for(Job j:jobs.values()) try { EeveeRuntime.automation(j.id,"automation",status(this,j.id)); }
        catch(org.json.JSONException ignored){ }
        if(media && player==null){player=new MusicLink(this,ignored->{});player.start();}
        if(!media && player!=null){player.stop();player=null;}
        schedule();
        WorkTiles.refresh(this);
        RuntimeTasks.changed();
    }

    private final Runnable clock=()->{
        long now=SystemClock.elapsedRealtime();
        for(Job j:new ArrayList<>(jobs.values())) if(!j.paused && j.spec.seconds>0 && now>=j.due){
            j.resetClock();offer(j,"interval",null);
        }
        schedule();
    };
    private void schedule(){
        main.removeCallbacks(clock);
        long next=Long.MAX_VALUE;
        for(Job j:jobs.values()) if(!j.paused && j.spec.seconds>0) next=Math.min(next,j.due);
        if(next!=Long.MAX_VALUE) main.postDelayed(clock,Math.max(10,next-SystemClock.elapsedRealtime()));
    }
    private boolean offer(Job job,String type,Object value) {
        if(job.paused || !job.spec.events.contains(type) || jobs.get(job.id)!=job) return false;
        if (!type.equals("tile") && !type.equals("manual") && !type.equals("message"))
            job.pending.removeIf(event->type.equals(event.type));
        if(job.pending.size()>=10)return false;
        job.pending.addLast(new Input(type,value));
        ready.add(job);
        if (!busy)main.post(pump);
        return true;
    }

    // Round-robin dispatch. A chatty sensor cannot monopolize the worker.
    private final Runnable pump=this::dispatch;
    private void dispatch(){
        if(busy || current!=this || ready.isEmpty())return;
        Iterator<Job> it=ready.iterator();
        Job job=it.next();it.remove();
        Input input=job.pending.pollFirst();
        if(!job.pending.isEmpty())ready.add(job);
        if(input==null || job.paused || job!=jobs.get(job.id)){main.post(pump);return;}
        int epoch=job.epoch;
        try {
            if(!permitted(this) || !job.source.equals(CodeBook.load(this,job.id))) {
                stop(job.id);main.post(pump);return;
            }
            JSONObject event=events.snapshot(job.spec,input.type,input.value);
            busy=true;
            worker.execute(job.spec.program(event,job.state),(value,error)->{
                busy=false;
                if (current!=this) return;
                if (job==jobs.get(job.id) && epoch==job.epoch && !job.paused) {
                    try {
                        if(error!=null)throw new IOException(error);
                        JSONObject response=AutomationSpec.decode(value);
                        JSONArray actions=job.spec.validate(response);
                        for(int i=0;i<actions.length();i++)perform(job,actions.getJSONArray(i));
                        JSONObject next=response.getJSONObject("state");
                        if(!next.toString().equals(job.state.toString()))
                            store(this).edit().putString(job.id,next.toString()).apply();
                        boolean refresh=job.errors>0 || job.hits==0;
                        job.state=next;job.hits++;job.errors=0;
                        job.record(describe(input.type)+" · "+(actions.length()==0?"已检查条件":actions.length()+" 个动作"));
                        EeveeRuntime.automation(job.id,"automation",status(this,job.id));
                        if(refresh)changedSoon();
                    } catch(Exception e){failed(job,e);}
                }
                main.post(pump);
            });
        } catch(Exception e){busy=false;failed(job,e);main.post(pump);}
    }
    private final Runnable changed=RuntimeTasks::changed;
    private void changedSoon(){main.removeCallbacks(changed);main.postDelayed(changed,600);}
    private static String describe(String type){
        return switch(type) {
            case "start" -> "启动"; case "tile" -> "磁贴"; case "manual" -> "手动";
            case "message" -> "作品消息"; case "interval","minute" -> "定时";
            case "screen" -> "屏幕"; case "battery" -> "电量"; case "power" -> "电源";
            case "network","wifi" -> "网络"; case "shake" -> "摇动"; default -> "环境光";
        };
    }
    private void failed(Job job,Exception e){
        job.errors++;
        String reason=e instanceof IOException || e instanceof IllegalArgumentException?e.getMessage():"请检查自动化代码、授权或参数";
        job.record("未完成 · "+reason);
        if(job.errors>=3){
            job.paused=true;job.clear();
            job.record("连续出错，已暂停");sync();
        }
        try { EeveeRuntime.automation(job.id,"automation",status(this,job.id)); }catch(Exception ignored){}
        changedSoon();
    }

    private void limit(String key,long gap) throws IOException{
        long now=SystemClock.elapsedRealtime();
        if(now-writes.getOrDefault(key,-gap)<gap)throw new IOException("操作太频繁，请稍后重试");
        writes.put(key,now);
    }
    private void perform(Job j,JSONArray call)throws Exception{
        String op=call.getString(0);
        switch(op){
            case "emit" -> EeveeRuntime.automation(j.id,"automationData",call.get(1));
            case "tile" -> {
                j.tile=call.getBoolean(1);j.hint=call.getString(2);
                WorkTiles.refresh(this);
            }
            case "speak" -> {
                if(SynthBus.level(this)<=0){
                    j.record("已静音，跳过语音");break;
                }
                limit("speech:"+j.id,3000);
                if(j.speech==null)j.speech=new SpeechEngine.Session(this,s->{
                    if("error".equals(s.optString("state"))){
                        j.record(s.optString("error"));
                        changedSoon();
                    }
                });
                j.speech.speak(new SpeechSpec(call.opt(1),call.opt(2),true));
            }
            case "notify" -> {
                limit("note:"+j.id,2000);
                Intent intent=CodeRunActivity.intent(this,j.id);
                notifications.notify(j.id,NOTICE+1,new Notification.Builder(this,ALERTS)
                        .setSmallIcon(R.drawable.effect_notice).setContentTitle("伊布 · "+j.title)
                        .setContentText(call.getString(1)).setVisibility(Notification.VISIBILITY_SECRET)
                        .setContentIntent(PendingIntent.getActivity(this,NOTICE+1,intent,PendingIntent.FLAG_IMMUTABLE))
                        .setAutoCancel(true).build());
            }
            case "vibrate" -> {
                limit(op,1000);
                Vibrator motor=ScenePorts.motor(this);
                if(motor==null) throw new IOException("没有可用的振动器");
                motor.vibrate(VibrationEffect.createOneShot(call.getInt(1),VibrationEffect.DEFAULT_AMPLITUDE));
            }
            case "filter" -> {
                if(TaskSession.filters==null || TaskSession.filters.hasTone()) throw new IOException("请先运行普通全局滤镜");
                limit(op,800);TaskSession.filters(TaskSession.filters,!call.getBoolean(1));
            }
            case "effect" -> {
                if(TaskSession.effect==null)throw new IOException("请先运行一个特效");
                limit(op,800);TaskSession.pause(this,!call.getBoolean(1));
            }
            case "media" -> {
                if (player==null) throw new IOException("未连接播放器");
                limit(op,600);
                player.control(call.getString(1),0);
            }
            default -> {
                boolean restore=op.equals("restore");
                if(restore)op=call.getString(1);
                limit(op,op.equals("dnd")?1500:400);
                JSONObject a=new JSONObject().put("action",restore?"restore":"set");
                if(!restore)a.put(op.equals("dnd")?"enabled":"percent",call.get(1));
                SystemAdjust.apply(this,op,a);
            }
        }
    }
    @Override public void onDestroy(){
        main.removeCallbacksAndMessages(null);
        if(player!=null)player.stop();
        worker.close();events.close();
        for(Job j:jobs.values()){j.clear();notifications.cancel(j.id,NOTICE+1);}
        jobs.clear();ready.clear();
        if(current==this)current=null;
        WorkTiles.refresh(this);RuntimeTasks.changed();
        super.onDestroy();
    }
}
