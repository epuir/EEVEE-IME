package ime.eevee;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.util.DisplayMetrics;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;

import ime.eevee.HomeLayout.Widget;

/** Local work cards use the launcher's grid, never an Android AppWidgetHost ID. */
final class HomeWork {
    static final String EFFECT = "local:effect", CODE = "local:code:";
    private static final String STORE = "home_work_effects";
    private static final String SAMPLE = "tidal-widget";

    static boolean valid(Widget w) {
        return w.idKey.matches("[0-9a-f]{32}") && (EFFECT.equals(w.provider)
                || w.provider.matches("local:code:[0-9a-f]{32}"));
    }

    static String codeId(Widget w) {
        return w.provider.startsWith(CODE) ? w.provider.substring(CODE.length()) : null;
    }

    private static SharedPreferences effects(Context c) {
        return c.getSharedPreferences(STORE,Context.MODE_PRIVATE);
    }

    // Recent history is evicted after 24 entries. Keep the selected visual and
    // its tuning independently, without putting source in layout/intent extras.
    static TaskBook.Entry effect(Context c, Widget w) {
        TaskBook.Entry task = TaskBook.Entry.decode(effects(c).getString(w.idKey,null));
        return task != null && task.visual() ? task : null;
    }

    static void cleanup(Context c, HomeLayout current, HomeLayout undo) {
        Set<String> keep = new HashSet<>();
        for (HomeLayout layout : new HomeLayout[]{current,undo}) if (layout != null)
            for (Widget w : layout.widgets) if (w.local() && EFFECT.equals(w.provider)) keep.add(w.idKey);
        SharedPreferences store = effects(c);
        SharedPreferences.Editor edit = store.edit();
        for (String key : store.getAll().keySet())
            if (!keep.contains(key)) edit.remove(key);
        edit.apply();
    }

    static String title(Context c, Widget w) {
        if (EFFECT.equals(w.provider)) {
            TaskBook.Entry task = effect(c,w);
            return task != null ? task.title : "特效不可用";
        }
        String source = CodeBook.load(c,codeId(w));
        return source == null ? "作品已删除" : CodeBook.title(source);
    }

    static void open(Activity ui, Widget w) {
        if (EFFECT.equals(w.provider)) {
            TaskBook.Entry task = effect(ui,w);
            if (task != null) ui.startActivity(TaskDetailActivity.preview(ui, task.encode()));
            else message(ui,"找不到原特效，可移除后重新添加");
        } else if (CodeBook.load(ui,codeId(w)) != null) ui.startActivity(CodeRunActivity.intent(ui,codeId(w)));
        else message(ui,"作品已删除，可移除这个小组件");
    }

    static void choose(LauncherActivity ui, LauncherGrid grid) {
        List<String> entries = new ArrayList<>();
        List<Runnable> add = new ArrayList<>();
        entries.add("应用小组件 · 已安装应用和伊布小应用");
        add.add(ui::pickAndroidWidget);
        entries.add("用 AI 创建小组件");
        add.add(() -> ui.startActivity(TerminalCompose.open(ui,"用代码写一个可互动的桌面小组件，")));
        entries.add("示例 · 律动星海 · 节拍与倾斜");
        add.add(() -> add(ui,grid,SAMPLE,null));
        entries.add("示例 · 窗沿接雨");
        add.add(() -> add(ui,grid,null,TaskBook.sample(0)));
        entries.add("代码特效 · 水母潮汐");
        add.add(() -> {
            try { add(ui,grid,null,CreativeExample.TIDE.open(ui)); }
            catch (java.io.IOException unavailable) { message(ui,"暂时无法打开水母潮汐"); }
        });
        for (TerminalWorks.Item item : TerminalWorks.list(ui,TerminalWorks.ALL)) {
            if (!item.widgetSupported(ui)) continue;
            entries.add(item.title + "  ·  " + item.type);
            add.add(() -> item.addWidget(ui,grid));
        }
        new Prompt.Builder(ui).setTitle("添加小组件").setItems(entries.toArray(new String[0]),
                (dialog,index) -> add.get(index).run()).setNegativeButton("取消",null).show();
    }

