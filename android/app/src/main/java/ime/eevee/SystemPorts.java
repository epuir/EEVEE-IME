package ime.eevee;

import android.app.KeyguardManager;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.View;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.Map;
import java.util.Set;
import java.util.WeakHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** DeviceHub owns each instance. Only an actual user tap in the app can raise system UI. */
final class SystemPorts implements DeviceChannel {
    private static final int SETTINGS=7161, CLOCK=7162;
    private static final Set<SystemPorts> LIVE=Collections.newSetFromMap(new WeakHashMap<>());
    private static final ExecutorService IO=Executors.newSingleThreadExecutor();
    private static final Map<String,Long> WRITES=new HashMap<>();
    private final Context app;
    private final CodeRunActivity page;
    private final CodeView view;
    private final String id;
    private final SystemGrants grants;
    private final Events events;
    private final Map<String,Long> queries=new HashMap<>();
    private boolean paused,closed;
    private volatile int generation;
    private int picking;
    private Prompt dialog;
    private Result waiting,worker;
    private Action onReturn;
    private interface Action { void run() throws Exception; }

    SystemPorts(CodeRunActivity page,CodeView view,String id,Events events) {
        this.page=page;
        this.view=view;
        this.id=id;
        this.events=events;
        app=view.getContext().getApplicationContext();
        grants=new SystemGrants(app,id);
        LIVE.add(this);
    }

    static boolean handles(String op) {
        return switch(op) {
            case "volume","brightness","dnd","usage","tiles","alarm","infrared" -> true;
            default -> false;
        };
    }
    static void describe(Context c,boolean main,JSONArray caps) {
        caps.put("volume").put("brightness").put("dnd").put("usage");
        if (!main) return;
        caps.put("tiles").put("alarm");
        if (c.getPackageManager().hasSystemFeature(android.content.pm.PackageManager.FEATURE_CONSUMER_IR))
            caps.put("infrared");
    }
    static void revoked(SystemGrants source,String id,String key) {
        for (SystemPorts p:new ArrayList<>(LIVE)) {
            if (p.grants!=source && (id==null || !id.equals(p.id))) continue;
            p.onReturn=null;
            p.complete(null,"系统授权已撤销");
            p.cancel();
            p.events.emit(key==null?"systemAccess":key.split("[.]")[0],DeviceHub.state("revoked"));
        }
    }
    static void clearPreviewAdjustments() {
        for (SystemPorts p:new ArrayList<>(LIVE)) if (p.id==null)
            for (String key:SystemGrants.KEYS) if (!"usage".equals(key) && p.grants.allowed(key))
                p.grants.revoke(key);
    }

