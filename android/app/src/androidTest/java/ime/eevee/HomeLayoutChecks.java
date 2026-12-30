package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;

import java.util.Arrays;
import java.util.List;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;
import ime.eevee.HomeLayout.Cell;

final class HomeLayoutChecks {
    static void run(Instrumentation test) {
        controls();
        for (String prompt : new String[]{"让桌面搜索框周围飘着星星", "在主屏时钟小组件四周画随音乐跳动的光环",
                "伊布桌面，保留现有布局，为桌面小组件（p1r1c1）添加功能，画一个光环"}) {
            require(TerminalRoute.pick(prompt,true).kind==TerminalRoute.Kind.CAMERA_CODE
                    && DesktopTask.requested(prompt) && !DesktopTask.redesign(prompt),"extend inherited controls");
        }
        require(!DesktopTask.requested("做一个桌面时钟小组件"), "keep standalone widget route");
        require(HomeStyle.detect("Redmi","Xiaomi")==HomeStyle.XIAOMI && HomeStyle.detect("OnePlus","unknown")==HomeStyle.OPPO
                && HomeStyle.detect("iQOO","unknown")==HomeStyle.VIVO && HomeStyle.detect("unknown","x")==HomeStyle.GENERIC,"brand");
        HomeLayout l = HomeLayout.create(HomeStyle.XIAOMI).blank(2);
        Cell[] a = l.pages.get(0), b = l.pages.get(1);
        a[1] = new Cell("test/One");
        a[2] = new Cell("test/Two");
        require(HomeLayout.move(a,1,a,2,true) && a[1]==null && a[2].folder(),"folder merge");
        require(HomeLayout.move(a,2,l.dock,1,false) && l.dock[1].items.size()==2,"dock");
        for (int i=0; i<a.length; i++) a[i]=new Cell("test/Item"+i);
        b[0] = new Cell("test/Fixed");
        HomeLayout small = l.resized(4,4,0);
        require(small.pages.get(1)[0].items.contains("test/Fixed"),"preserve next page");
        require(small.pages.get(1)[9].folder(),"dock overflow");
        for (HomeStyle style : HomeStyle.values()) {
            l.useStyle(style);
            String s = l.encode();
            require(s.equals(HomeLayout.decode(s).encode()), "round trip " + style);
        }
        require(HomeLayout.decode(l.encode().replace("\"cols\":4","\"cols\":0"))==null,"reject corrupt grid");
        Context c = test.getTargetContext();
        SharedPreferences prefs = c.getSharedPreferences("home_workspace",0);
        String old = prefs.getString("layout",null), previous = prefs.getString("previous",null);
        try {
            l.save(c);
            HomeLayout.reset(c);
            require(HomeLayout.load(c)==null,"reset");
            HomeLayout.undo(c);
            require(l.encode().equals(HomeLayout.saved(c)),"restore");
            verifyPreview(test,c);
        } finally {
            prefs.edit().putString("layout",old).putString("previous",previous).apply();
        }
    }

    private static void controls() {
        HomeLayout l = HomeLayout.create(HomeStyle.XIAOMI).blank(2);
        l.searchBar=true;
        l.searchTop=true;
        l.search=HomeLayout.Search.WEB;
        l.searchHold=HomeLayout.Action.TERMINAL;
        HomeLayout.Widget first=new HomeLayout.Widget("unique",73,"widgets/.Clock",0,0,0,2,2);
        l.widgets.add(first);
        require(l.fits(first.moved(1,1,1)) && !l.fits(first.resized(5,1)),"widget size");
        require(!l.fits(new HomeLayout.Widget("second",74,"widgets/.Other",0,1,1,2,1)),"widget collision");
        l.add(new Cell("tools/.Camera"),0);
        require(l.pages.get(0)[2]!=null && !l.fits(first.moved(0,1,0)),"skip widget in first free space");
        l.insertPage(0);
        l.swapPages(1,2);
        require(l.widgetAt(2,1,1)!=null && l.pages.get(2)[2]!=null,"reorder with widget");
        l.removePage(0);
        HomeLayout copy=HomeLayout.decode(l.encode());
        require(copy!=null && copy.widgetAt(1,1,1).widgetId==73 && copy.searchTop &&
                copy.search==HomeLayout.Search.WEB && copy.searchHold==HomeLayout.Action.TERMINAL,"save options");
        require(copy.resized(5,6,5).widgets.size()==1 && copy.blank(1).widgets.isEmpty(),"new layout clears bindings");
        copy.removePage(1);
        require(copy.widgets.isEmpty(),"delete page");
        try {
            org.json.JSONObject data = new org.json.JSONObject(l.encode()).put("version",1);
            data.getJSONArray("gestures").remove(5);
            HomeLayout migrated=HomeLayout.decode(data.toString());
            require(migrated!=null && !migrated.searchBar && migrated.widgets.isEmpty()
                    && migrated.pages.get(1)[2]!=null && migrated.gestures.length==6,"v1 migration");
        } catch (org.json.JSONException e) { throw new AssertionError(e); }
    }

    private static LauncherGrid grid(View v) {
        if (v instanceof LauncherGrid g) return g;
        if (v instanceof ViewGroup group) for (int i=0;i<group.getChildCount();i++) {
            LauncherGrid child=grid(group.getChildAt(i));
            if(child!=null) return child;
        }
        return null;
    }

    private static void await(Instrumentation test, BooleanSupplier ready, String label) {
        AtomicReference<Boolean> result = new AtomicReference<>(false);
        for (int i=0; i<125; i++) {
            test.runOnMainSync(() -> result.set(ready.getAsBoolean()));
            if (result.get()) return;
            SystemClock.sleep(50);
        }
        throw new AssertionError("inherited desktop: "+label);
    }

