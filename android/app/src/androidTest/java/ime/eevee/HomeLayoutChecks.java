package ime.eevee;

import android.app.Instrumentation;
import android.appwidget.AppWidgetHost;
import android.appwidget.AppWidgetManager;
import android.content.ComponentName;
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
import ime.eevee.HomeLayout.Widget;

final class HomeLayoutChecks {
    static void run(Instrumentation test) {
        run(test,false);
    }

    static void run(Instrumentation test, boolean miniWidgetHost) {
        controls();
        widgetPlans();
        bidirectionalPlans();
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
            verifyPaging(test,c);
            verifyReorder(test,c);
            if (miniWidgetHost) verifyMiniHost(test,c);
            else {
                verifyWidgetYield(test,c,new Widget("left",2147483607,"example/.Left",0,0,0,2,1));
                verifyWidgetDrag(test,c,new Widget("drag",2147483609,"example/.Missing",0,0,0,2,1));
            }
            verifyWorkWidgets(test,c);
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

    private static void widgetPlans() {
        HomeLayout full = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,4).blank(2);
        Widget source = new Widget("duo", 101, "sample/.Duo", 0,2,3,2,1);
        Widget fixed = new Widget("clock", 102, "sample/.Clock", 0,0,0,2,2);
        full.widgets.add(source);
        full.widgets.add(fixed);
        full.dock[0] = new Cell("app/Dock");
        for (int p=0; p<2; p++) for (int i=0; i<16; i++) {
            if (full.widgetAt(p,i%4,i/4)==null) full.pages.get(p)[i]=new Cell("app/Page"+p+"item"+i);
        }
        full.pages.get(0)[6] = new Cell("Folder",Arrays.asList("app/F1","app/F2"));
        String initial = full.encode();
        WidgetPlacement push = WidgetPlacement.plan(full,source,source.moved(0,1,1));
        require(push!=null && push.moves.containsKey(fixed) && push.moves.get(fixed).page==0
                && push.overflow==0 && initial.equals(full.encode()),"larger neighbour yields in place");
        Widget grow = WidgetFrame.resize(source,WidgetFrame.LEFT | WidgetFrame.TOP,-1,-1,4,4);
        require(grow.col==1 && grow.row==2 && grow.spanX==3 && grow.spanY==2,"corner resizes two sides");
        WidgetPlacement larger = WidgetPlacement.plan(full,source,grow);
        require(larger!=null && larger.overflow==4 && larger.overflowPage==2
                && initial.equals(full.encode()), "growth is a preview until release");
        larger.apply(full);
        require(full.pages.size()==3 && full.pages.get(2)[3]!=null && full.fits(grow), "growth uses one extra page");
        HomeLayout limited = HomeLayout.decode(initial);
        while (limited.pages.size()<12) {
            limited.insertPage(limited.pages.size());
            Arrays.fill(limited.pages.get(limited.pages.size()-1),new Cell("app/Blocked"));
        }
        require(WidgetPlacement.plan(limited,limited.widgets.get(0),grow)==null,"no room leaves grid intact");
        HomeLayout cross = HomeLayout.decode(initial);
        WidgetPlacement exchange = WidgetPlacement.plan(cross,cross.widgets.get(0),source.moved(1,1,1));
        require(exchange.overflowPage==0 && exchange.overflow==2, "full page uses original footprint");
        exchange.apply(cross);
        require(cross.pages.get(0)[14].items.contains("app/Page1item5") && cross.pages.get(0)[15].items.contains("app/Page1item6")
                && cross.pages.get(1)[5]==null && cross.pages.get(1)[6]==null, "cross-page exchange");
        // Exercise all valid rectangles from the same crowded state. Every
        // existing cell must still occur exactly once, including folders.
        for (int p=0;p<=2;p++) for (int row=0;row<4;row++) for (int col=0;col<4;col++)
            for (int h=1;h<=4-row;h++) for (int w=1;w<=4-col;w++) {
                HomeLayout l = HomeLayout.decode(initial);
                Widget a = l.widgets.get(0);
                Widget b = a.moved(p,col,row).resized(w,h);
                WidgetPlacement plan = WidgetPlacement.plan(l,a,b);
                require(plan!=null && initial.equals(l.encode()),"preview every destination without writing");
                java.util.HashSet<Cell> remaining = new java.util.HashSet<>();
                for (Cell[] page : l.pages) for (Cell cell : page) if (cell!=null) remaining.add(cell);
                plan.apply(l);
                for (Cell[] page : l.pages) for (Cell cell : page) if (cell!=null)
                    require(remaining.remove(cell),"no duplicate icons");
                Widget other = l.widgets.get(1);
                require(remaining.isEmpty() && l.widgets.get(0)==b && l.fits(b) && l.fits(other)
                        && other.widgetId==fixed.widgetId && other.spanX==2 && other.spanY==2
                        && l.dock[0].items.contains("app/Dock") && HomeLayout.decode(l.encode())!=null,"lossless widget move");
            }
    }