    private boolean visible() {
        return !paused && !closed && view.isShown() && view.getWindowVisibility()==View.VISIBLE
                && app.getSystemService(PowerManager.class).isInteractive()
                && !app.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }
    private void requireTap(boolean tap) throws IOException {
        if (page==null || !tap || !page.active(view)) throw new IOException("请在作品主窗口点按按钮确认");
    }
    static JSONObject status(Context context,String op) throws Exception {
        return switch(op) {
            case "brightness","volume","dnd" -> SystemAdjust.status(context,op);
            case "usage","alarm","infrared" -> SystemTools.status(context,op);
            default -> throw new IOException("不支持此系统操作");
        };
    }
    private JSONObject status(String op,String key) throws Exception {
        JSONObject state=status(app,op);
        if (key!=null) state.put("authorized",state.optBoolean("granted") && grants.allowed(key))
                .put("consent",grants.allowed(key));
        return state;
    }
    static Intent settings(Context context,String op) {
        Intent page=switch(op) {
            case "brightness" -> new Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS);
            case "usage" -> new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS);
            case "dnd" -> new Intent(Settings.ACTION_NOTIFICATION_POLICY_ACCESS_SETTINGS);
            default -> throw new IllegalArgumentException("本机没有对应的授权页");
        };
        if (!"dnd".equals(op)) {
            page.setData(Uri.parse("package:"+context.getPackageName()));
            if (page.resolveActivity(context.getPackageManager())==null) page.setData(null);
        }
        return page;
    }
    private static void throttle(Map<String,Long> recent,String key,long millis) throws IOException {
        long now=SystemClock.elapsedRealtime();
        if (now-recent.getOrDefault(key,-millis)<millis) throw new IOException("操作太频繁，请稍后重试");
        recent.put(key,now);
    }
    boolean needsTap(String op,JSONObject args) {
        String action=args.optString("action","status");
        if ("status".equals(action) || "disconnect".equals(action)) return false;
        if (op.equals("tiles") || op.equals("alarm") || op.equals("infrared")) return true;
        return action.equals("choose") || action.equals("connect")
                || !grants.allowed(SystemGrants.key(op,args.optString("stream","music")));
    }
    @Override public void request(String op,JSONObject args,boolean tapped,Result reply) throws Exception {
        if (closed || paused) throw new IOException("请先回到作品");
        String action=args.optString("action","status");
        boolean single=op.equals("alarm") || op.equals("infrared") || op.equals("tiles");
        String key=single?null:SystemGrants.key(op,args.optString("stream","music"));
        if (single && page==null) throw new IOException("此操作需要作品主窗口");
        if (action.equals("disconnect") && !single) {
            grants.revoke(key);
            reply.finish(true,null);
            return;
        }
        if (action.equals("status")) {
            throttle(queries,op,100);
            if (op.equals("tiles")) {
                JSONObject state=id==null?new JSONObject().put("bound",false):WorkTiles.status(app,id);
                reply.finish(state.put("supported",true).put("saved",id!=null),null);
            } else reply.finish(status(op,key),null);
            return;
        }
        if (!visible()) throw new IOException("仅在作品可见、手机已解锁时可用");
        if (waiting!=null || picking!=0) throw new IOException("请先完成上次系统操作");
        if (single) {
            requireTap(tapped);
            if (op.equals("tiles")) {
                if (id==null) throw new IOException("请先保存作品，再绑定磁贴");
                if (!action.equals("bind") && !action.equals("unbind")) throw new IOException("请选择绑定或解绑");
                dialog=WorkTiles.request(page,id,args,reply);
            } else if (op.equals("alarm")) {
                Intent intent=SystemTools.alarm(app,args);
                confirm("交给系统时钟？",SystemTools.alarmSummary(intent)+"\n部分时钟应用会直接开始计时或设置闹钟。请在时钟里查看或取消。","继续",reply,()->{
                    picking=CLOCK;
                    page.startActivityForResult(intent,CLOCK);
                    complete(new JSONObject().put("opened",true),null);
                });
            } else {
                if (!"send".equals(action)) throw new IOException("无效的红外操作");
                if (!status(app,"infrared").optBoolean("supported")) throw new IOException("没有可用的红外发射器");
                confirm("发送一次红外信号？",SystemTools.irSummary(args)+"\n请对准自己的设备。发射成功不代表设备已响应。","发送",reply,()->{
                    throttle(WRITES,"infrared",900);
                    waiting=null;
                    runIO(op,args,reply);
                });
            }
            return;
        }
        boolean connect="connect".equals(action) || "choose".equals(action);
        if (!connect && !(op.equals("usage") ? action.equals("query") : action.equals("set") || action.equals("restore")))
            throw new IOException("不支持此系统指令");
        if (!connect && op.equals("usage")) SystemTools.days(args);
        if (grants.allowed(key) && !action.equals("choose")) {
            if (connect) {
                JSONObject state=status(op,key);
                if (state.optBoolean("authorized")) { reply.finish(state,null);return; }
            } else {
                execute(op,args,reply);
                return;
            }
        }
        requireTap(tapped);
        JSONObject state=status(app,op);
        if (!state.optBoolean("supported")) throw new IOException("当前手机不支持此操作");
        boolean needsSettings=!state.optBoolean("granted");
        String note=switch(op) {
            case "usage" -> "允许读取最近 1 至 7 天内的应用名称、使用时长和估算打开次数。仅供该作品本机使用。";
            case "brightness" -> "允许根据传感器等信号调节整机亮度。自动亮度开启时不会强制接管。";
            case "volume" -> "允许直接调节"+SystemGrants.label(key)+"。请留意耳机音量及闹钟、来电提醒。";
            default -> "允许开启和停止伊布的优先通知规则。开启时可能错过通知，不会关闭其他勿扰规则。";
        };
        note+="\n\n"+(id==null?"仅本次预览有效。":"同一版本在可见的窗口、桌面上也可使用。")
                +(op.equals("usage")?"可在「终端 → 工具 → 系统控制」撤销授权。":"系统修改可在「终端 → 工具 → 系统控制」恢复。");
        if (needsSettings) note+="\n还需在系统设置中为伊布开启对应权限。";
        confirm("允许使用"+SystemGrants.label(key)+"？",note,needsSettings?"允许并去设置":"允许",reply,()->{
            Action allow=()->{
                if (!status(app,op).optBoolean("granted")) throw new IOException("尚未获得系统授权");
                grants.grant(key);
                if (connect) complete(status(op,key),null);
                else if (needsSettings) complete(null,"授权已完成，请再点一次执行");
                else {
                    execute(op,args,reply);
                    waiting=null;
                }
            };
            if (needsSettings) {
                picking=SETTINGS;
                onReturn=allow;
                page.startActivityForResult(settings(page,op),SETTINGS);
            } else allow.run();
        });
    }

    private void execute(String op,JSONObject args,Result reply) throws Exception {
        if (!visible()) throw new IOException("请先回到当前作品");
        if (op.equals("usage")) {
            throttle(queries,"summary",2000);
            runIO(op,args,reply);
            return;
        }
        String key=SystemGrants.key(op,args.optString("stream","music"));
        throttle(WRITES,key,op.equals("dnd")?1500:400);
        JSONObject state=SystemAdjust.apply(app,op,args);
        state.put("authorized",true).put("event","changed");
        reply.finish(state,null);
        events.emit(op,state);
    }

    private void confirm(String title,String text,String action,Result reply,Action task) {
        waiting=reply;
        dialog=new Prompt.Builder(page).setTitle(title).setMessage(text)
                .setPositiveButton(action,(d,w)->{
                    if (waiting!=reply || !visible()) { complete(null,"操作已取消");return; }
                    try { task.run(); }
                    catch (Exception error) {
                        picking=0; onReturn=null;
                        if (waiting==null) reply.finish(null,reason(error));
                        else complete(null,reason(error));
                    }
                })
                .setNegativeButton("取消",(d,w)->complete(null,"已取消"))
                .setOnCancelListener(d->complete(null,"已取消"))
                .setOnDismissListener(d->{if (dialog==d) dialog=null;}).show();
        MiniService.protect(dialog);
        dialog.getWindow().getDecorView().setFilterTouchesWhenObscured(true);
    }
    private void complete(Object value,String error) {
        Result task=waiting;
        waiting=null;
        if (task!=null) task.finish(value,error);
    }
    private static String reason(Exception error) {
        if (error instanceof android.content.ActivityNotFoundException) return "无法打开系统界面，请检查时钟应用或系统权限";
        if (error instanceof IOException || error instanceof IllegalArgumentException)
            if (error.getMessage()!=null) return error.getMessage();
        return "操作未完成，请检查系统权限和设备支持";
    }
    private void runIO(String op,JSONObject args,Result reply) throws IOException {
        if (worker!=null) throw new IOException("请等待上次操作完成");
        int token=generation;
        worker=reply;
        IO.execute(()->{
            if (generation!=token) return;
            try {
                JSONObject data=op.equals("usage") ? SystemTools.usage(app,args) : SystemTools.infrared(app,args);
                view.post(()->{
                    if (generation!=token || worker!=reply) return;
                    worker=null;
                    if (!visible() || op.equals("usage") && !grants.allowed(op)) reply.finish(null,"已停止读取");
                    else reply.finish(data,null);
                });
            } catch (Exception error) {
                view.post(()->{
                    if (worker!=reply) return;
                    worker=null;reply.finish(null,reason(error));
                });
            }
        });
    }
    String summary() { return grants.summary(); }
    void reset() { grants.revoke(null); }
    private void cancel() {
        generation++;
        if (worker!=null) { worker.finish(null,"操作已停止");worker=null; }
        if (dialog!=null) { dialog.dismiss();dialog=null; }
        if (!picking()) { onReturn=null;complete(null,"已取消系统操作"); }
    }
    @Override public boolean picking() { return picking!=0; }
    @Override public boolean result(int request,int result,Intent intent) {
        if (request!=picking || !picking()) return false;
        picking=0;
        return true;
    }
    @Override public void resume() {
        paused=false;
        if (picking() || onReturn==null || closed || !page.hasWindowFocus()) return;
        Action check=onReturn;
        onReturn=null;
        try { check.run(); }
        catch (Exception error) { complete(null,reason(error)); }
    }
    @Override public void pause() { paused=true;cancel(); }
    @Override public void close() {
        closed=true;
        picking=0;
        cancel();
        LIVE.remove(this);
    }
}
