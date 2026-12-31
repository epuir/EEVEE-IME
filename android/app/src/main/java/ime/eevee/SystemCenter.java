package ime.eevee;

import android.widget.LinearLayout;
import android.widget.Toast;
import org.json.JSONObject;

/** Part of the terminal's Tools sheet. No independent launcher, queue, or generation flow. */
final class SystemCenter extends ActionSheet {
    private final TerminalActivity terminal;
    private boolean returning;
    private SystemCenter(TerminalActivity page) {
        super(page);
        terminal=page;
        render();
    }

    static void show(TerminalActivity page) {
        SystemCenter sheet=new SystemCenter(page);
        page.panelSheet=sheet;
        sheet.setOnDismissListener(d->{ if (page.panelSheet==sheet) page.panelSheet=null; });
        sheet.show();
    }
    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && returning && isShowing()) {
            returning=false;
            render();
        }
    }
    private void render() {
        title("系统控制","按需授权，随时查看或撤销",false);
        LinearLayout actions=group();
        link(item(actions),icon(R.drawable.home_tune,accent,21),"试用系统遥控台","调亮度、音量，设置计时与遥控",()->{
            dismiss();
            CodeStudioActivity.compose(terminal,"",DeviceGuide.CONTROLS);
        });
        link(item(actions),icon(R.drawable.home_desktop,accent,21),"控制中心磁贴","触发自动化、切换滤镜或打开作品",()->{
            dismiss();WorkTiles.show(terminal);
        });
        section("系统授权","点按管理");
        LinearLayout settings=group();
        permission(settings,"usage",R.drawable.home_history);
        permission(settings,"brightness",R.drawable.home_filter);
        permission(settings,"dnd",R.drawable.home_settings);
        boolean any=false;
        LinearLayout list=null;
        for (String id:SystemGrants.store(terminal).getAll().keySet()) {
            String source=CodeBook.load(terminal,id);
            SystemGrants grant=new SystemGrants(terminal,id);
            if (source==null || grant.summary().isEmpty()) continue;
            if (!any) {
                section("作品授权","点按撤销");
                list=group();
                any=true;
            }
            String name=CodeBook.title(source);
            link(item(list),null,name,grant.summary(),()->manage(name,grant));
        }
        if (!any) note("暂无已授权的作品。预览授权会在结束时清除。");
        if (SystemAdjust.hasChanges(terminal)) primary("停止联动并恢复设置",()->{
            dismiss();restore(terminal);
        });
    }

    private void permission(LinearLayout group,String op,int image) {
        String info="在系统设置里查看";
        try {
            JSONObject status=SystemPorts.status(terminal,op);
            info=status.optBoolean("granted")?"系统已允许":"未授权";
            if (op.equals("brightness") && status.optBoolean("automatic")) info+=" · 自动亮度中";
            if (op.equals("dnd") && status.optBoolean("owned")) info+=" · 已有规则";
        } catch (Exception ignored) { }
        link(item(group),icon(image,accent,19),SystemGrants.label(op),info,()->{
            try {
                returning=true;
                terminal.startActivity(SystemPorts.settings(terminal,op));
            } catch (RuntimeException e) {
                returning=false;
                Toast.makeText(terminal,"请在系统设置中查找"+SystemGrants.label(op),Toast.LENGTH_LONG).show();
            }
        });
    }

    private void manage(String name,SystemGrants grant) {
        java.util.ArrayList<String> keys=new java.util.ArrayList<>();
        java.util.ArrayList<String> labels=new java.util.ArrayList<>();
        for (String key:SystemGrants.KEYS) if (grant.allowed(key)) {
            keys.add(key);labels.add("撤销"+SystemGrants.label(key));
        }
        labels.add("撤销该作品全部系统控制授权");
        new Prompt.Builder(terminal).setTitle(name).setItems(labels.toArray(new String[0]),(d,i)->{
            grant.revoke(i<keys.size()?keys.get(i):null);
            render();
        }).setNegativeButton("取消",null).show();
    }

    static void restore(TerminalActivity page) {
        new Prompt.Builder(page).setTitle("停止联动并恢复设置？")
                .setMessage("停止会调节系统的自动化，撤销各作品的亮度、音量和勿扰控制，恢复伊布改动的设置。之后手动调过的值会保留。系统权限、统计授权、已设的闹钟和磁贴不变。")
                .setPositiveButton("停止并恢复",(d,w)->{
                    AutomationService.stopAdjustments(page);
                    SystemGrants.revokeAdjustments(page);
                    String result=SystemAdjust.restoreAll(page);
                    page.systemChanged();
                    Toast.makeText(page,result,Toast.LENGTH_LONG).show();
                }).setNegativeButton("取消",null).show();
    }
}
