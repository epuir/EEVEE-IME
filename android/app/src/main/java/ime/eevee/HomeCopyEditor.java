package ime.eevee;

import android.Manifest;
import android.app.AlertDialog;
import android.content.ComponentName;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Future;

/** Editor-side consent and review. No incoming Intent may authorize a scan or install a layout. */
final class HomeCopyEditor {
    static final int NOTIFY=583;
    private final HomeImportActivity ui;
    private final ExecutorService worker;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final Runnable poll=this::refresh;
    private boolean visible;
    private AlertDialog progress;
    private Future<?> direct;
    private int generation;
    private HomeCopyService.Job waiting;

    HomeCopyEditor(HomeImportActivity ui,ExecutorService worker) { this.ui=ui; this.worker=worker; }

    void choose(List<LocalOpen.App> apps,HomeLayout template) {
        if (HomeCopyService.current()!=null) { refresh(); return; }
        if (apps==null || apps.isEmpty()) return;
        template.searchBar=false;
        template.themed=false;
        template.themeId="";
        pick(home -> confirm(home,label(home),apps,template));
    }

    String label(ComponentName home) {
        try {
            PackageManager pm=ui.getPackageManager();
            String name=pm.getActivityInfo(home,0).loadLabel(pm).toString().replaceAll("[\\p{C}]","");
            return name+" · "+home.getPackageName();
        } catch (RuntimeException | PackageManager.NameNotFoundException unavailable) { return home.getPackageName(); }
    }

    void pick(java.util.function.Consumer<ComponentName> choose) {
        PackageManager pm=ui.getPackageManager();
        ArrayList<ComponentName> choices=new ArrayList<>();
        ArrayList<String> names=new ArrayList<>();
        for (ResolveInfo r:pm.queryIntentActivities(HomeSource.intent(),0)) {
            if (r.activityInfo==null || r.activityInfo.name.endsWith(".FallbackHome")) continue;
            ComponentName c=new ComponentName(r.activityInfo.packageName,r.activityInfo.name);
            if (HomeSource.target(ui,c)==null || choices.contains(c)) continue;
            choices.add(c);
            names.add(String.valueOf(r.loadLabel(pm)).replaceAll("[\\p{C}]","")+" · "+c.getPackageName());
        }
        if (choices.isEmpty()) {
            toast("未找到其他可用桌面。可以选择截图或手动布局。");
            return;
        }
        if (choices.size()==1) choose.accept(choices.get(0));
        else new AlertDialog.Builder(ui).setTitle("选择要继承的原桌面")
                .setItems(names.toArray(new String[0]),(d,i)->choose.accept(choices.get(i)))
                .setNegativeButton("取消",null).show();
    }

