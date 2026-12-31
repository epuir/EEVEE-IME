package ime.eevee;

import android.content.Intent;
import android.text.format.DateFormat;
import android.widget.LinearLayout;
import android.widget.Toast;

import java.io.IOException;
import java.util.List;

/** Local source history. Restoring never starts code or replaces an active home layer. */
final class CodeVersions {
    private CodeVersions() {}

    static void show(Page ui,String current,Runnable refresh) {
        List<String> ids=CodeBook.versions(ui,current);
        if (ids.isEmpty()) { toast(ui,"找不到这个版本"); return; }
        ActionSheet sheet=new ActionSheet(ui);
        sheet.title("版本记录",ids.size()+" 个保存版本",false);
        LinearLayout list=sheet.group();
        for (String id:ids) {
            String source=CodeBook.load(ui,id);
            if (source==null) continue;
            String time=DateFormat.format("yyyy/MM/dd  HH:mm",CodeBook.created(ui,id)).toString();
            String name="V"+CodeBook.version(ui,id)+"  "+CodeBook.title(source);
            String detail=(current.equals(id)?"选中版本 · ":"")+time+" · "+ProjectFiles.count(source)+" 个文件";
            sheet.link(sheet.item(list),null,name,detail,()->{
                sheet.dismiss();
                choose(ui,current,id,refresh);
            });
        }
        sheet.note(ids.size()==1 ? "从「修改程序」保存新版后，早先的源码会留在这里。"
                : "恢复只复制源码。新版使用独立存档，按相同源码记住的声音、桌面感应设置仍可能生效。");
        sheet.show();
    }

    private static void choose(Page ui,String current,String id,Runnable refresh) {
        String source=CodeBook.load(ui,id);
        if (source==null) { toast(ui,"这个版本已删除"); return; }
        Prompt.Builder box=new Prompt.Builder(ui).setTitle("V"+CodeBook.version(ui,id)+" · "+CodeBook.title(source))
                .setMessage(current.equals(id) ? "这是选中的版本。预览使用空白存档。"
                        : "恢复会另存源码，现有版本和桌面保持原样。预览使用空白存档，相同源码的声音和桌面感应设置可能继续生效。")
                .setNegativeButton("关闭",null)
                .setNeutralButton("预览",(d,w)->ui.startActivity((EeveeRuntime.desktopOnly(source)
                        ? DesktopPreviewActivity.preview(ui,source)
                        : CodeRunActivity.preview(ui, source))
                        .putExtra(TerminalCompose.PARENT,id)));
        if (!id.equals(current)) box.setPositiveButton("恢复为新版",(d,w)->{
            try {
                String next=CodeBook.restore(ui,current,id);
                refresh.run();
                boolean desktop=DesktopTask.uses(source);
                boolean replace=desktop && DesktopTask.find(ui,current)!=null;
                new Prompt.Builder(ui).setTitle("已恢复为 V"+CodeBook.version(ui,next))
                        .setMessage("新版已保存到「我的作品」。"+(desktop ? "要更换当前桌面功能，可在预览后确认应用。" : "原来的运行数据和授权保持不变。"))
                        .setNegativeButton("完成",null)
                        .setPositiveButton(desktop ? "预览桌面" : "运行新版",(p,i)->{
                            Intent intent=desktop ? DesktopPreviewActivity.saved(ui,next) : CodeRunActivity.intent(ui,next);
                            if (replace) intent.putExtra("replaceId",current);
                            ui.startActivity(intent);
                        }).show();
            } catch (IOException e) { toast(ui,e.getMessage()); }
        });
        box.show();
    }

    private static void toast(Page ui,String message) {
        Toast.makeText(ui,message,Toast.LENGTH_LONG).show();
    }
}