    private static void bidirectionalPlans() {
        HomeLayout layout = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,4).blank(2);
        Widget a = new Widget("a",11,"sample/.Clock",0,0,0,2,1);
        Widget b = new Widget("b",12,"sample/.Duo",0,2,0,2,1);
        Widget c = new Widget("c",13,"sample/.Weather",1,0,2,2,1);
        layout.widgets.addAll(Arrays.asList(a,b,c));
        for (int p=0; p<2; p++) for (int i=0; i<16; i++)
            if (layout.widgetAt(p,i%4,i/4)==null) layout.pages.get(p)[i] = new Cell("app/P"+p+"item"+i);
        layout.dock[0] = new Cell("Folder",Arrays.asList("app/F1","app/F2"));
        String initial = layout.encode();
        for (Widget hit : new Widget[]{b,c}) {
            HomeLayout l = HomeLayout.decode(initial);
            WidgetPlacement swap = WidgetPlacement.plan(l,l.widgets.get(0),a.moved(hit.page,hit.col,hit.row));
            require(swap!=null && swap.overflow==0 && swap.moves.size()==1,"direct exchange");
            swap.apply(l);
            require(l.widgetAt(0,0,0).widgetId==hit.widgetId && l.widgetAt(hit.page,hit.col,hit.row).widgetId==11
                    && HomeLayout.decode(l.encode())!=null,"swap preserves widget IDs and icons");
        }
        // An icon or folder from this page, another page, or the dock can take
        // either half of either widget. Check the exact set of cell objects.
        for (int origin=-1; origin<2; origin++) for (int to=0; to<4; to++) {
            HomeLayout l = HomeLayout.decode(initial);
            Cell[] from = origin<0 ? l.dock : l.pages.get(origin);
            int index = origin<0 ? 0 : 14;
            Cell held = from[index];
            java.util.HashSet<Cell> body = new java.util.HashSet<>();
            for (Cell[] page : l.pages) for (Cell cell : page) if (cell!=null) body.add(cell);
            body.add(l.dock[0]);
            WidgetPlacement push = WidgetPlacement.icon(l,from,index,0,to);
            require(push!=null && !push.moves.isEmpty() && initial.equals(l.encode()),"preview icon over widget");
            push.apply(l);
            require(l.pages.get(0)[to]==held && l.widgetAt(0,to,0)==null && l.pages.size()==2
                    && HomeLayout.decode(l.encode())!=null,"held cell lands on target");
            for (Cell[] page : l.pages) for (Cell cell : page) if (cell!=null)
                require(body.remove(cell),"icon appears once");
            require(body.remove(l.dock[0]) && body.isEmpty(),"reuse lifted vacancy and preserve dock");
        }
        WidgetPlacement both = WidgetPlacement.plan(layout,c,c.moved(0,1,0));
        require(both!=null && both.moves.size()==2 && both.overflow==2,"two neighbours yield together");
        both.apply(layout);
        require(layout.widgetAt(0,1,0).widgetId==13 && HomeLayout.decode(layout.encode())!=null,"multiple neighbours saved");

