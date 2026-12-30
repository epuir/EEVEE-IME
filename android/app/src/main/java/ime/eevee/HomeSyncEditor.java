package ime.eevee;

import android.app.AlertDialog;
import android.content.ComponentName;
import android.os.Build;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.text.DateFormat;
import java.util.Date;
import java.util.List;

/** Controls only the applied workspace. Neither opening this page nor enabling sync starts a scan. */
final class HomeSyncEditor {
    private final HomeImportActivity ui;
    private final HomeCopyEditor copies;
    private final TextView status;
    private final Button settings, check;
    private List<LocalOpen.App> apps;
    private AlertDialog dialog;

    HomeSyncEditor(HomeImportActivity ui, HomeCopyEditor copies, LinearLayout panel) {
        this.ui = ui;
        this.copies = copies;
        ui.divider(panel,0);
        LinearLayout row = ui.row();
        settings = ui.button("持续同步",ui.INK,ui.CARD,v -> open());
        settings.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        settings.setPadding(ui.dp(4),0,ui.dp(4),0);
        settings.setTextSize(15);
        settings.setFilterTouchesWhenObscured(true);
        ui.flex(row,settings,0);
        check = ui.button("立即同步",ui.CLAY,ui.WASH,v -> {
            if (ready()) {
                HomeSync.request(ui,true,true,null);
                render();
            }
        });
        check.setTextSize(13);
        check.setFilterTouchesWhenObscured(true);
        row.addView(check);
        ui.add(panel,row,6);
        status = ui.text("",12,ui.MUTED,false);
        ui.add(panel,status,4);
        render();
    }

    void loaded(List<LocalOpen.App> list) { apps = list; render(); }

    void render() {
        boolean enabled = HomeSync.enabled(ui);
        settings.setText(enabled ? "持续同步 · 已开启" : "持续同步");
        settings.setCompoundDrawablesRelative(ui.icon(R.drawable.home_tune,ui.CLAY,18),null,
                ui.icon(R.drawable.home_next,ui.MUTED,15),null);
        settings.setCompoundDrawablePadding(ui.dp(7));
        check.setVisibility(enabled ? View.VISIBLE : View.GONE);
        check.setEnabled(!HomeSync.running());
        if (!enabled) {
            status.setText(HomeLayout.saved(ui).isEmpty() ? "应用布局后，可开启应用、位置和图标同步。" :
                    "当前只继承一次。开启后，新应用会自动补位。");
        } else if (HomeSync.running()) status.setText("正在检查应用、布局和图标…");
        else {
            long time = HomeSync.time(ui);
            String stamp = time == 0 ? "" : DateFormat.getDateTimeInstance(DateFormat.SHORT,DateFormat.SHORT)
                    .format(new Date(time)) + " · ";
            status.setText(ui.getString(R.string.home_sync_status,stamp,HomeSync.status(ui)));
        }
    }

    private void toast(String text) { Toast.makeText(ui,text,Toast.LENGTH_LONG).show(); }

    private boolean ready() {
        if (ui.hasDraftChanges()) { toast("请先应用或放弃草稿，再同步已保存的桌面。"); return false; }
        if (HomeLayout.saved(ui).isEmpty()) { toast("先继承或手动摆放图标，再点右上角「应用布局」。"); return false; }
        if (apps == null) { toast("应用列表尚未就绪。"); return false; }
        if (HomeSync.running() || HomeCopyService.current()!=null) { toast("请等本次检查或扫描结束。"); return false; }
        return true;
    }

    private LinearLayout sheet() {
        LinearLayout body = ui.column();
        body.setPadding(ui.dp(22),ui.dp(8),ui.dp(22),ui.dp(8));
        return body;
    }

    private AlertDialog.Builder panel(String title, LinearLayout body) {
        ScrollView scroll = new ScrollView(ui);
        scroll.addView(body);
        return new AlertDialog.Builder(ui).setTitle(title).setView(scroll);
    }

