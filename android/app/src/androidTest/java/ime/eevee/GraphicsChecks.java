package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.graphics.Bitmap;
import android.os.SystemClock;
import android.view.View;
import android.widget.FrameLayout;

import java.io.FileOutputStream;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

/** Run only on a dedicated test device. No Home role, services, sensors or network. */
final class GraphicsChecks {
    private final Instrumentation t;
    private final TerminalActivity activity;
    private final AtomicReference<String> error = new AtomicReference<>();
    private LauncherGrid grid;
    private DesktopEngine engine;
    private FrameLayout host;
    private final StringBuilder report=new StringBuilder();

    private GraphicsChecks(Instrumentation t) {
        this.t=t;
        activity=(TerminalActivity)t.startActivitySync(new Intent(t.getTargetContext(), TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
    }
    static String run(Instrumentation t,boolean demo) throws Exception {
        RenderBudget b=new RenderBudget();
        for(int i=0;i<32;i++) b.sample(40_000_000,false,false,false);
        if(b.sample(0,true,false,false)!=.5f) throw new AssertionError("quality down");
        for(int i=0;i<360;i++) b.sample(16_000_000,false,false,false);
        if(b.sample(0,true,false,false)!=1 || b.sample(0,true,true,false)!=.75f
                || b.sample(0,true,false,true)!=.5f) throw new AssertionError("quality caps");
        GraphicsChecks g=new GraphicsChecks(t);
        try {
            for (int n:new int[]{DesktopTask.GLASS,DesktopTask.CITY,DesktopTask.SHATTER,DesktopTask.TIDE}) g.scene(n,demo);
            if (demo) return "PASS scene tour "+g.report;
            t.runOnMainSync(()->{ g.host=new FrameLayout(g.activity);g.activity.setContentView(g.host); });
            CreativeUiChecks.render(t,g.host,TaskBook.creative(CreativeProgram.parse("""
                // EEVEE webgl2 海面
                function draw(f) {
                    if (f.glVersion!==2 || !f.gl.createVertexArray || !(f.quality>=.5)) throw Error("Missing WebGL 2");
                    f.gl.clearColor(0,.2,.5,1);
                    f.gl.clear(f.gl.COLOR_BUFFER_BIT);
                }
                """)),false,null);
            return "PASS desktop previews, input, reassembly, quality and WebGL 2 "+g.report;
        } finally {t.runOnMainSync(g.activity::finish);}
    }
    private void await(BooleanSupplier check,String label) {
        long deadline=SystemClock.elapsedRealtime()+14000;
        AtomicBoolean ok=new AtomicBoolean();
        do {
            t.runOnMainSync(()->ok.set(check.getAsBoolean()));
            if (error.get()!=null) throw new AssertionError(label+" "+error.get());
            if (ok.get()) return;
            SystemClock.sleep(50);
        } while (SystemClock.elapsedRealtime()<deadline);
        throw new AssertionError("timeout "+label+" "+report);
    }

    // Optional longer gesture traces for recording the same three real render paths.
    private void tour(int n) {
        long start=SystemClock.elapsedRealtime();
        int next=0;
        while(true) {
            long elapsed=SystemClock.elapsedRealtime()-start;
            if (elapsed>=4600) break;
            if (n==DesktopTask.SHATTER) {
                if (next<3 && elapsed>=next*450) {
                    int index=new int[]{5,10,6}[next++];
                    t.runOnMainSync(()->{
                        if(index>=grid.icons().size()) return;
                        View icon=grid.icons().get(index);
                        float d=activity.getResources().getDisplayMetrics().density;
                        engine.gesture("doubleTap",index,(icon.getX()+icon.getWidth()*.5f)/d,
                                (icon.getY()+icon.getHeight()*.5f)/d);
                    });
                }
            } else if (elapsed<2800) {
                t.runOnMainSync(()->{
                    float d=activity.getResources().getDisplayMetrics().density;
                    double phase=elapsed*Math.PI*2/2800;
                    float x=(float)(.47+.29*Math.sin(phase))*host.getWidth()/d;
                    float y=(float)(.54-.28*Math.sin(phase*.8))*host.getHeight()/d;
                    engine.touches("[{\"id\":1,\"x\":"+x+",\"y\":"+y+"}]");
                });
            } else if(next==0) {
                next++;
                t.runOnMainSync(()->{ engine.touches("[]");engine.gesture("up",-1,112,220); });
            }
            SystemClock.sleep(n==DesktopTask.SHATTER?40:16);
        }
        if(error.get()!=null) throw new AssertionError(error.get());
    }

    private void scene(int n,boolean demo) throws Exception {
        String name=CodeBook.EXAMPLES[n], code=CodeBook.example(activity,name);
        if (!CodeBook.title(code).equals(CodeStudioActivity.TITLES[n]) || !DesktopTask.uses(code)
                || DesktopTask.defaultLayer(activity,code)) throw new AssertionError(name+" metadata");
        boolean art=DesktopTask.art(activity,code);
        try {
            t.runOnMainSync(()->{
                FrameLayout root=new FrameLayout(activity);
                host=new FrameLayout(activity);
                grid=new LauncherGrid(activity,()->{},(k,index)->{});
                root.addView(host);
                root.addView(grid);
                activity.setContentView(root);
                grid.refresh();
                if(n==DesktopTask.SHATTER) DesktopTask.art(activity,code,true);
                engine=new DesktopEngine(activity,host,grid,error::set);
                engine.start(code,"{}",null);
            });
            await(()->!grid.icons().isEmpty() && engine.absolute,name+" pose");
            if (n==DesktopTask.TIDE) {
                await(()->engine.shader!=null && engine.shader.programmable() &&
                        (engine.shader.vulkan() || !engine.shader.warning.isEmpty() || engine.shader.background()==false),"pixel program");
                t.runOnMainSync(()->{
                    if (engine.shader.warning.contains("像素程序错误")) error.set(engine.shader.warning);
                    report.append(engine.shader.status());
                });
            }
            if(n==DesktopTask.GLASS) {
                await(()->engine.shader!=null && (!DesktopShaders.supported(host) || engine.shader.page()
                        || !engine.shader.warning.isEmpty()),"AGSL");
                t.runOnMainSync(()->{
                    report.append(engine.shader.status());
                    if (DesktopShaders.supported(host) && !engine.shader.page()) error.set(engine.shader.warning);
                });
            }
            if(n==DesktopTask.SHATTER) await(()->engine.claims("doubleTap"),"double tap");
            SystemClock.sleep(1200);
            t.runOnMainSync(()->{
                View v=grid.icons().get(0);
                float d=activity.getResources().getDisplayMetrics().density;
                float x=(v.getX()+v.getWidth()*.5f)/d,y=(v.getY()+v.getHeight()*.5f)/d;
                if(n==DesktopTask.SHATTER) { if (!demo) engine.gesture("doubleTap",0,x,y); }
                else {
                    float px=host.getWidth()*.47f/d, py=host.getHeight()*.54f/d;
                    engine.touches("[{\"id\":1,\"x\":"+px+",\"y\":"+py+"}]");
                    engine.gesture("down",-1,px,py);
                }
                report.append(" [").append(engine.graphicsInfo()).append("]");
            });
            if(demo) { tour(n); return; }
            if(n==DesktopTask.SHATTER) await(()->engine.painted,"icon fragment artwork");
            SystemClock.sleep(260);
            if(error.get()!=null)throw new AssertionError(name+": "+error.get());
            Bitmap b=t.getUiAutomation().takeScreenshot();
            if(b==null)throw new AssertionError("no frame");
            if (n==DesktopTask.CITY) {
                // Verify actual roof and road pixels underneath the skyline.
                int lit=0, total=0;
                for(int y=b.getHeight()*62/100;y<b.getHeight()*88/100;y+=4)
                    for(int x=b.getWidth()/6;x<b.getWidth()*5/6;x+=4) {
                        int rgb=b.getPixel(x,y);
                        total++;
                        if((rgb&255)>76 || (rgb>>16&255)>56) lit++;
                    }
                if(lit*12<total) {
                    b.recycle();
                    throw new AssertionError("City WebGL surface disappeared during touch");
                }
            }
            try (FileOutputStream out=activity.openFileOutput("graphics72-"+name+".png",0)) {
                b.compress(Bitmap.CompressFormat.PNG,100,out);
            } finally { b.recycle(); }
            t.runOnMainSync(()->{
                engine.touches("[]");
                engine.gesture(n==DesktopTask.SHATTER?"doubleTap":"up",-1,112,220);
            });
            if(n==DesktopTask.SHATTER) await(()->!engine.painted,"restore");
            report.append(" ").append(name);
        } finally {
            t.runOnMainSync(()->{
                if(engine!=null) engine.close();
                if(n==DesktopTask.SHATTER) DesktopTask.art(activity,code,art);
            });
        }
    }
}
