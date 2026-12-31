package ime.eevee;

import android.app.Activity;
import android.os.Build;
import android.os.Debug;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.view.FrameMetrics;
import android.view.Window;
import android.widget.Toast;

import java.util.Arrays;
import java.util.Locale;
import java.util.function.Consumer;

/** Explicit one-shot sampling of the foreground host. No continuous tracing or screen capture. */
final class WorkPerformance {
    static final String OPTIMIZE="performanceDraft";
    private static final int SAMPLE_MS=4000;
    private final Handler main=new Handler(Looper.getMainLooper());
    private Session active;

    void start(Activity ui,Consumer<String> optimize) {
        if (active!=null) { toast(ui,"正在实测，请继续操作"); return; }
        if (ui.isFinishing() || ui.isDestroyed()) return;
        if (!ui.getWindow().getDecorView().isHardwareAccelerated()) {
            toast(ui,"当前窗口无法采集绘制耗时");
            return;
        }
        active=new Session(ui,optimize);
        active.begin();
    }

    void cancel() {
        if (active==null) return;
        Session old=active;
        active=null;
        old.close();
    }

    private static void toast(Activity ui,String message) {
        Toast.makeText(ui,message,Toast.LENGTH_SHORT).show();
    }

    private final class Session implements Window.OnFrameMetricsAvailableListener {
        final Activity ui;
        final Window window;
        final Consumer<String> optimize;
        final HandlerThread worker=new HandlerThread("eevee-frame-sample");
        final Runnable done=this::finish;
        final Stats stats;
        Handler events;
        boolean attached;

        Session(Activity ui,Consumer<String> optimize) {
            this.ui=ui;
            this.optimize=optimize;
            window=ui.getWindow();
            float rate=window.getDecorView().getDisplay()==null ? 60 :
                    window.getDecorView().getDisplay().getRefreshRate();
            stats=new Stats(rate);
        }

        void begin() {
            try {
                worker.start();
                events=new Handler(worker.getLooper());
                window.addOnFrameMetricsAvailableListener(this,events);
                attached=true;
                main.postDelayed(done,SAMPLE_MS);
                toast(ui,"实测 4 秒，请滑动或操作作品");
            } catch (RuntimeException unavailable) {
                cancel();
                toast(ui,"当前窗口无法开始实测");
            }
        }

        @Override public void onFrameMetricsAvailable(Window source,FrameMetrics metrics,int lost) {
            // FrameMetrics is reused. Read it here and retain scalar totals only.
            long deadline=Build.VERSION.SDK_INT>=31 ? metrics.getMetric(FrameMetrics.DEADLINE) : -1;
            stats.add(metrics.getMetric(FrameMetrics.TOTAL_DURATION),deadline,lost,
                    metrics.getMetric(FrameMetrics.INTENDED_VSYNC_TIMESTAMP));
        }

        void detach() {
            if (!attached) return;
            attached=false;
            try { window.removeOnFrameMetricsAvailableListener(this); }
            catch (RuntimeException gone) { /* Window closed during sampling. */ }
        }
        void close() {
            main.removeCallbacks(done);
            detach();
            worker.quitSafely();
        }
        void finish() {
            detach();
            events.post(()->{
                long memory=0;
                try { memory=Debug.getPss()/1024; } catch (RuntimeException ignored) {}
                String summary=stats.summary(memory);
                String recommendation=stats.instruction();
                main.post(()->{
                    if (active!=this) return;
                    cancel();
                    if (ui.isFinishing() || ui.isDestroyed() || !ui.hasWindowFocus()) return;
                    Prompt.Builder box=new Prompt.Builder(ui).setTitle("性能实测 · 当前窗口")
                            .setMessage(summary)
                            .setNegativeButton("关闭",null)
                            .setNeutralButton("再测一次",(d,w)->start(ui,optimize));
                    if (optimize!=null && !recommendation.isEmpty())
                        box.setPositiveButton("让 AI 优化",(d,w)->optimize.accept(recommendation));
                    box.show();
                });
            });
        }
    }

    static final class Stats {
        private final long[] times=new long[2048];
        private final long[] intervals=new long[times.length];
        private final long fallback;
        private long sum, worst, lost, last;
        private int count, late, slow, estimated, gaps;

        Stats(float hz) { fallback=(long)(1e9 / (hz>=20 && hz<=500 ? hz : 60)); }
        void add(long duration,long deadline,int dropped,long stamp) {
            lost+=Math.max(0,dropped);
            if (duration<=0) { last=0; return; }
            if (count==times.length) { lost++; return; }
            // Pipelined frames overlap. Their total duration alone cannot describe the cadence.
            // Skip holes in this listener's reports so they cannot look like rendering stalls.
            if (last>0 && stamp>last && dropped==0) intervals[gaps++]=stamp-last;
            last=stamp;
            times[count++]=duration;
            sum+=duration;
            worst=Math.max(worst,duration);
            if (deadline<=0) { deadline=fallback; estimated++; }
            if (duration>deadline) late++;
            if (duration>=50_000_000L) slow++;
        }

        private static String ms(long n) { return String.format(Locale.ROOT,"%.1f",n/1e6); }
        private String figures() {
            Arrays.sort(times,0,count);
            if (count==0) return "没有收到窗口绘制样本。";
            Arrays.sort(intervals,0,gaps);
            return "4 秒内共采到 "+count+" 帧，平均 "+ms(sum/count)+" ms\n"
                    +"耗时 P95 "+ms(times[(95*count-1)/100])+" ms · 最慢 "+ms(worst)+" ms\n"
                    +(gaps>=9 ? "帧间隔中位数 "+ms(intervals[(gaps-1)/2])+" ms · P95 "
                            +ms(intervals[(95*gaps-1)/100])+" ms\n" : "")
                    +"超时 "+late+" 帧 · 达到 50 ms 的有 "+slow+" 帧"
                    +(estimated>0 ? "\n部分帧按屏幕刷新率估算时限。" : "")
                    +(lost>0 ? "\n另有 "+lost+" 条采样报告未计入。" : "");
        }
        String summary(long memory) {
            return figures()+(memory>0 ? "\n伊布主进程 PSS 约 "+memory+" MiB" : "")
                    +(count<10 ? "\n\n样本较少。请保持动画运行或持续滑动，再测一次。" :
                    "\n\nP95 表示 95% 的样本在这个时间内。帧间隔按当前窗口的计划绘制时间计算，静止时会变长。");
        }
        String instruction() {
            if (count<10) return "";
            return "请优化当前作品的运行性能，保留交互、功能和清晰度。以下是宿主窗口的局部实测，"
                    +"请结合源码检查逐帧分配、重复布局、像素读回和不必要的重绘，勿仅降低帧率。\n"+figures();
        }
    }
}