    void open() {
        ComponentName home = HomeSync.source(ui);
        if (!HomeSync.enabled(ui) || home == null) {
            if (!ready()) return;
            if (home == null) copies.pick(this::confirm);
            else confirm(home);
            return;
        }
        LinearLayout body = sheet();
        ui.add(body,ui.text(copies.label(home),14,ui.CLAY,true),0);
        ui.add(body,ui.text("回到伊布桌面时检查变化，后台约每 30 分钟检查一次。系统可能延后执行。只更新伊布桌面。",14,ui.INK,false),10);
        ui.add(body,ui.text(HomeSync.adb(ui) ? "允许按需重连本机 ADB，只读布局。" : "自动检查只使用系统开放的接口。",13,ui.MUTED,false),8);
        if (Build.VERSION.SDK_INT >= 30) {
            ui.add(body,ui.text("布局或主题未开放时，可在前台补扫。合并前可以检查草稿。",13,ui.MUTED,false),8);
            Button scan = ui.button("补扫并合并",ui.ON_ACCENT,ui.CLAY,v -> {
                if (!ready()) return;
                dialog.dismiss();
                scan(home);
            });
            scan.setFilterTouchesWhenObscured(true);
            ui.add(body,scan,12);
        }
        ui.add(body,ui.button("来源与权限",ui.CLAY,ui.WASH,v -> {
            if (!ready()) return;
            dialog.dismiss();
            confirm(home);
        }),6);
        dialog = panel("持续同步",body).setNegativeButton("关闭同步",(d,w) -> {
            HomeSync.disable(ui);
            render();
            toast("持续同步已关闭，当前桌面已保留。");
        }).setPositiveButton("完成",null).show();
    }

    private void confirm(ComponentName home) {
        LinearLayout body = sheet();
        ui.add(body,ui.text(copies.label(home),14,ui.CLAY,true),0);
        ui.add(body,ui.text("开启后会立即检查，并定期同步应用、可读取的布局和系统图标。新应用自动补位，卸载后清理。",14,ui.INK,false),10);
        ui.add(body,ui.text("保留伊布的 AI 功能、手势和小组件。首次对齐可能移动同名图标，可恢复上次布局。不会在后台截图或翻页。",14,ui.INK,false),8);
        CheckBox adb = new CheckBox(ui);
        if (Build.VERSION.SDK_INT >= 30) {
            adb.setText(R.string.home_sync_adb);
            adb.setChecked(HomeSync.adb(ui));
            adb.setTextSize(14);
            adb.setTextColor(ui.INK);
            adb.setMinHeight(ui.dp(48));
            ui.add(body,adb,8);
            ui.add(body,ui.text("可选。只在设备解锁且普通读取失败时尝试，临时连接用完即断开。",12,ui.MUTED,false),0);
        }
        dialog = panel("同步原桌面",body).setNegativeButton("取消",null)
                .setNeutralButton("更换来源",(d,w) -> copies.pick(this::confirm))
                .setPositiveButton(HomeSync.enabled(ui) ? "保存并同步" : "开启同步",(d,w) -> {
                    if (!ready()) return;
                    if (HomeSource.target(ui,home) == null) { toast("原桌面不可用，请更换来源。"); return; }
                    HomeSync.enable(ui,home,adb.isChecked(),apps);
                    render();
                    if (!HomeSyncJob.schedule(ui)) toast("系统未允许定时任务，将在进入伊布桌面时检查。");
                }).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void scan(ComponentName home) {
        dialog = new AlertDialog.Builder(ui).setTitle("补扫并合并")
                .setMessage(copies.label(home) + "\n\n请先连接本机 ADB，将原桌面停在第一页。开始后会打开原桌面并自动翻页，最多 12 页。保持竖屏，扫描期间请勿操作。可从通知随时停止。\n\n只在本机识别，不保存整页、不上传。未识别的图标会保留。")
                .setNegativeButton("取消",null)
                .setPositiveButton("开始补扫",(d,w) -> {
                    if (ready()) copies.supplement(home,apps,HomeLayout.load(ui).blank(1));
                }).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }
}
