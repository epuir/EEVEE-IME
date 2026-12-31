package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.Debug;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.SystemClock;
import android.view.FrameMetrics;
import android.view.Window;
import android.widget.FrameLayout;

import java.lang.reflect.Field;
import java.util.Arrays;
import java.util.Locale;
import java.util.concurrent.atomic.AtomicReference;

/** Same test APK on 0.70.0 and newer. Includes the JS round trip, real icon Views and window draws.
 * Serial counts requests (one outstanding), not display frames. Main thread time excludes WebView workers. */
final class DesktopSpeedChecks {
    private static final String MOTION="""
        <html><script>
        ee.onDesktop(f=>{
          const t=f.time*2;
          return {scene:f.icons.map((a,i)=>[
              a.x+Math.sin(t*1.3+i*.7)*5,a.y+Math.sin(t+i*.6)*12,Math.cos(t+i)*6,
              1+.06*Math.cos(t+i),Math.sin(t+i*2)*6,Math.sin(t+i)*11,Math.cos(t+i)*6,.98
          ]),visual:false};
        });
        </script></html>
        """;

    private static final class Sample {
        private final long[] times=new long[1500];
        private int count,late,dropped;
        private long slowStarts,draw,swap,sync,gpu,commands,goalNs,last,skipped;
        synchronized void add(FrameMetrics frame,int lost) {
            long duration=frame.getMetric(FrameMetrics.TOTAL_DURATION);
            long goal=frame.getMetric(FrameMetrics.DEADLINE);
            if (duration<=0 || count>=times.length) return;
            times[count++]=duration;
            if (goal>0 && duration>goal) late++;
            dropped+=lost;
            long stamp=frame.getMetric(FrameMetrics.INTENDED_VSYNC_TIMESTAMP);
            if(last>0 && stamp-last>24000000L) skipped++;
            last=stamp;
            slowStarts+=frame.getMetric(FrameMetrics.UNKNOWN_DELAY_DURATION);
            draw+=frame.getMetric(FrameMetrics.DRAW_DURATION);
            swap+=frame.getMetric(FrameMetrics.SWAP_BUFFERS_DURATION);
            gpu+=frame.getMetric(FrameMetrics.GPU_DURATION);
            sync+=frame.getMetric(FrameMetrics.SYNC_DURATION);
            commands+=frame.getMetric(FrameMetrics.COMMAND_ISSUE_DURATION);
            goalNs+=goal;
        }
        synchronized String report() {
            if (count<10) throw new AssertionError("No window metrics");
            Arrays.sort(times,0,count);
            return String.format(Locale.ROOT,"frameReports=%d p50ms=%.2f p95ms=%.2f late=%d missing=%d",
                    count,times[count/2]/1e6,times[(95*count-1)/100]/1e6,late,dropped)
                    +String.format(Locale.ROOT," intervalsOver24ms=%d deadline=%.2f wait=%.2f draw=%.2f sync=%.2f commands=%.2f swap=%.2f gpu=%.2f",
                    skipped,goalNs/(count*1e6),slowStarts/(count*1e6),draw/(count*1e6),sync/(count*1e6),
                    commands/(count*1e6),swap/(count*1e6),gpu/(count*1e6));
        }
    }
    private static final class Reading {
        long cpu,wall,bytes;
        int sent,icons;
    }
    private static Reading read(Instrumentation t,DesktopEngine engine,LauncherGrid grid,Field serial) {
        Reading r=new Reading();
        t.runOnMainSync(()->{
            try {
                r.wall=System.nanoTime();
                r.cpu=Debug.threadCpuTimeNanos();
                r.bytes=Long.parseLong(Debug.getRuntimeStat("art.gc.bytes-allocated"));
                r.sent=serial.getInt(engine);
                r.icons=grid.icons().size();
            } catch (IllegalAccessException bad) { throw new AssertionError(bad); }
        });
        return r;
    }
    static String run(Instrumentation t,boolean layers) throws Exception {
        TerminalActivity ui=(TerminalActivity)t.startActivitySync(
                new Intent(t.getTargetContext(),TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        HandlerThread thread=new HandlerThread("eevee-ui-bench");
        thread.start();
        Handler handler=new Handler(thread.getLooper());
        Field serial=DesktopEngine.class.getDeclaredField("serial");
        serial.setAccessible(true);
        AtomicReference<DesktopEngine> engine=new AtomicReference<>();
        AtomicReference<LauncherGrid> grid=new AtomicReference<>();
        AtomicReference<String> error=new AtomicReference<>();
        AtomicReference<Sample> sample=new AtomicReference<>();
        Window.OnFrameMetricsAvailableListener listener=(window,frame,missed)->{
            Sample target=sample.get();
            if (target!=null) target.add(frame,missed);
        };
        StringBuilder results=new StringBuilder(layers?"Desktop layers ABBA, 8 x 4 seconds\n":"Desktop load, 3 x 4 seconds\n");
        try {
            t.runOnMainSync(()->{
                FrameLayout root=new FrameLayout(ui),host=new FrameLayout(ui);
                LauncherGrid icons=new LauncherGrid(ui,()->{},(k,i)->{});
                root.addView(host);
                root.addView(icons);
                ui.setContentView(root);
                icons.refresh();
                grid.set(icons);
                DesktopEngine e=new DesktopEngine(ui,host,icons,error::set);
                engine.set(e);
                ui.getWindow().addOnFrameMetricsAvailableListener(listener,handler);
                e.start(MOTION,"{}",null);
            });
            SystemClock.sleep(3300);
            for (int n=0;n<(layers?8:3);n++) {
                if (layers) {
                    boolean cache=(n%4==1 || n%4==2) != (n>=4);
                    t.runOnMainSync(()->{
                        for (android.view.View icon:grid.get().icons())
                            icon.setLayerType(cache ? android.view.View.LAYER_TYPE_HARDWARE : android.view.View.LAYER_TYPE_NONE,null);
                    });
                    SystemClock.sleep(850);
                    results.append(cache?"cache ":"plain ");
                }
                Sample trace=new Sample();
                Reading start=read(t,engine.get(),grid.get(),serial);
                sample.set(trace);
                SystemClock.sleep(4000);
                sample.set(null);
                Reading end=read(t,engine.get(),grid.get(),serial);
                int sent=end.sent-start.sent;
                if (error.get()!=null || start.icons<1 || start.icons!=end.icons || sent<10)
                    throw new AssertionError("unexpected motion "+error.get()+" "+sent+" "+start.icons+" "+end.icons);
                results.append(String.format(Locale.ROOT,
                    "icons=%d requests/s=%.1f uiCpuUs/req=%.1f artBytes/req=%d %s\n",
                    start.icons,1e9*sent/(end.wall-start.wall),(end.cpu-start.cpu)/1000.0/sent,
                    (end.bytes-start.bytes)/sent,trace.report()));
            }
            return results.append("PASS desktop load").toString();
        } finally {
            t.runOnMainSync(()->{
                ui.getWindow().removeOnFrameMetricsAvailableListener(listener);
                if(engine.get()!=null)engine.get().close();
                if(grid.get()!=null)grid.get().close();
                ui.finish();
            });
            thread.quitSafely();
        }
    }
}
