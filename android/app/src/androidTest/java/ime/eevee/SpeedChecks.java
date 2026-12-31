package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.os.Debug;
import android.os.SystemClock;
import android.view.View;
import android.widget.FrameLayout;

import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.Arrays;
import java.util.List;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;

/** Can run against both 0.70.0 and the current build. Uses the APK's real shell to encode packets. */
final class SpeedChecks {
    private static final int ICONS = 32, N = 96;
    private static Field field(String name) throws Exception {
        Field f = DesktopEngine.class.getDeclaredField(name);
        f.setAccessible(true);
        return f;
    }
    static String run(Instrumentation t) throws Exception {
        TerminalActivity ui = (TerminalActivity)t.startActivitySync(
                new Intent(t.getTargetContext(),TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        AtomicReference<String> error = new AtomicReference<>();
        AtomicReference<CodeView> view = new AtomicReference<>();
        AtomicReference<DesktopEngine> engine = new AtomicReference<>();
        CountDownLatch ready = new CountDownLatch(1);
        String[] packets = new String[2];
        String anchors = "{\"icons\":[" + String.join(",",java.util.Collections.nCopies(ICONS,"{\"x\":100,\"y\":260}")) + "]}";
        try {
            t.runOnMainSync(() -> {
                LauncherGrid grid = new LauncherGrid(ui, ()->{}, (k,i)->{});
                FrameLayout host = new FrameLayout(ui);
                ui.setContentView(host);
                CodeView v = new CodeView(ui,error::set,null);
                host.addView(v);
                view.set(v);
                v.bindDesktop(reply -> {
                    if (reply.startsWith("1:")) {
                        packets[0] = reply;
                        v.event('I',"2:"+anchors);
                    } else if (reply.startsWith("2:")) {
                        packets[1] = reply;
                        ready.countDown();
                    }
                }, ()->v.event('I',"1:"+anchors));
                v.load("""
                        <html><script>
                        let t=0;
                        ee.onDesktop(f=>({scene:f.icons.map((a,i)=>[a.x+Math.sin(++t/7)*4.55,
                          a.y+Math.sin(i/3)*10,Math.cos(i/8)*24,1.011,2.5,4.56,12.88,.98]),visual:false}));
                        </script></html>
                        ""","{}");
                DesktopEngine e = new DesktopEngine(ui,host,grid,error::set);
                engine.set(e);
                try {
                    field("view").set(e,v);
                    field("generation").setInt(e,grid.generation());
                    field("areaHeight").setInt(e,2100);
                    grid.layout(0,0,1080,2200);
                    @SuppressWarnings("unchecked") List<View> targets=(List<View>)field("targets").get(e);
                    for(int i=0;i<ICONS;i++){
                        View tile = new View(ui);
                        tile.layout(0,0,90,104);
                        targets.add(tile);
                    }
                } catch(Exception bad) { throw new AssertionError(bad); }
            });
            if (!ready.await(12,TimeUnit.SECONDS)) throw new AssertionError("desktop bridge: "+error.get());
            Method accept = DesktopEngine.class.getDeclaredMethod("apply",String.class);
            accept.setAccessible(true);
            Field pending=field("awaiting"), bad=field("failed"), poses=field("poses");
            String[] prefixes={"1:","2:"};
            long[] cpu=new long[9], wall=new long[9], alloc=new long[9];
            for(int batch=-3;batch<9;batch++) {
                int index=batch;
                t.runOnMainSync(()->{
                    try {
                        DesktopEngine e=engine.get();
                        long mem=allocated(),start=System.nanoTime(), clock=Debug.threadCpuTimeNanos();
                        for(int i=0;i<N;i++) {
                            pending.set(e,prefixes[i%2]);
                            accept.invoke(e,packets[i%2]);
                        }
                        long elapsed=Debug.threadCpuTimeNanos()-clock, duration=System.nanoTime()-start;
                        if (bad.getBoolean(e) || ((Object[])poses.get(e)).length!=ICONS) throw new AssertionError("invalid reply");
                        if(index>=0) {
                            cpu[index]=elapsed/N;
                            wall[index]=duration/N;
                            alloc[index]=(allocated()-mem)/N;
                        }
                    } catch(Exception failure) { throw new AssertionError(failure); }
                });
                if(error.get()!=null)throw new AssertionError(error.get());
                SystemClock.sleep(24);
            }
            Arrays.sort(cpu);Arrays.sort(wall);Arrays.sort(alloc);
            return "PASS: icons="+ICONS+" replyChars="+packets[0].length()+" decodeApplyCpuNs="+cpu[4]
                    +" wallNs="+wall[4]+" appAllocBytesPerFrame="+alloc[4]+" "+state(ui);
        } finally {
            t.runOnMainSync(()->{
                if(engine.get()!=null)engine.get().close();
                if(view.get()!=null)view.get().close();
                ui.finish();
            });
        }
    }

    static String checkpoint(Context c) throws Exception {
        String id=java.util.UUID.randomUUID().toString();
        AiProfile profile=new AiProfile(AiProfile.Service.OPENAI,"bench","https://example.org");
        String unit="ctx.fillStyle='#abc';// 引号与中文🌧\n";
        String base="<html><script>"+String.join("",java.util.Collections.nCopies(6500,unit))+"</script></html>";
        GenerationDraft draft=new GenerationDraft(AiProfile.Purpose.CODE,"bench",base,profile);
        StringBuilder partial=new StringBuilder(base.substring(0,92000));
        GenerationDraft.attach(c,id,text->{},n->{});
        try {
            long[] cpu=new long[19],elapsed=new long[19],bytes=new long[19];
            for (int i=-3;i<cpu.length;i++) {
                partial.append(unit);
                long heap=allocated(), begin=Debug.threadCpuTimeNanos(), start=System.nanoTime();
                draft.checkpoint(partial,true);
                if(i<0)continue;
                elapsed[i]=(System.nanoTime()-start)/1000;
                cpu[i]=(Debug.threadCpuTimeNanos()-begin)/1000;
                bytes[i]=allocated()-heap;
            }
            GenerationDraft restored=GenerationDraft.read(c,id,profile);
            if(!base.equals(restored.source)||!partial.toString().equals(restored.prefix))
                throw new AssertionError("checkpoint lost characters");
            Arrays.sort(cpu);Arrays.sort(elapsed);Arrays.sort(bytes);
            return "checkpoint source="+base.length()+" partial="+partial.length()
                    +" cpuMedianUs="+cpu[9]+" timeMedianUs="+elapsed[9]+" allocated="+bytes[9];
        } finally {
            GenerationDraft.detach();
            GenerationDraft.clear(c,id);
        }
    }

    private static long allocated() {
        return Long.parseLong(Debug.getRuntimeStat("art.gc.bytes-allocated"));
    }

    // Drain asynchronous preference writes for each individual user save in a populated library.
    @SuppressWarnings("ApplySharedPref")
    private static String state(Context c) throws Exception {
        String[] ids=new String[8];
        try {
            String source="<html><title>bench</title><!--"+new String(new char[96000]).replace('\0','x')+"--></html>";
            for(int n=0;n<ids.length;n++)ids[n]=CodeBook.create(c,source);
            android.content.SharedPreferences sourcePrefs=c.getSharedPreferences("code_works_v1",0);
            android.content.SharedPreferences states=c.getSharedPreferences("code_state_"+ids[0],0);
            sourcePrefs.edit().commit();
            long[] times=new long[15];
            for (int i=-3;i<times.length;i++) {
                long start=System.nanoTime();
                String data="{\"test\":"+i+"}";
                CodeBook.save(c,ids[0],data);
                sourcePrefs.edit().commit();
                states.edit().commit();
                if(i>=0)times[i]=(System.nanoTime()-start)/1000;
                if(!data.equals(CodeBook.data(c,ids[0])))throw new AssertionError("missing save");
            }
            Arrays.sort(times);
            return "saveMedianUs="+times[7];
        } finally {
            for(String id : ids) if(id!=null) CodeBook.delete(c,id);
            if (!c.getSharedPreferences("code_works_v1",0).edit().commit()) throw new AssertionError("fixture cleanup");
        }
    }
}