        HomeLayout dense = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0).blank(1);
        for (int i=0; i<4; i++) dense.widgets.add(new Widget("row"+i,31+i,"app/.Row",0,0,i,3,1));
        dense.pages.get(0)[3] = new Cell("app/Held");
        WidgetPlacement chain = WidgetPlacement.icon(dense,dense.pages.get(0),3,0,1);
        require(chain!=null && chain.moves.size()==1 && chain.moves.values().iterator().next().page==1,
                "no local rectangle uses a new page");
        chain.apply(dense);
        require(dense.pages.size()==2 && dense.widgetAt(1,0,0).widgetId==31
                && HomeLayout.decode(dense.encode())!=null,"moved widget retained on new page");

        HomeLayout chainLayout = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0);
        chainLayout.widgets.addAll(Arrays.asList(
                new Widget("square",50,"app/.Square",0,0,0,2,2),
                new Widget("bar",51,"app/.Bar",0,0,2,2,1),
                new Widget("wide",52,"app/.Wide",0,2,0,2,4)));
        chainLayout.pages.get(0)[12] = new Cell("app/Slide");
        WidgetPlacement slide = WidgetPlacement.icon(chainLayout,chainLayout.pages.get(0),12,0,5);
        require(slide!=null && slide.moves.size()==2,"neighbouring widgets can yield as a chain");
        slide.apply(chainLayout);
        require(chainLayout.pages.size()==1 && chainLayout.widgetAt(0,0,2).widgetId==50
                && chainLayout.widgetAt(0,0,0).widgetId==51 && HomeLayout.decode(chainLayout.encode())!=null,
                "fragmented page repacks without spilling");

        HomeLayout limited = HomeLayout.create(HomeStyle.XIAOMI).resized(6,8,1).blank(12);
        for (int p=0; p<12; p++) limited.widgets.add(new Widget("all"+p,60+p,"app/.Full",p,0,0,6,8));
        limited.dock[0] = new Cell("app/Last");
        String unchanged = limited.encode();
        require(WidgetPlacement.icon(limited,limited.dock,0,11,47)==null && unchanged.equals(limited.encode()),
                "no whole rectangle on twelve pages cancels without a write");
    }

    private static View findWidget(LauncherGrid g) {
        if (g==null || g.icons().isEmpty()) return null;
        ViewGroup sheet=(ViewGroup)g.icons().get(0).getParent();
        for (int i=0;i<sheet.getChildCount();i++)
            if (sheet.getChildAt(i).getTag() instanceof Widget) return sheet.getChildAt(i);
        return null;
    }

    // Opt in on a disposable device with widget binding already allowed for the test host.
    private static void verifyMiniHost(Instrumentation test, Context c) {
        AppWidgetHost host = new AppWidgetHost(c,HomeWidgets.HOST);
        int id = host.allocateAppWidgetId();
        ComponentName provider = new ComponentName(c,MiniWidget.class);
        AtomicReference<String> key = new AtomicReference<>();
        try {
            require(AppWidgetManager.getInstance(c).bindAppWidgetIdIfAllowed(id,provider),"bind MiniWidget");
            test.runOnMainSync(() -> {
                try {
                    key.set(MiniStore.create(c,MiniSpec.parse(MiniDesign.EXAMPLES[1])));
                    require(MiniWidget.bind(c,id,key.get()),"link test recipe");
                } catch (java.io.IOException badRecipe) { throw new AssertionError(badRecipe); }
            });
            Widget mini = new Widget("left",id,provider.flattenToString(),0,0,0,2,1);
            verifyWidgetYield(test,c,mini);
            verifyWidgetDrag(test,c,mini);
            require(MiniWidget.owned(c,id),"host binding survived reflow");
        } finally {
            host.deleteAppWidgetId(id);
            if (key.get()!=null) test.runOnMainSync(() -> MiniStore.delete(c,key.get()));
        }
    }

    // RemoteViews can be a separate view namespace. Search inside the hosted
    // card so that the check also exercises its actual visible contents.
    private static View miniText(View view, String text) {
        if (view == null || !view.isShown()) return null;
        if (view instanceof android.widget.TextView label && text.contentEquals(label.getText())) return view;
        if (view instanceof ViewGroup group) for (int i=0; i<group.getChildCount(); i++) {
            View found = miniText(group.getChildAt(i),text);
            if (found != null) return found;
        }
        return null;
    }

    // Opt-in on a disposable AVD with simulated front/back cameras and CAMERA already granted.
    static void interactive(Instrumentation test) throws Exception {
        require(android.os.Build.HARDWARE.contains("ranchu"),"use an emulator with synthetic cameras");
        Context c=test.getTargetContext();
        SharedPreferences prefs=c.getSharedPreferences("home_workspace",0);
        String old=prefs.getString("layout",null), prev=prefs.getString("previous",null);
        String source="""
                <html><title>互动验证</title><body><script>
                let motion=false, music=false, lens='', sound=false, sent=false;
                ee.onCamera(f=>{
                  const next=f && f.image ? (f.front?'front':'back') : 'off';
                  if(lens!==next){lens=next;ee.set('lens',next)}
                });
                ee.onSensors(s=>{if(s.tiltAvailable&&!motion){motion=true;ee.set('tilted',true)}});
                ee.onMusic(m=>{
                  if(m.status==='demo'&&!music){music=true;ee.set('beat',true)}
                  if(m.status==='live'||m.status==='silent'||m.status==='unavailable'){
                    if(!ee.get('playback'))ee.set('playback',m.status)
                    if(!sent && ee.sound.enabled){
                      sent=ee.sound.play({id:'probe',wave:'sine',freq:760,gain:.18,duration:1.2});
                    }
                    if(m.status==='live'&&m.mid>0&&!ee.get('measured'))ee.set('measured',m.mid)
                  }
                });
                setInterval(()=>{if(ee.sound.enabled!==sound){sound=!sound;ee.set('audible',sound)}},100);
                ee.set('mounted',true)
                </script></body></html>
                """;
        String id=CodeBook.create(c,source);
        HomeLayout l=HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0).blank(2);
        List<LocalOpen.App> apps=LauncherAppsStore.inventory(c);
        for(int i=0;i<2;i++) l.pages.get(i)[15]=new Cell(apps.get(i).component.flattenToString());
        Widget w=HomeWork.findSpace(l,0,HomeWork.CODE+id,3,2);
        HomeWork.place(c,l,w,null);
        LauncherActivity ui=(LauncherActivity)test.startActivitySync(new Intent(c,LauncherActivity.class)
                .setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<HomeInputs> ref=new AtomicReference<>();
            await(test,()->{
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                if(g==null || g.tools==null) return false;
                ref.set(g.tools.inputs);
                return ui.hasWindowFocus() && g.tools.inputs.find(w)!=null && CodeBook.data(c,id).contains("mounted");
            },"widget mounted");
            HomeInputs inputs=ref.get();
            require(!CodeBook.data(c,id).matches(".*(front|back|tilted|beat|audible).*"),"default off");
            HomeInputs.Options demo=new HomeInputs.Options(1<<Signal.TILT.ordinal(),true,HomeInputs.Music.DEMO);
            test.runOnMainSync(()->inputs.configure(inputs.find(w),demo,HomeInputs.Lens.FRONT));
            await(test,()->{
                String data=CodeBook.data(c,id);
                return data.contains("front") && data.contains("tilted") && data.contains("beat")
                        && data.contains("\"audible\":true");
            },"front camera, sensor and demo data");
            String rev=HomeInputs.fingerprint(w,CodeBook.load(c,id));
            require(HomeInputs.read(c,w.idKey,rev).equals(demo)
                    && HomeInputs.read(c,w.idKey,HomeInputs.fingerprint(w,source+" ")).equals(HomeInputs.NONE)
                    && HomeInputs.read(c,"other",rev).equals(HomeInputs.NONE),"scoped to one widget revision");
            test.runOnMainSync(()->inputs.focus(false));
            await(test,()->CodeBook.data(c,id).contains("off") && CodeBook.data(c,id).contains("\"audible\":false"),
                    "lost focus stops capture and sound");
            test.runOnMainSync(()->inputs.focus(true));
            await(test,()->CodeBook.data(c,id).contains("\"audible\":true"),"sound restored");
            SystemClock.sleep(400);
            require(CodeBook.data(c,id).contains("off"),"camera does not restart");
            test.runOnMainSync(()->inputs.configure(inputs.find(w),
                    new HomeInputs.Options(0,true,HomeInputs.Music.LIVE),HomeInputs.Lens.BACK));
            await(test,()->CodeBook.data(c,id).contains("\"back\"") && CodeBook.data(c,id).contains("playback"),
                    "rear camera and playback status");
            await(test,()->CodeBook.data(c,id).contains("measured"),"synth tone in playback spectrum");
            android.util.Log.i("WidgetChecks","received "+CodeBook.data(c,id));
            test.runOnMainSync(()->{
                inputs.stopCamera();
                inputs.configure(inputs.find(w),HomeInputs.NONE,HomeInputs.Lens.OFF);
            });
            await(test,()->CodeBook.data(c,id).contains("off"),"stop camera");
        } catch(AssertionError failure) {
            throw new AssertionError(failure.getMessage()+" data="+CodeBook.data(c,id),failure);
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
            HomeInputs.save(c,w.idKey,"",HomeInputs.NONE);
            test.runOnMainSync(()->CodeBook.delete(c,id));
            // Instrumentation exits immediately after this check. Flush asynchronous test saves.
            c.getSharedPreferences("code_works_v1",0).edit().commit();
            c.getSharedPreferences("home_widget_inputs",0).edit().commit();
            prefs.edit().putString("layout",old).putString("previous",prev).commit();
        }
    }

    private static void verifyWorkWidgets(Instrumentation test, Context c) {
        String id;
        try {
            id = CodeBook.create(c,"<html><title>分屏</title><body style='background:#68c'>"
                    + "<script>if(ee.widget && ee.floating && ee.windowId==='main'){"
                    + "ee.createWindow('mini',{width:52,height:44});ee.set('ready','mounted')}"
                    + "</script></body></html>");
        } catch (java.io.IOException invalid) { throw new AssertionError(invalid); }
        try {
            HomeLayout l = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0);
            Widget effect=HomeWork.findSpace(l,0,HomeWork.EFFECT,2,1);
            HomeWork.place(c,l,effect,TaskBook.sample(0));
            Widget code=HomeWork.findSpace(l,0,HomeWork.CODE+id,2,1);
            HomeWork.place(c,l,code,null);
            require(HomeLayout.load(c).widgets.size()==2 && effect.col==0 && code.col==2
                    && HomeWork.effect(c,effect).sample==0 && HomeWork.title(c,code).equals("分屏"),"local works coexist");
            require(HomeLayout.decode(l.encode().replace(HomeWork.CODE+id,"local:code:unknown"))==null,"reject bad work id");
            for (Widget initial : new Widget[]{effect,code.moved(0,0,0)}) {
                verifyWidgetYield(test,c,initial);
                verifyWidgetDrag(test,c,initial);
            }
            HomeLayout scene = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0);
            Widget tide=HomeWork.findSpace(scene,0,HomeWork.EFFECT,2,1);
            HomeWork.place(c,scene,tide,CreativeExample.TIDE.open(c));
            verifyWidgetDrag(test,c,tide);
        } catch (java.io.IOException invalid) {
            throw new AssertionError(invalid);
        } finally {
            test.runOnMainSync(() -> CodeBook.delete(c,id));
        }
    }

    private static void awaitMini(Instrumentation test, LauncherGrid g, Widget w) {
        if (w.local()) {
            await(test,() -> {
                if (!(findWidget(g) instanceof HomeWorkTile t) || t.getChildCount()<2) return false;
                View guest=t.getChildAt(1);
                if (HomeWork.EFFECT.equals(w.provider)) return guest instanceof HomeEffectWidget effect
                        && effect.ready() && guest.isLaidOut();
                return guest instanceof HomeCodeWidget code && code.getChildCount()==2
                        && CodeBook.data(g.getContext(),HomeWork.codeId(w)).contains("mounted");
            },"render local widget "+w.provider);
            return;
        }
        if (!w.provider.endsWith(".MiniWidget")) return;
        await(test,() -> miniText(findWidget(g),"喝水计划")!=null,"render bound MiniWidget");
    }

    private static void verifyWidgetYield(Instrumentation test, Context c, Widget initial) {
        HomeLayout l = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0);
        l.widgets.add(initial);
        l.widgets.add(new Widget("right",2147483608,"example/.Right",0,2,0,2,1));
        Cell held = new Cell(LauncherAppsStore.inventory(c).get(0).component.flattenToString());
        l.pages.get(0)[4] = held;
        l.save(c);
        LauncherActivity ui = (LauncherActivity)test.startActivitySync(new Intent(c,LauncherActivity.class)
                .setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref = new AtomicReference<>();
            await(test,() -> {
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                ref.set(g);
                return findWidget(g)!=null && findWidget(g).isLaidOut() && ui.hasWindowFocus();
            },"two widgets ready");
            LauncherGrid g = ref.get();
            awaitMini(test,g,initial);
            View left = findWidget(g), icon = g.icons().get(0);
            float x = icon.getLeft()+icon.getWidth()/2f, y = icon.getTop()+icon.getHeight()/2f;
            float top = left.getTop()+left.getHeight()/2f;
            long start=SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,start,MotionEvent.ACTION_DOWN,x,y);
                icon.performLongClick();
                touch(g,start,MotionEvent.ACTION_MOVE,x,top);
            });
            await(test,() -> left.getTranslationY()>(y-top)*.95f,"widget yields to icon in real time");
            require(l.encode().equals(HomeLayout.saved(c)),"icon over widget is a preview");
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_MOVE,x,y));
            await(test,() -> left.getTranslationY()==0,"retreat returns displaced widget");
            test.runOnMainSync(() -> {
                touch(g,start,MotionEvent.ACTION_MOVE,x,top);
                touch(g,start,MotionEvent.ACTION_CANCEL,x,top);
            });
            require(left.getTranslationY()==0 && left.getAlpha()==1 && icon.getVisibility()==View.VISIBLE
                    && l.encode().equals(HomeLayout.saved(c)),"cancel restores widget and icon");
            long retry=SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,retry,MotionEvent.ACTION_DOWN,x,y);
                icon.performLongClick();
                touch(g,retry,MotionEvent.ACTION_MOVE,x,top);
                touch(g,retry,MotionEvent.ACTION_UP,x,top);
            });
            await(test,() -> findWidget(g)==left && left.getTop()>top && left.isLaidOut()
                    && left.getTranslationY()==0,"same host finishes rapid drop");
            HomeLayout after = HomeLayout.load(c);
            require(after.pages.get(0)[0].items.equals(held.items) && after.widgetAt(0,0,1).idKey.equals(initial.idKey),
                    "icon and widget saved together");

            View first = findWidget(g);
            ViewGroup sheet = (ViewGroup)first.getParent();
            View second = sheet.getChildAt(sheet.getChildCount()-1);
            float sx = first.getLeft()+first.getWidth()/2f, sy=first.getTop()+first.getHeight()/2f;
            float tx = second.getLeft()+second.getWidth()/2f, ty=second.getTop()+second.getHeight()/2f;
            long hold = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_DOWN,sx,sy));
            await(test,g::arranging,"widget swap hold");
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_MOVE,tx,ty));
            await(test,() -> second.getTranslationX()<-.95f*(tx-sx) && second.getTranslationY()>.95f*(sy-ty),
                    "second widget slides to first position");
            require(after.encode().equals(HomeLayout.saved(c)),"widget swap not saved early");
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_UP,tx,ty));
            HomeLayout swapped = HomeLayout.load(c);
            require(swapped.widgetAt(0,0,1).idKey.equals("right") && swapped.widgetAt(0,2,0).idKey.equals(initial.idKey)
                    && swapped.pages.get(0)[0].items.equals(held.items),"widget swap saved");
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void verifyWidgetDrag(Instrumentation test, Context c, Widget initial) {
        HomeLayout l = HomeLayout.create(HomeStyle.XIAOMI).resized(4,4,0).blank(2);
        l.widgets.add(initial);
        List<LocalOpen.App> apps = LauncherAppsStore.inventory(c);
        for (int i=0;i<2;i++) l.pages.get(0)[2+i] = new Cell(apps.get(i).component.flattenToString());
        l.pages.get(1)[15] = new Cell(apps.get(2).component.flattenToString());
        l.save(c);
        LauncherActivity ui = (LauncherActivity)test.startActivitySync(new Intent(c,LauncherActivity.class)
                .setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref=new AtomicReference<>();
            await(test,() -> {
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                ref.set(g);
                View view=findWidget(g);
                return view!=null && view.isLaidOut() && ui.hasWindowFocus();
            }, "widget visible");
            LauncherGrid g = ref.get();
            awaitMini(test,g,initial);
            View widget = findWidget(g);
            float x=widget.getLeft()+widget.getWidth()/2f, y=widget.getTop()+widget.getHeight()/2f;
            float step=g.getWidth()/4f;
            long start=SystemClock.uptimeMillis();
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_DOWN,x,y));
            await(test,g::arranging,"widget hold");
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_MOVE,x+step,y));
            await(test,() -> {
                View art = ((ViewGroup)g.icons().get(0)).getChildAt(0);
                return widget.getVisibility()==View.INVISIBLE && Math.hypot(art.getTranslationX(),art.getTranslationY())>step*.5f;
            }, "widget displaces neighbour");
            require(l.encode().equals(HomeLayout.saved(c)),"no intermediate saves");
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_CANCEL,x+step,y));
            require(widget.getVisibility()==View.VISIBLE && l.encode().equals(HomeLayout.saved(c)), "cancel restores widget");
            long hold=SystemClock.uptimeMillis();
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_DOWN,x,y));
            await(test,g::arranging,"second widget hold");
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_UP,x,y));
            await(test,() -> g.getChildAt(g.getChildCount()-1) instanceof WidgetFrame f && f.isLaidOut(),"resize handles");
            long resize=SystemClock.uptimeMillis();
            float right=widget.getRight()-3;
            test.runOnMainSync(() -> {
                touch(g,resize,MotionEvent.ACTION_DOWN,right,y);
                touch(g,resize,MotionEvent.ACTION_MOVE,right+step,y);
                touch(g,resize,MotionEvent.ACTION_UP,right+step,y);
            });
            await(test,() -> findWidget(g)!=null && findWidget(g).isLaidOut() && findWidget(g).getWidth()>step*2.5f,
                    "resize rebounds");
            Widget resized=HomeLayout.load(c).widgets.get(0);
            if (initial.local()) require(findWidget(g)==widget,"resize keeps the live instance");
            require(resized.spanX==3 && resized.spanY==1 && resized.widgetId==initial.widgetId,"resize saved, binding stable");
            long move=SystemClock.uptimeMillis();
            float edge=g.getWidth()*.98f;
            test.runOnMainSync(() -> {
                touch(g,move,MotionEvent.ACTION_DOWN,x,y);
                touch(g,move,MotionEvent.ACTION_MOVE,edge,y);
            });
            await(test,() -> g.pageIndex()==1 && !g.paging(),"widget turns page");
            test.runOnMainSync(() -> {
                touch(g,move,MotionEvent.ACTION_MOVE,x,y);
                touch(g,move,MotionEvent.ACTION_UP,x,y);
            });
            HomeLayout after=HomeLayout.load(c);
            require(after.widgets.size()==1 && after.widgets.get(0).page==1 && after.widgets.get(0).spanX==3
                    && after.widgets.get(0).widgetId==initial.widgetId && after.widgets.get(0).idKey.equals(initial.idKey)
                    && after.widgetAt(0,0,0)==null,
                    "cross-page widget saved exactly once");
            awaitMini(test,g,initial);
            if (initial.provider.endsWith(".MiniWidget")) {
                test.runOnMainSync(() -> miniText(findWidget(g),"喝一杯").performClick());
                await(test,() -> miniText(findWidget(g),"今日进度  1 / 8 杯")!=null,"mini action after moving");
            }
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void verifyReorder(Instrumentation test, Context c) {
        List<LocalOpen.App> apps = LauncherAppsStore.inventory(c);
        require(apps.size() >= 4, "four apps for a full row");
        HomeLayout layout = HomeLayout.create(HomeStyle.XIAOMI).blank(1);
        Cell[] before = layout.pages.get(0);
        for (int i=0; i<4; i++) before[i] = new Cell(apps.get(i).component.flattenToString());
        layout.save(c);
        LauncherActivity ui = (LauncherActivity)test.startActivitySync(new Intent(c,LauncherActivity.class)
                .setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref = new AtomicReference<>();
            await(test, () -> {
                LauncherGrid g = grid(ui.getWindow().getDecorView());
                ref.set(g);
                return g != null && g.icons().size()==4 && g.icons().get(3).isLaidOut() && ui.hasWindowFocus();
            }, "full row ready");
            LauncherGrid g = ref.get();
            View source = g.icons().get(0);
            ViewGroup second = (ViewGroup)g.icons().get(1), last = (ViewGroup)g.icons().get(3);
            float x = source.getLeft() + source.getWidth()*.5f, y = source.getTop() + source.getHeight()*.5f;
            float pitch = g.getWidth() / 4f;
            long start = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,start,MotionEvent.ACTION_DOWN,x,y);
                source.performLongClick();
                touch(g,start,MotionEvent.ACTION_MOVE,x+3*pitch,y);
            });
            await(test, () -> second.getChildAt(0).getTranslationX() < -.95f*pitch
                    && last.getChildAt(0).getTranslationX() < -.95f*pitch
                    && last.getChildAt(1).getTranslationX() < -.95f*pitch
                    && last.getVisibility()==View.VISIBLE, "icons and titles yield before release");
            require(layout.encode().equals(HomeLayout.saved(c)), "preview is not a write");
            float boundary = x + 2.5f*pitch;
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_MOVE,boundary-1,y));
            SystemClock.sleep(70);
            require(last.getChildAt(0).getTranslationX()<-.95f*pitch, "boundary jitter keeps the open slot");
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_MOVE,x+pitch,y));
            await(test, () -> last.getChildAt(0).getTranslationX()==0 && second.getChildAt(0).getTranslationX()<0,
                    "reverse during drag closes the old gap");
            test.runOnMainSync(() -> touch(g,start,MotionEvent.ACTION_CANCEL,x+pitch,y));
            require(source.getVisibility()==View.VISIBLE && second.getChildAt(0).getTranslationX()==0
                    && layout.encode().equals(HomeLayout.saved(c)), "cancel resets preview");
            long retry = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,retry,MotionEvent.ACTION_DOWN,x,y);
                source.performLongClick();
                touch(g,retry,MotionEvent.ACTION_MOVE,x+3*pitch,y);
                touch(g,retry,MotionEvent.ACTION_UP,x+3*pitch,y);
            });
            Cell[] after = HomeLayout.load(c).pages.get(0);
            for (int i=0; i<4; i++) require(after[i].items.equals(before[(i+1)%4].items), "insert follows preview");
            await(test, () -> g.icons().get(0).isLaidOut()
                    && ((ViewGroup)g.icons().get(0)).getChildAt(0).getTranslationX()==0
                    && ((ViewGroup)g.icons().get(3)).getChildAt(0).getTranslationY()==0, "quick release settles");
            long hold = SystemClock.uptimeMillis();
            ViewGroup target = (ViewGroup)g.icons().get(2);
            test.runOnMainSync(() -> {
                touch(g,hold,MotionEvent.ACTION_DOWN,x,y);
                g.icons().get(0).performLongClick();
                touch(g,hold,MotionEvent.ACTION_MOVE,x+2*pitch,y);
            });
            await(test, () -> target.getChildAt(0).getTranslationX()<0, "preview before merge");
            await(test, () -> target.getChildAt(0).getTranslationX()==0, "return before merging");
            test.runOnMainSync(() -> touch(g,hold,MotionEvent.ACTION_UP,x+2*pitch,y));
            Cell[] folder = HomeLayout.load(c).pages.get(0);
            require(folder[0]==null && folder[1].items.equals(after[1].items) && folder[2].folder(),
                    "folder merge supersedes insertion");
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void verifyDots(Context c) {
        int[] jump = {-1};
        LauncherPageDots dots = new LauncherPageDots(c, i -> jump[0] = i);
        dots.bind(1, 0);
        require(dots.getChildCount() == 0, "single page needs no dots");
        StringBuilder frame = new StringBuilder();
        dots.appendFrame(frame,0,0,800,60,1,false);
        require(frame.length()==0,"no real indicator on one page");
        dots.appendFrame(frame,0,0,800,60,1,true);
        require(frame.toString().contains("\"demo\":true") && dots.getChildCount()==0,"demo without extra pages");
        frame.setLength(0);
        dots.appendFrame(frame,0,0,800,60,3,true,-.375f);
        require(frame.toString().contains("\"position\":0.625") && frame.toString().contains("\"target\":0"),
                "single page transition controls the preview dots");
        dots.bind(2, 0);
        dots.measure(0, View.MeasureSpec.makeMeasureSpec(80, View.MeasureSpec.EXACTLY));
        int width = dots.getMeasuredWidth();
        dots.layout(0,0,width,80);
        android.graphics.Bitmap bitmap = android.graphics.Bitmap.createBitmap(width,80,android.graphics.Bitmap.Config.ARGB_8888);
        android.graphics.Canvas canvas = new android.graphics.Canvas(bitmap);
        dots.follow(-1,.25f);
        dots.draw(canvas);
        int first = width/2 - Math.round(15*c.getResources().getDisplayMetrics().density)/2;
        require(bitmap.getPixel(first,40)==android.graphics.Color.WHITE, "no fading past first page");
        bitmap.eraseColor(0);
        dots.follow(1,-.5f);
        dots.draw(canvas);
        require(bitmap.getPixel(width/2,40)==android.graphics.Color.WHITE, "selection follows half swipe");
        bitmap.recycle();
        dots.bind(12,5);
        require(dots.getChildCount()==7 && dots.getChildAt(3).isSelected(), "centered page window");
        dots.bind(12,11);
        dots.getChildAt(0).performClick();
        require(jump[0]==5 && dots.getChildAt(6).isSelected(), "reused dots jump to updated page");
        dots.follow(8,.5f);
        frame.setLength(0);
        dots.appendFrame(frame,18,800,900,68,0,false);
        try {
            org.json.JSONObject p=new org.json.JSONObject("{\"v\":1"+frame+"}").getJSONObject("pager");
            require(p.getInt("target")==8 && p.getDouble("position")==9.5 && p.getDouble("progress")==.5
                    && p.getJSONArray("dots").length()==7 && p.getDouble("activeX")>p.getDouble("w")*.5,
                    "reverse non-adjacent jump in sliding window");
        } catch (org.json.JSONException error) { throw new AssertionError(error); }
    }

    private static void verifyPagerScript(Instrumentation test, Context c) {
        String code="""
                <!doctype html><html><head><meta name="eevee-desktop"><meta name="eevee-layer">
                <title>分页验证</title></head><body><script>
                let turn=0;
                const remove=ee.onPageTransform(p=>({
                    x:p.incoming?p.position:0,
                    pivotX:p.position<0?1:0,rotationY:p.position*90,
                    scale:1-.2*Math.sin(Math.PI*p.progress),z:p.incoming?1:-1,
                    shade:p.progress*.2
                }),{duration:310,ease:t=>t*t});
                ee.onDesktop(f=>({scene:f.icons.map(a=>[a.x,a.y,turn,1])}));
                ee.onPager((ctx,p,f)=>{
                    if(p!==f.pager || p.demo || p.count!==2 || p.dots.length!==2 || p.h<25 || p.w<100)
                        throw Error('wrong pager geometry');
                    turn=p.page===1?25:p.target===1 && Math.abs(p.position-.5)<.01?15:5;
                    ctx.fillRect(p.activeX-3,p.cy-3,6,6);
                    if(p.page===1 && p.progress>.2)remove();
                    return p.page!==1;
                });
                </script></body></html>
                """;
        DesktopPreviewActivity ui=(DesktopPreviewActivity)test.startActivitySync(
                DesktopPreviewActivity.preview(c,code).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref=new AtomicReference<>();
            await(test,()->{
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                ref.set(g);
                return g!=null && ui.hasWindowFocus() && g.icons().size()==1 && g.icons().get(0).getRotation()==5;
            },"custom pager first frame");
            LauncherGrid g=ref.get();
            test.runOnMainSync(()->{
                View outgoing=(View)g.icons().get(0).getParent();
                g.dragPage(-.5f*g.getWidth());
                require(outgoing.getTranslationX()==0 && Math.abs(g.pageOffset()+g.getWidth()*.5f)<.1f,
                        "custom x cannot affect gesture progress");
                require(Math.abs(outgoing.getRotationY()+45)<.01f && Math.abs(outgoing.getScaleX()-.8f)<.01f,
                        "outgoing face uses transform track");
                float[] edge={0,outgoing.getPivotY()};
                outgoing.getMatrix().mapPoints(edge);
                float ratio=edge[0]/g.getWidth();
                require(ratio>.43f && ratio<.57f,"cube perspective must be independent of screen density " + ratio);
                boolean found=false;
                for(int i=0;i<g.getChildCount();i++) {
                    View face=g.getChildAt(i);
                    if(face!=outgoing && face.getVisibility()==View.VISIBLE && face.getRotationY()==45
                            && face.getTranslationZ()>outgoing.getTranslationZ()) found=true;
                }
                require(found,"incoming face rotates in front");
                g.dragPage(-.273f*g.getWidth());
                require(Math.abs(outgoing.getRotationY()+.273f*90)<.01f,"reverse interpolates between samples");
                g.dragPage(-.5f*g.getWidth());
            });
            await(test,()->g.icons().get(0).getRotation()==15,"custom pager follows touch");
            test.runOnMainSync(()->g.finishPageDrag(true));
            await(test,()->!g.paging() && g.icons().get(0).getRotation()==5,"pager reverses on cancel");
            test.runOnMainSync(()->{
                View face=(View)g.icons().get(0).getParent();
                require(face.getTranslationZ()==0 && face.getScaleX()==1 && face.getRotationY()==0,
                        "cancel resets sheet transform");
                for(int i=0;i<g.getChildCount();i++) if(g.getChildAt(i) instanceof LauncherPageDots dots) {
                    require(!nativeDotsDrawn(dots),"hide native paint only");
                    dots.getChildAt(1).performClick();
                }
            });
            await(test,()->!g.paging() && g.pageIndex()==1 && g.icons().get(0).getRotation()==25,"native jump on custom pager");
            test.runOnMainSync(()->{
                for(int i=0;i<g.getChildCount();i++) if(g.getChildAt(i) instanceof LauncherPageDots dots)
                    require(nativeDotsDrawn(dots),"return false restores native paint");
                g.dragPage(g.getWidth()*.5f);
                require(((View)g.icons().get(0).getParent()).getRotationY()==45,"previous direction");
            });
            await(test,()->{
                View face=(View)g.icons().get(0).getParent();
                return face.getRotationY()==0 && face.getTranslationX()==g.getWidth()*.5f;
            },"unregister restores native scroll while moving");
            test.runOnMainSync(()->g.finishPageDrag(false));
            await(test,()->!g.paging() && g.pageIndex()==0,"return to first page");
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static boolean nativeDotsDrawn(LauncherPageDots dots) {
        int w=dots.getWidth(), h=dots.getHeight();
        android.graphics.Bitmap image=android.graphics.Bitmap.createBitmap(w,h,android.graphics.Bitmap.Config.ARGB_8888);
        dots.draw(new android.graphics.Canvas(image));
        boolean drawn=false;
        for(int x=0;x<w;x++) drawn|=image.getPixel(x,h/2)!=0;
        image.recycle();
        return drawn;
    }

    private static int pixel(Instrumentation test, DesktopPreviewActivity ui, LauncherGrid g, float x) {
        android.graphics.Bitmap bmp=android.graphics.Bitmap.createBitmap(1,1,android.graphics.Bitmap.Config.ARGB_8888);
        java.util.concurrent.CountDownLatch latch=new java.util.concurrent.CountDownLatch(1);
        int[] result={-1};
        test.runOnMainSync(()->{
            int[] location=new int[2];
            g.getLocationInWindow(location);
            int px=location[0]+Math.round(g.getWidth()*x), py=location[1]+Math.round(g.getHeight()*.65f);
            android.view.PixelCopy.request(ui.getWindow(),new android.graphics.Rect(px,py,px+1,py+1),bmp,
                    value->{result[0]=value; latch.countDown();},new android.os.Handler(android.os.Looper.getMainLooper()));
        });
        try {
            require(latch.await(3,java.util.concurrent.TimeUnit.SECONDS) && result[0]==android.view.PixelCopy.SUCCESS,
                    "capture shader fixture");
            return bmp.getPixel(0,0);
        } catch (InterruptedException e) { throw new AssertionError(e); }
        finally { bmp.recycle(); }
    }

    private static void verifyLive(Instrumentation test, Context c, boolean invalid) {
        String code="""
                <!doctype html><html><head><meta name="eevee-desktop"><meta name="eevee-layer">
                <title>桌面渲染验证</title></head><body><script>
                const sim=ee.physics();
                ee.desktopShader({
                  background:'half4 main(float2 p){return half4(0.18,uData.y,0.65,1.0);}',
                  page:'half4 main(float2 p){half4 c=content.eval(p);return c.a>0.5?c:half4(0.2+0.6*uIncoming,uProgress,uData.z,1.0);}'
                });
                ee.onPageFrame((p,f)=>({dy:p.incoming?.04:-.04,rotationY:p.position*60,scale:.9}));
                ee.onDesktop(f=>{
                    const state=f.shader;
                    const marker=!state.supported?9:state.error?11:state.page&&state.background?15:0;
                    return {scene:sim.layout(f,()=>({rotation:marker})),visual:false,uniforms:[0,.4,.25,1]};
                });
                </script></body></html>
                """;
        if (invalid) code=code.replace("content.eval(p)","missing_function(p)");
        DesktopPreviewActivity ui=(DesktopPreviewActivity)test.startActivitySync(
                DesktopPreviewActivity.preview(c,code).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref=new AtomicReference<>();
            await(test,()->{
                LauncherGrid g=grid(ui.getWindow().getDecorView());
                ref.set(g);
                return g!=null && ui.hasWindowFocus() && g.icons().size()==1 && g.icons().get(0).getRotation()!=0;
            },"live shader registration");
            LauncherGrid g=ref.get();
            boolean gpu=DesktopShaders.supported(g);
            float marker=g.icons().get(0).getRotation();
            require(marker==(!gpu?9:invalid?11:15),"shader and fallback state "+marker);
            SystemClock.sleep(180);
            if (gpu) {
                int bg=pixel(test,ui,g,.25f);
                require(Math.abs(android.graphics.Color.green(bg)-102)<12 && Math.abs(android.graphics.Color.blue(bg)-166)<12,
                        "background shader with JS uniforms "+Integer.toHexString(bg));
            }
            test.runOnMainSync(()->g.dragPage(-.5f*g.getWidth()));
            await(test,()->g.turnFace(false).getRotationY()==-30 && g.turnFace(true).getRotationY()==30,
                    "opposite live page turns without a baked track");
            SystemClock.sleep(180);
            if (gpu && !invalid) {
                int a=pixel(test,ui,g,.25f), b=pixel(test,ui,g,.75f);
                require(Math.abs(android.graphics.Color.red(a)-51)<12 && Math.abs(android.graphics.Color.red(b)-204)<12
                        && Math.abs(android.graphics.Color.green(a)-128)<12 && Math.abs(android.graphics.Color.blue(b)-64)<12,
                        "real native shader faces "+Integer.toHexString(a)+" "+Integer.toHexString(b));
            }
            test.runOnMainSync(()->g.finishPageDrag(true));
            await(test,()->!g.paging() && g.turnFace(false).getRotationY()==0 && g.turnFace(false).getScaleX()==1,
                    "restore live pages after cancellation");
            if (gpu) {
                SystemClock.sleep(140);
                int bg=pixel(test,ui,g,.25f);
                require(Math.abs(android.graphics.Color.blue(bg)-166)<12,"clear sheet effect after turn");
            }
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void verifyPaging(Instrumentation test, Context c) {
        test.runOnMainSync(()->verifyDots(c));
        List<LocalOpen.App> apps = LauncherAppsStore.inventory(c);
        require(apps.size() >= 2, "two apps for cross-page swap");
        String first = apps.get(0).component.flattenToString(), second = apps.get(1).component.flattenToString();
        HomeLayout layout = HomeLayout.create(HomeStyle.XIAOMI).blank(2);
        layout.searchBar = true;
        layout.searchTop = true;
        layout.pages.get(0)[5] = new Cell(first);
        layout.pages.get(1)[5] = new Cell(second);
        layout.save(c);
        verifyPagerScript(test,c);
        verifyLive(test,c,false);
        verifyLive(test,c,true);
        LauncherActivity ui = (LauncherActivity)test.startActivitySync(new Intent(c,LauncherActivity.class)
                .setAction(Intent.ACTION_MAIN).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            AtomicReference<LauncherGrid> ref = new AtomicReference<>();
            await(test, () -> {
                LauncherGrid g = grid(ui.getWindow().getDecorView());
                ref.set(g);
                return g != null && g.pages() == 2 && g.icons().size() == 1 && g.icons().get(0).isLaidOut()
                        && ui.hasWindowFocus();
            }, "inherited two-page fixture");
            LauncherGrid g = ref.get();
            View source = g.icons().get(0);
            float x = source.getLeft() + source.getWidth()*.5f, y = source.getTop() + source.getHeight()*.5f;
            float edge = g.getWidth()*.94f;
            long press = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> touch(g,press,MotionEvent.ACTION_DOWN,x,y));
            await(test, g::arranging, "native long press");
            test.runOnMainSync(() -> touch(g,press,MotionEvent.ACTION_MOVE,edge,y));
            require(source.getVisibility() == View.INVISIBLE, "drag hides source");
            await(test, () -> g.pageIndex() == 1 && !g.paging() && g.arranging(), "held edge turns page");
            test.runOnMainSync(() -> {
                touch(g,press,MotionEvent.ACTION_MOVE,x,y);
                touch(g,press,MotionEvent.ACTION_UP,x,y);
            });
            HomeLayout result = HomeLayout.load(c);
            require(result.pages.get(0)[5].items.get(0).equals(second)
                    && result.pages.get(1)[5].items.get(0).equals(first), "cross-page swap persisted");
            await(test, () -> g.icons().get(0).isLaidOut(), "swap rebound");
            long cancel = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,cancel,MotionEvent.ACTION_DOWN,x,y);
                g.icons().get(0).performLongClick();
                touch(g,cancel,MotionEvent.ACTION_MOVE,edge,y);
            });
            await(test, () -> g.pageIndex() == 2 && !g.paging(), "temporary empty page");
            test.runOnMainSync(() -> touch(g,cancel,MotionEvent.ACTION_CANCEL,edge,y));
            require(g.pageIndex() == 1 && g.pages() == 2 && !g.arranging() && g.icons().get(0).getVisibility()==View.VISIBLE
                    && result.encode().equals(HomeLayout.saved(c)), "cancel removes tentative page and restores artwork");

            // A short, quick flick should turn even below the slow-swipe threshold.
            test.runOnMainSync(() -> {
                long t = SystemClock.uptimeMillis() - 60;
                for (int i = 0; i <= 4; i++) {
                    int action = i==0 ? MotionEvent.ACTION_DOWN : i==4 ? MotionEvent.ACTION_UP : MotionEvent.ACTION_MOVE;
                    MotionEvent event = MotionEvent.obtain(t,t+15*i,action,x+g.getWidth()*.028f*i,y+i,0);
                    g.dispatchTouchEvent(event);
                    event.recycle();
                }
            });
            await(test, () -> g.pageIndex()==0 && !g.paging(), "short velocity-based flick");
            // Passing the same row on another page must show a target, not the
            // source icon or an unintended folder after a short pause.
            long back = SystemClock.uptimeMillis();
            test.runOnMainSync(() -> {
                touch(g,back,MotionEvent.ACTION_DOWN,x,y);
                g.icons().get(0).performLongClick();
                touch(g,back,MotionEvent.ACTION_MOVE,edge,y);
            });
            await(test, () -> g.pageIndex()==1 && !g.paging(), "return to second page");
            test.runOnMainSync(() -> touch(g,back,MotionEvent.ACTION_MOVE,x,y));
            SystemClock.sleep(700);
            test.runOnMainSync(() -> touch(g,back,MotionEvent.ACTION_UP,x,y));
            require(layout.encode().equals(HomeLayout.saved(c)), "brief hover swaps without merging");
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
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
              <script>let turn=14;ee.onPageTransform(p=>({rotationY:90*p.position}));ee.onDesktop(f=>{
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
                require(((View)dock.getParent()).getTranslationX()==0 && ((View)dock.getParent()).getRotationY()==0,"fixed dock");
                ViewGroup face=(ViewGroup)g.icons().get(0).getParent();
                require(Math.abs(face.getRotationY()+40.5f)<.01f &&
                        face.getChildAt(face.getChildCount()-1).getTag() instanceof HomeLayout.Widget,
                        "widget and icon share a rotating sheet");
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
