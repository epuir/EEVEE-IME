package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.SystemClock;
import android.view.View;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONException;

import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

/** Offline desktop guest tests. Never change the launcher role, launch other apps or request audio. */
final class DesktopEngineChecks {
    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError("DesktopEngine: " + detail);
    }

    static void run() throws Exception {
        check(EeveeWallpaper.Pacer.interval(3_000_000L, false, false) < 8_333_333L,
                "fast wallpaper follows display");
        check(EeveeWallpaper.Pacer.interval(16_000_000L, false, false) == 32_000_000L
                        && EeveeWallpaper.Pacer.interval(3_000_000L, false, true) == 32_000_000L
                        && EeveeWallpaper.Pacer.interval(3_000_000L, true, true) < 8_333_333L,
                "wallpaper protects main thread while prioritizing input");
        JSONArray row = new JSONArray("[100,-1.5,-999,9]");
        check(DesktopEngine.bounded(row, 0, 3, -30, 30) == 30, "max offset");
        check(DesktopEngine.bounded(row, 1, 3, -30, 30) == -4.5f, "dp offset");
        check(DesktopEngine.bounded(row, 2, 1, -35, 35) == -35, "rotation");
        check(DesktopEngine.bounded(row, 3, 1, .72f, 1.22f) == 1.22f, "scale");
        for (String bad : new String[]{"[]", "[true]", "[null]", "[\"12\"]", "[{}]"}) {
            try {
                DesktopEngine.bounded(new JSONArray(bad), 0, 1, -1, 1);
                throw new AssertionError("bad transform");
            } catch (JSONException expected) { }
        }
    }

    private static void await(Instrumentation test, BooleanSupplier ready, AtomicReference<String> error, String detail) {
        long end = SystemClock.uptimeMillis() + 12000;
        AtomicBoolean done = new AtomicBoolean();
        do {
            test.runOnMainSync(() -> done.set(ready.getAsBoolean()));
            if (done.get()) return;
            if (error.get() != null) break;
            SystemClock.sleep(40);
        } while (SystemClock.uptimeMillis() < end);
        throw new AssertionError("DesktopEngine: " + detail + " / " + error.get());
    }

    static String ui(Instrumentation test, boolean testOutput) throws Exception {
        TerminalActivity ui = (TerminalActivity) test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        AtomicReference<LauncherGrid> grid = new AtomicReference<>();
        AtomicReference<DesktopEngine> engine = new AtomicReference<>();
        AtomicReference<FrameLayout> canvas = new AtomicReference<>();
        AtomicReference<String> saved = new AtomicReference<>(), error = new AtomicReference<>();
        try {
            String example = CodeBook.example(ui, "dance");
            test.runOnMainSync(() -> {
                FrameLayout root = new FrameLayout(ui);
                canvas.set(new FrameLayout(ui));
                grid.set(new LauncherGrid(ui, () -> {}, (type, index) -> {}));
                root.addView(canvas.get());
                root.addView(grid.get());
                ui.setContentView(root);
                grid.get().refresh();
                DesktopStage schedule = new DesktopStage(grid.get());
                int[] rhythm = {0, 0};
                schedule.rhythm(() -> rhythm[0]++, () -> rhythm[1]++);
                long now = 1_000_000_000L;
                check(schedule.dispatch(now, false) && schedule.dispatch(now, false), "shared first tick");
                DesktopEngine late = new DesktopEngine(ui, canvas.get(), grid.get(), error::set, schedule, true, true);
                check(schedule.dispatch(now + 8_333_333L, false), "120 Hz display tick");
                check(schedule.dispatch(now + 16_666_667L, false), "no fixed passive frame cap");
                check(!schedule.dispatch(now + 33_333_334L, true), "battery saver coalesces idle work");
                late.gesture("down", -1, 20, 20);
                check(schedule.dispatch(now + 41_666_667L, true), "prompt interaction");
                late.clearInput();
                check(schedule.dispatch(now + 41_666_667L, true), "same tick after input delivered");
                schedule.unchanged();
                schedule.unchanged();
                check(rhythm[0]==4 && rhythm[1]==1, "sample once per tick, coalesce pending beats");
                late.gesture("move", -1, 23, 24);
                check(schedule.dispatch(now + 50_000_001L, true), "drag follows high refresh input");
                late.clearInput();
                check(!schedule.dispatch(now + 66_666_668L, true), "idle saver rate restored");
                check(schedule.dispatch(now + 83_333_335L, true), "passive animations continue in saver");
                schedule.close();
                DesktopEngine session = new DesktopEngine(ui, canvas.get(), grid.get(), error::set);
                engine.set(session);
                session.start(example, "{}", null);
                session.music("{\"status\":\"demo\",\"beat\":1,\"level\":1,\"bass\":1,\"mid\":1,\"treble\":1}");
            });
            await(test, () -> !grid.get().icons().isEmpty() && grid.get().icons().get(0).getScaleX() > 1.001f,
                    error, "beat reached native icons");
            View first = grid.get().icons().get(0);
            String result = "desktop gestures, layout, restore, ";
            if (testOutput) {
                // Only opted-in disposable AVDs should play the output-mix diagnostic.
                test.runOnMainSync(() -> engine.get().music(null));
                await(test, () -> first.getScaleX() == 1 && first.getTranslationY() == 0,
                        error, "silent baseline");
                AtomicBoolean live = new AtomicBoolean(), jumped = new AtomicBoolean();
                try (BeatSpectrum spectrum = new BeatSpectrum(ui, json -> {
                    engine.get().music(json);
                    if (json.contains("\"live\"")) live.set(true);
                    if (live.get() && first.getTranslationY() < -first.getHeight() * .025f) jumped.set(true);
                })) {
                    spectrum.start();
                    WindowChecks.diagnosticTone();
                }
                if (live.get()) check(jumped.get(), "live band values did not move native icons");
                result += jumped.get() ? "output mix moved icons, " : "desktop mix unavailable, ";
            }
            test.runOnMainSync(() -> engine.get().close());
            check(first.getScaleX() == 1 && first.getTranslationX() == 0 && first.getRotation() == 0
                    && canvas.get().getChildCount() == 0, "restored original buttons");

            test.runOnMainSync(() -> {
                DesktopEngine session = new DesktopEngine(ui, canvas.get(), grid.get(), error::set);
                engine.set(session);
                session.start("""
                        <script>
                        let frames=0,anchor;
                        ee.onDesktop(f=>{
                          if(!ee.desktop||ee.floating||ee.launch('x')||ee.createWindow('x',{}))throw Error('capabilities');
                          if(!(f.pixelRatio>0&&f.pixelRatio<=4&&devicePixelRatio===f.pixelRatio))throw Error('canvas budget');
                          let icon=f.icons[0];
                          if(Object.keys(icon).sort().join(',')!=='col,h,row,w,x,y')throw Error('private metadata');
                          if(!frames && (f.gesture?.type!=='down'||f.tiltX!==1))throw Error('missing input');
                          if(frames && icon.x!==anchor)throw Error('anchor drift');
                          if(++frames===3)ee.set('passed',true);
                          anchor=icon.x;
                          const rows=f.icons.map(()=>[999,0,80,2]);
                          icon.x=-1;
                          f.icons.length=0;
                          return rows;
                        });
                        </script>""", "{}", saved::set);
                session.gesture("down", -1, 20, 20);
                session.tilt(2, 0);
            });
            await(test, () -> saved.get() != null && first.getRotation() == 35
                    && first.getTranslationX() == first.getWidth() * .25f && first.getScaleX() == 1.22f,
                    error, "stable anonymous anchors and bounds");
            test.runOnMainSync(() -> {
                engine.get().close();
                DesktopEngine session = new DesktopEngine(ui, canvas.get(), grid.get(), error::set);
                engine.set(session);
                session.start("""
                        <script>ee.onDesktop(f=>({layout:f.icons.map(i=>
                            [f.area.x+f.area.w, f.area.y, 7, 1])}))</script>""", "{}", null);
            });
            await(test, () -> first.getRotation() == 7 && first.getY() == 0
                    && first.getX() + first.getWidth() == grid.get().getWidth(),
                    error, "absolute layout bounded to grid");
            test.runOnMainSync(() -> {
                engine.get().close();
                saved.set(null);
                first.setPressed(true);
                DesktopEngine session = new DesktopEngine(ui,canvas.get(),grid.get(),error::set);
                engine.set(session);
                session.start("""
                        <script>
                        const sim=ee.physics();
                        let done=false;
                        ee.onDesktop(f=>{
                          if(f.art!==null||ee.launch("anything")||f.touches.length!==2||f.touches[1].x!==56)
                            throw Error('touch list or unauthorized artwork');
                          if(!f.sensors.gyroAvailable||f.sensors.gyroY!==3||f.tiltX!==.5)throw Error('signals');
                          const b={x:30,y:30,r:10,vx:60,vy:0};
                          sim.step(.05,[b],f.area,{drag:0});
                          if(b.x>31&&!done){done=true;ee.set('sim',true);}
                          return {scene:f.icons.map(a=>[a.x,a.y,165,.58,525,-160,35,.8]),
                             labels:false,capture:true,interact:true,painted:true};
                        });</script>""", "{}", saved::set);
                session.sensors("{\"tiltX\":0.5,\"gyroAvailable\":true,\"gyroY\":3}");
                session.touches("[{\"id\":0,\"x\":32,\"y\":71},{\"id\":1,\"x\":56,\"y\":40}]");
            });
            await(test, () -> saved.get()!=null && grid.get().captures(), error, "pressed scene received");
            test.runOnMainSync(() -> {
                check(first.getRotation()==0, "pressed target remains stable");
                first.setPressed(false);
            });
            await(test, () -> saved.get()!=null && grid.get().captures() && first.getRotation()==165
                    && first.getRotationX()==165 && first.getRotationY()==-160 && first.getTranslationZ()==35
                    && first.getScaleX()==.58f && first.getAlpha()==.8f, error, "scene, physics, sensors");
            test.runOnMainSync(() -> {
                check(grid.get().hit(first.getX()+first.getWidth()/2f,first.getY()+first.getHeight()/2f)==0,
                        "transformed hit test");
                engine.get().close();
                check(!grid.get().captures() && first.getRotationX()==0 && first.getRotationY()==0
                        && first.getTranslationZ()==0 && first.getAlpha()==1 && first.getScaleX()==1,
                        "restored scene input and visuals");
            });
            for (String sample : new String[]{"float", "orbit"}) {
                String html = CodeBook.example(ui, sample);
                test.runOnMainSync(() -> {
                    DesktopEngine session = new DesktopEngine(ui,canvas.get(),grid.get(),error::set);
                    engine.set(session);
                    session.start(html,"{}",null);
                    session.gesture("down",0,40,80);
                    session.tilt(.3f,.15f);
                });
                await(test, () -> grid.get().captures() && first.getScaleX()!=1,error, sample+" rendered");
                test.runOnMainSync(() -> engine.get().close());
            }
            LauncherGrid pager = grid.get();
            composition(test, ui, canvas.get(), pager, error);
            test.runOnMainSync(() -> {
                int unit = Math.round(ui.getResources().getDisplayMetrics().density * 100);
                pager.setLayoutParams(new FrameLayout.LayoutParams(unit*2, unit*2));
            });
            await(test, () -> pager.pages()>1 && pager.rows()==1 && !pager.icons().isEmpty(), error, "multi-page grid");
            AtomicReference<View> incoming = new AtomicReference<>();
            AtomicReference<String> anchors = new AtomicReference<>();
            test.runOnMainSync(() -> {
                pager.icons().get(0).setTranslationY(8);
                anchors.set(pager.anchors(0,0));
                pager.dragPage(-pager.getWidth()*.45f);
                check(anchors.get()!=null && anchors.get()==pager.anchors(0,0), "stable anchors during swipe");
                check(pager.pageIndex()==0 && Math.abs(pager.pageOffset()/pager.getWidth()+.45f)<.01,
                        "track finger before commit");
                for (int i=0; i<pager.getChildCount(); i++) {
                    View layer = pager.getChildAt(i);
                    if (layer instanceof FrameLayout frame && frame.getVisibility()==View.VISIBLE && frame.getX()>0)
                        incoming.set(frame.getChildAt(0));
                }
                check(incoming.get()!=null && incoming.get().getTranslationY()==8, "neighbour uses scene layout");
                pager.finishPageDrag(false);
            });
            await(test, () -> !pager.paging() && pager.pageIndex()==1 && pager.icons().get(0)==incoming.get()
                    && pager.pageOffset()==0, error, "land without rebuilding incoming icons");
            test.runOnMainSync(() -> {
                check(pager.anchors(0,0)!=null && anchors.get()!=pager.anchors(0,0), "new page anchors");
                pager.dragPage(pager.getWidth()*.7f);
                pager.finishPageDrag(true);
            });
            await(test, () -> !pager.paging() && pager.pageIndex()==1 && pager.pageOffset()==0, error, "cancel drag");
            test.runOnMainSync(() -> pager.move(0));
            await(test, () -> !pager.paging() && pager.pageIndex()==0, error, "return to first page");
            result += "composed desktop, isolated layers, 3D scene, physics, programmable long press, double tap, swipe, pinch, paging, sensor snapshots, native recovery, ";
            for (String bad : new String[]{"<script>void 0</script>",
                    "<script>ee.onDesktop(f=>({scene:[]}))</script>",
                    "<script>ee.onDesktop(f=>({scene:f.icons.map(()=>[1,1,0,1,Infinity])}))</script>",
                    "<script>ee.onDesktop(f=>f.icons.map(()=>[NaN,1,2,3]))</script>"}) {
                test.runOnMainSync(() -> {
                    engine.get().close();
                    DesktopEngine session = new DesktopEngine(ui, canvas.get(), grid.get(), error::set);
                    engine.set(session);
                    session.start(bad, "{}", null);
                });
                await(test, () -> error.get() != null, error, "invalid frame rejected");
                check(canvas.get().getChildCount() == 0 && first.getRotation() == 0, "fallback after bad program");
                error.set(null);
            }
            return result;
        } finally {
            test.runOnMainSync(() -> {
                if (engine.get() != null) engine.get().close();
                if (grid.get() != null) grid.get().close();
                ui.finish();
            });
        }
    }

    private static void composition(Instrumentation test, TerminalActivity ui, FrameLayout canvas, LauncherGrid grid,
                                    AtomicReference<String> error) {
        DesktopStage stage = new DesktopStage(grid);
        DesktopEngine[] parts = new DesktopEngine[3];
        View first = grid.icons().get(0);
        try {
            test.runOnMainSync(() -> {
                for (int i=0; i<3; i++) parts[i] = new DesktopEngine(ui,canvas,grid,error::set,stage,i!=0,true);
                parts[0].start("""
                        <script>let held=false;ee.onDesktop(f=>{
                          if(f.layer||!f.combined||f.music.status!=='off'||f.sensors.gyroY)throw Error('base leak');
                          if(f.gesture?.type==='hold')held=true;
                          return {scene:f.icons.map(a=>[a.x+4,a.y,held?90:10,.8]),controls:{hold:true}};
                        })</script>""","{}",null);
                parts[1].start("""
                        <script>ee.onDesktop(f=>{
                          if(!f.layer||!f.combined||f.music.status!=='demo'||f.sensors.gyroY!==3)throw Error('inputs');
                          return {scene:f.icons.map(a=>[a.x+5,a.y,15,1.25]),visual:false};
                        })</script>""","{}",null);
                parts[1].musicMode = DesktopTask.DEMO;
                parts[1].sensors("{\"gyroY\":3}");
                stage.music(DesktopTask.DEMO, "{\"status\":\"demo\"}");
                parts[2].start("""
                        <script>let menu=false;ee.onDesktop(f=>{
                          if(!f.layer||f.music.status!=='off'||f.sensors.gyroY)throw Error('sibling leak');
                          if(f.gesture?.type==='hold')menu=true;
                          if(f.gesture?.type==='back')menu=false;
                          return {scene:f.icons.map(a=>[a.x,a.y,5,1]),controls:{hold:true,overlay:menu},visual:menu,idle:!menu};
                        })</script>""","{}",null);
            });
            float density = ui.getResources().getDisplayMetrics().density;
            await(test, () -> first.getRotation()==30 && Math.abs(first.getTranslationX()-9*density)<.01
                    && first.getScaleX()==1 && canvas.getChildCount()==3
                    && canvas.getChildAt(1).getAlpha()==0 && canvas.getChildAt(2).getAlpha()==0,
                    error, "independent poses without empty textures");
            test.runOnMainSync(() -> stage.gesture("hold", 0, 42, 55));
            await(test, () -> grid.getAlpha()==0 && grid.captures() && canvas.getChildAt(2).getAlpha()==1,
                    error, "wake highest menu");
            test.runOnMainSync(() -> stage.gesture("back", -1, 0, 0));
            await(test, () -> !grid.captures() && grid.getAlpha()==1 && first.getRotation()==30
                    && canvas.getChildAt(2).getAlpha()==0, error, "exclusive gesture");
            test.runOnMainSync(parts[1]::close);
            await(test, () -> first.getRotation()==15 && first.getScaleX()==.8f
                    && canvas.getChildCount()==2, error, "remove without stopping siblings");
            test.runOnMainSync(parts[0]::close);
            await(test, () -> first.getRotation()==5 && first.getScaleX()==1, error, "layers on native grid");
        } finally {
            test.runOnMainSync(stage::close);
        }
        check(first.getRotation()==0 && canvas.getChildCount()==0 && !grid.captures(), "release group");
    }
}