    static void add(Activity ui, LauncherGrid grid, String id, TaskBook.Entry task) {
        final String source;
        try { source = SAMPLE.equals(id) ? CodeBook.example(ui,SAMPLE) : CodeBook.load(ui,id); }
        catch (java.io.IOException e) { message(ui,"暂时无法打开律动星海"); return; }
        if (task != null ? !task.visual() : source == null || EeveeRuntime.desktopOnly(source)) {
            message(ui,"这份作品无法作为小组件打开");
            return;
        }
        String baseline = HomeLayout.saved(ui);
        HomeLayout layout = HomeLayout.decode(baseline);
        if (layout != null) {
            offer(ui,grid,layout,baseline,id,source,task);
            return;
        }
        if (!baseline.isEmpty()) { message(ui,"请先在伊布桌面检查现有布局"); return; }
        LauncherAppsStore store = new LauncherAppsStore(ui);
        store.reload(list -> {
            try {
                if (ui.isFinishing() || ui.isDestroyed()) return;
                if (list == null || list.isEmpty()) { message(ui,"暂时无法读取桌面应用"); return; }
                DisplayMetrics dm = ui.getResources().getDisplayMetrics();
                int cols = grid == null ? (int)(dm.widthPixels / dm.density / 84) : grid.columns();
                int rows = grid == null ? (int)((dm.heightPixels / dm.density - 150) / 90) : grid.rows();
                HomeLayout copy = HomeLayout.automatic(store.arranged(list),cols,rows);
                if (copy == null) { message(ui,"应用太多，请先编辑桌面布局"); return; }
                offer(ui,grid,copy,baseline,id,source,task);
            } finally { store.close(); }
        });
    }

    static Widget findSpace(HomeLayout layout, int start, String provider, int width, int height) {
        String key = UUID.randomUUID().toString().replace("-","");
        for (int i=0; i<layout.pages.size(); i++) {
            int page = (start+i)%layout.pages.size();
            for (int y=0; y<=layout.rows-height; y++) for (int x=0; x<=layout.cols-width; x++) {
                Widget w = new Widget(key,0,provider,page,x,y,width,height);
                if (layout.fits(w)) return w;
            }
        }
        return layout.pages.size() < 12 && width<=layout.cols && height<=layout.rows
                ? new Widget(key,0,provider,layout.pages.size(),0,0,width,height) : null;
    }

    private static void offer(Activity ui, LauncherGrid grid, HomeLayout layout, String baseline,
                              String id, String source, TaskBook.Entry task) {
        int start = grid == null ? 0 : grid.pageIndex();
        String title = task == null ? CodeBook.title(source) : task.title;
        Widget w = findSpace(layout,start,task == null ? CODE+id : EFFECT,Math.min(layout.cols,task == null ? 3 : 2),2);
        if (w == null) { message(ui,"没有连续空位，请先整理桌面"); return; }
        String where = (w.page == layout.pages.size() ? "新增第 " : "第 ") + (w.page+1) + " 页";
        boolean demo = SAMPLE.equals(id);
        String help = demo ? "示例会保存到「我的作品」，默认使用无声演示节拍。长按后点「更多 → 互动设置」，可跟随音乐、倾斜互动、点按发声，或将相机画面放进星球。"
                : task == null || task.creative != null ? "默认不开启设备和音效。长按后点「更多 → 互动设置」，按需开启作品支持的功能。"
                : "保留当前特效和参数。";
        Prompt prompt = new Prompt.Builder(ui).setTitle("添加「"+title+"」到伊布桌面？")
                .setMessage(where+" · "+w.spanX+" × "+w.spanY+" 格，长按可移动或调整大小。\n\n"
                        + help + "只在格子内运行，不开启全局悬浮窗，也不更换壁纸。")
                .setNegativeButton("取消",null)
                .setPositiveButton("添加",(d,i) -> {
                    if (!baseline.equals(HomeLayout.saved(ui)) || HomeSync.running()) {
                        message(ui,"桌面布局正在更新，请稍后重新添加");
                        return;
                    }
                    Widget card = w;
                    if (demo) {
                        String saved = null;
                        for (String key : CodeBook.ids(ui)) {
                            if (source.equals(CodeBook.load(ui,key))) { saved=key; break; }
                        }
                        if (saved==null) {
                            try { saved=CodeBook.create(ui,source); }
                            catch (java.io.IOException e) { message(ui,e.getMessage()); return; }
                        }
                        card=new Widget(w.idKey,0,CODE+saved,w.page,w.col,w.row,w.spanX,w.spanY);
                        HomeInputs.save(ui,card.idKey,HomeInputs.fingerprint(card,source),HomeInputs.DEMO);
                    } else if (task == null && !source.equals(CodeBook.load(ui,id))) {
                        message(ui,"作品已变化，请重新选择"); return;
                    }
                    place(ui,layout,card,task);
                    HomeLayout.cleanup(ui);
                    if (grid != null && ui instanceof LauncherActivity launcher) launcher.revealWork(w.idKey);
                    else ui.startActivity(DesktopPreviewActivity.combined(ui).putExtra("revealWork",w.idKey));
                }).show();
        prompt.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    static void place(Context c, HomeLayout layout, Widget w, TaskBook.Entry task) {
        if (task != null) effects(c).edit().putString(w.idKey,task.encode()).apply();
        if (w.page == layout.pages.size()) layout.insertPage(w.page);
        layout.widgets.add(w);
        layout.save(c);
    }

    private static void message(Context c, String text) {
        Toast.makeText(c,text,Toast.LENGTH_LONG).show();
    }
}
