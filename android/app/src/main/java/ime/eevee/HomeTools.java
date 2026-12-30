package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.content.res.ColorStateList;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.List;
import java.util.Locale;
import java.util.Date;

/** Search and shortcuts are native controls. Neither query text nor a widget's RemoteViews enter JS. */
final class HomeTools {
    private final LauncherActivity ui;
    private final LauncherGrid grid;
    private final HomeWidgets widgets;
    private View bar;
    private android.app.Dialog dialog;
    private String geometry;
    private int dx,dy;

    HomeTools(Activity owner, LauncherGrid grid) {
        ui = (LauncherActivity)owner;
        this.grid = grid;
        widgets = new HomeWidgets(ui);
    }
    void start() { widgets.start(); }
    void stop() { widgets.stop(); }
    void close() { dismiss(); widgets.close(); }
    boolean showing() { return dialog != null && dialog.isShowing(); }
    void dismiss() {
        if (dialog!=null) dialog.dismiss();
        dialog=null;
    }
    int dp(int n) { return Math.round(ui.getResources().getDisplayMetrics().density*n); }

    void searchBar(HomeLayout layout, int height, int bottom) {
        if (bar != null) grid.removeView(bar);
        bar = null;
        if (layout==null || !layout.searchBar || height<=0) return;
        boolean compact = layout.style==HomeStyle.XIAOMI && !layout.searchTop;
        TextView search = new TextView(ui);
        search.setText(compact && layout.search==HomeLayout.Search.APPS ? "搜索" : layout.search.title);
        int fg = compact ? Color.WHITE : 0xff212b3d;
        search.setTextColor(fg);
        search.setTextSize(compact ? 14 : 15);
        search.setGravity(compact ? Gravity.CENTER : Gravity.START|Gravity.CENTER_VERTICAL);
        search.setSingleLine();
        search.setPadding(dp(compact ? 15 : 18),0,dp(compact ? 15 : 16),0);
        Drawable glyph = ui.getDrawable(switch(layout.search) {
            case CHAT -> R.drawable.home_chat;
            case TERMINAL -> R.drawable.home_terminal;
            default -> R.drawable.home_search;
        }).mutate();
        glyph.setTint(fg);
        glyph.setBounds(0,0,dp(19),dp(19));
        search.setCompoundDrawablesRelative(glyph,null,null,null);
        search.setCompoundDrawablePadding(dp(8));
        GradientDrawable pill=new GradientDrawable();
        pill.setColor(compact ? 0x8c101626 : 0xecffffff);
        pill.setCornerRadius(dp(26));
        pill.setStroke(dp(1),0x4dffffff);
        search.setBackground(new RippleDrawable(ColorStateList.valueOf(0x30101a38),pill,null));
        search.setFocusable(true);
        search.setContentDescription(layout.search.title+"，长按"+layout.searchHold.title);
        search.setOnClickListener(v -> {
            switch(layout.search) {
                case APPS -> grid.search();
                case CHAT -> ui.desktopAction(HomeLayout.Action.CHAT);
                case TERMINAL -> ui.terminal();
                case WEB -> ui.startActivity(new Intent(ui,WebActivity.class)
                        .putExtra("focusWebSearch",true).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            }
        });
        search.setOnLongClickListener(v -> {
            if (!ui.handleSearchHold()) ui.desktopAction(layout.searchHold);
            return true;
        });
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(compact ? -2 : -1,
                Math.max(1,Math.min(height,dp(46))),
                Gravity.CENTER_HORIZONTAL|(layout.searchTop ? Gravity.TOP : Gravity.BOTTOM));
        lp.leftMargin=lp.rightMargin=dp(22);
        int pad=(height-lp.height)/2;
        if (layout.searchTop) lp.topMargin=pad;
        else lp.bottomMargin=bottom+pad;
        bar=search;
        grid.addView(bar,lp);
    }

    void mount(FrameLayout sheet, HomeLayout.Widget w, int top,int width,int height,int cols,int rows) {
        int x = width*w.col/cols, y = height*w.row/rows, gap = dp(5);
        int sx=Math.max(1,width*(w.col+w.spanX)/cols-x-2*gap);
        int sy=Math.max(1,height*(w.row+w.spanY)/rows-y-2*gap);
        View tile=widgets.create(w,sx,sy);
        tile.setTag(w);
        tile.setClickable(true);
        tile.setOnLongClickListener(v -> { widgetMenu(w); return true; });
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(sx,sy,Gravity.TOP | Gravity.START);
        lp.leftMargin=x+gap;
        lp.topMargin=top+y+gap;
        sheet.addView(tile,lp);
    }

    private void widgetMenu(HomeLayout.Widget w) {
        if (showing() || ui.isFinishing() || ui.isDestroyed()) return;
        dialog=new AlertDialog.Builder(ui).setTitle(widgets.label(w))
                .setItems(new String[]{"编辑位置与大小","添加 AI 功能","添加其他小组件"},(d,key) -> {
                    if (key==0) ui.layoutEditor();
                    if (key==1) extend("桌面小组件（"+w.position()+"）");
                    if (key==2) ui.pickWidget();
                }).setNegativeButton("取消",null).show();
    }

    void extend(String where) {
        ui.startActivity(TerminalCompose.open(ui,"伊布桌面，保留现有布局，为"+where+"添加功能，")
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }

    void shortcuts() {
        if (showing() || ui.isFinishing()) return;
        ActionSheet panel=new ActionSheet(ui);
        dialog=panel;
        panel.title(new java.text.SimpleDateFormat("M 月 d 日   EEEE",Locale.CHINA).format(new Date()),
                "快捷页 · 在手势设置中可更改",false);
        LinearLayout quick=panel.group();
        panel.link(panel.item(quick),panel.icon(R.drawable.home_search,panel.accent,22),"搜索应用","查找本机应用",() -> {
            panel.dismiss();
            grid.search();
        });
        panel.link(panel.item(quick),panel.icon(R.drawable.home_chat,panel.accent,22),"和伊布聊聊","打开对话",() -> {
            panel.dismiss();
            ui.desktopAction(HomeLayout.Action.CHAT);
        });
        panel.link(panel.item(quick),panel.icon(R.drawable.home_desktop,panel.accent,22),"添加小组件","时钟、天气等已安装组件",() -> {
            panel.dismiss();
            ui.pickWidget();
        });
        List<DesktopTask> tasks=DesktopTask.all(ui);
        if (!tasks.isEmpty()) {
            panel.section("桌面作品","点按管理");
            LinearLayout list=panel.group();
            for (DesktopTask task : tasks)
                panel.link(panel.item(list),panel.icon(R.drawable.home_code,panel.accent,20),
                    CodeBook.title(task.source), task.layer ? "叠加功能" : "基础场景",
                    () -> { panel.dismiss(); DesktopManager.details(ui,task); });
        }
        panel.primary("打开伊布终端",() -> { panel.dismiss(); ui.terminal(); });
        panel.show();
    }

    // Decorative guests receive only anonymous bounding boxes in the host's dp coordinates.
    void invalidate() { geometry = null; }
    String geometry(FrameLayout sheet, int left,int top) {
        if (geometry!=null && dx==left && dy==top) return geometry;
        dx=left;
        dy=top;
        StringBuilder json=new StringBuilder(",\"searchBar\":");
        if (bar==null) json.append("null");
        else box(json,bar,"search");
        json.append(",\"widgets\":[");
        int count=0;
        for (int i=0; i<sheet.getChildCount(); i++) {
            View tile=sheet.getChildAt(i);
            if (!(tile.getTag() instanceof HomeLayout.Widget w)) continue;
            if (count++>0) json.append(',');
            box(json,tile,w.position());
        }
        String result=json.append(']').toString();
        if ((bar==null || bar.isLaidOut()) && !grid.isLayoutRequested()) geometry=result;
        return result;
    }

    private void box(StringBuilder b,View tile,String slot) {
        float density=ui.getResources().getDisplayMetrics().density;
        b.append("{\"slot\":\"").append(slot).append("\",\"x\":").append((tile.getLeft()+dx)/density)
                .append(",\"y\":").append((tile.getTop()+dy)/density)
                .append(",\"w\":").append(tile.getWidth()/density)
                .append(",\"h\":").append(tile.getHeight()/density).append('}');
    }
    View target(FrameLayout sheet,float x,float y) {
        if (bar!=null && inside(bar,x,y)) return bar;
        for (int i=sheet.getChildCount()-1; i>=0; i--) {
            View child=sheet.getChildAt(i);
            if (!(child.getTag() instanceof HomeLayout.Widget)) break;
            if (inside(child,x,y)) return child;
        }
        return null;
    }
    private static boolean inside(View v,float x,float y) {
        return x>=v.getLeft() && x<v.getRight() && y>=v.getTop() && y<v.getBottom();
    }
}
