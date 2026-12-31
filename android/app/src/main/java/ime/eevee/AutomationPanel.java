package ime.eevee;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.hardware.Sensor;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;
import java.util.LinkedHashMap;

/** Native consent stays outside the generated work. A grant lives only for this running job. */
final class AutomationPanel {
    static final int NOTICES=7861,LOCATION=7862;

    private record Request(int code,String id, String source) {}
    private static final java.util.WeakHashMap<Page,Request> pending=new java.util.WeakHashMap<>();
    private static void ask(Page ui,String id,int code,String... permissions) {
        pending.put(ui,new Request(code,id,CodeBook.load(ui,id)));
        ui.requestPermissions(permissions,code);
    }
    static boolean permission(Page ui,int code) {
        if (code!=NOTICES && code!=LOCATION) return false;
        Request r=pending.remove(ui);
        if(r==null || r.code!=code || ui.isFinishing() || ui.isDestroyed())return true;
        if (!(code==NOTICES?AutomationService.permitted(ui):
                ui.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)==PackageManager.PERMISSION_GRANTED)){
            toast(ui,"未获授权，暂时无法启动该任务");return true;
        }
        if(r.source==null || !r.source.equals(CodeBook.load(ui,r.id))) return true;
        try { start(ui,r.id,AutomationSpec.parse(r.source)); }
        catch(java.io.IOException e){toast(ui,e.getMessage());}
        return true;
    }

    static void show(Page ui,String id) {
        String source=CodeBook.load(ui,id);
        if(source==null) { toast(ui,"请先保存运行此作品");return; }
        AutomationSpec spec;
        try {spec=AutomationSpec.parse(source);}
        catch(Exception e){toast(ui,e.getMessage());return;}
        if (!AutomationService.running(id)) {
            String note="触发条件\n"+spec.names(true)+"\n\n允许的后台动作\n"+spec.names(false)
                    +"\n\n退出页面后仍会运行，直到停止或进程结束。可在终端暂停或停止。"
                    +(spec.actions.contains("speak")?"\n\n允许本任务通过媒体音量在后台和锁屏时播报，旁人也可能听到。可在终端声音设置中静音。":"")
                    +(spec.adjusts()?"系统调节可能保留，去「系统控制」恢复。":"")
                    +(spec.events.contains("wifi")?"\n\n需要精确位置权限，运行中会在后台读取 Wi-Fi 名称，不读取坐标。系统限制或定位关闭时名称为空。":"");
            Prompt.Builder builder=new Prompt.Builder(ui).setTitle("开启「"+CodeBook.title(source)+"」？").setMessage(note)
                    .setNegativeButton("取消",null).setPositiveButton("开启自动化",(d,w)->start(ui,id,spec));
            if(spec.events.contains("tile"))builder.setNeutralButton("绑定磁贴",(d,w)->WorkTiles.chooseTrigger(ui,id));
            secure(builder.show());
            return;
        }
        LinkedHashMap<String,Runnable> options=new LinkedHashMap<>();
        boolean paused=AutomationService.paused(id);
        if(!paused && spec.events.contains("manual"))
            options.put("立即运行一次",()->AutomationService.signal(id,"manual",null));
        options.put(paused?"继续自动化":"暂停自动化",()->AutomationService.pause(id,!paused));
        if(spec.events.contains("tile"))options.put("绑定控制中心磁贴",()->WorkTiles.chooseTrigger(ui,id));
        options.put("触发条件与日志",()->new Prompt.Builder(ui).setTitle("最近的自动化事件")
                .setMessage(spec.names(true)+"\n"+spec.names(false)+"\n\n"+AutomationService.log(id))
                .setPositiveButton("关闭",null).show());
        options.put("停止自动化",()->AutomationService.stop(id));
        String[] labels=options.keySet().toArray(new String[0]);
        secure(new Prompt.Builder(ui).setTitle(AutomationService.summary(id)+" · "+jobCount(ui,id)+" 次")
                .setItems(labels,(d,n)->options.get(labels[n]).run()).setNegativeButton("返回",null).show());
    }
    private static int jobCount(Page ui,String id) {
        try { return AutomationService.status(ui,id).optInt("hits"); }
        catch (org.json.JSONException ignored) { return 0; }
    }
    private static void secure(Prompt dialog){
        MiniService.protect(dialog);
        dialog.getWindow().getDecorView().setFilterTouchesWhenObscured(true);
    }
    private static void toast(Page ui,String text){Toast.makeText(ui,text,Toast.LENGTH_LONG).show();}
    private static void settings(Page ui,String label,Intent page) {
        new Prompt.Builder(ui).setTitle("需要开启"+label).setMessage("授权后请返回作品，再点「自动化」开启。")
                .setNegativeButton("取消",null).setPositiveButton("去设置",(d,w)->{
                    try {ui.startActivity(page);}catch(RuntimeException e){toast(ui,"请在系统设置里查找"+label);}
                }).show();
    }
    private static void start(Page ui,String id,AutomationSpec spec) {
        try {
            if(!AutomationService.permitted(ui)){
                if(Build.VERSION.SDK_INT>=33 && ui.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)!=PackageManager.PERMISSION_GRANTED)
                    ask(ui,id,NOTICES,Manifest.permission.POST_NOTIFICATIONS);
                else settings(ui,"通知",new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE,ui.getPackageName()));
                return;
            }
            if(spec.events.contains("wifi") && ui.checkSelfPermission(Manifest.permission.ACCESS_FINE_LOCATION)!=PackageManager.PERMISSION_GRANTED){
                ask(ui,id,LOCATION,Manifest.permission.ACCESS_COARSE_LOCATION,Manifest.permission.ACCESS_FINE_LOCATION);
                return;
            }
            for(String op:new String[]{"dnd","brightness"})if(spec.actions.contains(op)){
                var status=SystemAdjust.status(ui,op);
                if(!status.optBoolean("granted")){
                    settings(ui,SystemGrants.label(op),SystemPorts.settings(ui,op));return;
                }
                if(status.optBoolean("automatic")){toast(ui,"请先在系统设置中关闭自动亮度，再开启此作品");return;}
            }
            if(spec.actions.contains("media") && !new SceneGrant(ui,null,id,()->{}).access()){
                settings(ui,"通知使用权以控制播放器",new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS));return;
            }
            var sensors=ui.getSystemService(android.hardware.SensorManager.class);
            if(spec.events.contains("shake") && sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)==null
                    || spec.events.contains("light") && sensors.getDefaultSensor(Sensor.TYPE_LIGHT)==null)
                toast(ui,"此手机缺少部分传感器，其他事件仍可使用");
            AutomationService.start(ui,id);
        } catch(Exception e){toast(ui,"无法开启，请检查手机权限和设备支持");}
    }
}