    private void confirm(ComponentName home,String label,List<LocalOpen.App> apps,HomeLayout template) {
        LinearLayout body=ui.column();
        body.setPadding(ui.dp(22),ui.dp(12),ui.dp(22),0);
        TextView name=ui.text(label,14,ui.CLAY,true);
        name.setMaxLines(2);
        body.addView(name);
        boolean wireless=Build.VERSION.SDK_INT>=30;
        TextView info=ui.text(wireless ?
                "优先读取布局和系统图标。无法读取布局或需要补扫图标时，伊布会用本机 ADB 打开原桌面，自动翻页扫描，最多 12 页。\n\n默认桌面会尝试回到首页。建议先停在第一页，保持竖屏。扫描时请勿操作手机。离开桌面或点通知中的「停止扫描」可中止。\n\n只在本机识别，不保存整页，不上传。完成后点通知检查草稿。小组件需要重新添加。" :
                "将尝试读取原桌面提供的布局和系统图标。当前系统不支持无线调试，若读取失败，可改用选择截图。",14,ui.INK,false);
        ui.add(body,info,10);
        CheckBox art=new CheckBox(ui);
        art.setText("布局未附带主题时自动补扫图标");
        art.setChecked(Build.VERSION.SDK_INT>=30);
        art.setTextColor(ui.INK);
        art.setTextSize(14);
        art.setMinHeight(ui.dp(44));
        if (Build.VERSION.SDK_INT>=30) ui.add(body,art,7);
        ScrollView scroll=new ScrollView(ui);
        scroll.addView(body);
        AlertDialog.Builder prompt=new AlertDialog.Builder(ui).setTitle("一键继承原桌面").setView(scroll);
        if (wireless) prompt.setNeutralButton("本机 ADB",(d,w)->DeviceBridgeActivity.open(ui,null));
        AlertDialog dialog=prompt
                .setNegativeButton("取消",null)
                .setPositiveButton("开始继承",(d,w)->read(home,apps,template,art.isChecked())).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void read(ComponentName home,List<LocalOpen.App> apps,HomeLayout template,boolean theme) {
        int token=++generation;
        progress=new AlertDialog.Builder(ui).setMessage("正在读取原桌面布局…")
                .setOnCancelListener(d -> cancelRead()).show();
        direct=worker.submit(() -> {
            HomeLayout layout=HomeExport.read(ui.getApplicationContext(),home.getPackageName(),apps,template);
            main.post(() -> {
                if (token==generation) offer(home,apps,template,layout,theme);
            });
        });
        main.postDelayed(() -> {
            if (token==generation) offer(home,apps,template,null,theme);
        },4800);
    }

    private void cancelRead() {
        generation++;
        if (direct!=null) direct.cancel(true);
        direct=null;
        dismiss();
    }

    private void offer(ComponentName home,List<LocalOpen.App> apps,HomeLayout template,HomeLayout layout,boolean theme) {
        cancelRead();
        if (!visible || ui.isFinishing() || ui.isDestroyed()) return;
        if (layout!=null && !theme) {
            review(home,layout,"已从原桌面读取布局。图标使用系统提供的样式。",false,false);
            return;
        }
        if (Build.VERSION.SDK_INT<30) {
            toast("当前桌面未提供可用布局。自动扫描需要 Android 11 及以上版本。");
            return;
        }
        waiting=new HomeCopyService.Job(home,apps,template,layout,theme);
        authorize();
    }

    void supplement(ComponentName home,List<LocalOpen.App> apps,HomeLayout template) {
        if (HomeCopyService.current()!=null) { refresh(); return; }
        template.searchBar=false;
        template.themed=false;
        template.themeId="";
        waiting=new HomeCopyService.Job(home,apps,template,null,true);
        waiting.mergeSync=true;
        authorize();
    }

    private void authorize() {
        if (Build.VERSION.SDK_INT>=33 && ui.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)
                !=PackageManager.PERMISSION_GRANTED) {
            ui.requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS},NOTIFY);
        } else permission();
    }

    void permission() {
        HomeCopyService.Job job=waiting;
        waiting=null;
        if (job==null || ui.isFinishing() || ui.isDestroyed()) return;
        try {
            if (!HomeCopyService.canNotify(ui)) {
                String detail="自动翻页需要通知显示进度和停止按钮。允许通知后请重新开始。";
                if (job.direct!=null) { review(job.choice,job.direct,detail,false,false); return; }
                new AlertDialog.Builder(ui).setTitle("需要显示导入进度").setMessage(detail)
                        .setPositiveButton("通知设置",(d,w)->{
                            try {
                                ui.startActivity(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                                        .putExtra(Settings.EXTRA_APP_PACKAGE,ui.getPackageName()));
                            } catch (RuntimeException e) {
                                ui.startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                                        Uri.parse("package:"+ui.getPackageName())));
                            }
                        }).setNegativeButton("取消",null).show();
                return;
            }
            HomeCopyService.begin(ui,job);
            refresh();
        } catch (RuntimeException denied) { toast("暂时无法自动扫描，请回到继承页面重试。"); }
    }

    void resume() { visible=true; refresh(); }
    void pause() { visible=false; main.removeCallbacks(poll); }
    void close() { pause(); cancelRead(); main.removeCallbacksAndMessages(null); }
    private void dismiss() {
        if (progress!=null) progress.dismiss();
        progress=null;
    }

    private void refresh() {
        main.removeCallbacks(poll);
        HomeCopyService.Job job=HomeCopyService.current();
        if (!visible || job==null || ui.isFinishing() || ui.isDestroyed()) return;
        if (job.done) {
            dismiss();
            HomeCopyService.take(ui,job);
            if (job.result!=null) review(job.choice,job.result,job.detail,job.partial,job.mergeSync);
            else {
                AlertDialog.Builder result=new AlertDialog.Builder(ui).setTitle("已保留当前布局")
                        .setMessage(job.detail).setNegativeButton("知道了",null);
                if (!job.cancelled) result.setPositiveButton("本机 ADB",(d,w)->DeviceBridgeActivity.open(ui,null));
                result.show();
            }
            return;
        }
        if (progress==null) {
            progress=new AlertDialog.Builder(ui).setTitle("一键继承原桌面").setMessage(job.progress)
                    .setNegativeButton("停止",(d,w)->job.cancel()).setOnCancelListener(d->job.cancel()).show();
        }
        progress.setMessage(job.cancelled?"正在停止…":job.progress);
        if (job.ready && !job.launched && !job.cancelled && progress.isShowing() &&
                progress.getWindow().getDecorView().hasWindowFocus()) {
            if (ui.isInMultiWindowMode() || ui.getResources().getConfiguration().orientation!=1) {
                job.cancel();
                toast("请退出分屏或小窗，保持竖屏再开始。");
            } else {
                try {
                    ui.startActivity(HomeSource.intent().setComponent(job.choice)
                            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_RESET_TASK_IF_NEEDED));
                    job.launched=true;
                    job.opened.countDown();
                } catch (RuntimeException denied) { job.cancel(); toast("请先把原桌面设为主屏再试。"); }
            }
        }
        main.postDelayed(poll,200);
    }

    private void review(ComponentName home,HomeLayout layout,String detail,boolean partial,boolean mergeSync) {
        int icons=0,folders=0;
        List<HomeLayout.Cell[]> all=new ArrayList<>(layout.pages);
        all.add(layout.dock);
        for (HomeLayout.Cell[] line:all) for (HomeLayout.Cell cell:line) if (cell!=null) {
            icons+=cell.items.size();
            if (cell.folder()) folders++;
        }
        if (icons==0) { ui.receiveCopy(home,layout,partial,mergeSync); return; }
        String counts=layout.pages.size()+" 页 · "+icons+" 个应用"+(folders==0?"":" · "+folders+" 个文件夹");
        new AlertDialog.Builder(ui).setTitle(counts)
                .setMessage(detail+"\n\n"+(layout.themed?"已提取匹配图标的外观。":"当前使用系统图标。")+
                        (mergeSync ? "将合并到现有布局，保留本地调整和小组件。点「应用布局」才会保存。" :
                        "小组件需要重新添加。载入会替换本页草稿，点「应用布局」才更新伊布桌面。"))
                .setNegativeButton("放弃",null).setPositiveButton(mergeSync?"合并到草稿":"载入草稿",
                        (d,w)->ui.receiveCopy(home,layout,partial,mergeSync)).show();
    }

    private void toast(String message) { Toast.makeText(ui,message,Toast.LENGTH_LONG).show(); }
}
