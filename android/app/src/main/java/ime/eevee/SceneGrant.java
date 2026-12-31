package ime.eevee;

import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Build;
import android.provider.Settings;
import android.widget.CheckBox;
import android.widget.LinearLayout;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Grants are keyed to immutable saved revisions, never to model-provided work titles. */
final class SceneGrant {
    private final Context app;
    private final String id;
    private final CodeRunActivity page;
    private final Runnable changed;
    private final SharedPreferences store;
    private final Set<String> preview=new HashSet<>();
    private Prompt prompt;
    private boolean loading, closed, settings;
    private static final int ACCESS_SETTINGS=7108;
    boolean picking() { return settings; }
    boolean returned(int request) {
        if (!settings || request!=ACCESS_SETTINGS) return false;
        settings=false;
        return true;
    }
    private int version;
    private DeviceChannel.Result waiting;

    SceneGrant(Context app,CodeRunActivity page,String id,Runnable changed) {
        this.app=app;
        this.page=page;
        this.id=id;
        this.changed=changed;
        store=prefs(app);
    }
    private static SharedPreferences prefs(Context c) { return c.getSharedPreferences("work_links",Context.MODE_PRIVATE); }
    static void delete(Context c,String id) {
        if (id!=null) prefs(c).edit().remove(id).apply();
    }
    Set<String> values() {
        return id==null?preview:store.getStringSet(id,Collections.emptySet());
    }
    boolean allowed(String op) { return values().contains(op); }
    boolean access() {
        try {
            if (Build.VERSION.SDK_INT>=27)
                return app.getSystemService(NotificationManager.class).isNotificationListenerAccessGranted(
                        new ComponentName(app,HomeBadges.class));
            return HomeBadges.connected();
        } catch (RuntimeException denied) { return false; }
    }
    private void commit(Set<String> keys) {
        if (id!=null) {
            if (CodeBook.load(app,id)==null) return;
            store.edit().putStringSet(id,new HashSet<>(keys)).apply();
        } else { preview.clear(); preview.addAll(keys); }
        changed.run();
    }
    void remove(String op) {
        Set<String> next=new HashSet<>(values());
        next.remove(op);
        if (op.equals("media")) next.remove("transport");
        if (op.equals("notifications")) next.removeIf(key->key.startsWith("app:"));
        commit(next);
    }
    void revoke() { cancel(); commit(Collections.emptySet()); }

    String duration() {
        return id==null ? "本次预览有效，保存作品后请重新选择。" :
                "授权仅用于此作品及它的桌面和窗口。可在「设备」里撤销。";
    }

    void choose(String op,DeviceChannel.Result done) {
        if (closed || page==null || prompt!=null || loading || waiting!=null) {
            done.finish(null,"请先完成当前授权"); return;
        }
        waiting=done;
        if (!op.equals("haptics") && !access()) {
            show(new Prompt.Builder(page).setTitle("需要系统通知使用权")
                    .setMessage("Android 的授权范围包含通知内容。伊布只用它连接系统播放器、显示通知圆点或转发所选应用的通知变化。作品拿不到通知正文。\n\n请在系统中选择「伊布 · 通知圆点与设备联动」，返回后再点连接为当前作品授权。")
                    .setPositiveButton("去设置",(d,w)->{
                        finish("返回作品后再点连接");
                        try {
                            settings=true;
                            page.startActivityForResult(new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS),ACCESS_SETTINGS);
                        }
                        catch (RuntimeException unavailable) { settings=false; android.widget.Toast.makeText(page,"请在系统设置中搜索通知使用权",android.widget.Toast.LENGTH_LONG).show(); }
                    }));
        } else if ("notifications".equals(op)) {
            int request=++version;
            loading=true;
            new Thread(()->{
                List<LocalOpen.App> apps;
                try { apps=LocalOpen.launchers(app); } catch (RuntimeException denied) { apps=Collections.emptyList(); }
                List<LocalOpen.App> result=apps;
                page.runOnUiThread(()->{
                    if (request!=version || closed) return;
                    loading=false;
                    if (page.isDestroyed() || page.isFinishing() || !page.hasWindowFocus() || result.isEmpty())
                        finish("未获取可选择的应用");
                    else chooseApps(result);
                });
            },"eevee-notify-picker").start();
        } else {
            boolean music="media".equals(op);
            LinearLayout panel=page.column();
            page.add(panel,page.text((music ? "作品将读取当前系统播放器的曲名、艺人、播放进度和状态。"
                    : "允许作品在可见时按照节奏触发短振动，受系统设置和频率限制。")+"\n"+duration(),14,page.MUTED,false),0);
            CheckBox control=new CheckBox(page);
            if (music) {
                control.setText("同时允许播放、暂停、切歌和调整进度");
                control.setTextColor(page.INK);
                control.setFilterTouchesWhenObscured(true);
                page.add(panel,control,12);
            }
            show(new Prompt.Builder(page).setTitle(music?"连接系统播放器？":"允许节奏振动？").setView(panel)
                    .setPositiveButton("允许",(d,w)->{
                        Set<String> next=new HashSet<>(values());
                        next.add(op);
                        if (music) {
                            if (control.isChecked()) next.add("transport"); else next.remove("transport");
                        }
                        commit(next);
                        finish(null);
                    }));
        }
    }
    private void chooseApps(List<LocalOpen.App> apps) {
        List<String> keys=new ArrayList<>(), labels=new ArrayList<>();
        for (LocalOpen.App app:apps) {
            String packageName=app.component.getPackageName();
            if (keys.contains("app:"+packageName)) continue;
            keys.add("app:"+packageName);
            labels.add(app.label+"\n"+packageName);
        }
        boolean[] enabled=new boolean[keys.size()];
        for (int i=0;i<enabled.length;i++) enabled[i]=allowed(keys.get(i));
        LinearLayout heading=page.column();
        page.add(heading,page.text("哪些应用能触发联动？",18,page.INK,true),0);
        page.add(heading,page.text("仅传递勾选应用的包名和通知到达、移除事件。没有标题或正文。"+duration(),13,page.MUTED,false),6);
        show(new Prompt.Builder(page).setCustomTitle(heading)
                .setMultiChoiceItems(labels.toArray(new String[0]),enabled,(d,i,yes)->enabled[i]=yes)
                .setPositiveButton("应用选择",(d,w)->{
                    Set<String> next=new HashSet<>(values());
                    next.removeIf(key->key.startsWith("app:")||key.equals("notifications"));
                    for (int i=0;i<enabled.length;i++) if (enabled[i]) {
                        next.add(keys.get(i)); next.add("notifications");
                    }
                    commit(next);
                    finish(next.contains("notifications")?null:"未选择应用");
                }));
        prompt.getListView().setFilterTouchesWhenObscured(true);
    }
    private void show(Prompt.Builder builder) {
        prompt=builder.setNegativeButton("取消",(d,w)->finish("已取消授权"))
                .setOnCancelListener(d->finish("已取消授权"))
                .setOnDismissListener(d->{ if (prompt==d) prompt=null; }).show();
        MiniService.protect(prompt);
        prompt.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }
    private void finish(String error) {
        DeviceChannel.Result task=waiting;
        waiting=null;
        if (task!=null) task.finish(null,error);
    }
    void cancel() {
        version++;
        loading=false;
        finish("本次授权已取消");
        if (prompt!=null) { prompt.dismiss(); prompt=null; }
    }
    void close() { closed=true; cancel(); }
}