    private static void touch(LauncherGrid g, long start, int action, float x, float y) {
        MotionEvent e = MotionEvent.obtain(start, SystemClock.uptimeMillis(),action,x,y,0);
        g.dispatchTouchEvent(e);
        e.recycle();
    }

    private static void verifyPreview(Instrumentation test, Context c) {
        List<LocalOpen.App> apps = LocalOpen.launchers(c);
        apps.removeIf(app -> c.getPackageName().equals(app.component.getPackageName()));
        require(!apps.isEmpty(),"launcher inventory");
        String one = apps.get(0).component.flattenToString();
        String two = new android.content.ComponentName(c,MainActivity.class).flattenToString();
        HomeLayout layout = HomeLayout.create(HomeStyle.XIAOMI).blank(2);
        layout.pages.get(0)[5] = new Cell(one);
        layout.pages.get(1)[11] = new Cell("私有名称",Arrays.asList(one,two));
        layout.dock[3] = new Cell(two);
        layout.searchBar=true;
        layout.searchTop=true;
        layout.widgets.add(new HomeLayout.Widget("private",2147483610,"example/.Missing",0,2,2,2,2));
        layout.save(c);
        String html="""
              <!doctype html><html><head><meta name="eevee-desktop"><title>位置测试</title></head><body>
              <script>let turn=14;ee.onDesktop(f=>{
                if(f.gesture && f.gesture.type==="hold" && f.gesture.index===1)turn=26;
                if(f.gesture && f.gesture.type==="searchHold")turn=31;
                if(!f.searchBar || f.searchBar.w<=0 || (f.page===0 && f.widgets[0]?.slot!=='p1r3c3'))return {scene:f.icons.map(a=>[a.x,a.y,0,1])};
                return {controls:{hold:true,holdSlot:"d4",searchHold:true},scene:f.icons.map(a=>[a.x,a.y,
                  f.inherited && f.dockCount===5 ? a.slot==='d4' && a.dock ? turn : a.folder ? 8 : 4 : 0,1])};
              });</script></body></html>
              """;
        DesktopPreviewActivity ui = (DesktopPreviewActivity)test.startActivitySync(
                DesktopPreviewActivity.preview(c,html).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref=new AtomicReference<>();
            await(test,() -> {
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                ref.set(g);
                return g!=null && g.inherited() && g.icons().size()==2 && g.icons().get(1).getRotation()==14;
            },"runtime sees dock");
            LauncherGrid g=ref.get();
            test.runOnMainSync(() -> {
                String json=g.anchors(0,0);
                require(json.contains("p1r2c2") && json.contains("d4") && !json.contains(one),"sparse labels");
                View dock=g.icons().get(1);
                int[] pos = new int[2];
                dock.getLocationOnScreen(pos);
                long now = SystemClock.uptimeMillis();
                MotionEvent event = MotionEvent.obtain(now,now,MotionEvent.ACTION_DOWN,
                        pos[0]+dock.getWidth()*.5f,pos[1]+dock.getHeight()*.5f,0);
                ui.dispatchTouchEvent(event);
                require(!ui.customHold(-1) && !ui.customHold(0) && ui.customHold(1),"only selected slot claims hold");
                event.setAction(MotionEvent.ACTION_UP);
                ui.dispatchTouchEvent(event);
                event.recycle();
            });
            await(test,() -> g.icons().get(1).getRotation()==26,"scoped hold executed");
            test.runOnMainSync(() -> {
                String controls=g.controlsGeometry(0,0);
                require(controls.contains("searchBar") && controls.contains("p1r3c3") &&
                        !controls.contains("example") && !controls.contains("private") &&
                        !controls.contains("2147483610"),"widget data stays native");
                require(ui.handleSearchHold(),"scripted search");
            });
            await(test,() -> g.icons().get(1).getRotation()==31,"bar hold executed");
            test.runOnMainSync(() -> {
                View dock=g.icons().get(1);
                g.dragPage(-g.getWidth()*.45f);
                require(((View)dock.getParent()).getTranslationX()==0,"fixed dock");
                g.finishPageDrag(false);
            });
            await(test,() -> !g.paging() && g.pageIndex()==1 && g.icons().size()==2 && g.icons().get(0).getRotation()==8,"folder pose");
            test.runOnMainSync(() -> {
                require(!g.anchors(0,0).contains("私有名称") && g.anchors(0,0).contains("p2r3c4"),"folder privacy");
                require(g.controlsGeometry(0,0).contains("\"widgets\":[]"),"widget stays on first page");
                View tile=g.icons().get(0);
                float x=tile.getLeft()+tile.getWidth()*.5f, y=tile.getTop()+tile.getHeight()*.5f;
                require(g.hit(x,y)==0,"hit");
                long start=SystemClock.uptimeMillis();
                touch(g,start,MotionEvent.ACTION_DOWN,x,y);
                tile.performLongClick();
                require(g.arranging(),"hold to move");
                touch(g,start,MotionEvent.ACTION_MOVE,x-g.getWidth()*.25f,y);
                touch(g,start,MotionEvent.ACTION_UP,x-g.getWidth()*.25f,y);
                require(!g.arranging() && HomeLayout.load(c).pages.get(1)[10].folder(),"persist drag");
            });
            await(test,() -> g.icons().get(0).isLaidOut() && g.icons().get(0).getRotation()==8,"runtime rebind");
            test.runOnMainSync(() -> g.icons().get(0).performLongClick());
            await(test,() -> !ui.hasWindowFocus(),"folder menu");
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }
    private static void require(boolean ok,String message) {
        if(!ok) throw new AssertionError("Inherited desktop: "+message);
    }
}
