package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.SystemClock;

import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

final class StudioTransportChecks {
    private static void check(boolean value, String why) {
        if (!value) throw new AssertionError("Studio: " + why);
    }

    private static void await(Instrumentation test, BooleanSupplier ready, AtomicReference<String> error, String why) {
        boolean[] done = {false};
        for (int i = 0; i < 160; i++) {
            test.runOnMainSync(() -> done[0] = ready.getAsBoolean());
            check(error.get() == null, error.get());
            if (done[0]) return;
            SystemClock.sleep(50);
        }
        throw new AssertionError("Studio timeout: " + why);
    }

    static void run(Instrumentation test) throws Exception {
        check(TerminalRoute.pick("音乐工作站", false).index == SynthBus.STUDIO, "local demo route");
        check(TerminalRoute.pick("创作一首三分钟的原创音乐，支持录音和导出 WAV", true).kind
                == TerminalRoute.Kind.CAMERA_CODE, "generated arrangement");
        String source = """
                <title>Studio test</title><script>
                const s=ee.sound;
                let seen=false;
                s.onStudio(v=>{
                  if(v.peak>0 && v.playing && v.beat>=2 && !seen){seen=true;ee.set('reached',true)}
                });
                ee.onSensors(v=>{
                    if(v.idx===1) {
                        const pcm=s.pcm(t=>.1*Math.sin(t*1700),.3,24000);
                        s.score({bpm:120,beats:4,loop:true,tracks:[{id:'a',instrument:{wave:'sample',pcm,rate:24000},
                          notes:[{at:2,len:1,note:60}]}]});
                        s.start(2);ee.set('sent',true);
                    } else if(v.idx===2) {
                        s.start(2);
                        s.control('a',{gain:.2,pan:v.tiltX,mute:false});
                    } else if(v.idx===3) s.pause();
                    else if(v.idx===4) {s.start();s.seek(2);}
                    else s.stop();
                });
                </script>
                """;
        TerminalActivity ui=(TerminalActivity)test.startActivitySync(new Intent(test.getTargetContext(),
                TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        AtomicReference<String> state=new AtomicReference<>(""), error=new AtomicReference<>();
        SharedPreferences prefs=SynthBus.prefs(ui);
        String key=SynthBus.key(source);
        boolean muted=prefs.getBoolean("muted",false);
        int level=prefs.getInt("level",SynthBus.DEFAULT_LEVEL);
        CodeView[] view={null};
        String demo = CodeBook.example(ui, "studio");
        TaskBook.Entry effect = TaskBook.creative(CreativeProgram.parse("""
                // EEVEE 2d 工作站联动测试
                function draw(f){
                    if(f.tap){
                        f.sound.score({bpm:110,beats:8,tracks:[{id:'t1',gain:.05,notes:[{at:0,len:7,note:50}]}]});
                        f.sound.start();
                    }
                    f.ctx.fillStyle=f.sound.state.peak>0?'#ee88bb':'#224444';
                    f.ctx.fillRect(0,0,32,32);
                    if(f.sound.state.beat>0 && f.sound.state.peak>0 && !draw.sent){
                        draw.sent=true;
                        f.sound.play({id:'meter',freq:370,gain:0,duration:.02});
                    }
                }
                """));
        CreativeView[] fx={null};
        String dKey=SynthBus.key(demo),fxKey=SynthBus.key(effect.creative.source);
        String old=prefs.getString(dKey,null),oldFx=prefs.getString(fxKey,null);
        long base=StudioPlayer.written();
        try {
            test.runOnMainSync(() -> {
                prefs.edit().putBoolean("muted",false).putInt("level",15).remove(key).apply();
                SynthBus.update(ui);
                view[0]=new CodeView(ui,error::set,state::set);
                ui.setContentView(view[0]);
                view[0].load(source,"{}");
            });
            await(test,()->view[0].ready(),error,"load");
            test.runOnMainSync(()->view[0].sensors("{\"idx\":1}"));
            await(test,()->state.get().contains("sent"),error,"submit");
            SystemClock.sleep(300);
            check(StudioPlayer.written()==base,"no grant");
            test.runOnMainSync(()->{
                SynthBus.allow(ui,key,"Studio test",true);
                view[0].sensors("{\"idx\":2,\"tiltX\":0.5}");
            });
            await(test,()->StudioPlayer.written()>base && state.get().contains("reached"),error,"PCM and telemetry");
            test.runOnMainSync(()->view[0].sensors("{\"idx\":3}"));
            silent();
            long paused=StudioPlayer.written();
            test.runOnMainSync(()->view[0].sensors("{\"idx\":4}"));
            await(test,()->StudioPlayer.written()>paused,error,"seek");
            test.runOnMainSync(()->SynthBus.allow(ui,key,"",false));
            silent();
            long idle=StudioPlayer.written();
            AtomicReference<String> reply=new AtomicReference<>();
            test.runOnMainSync(()->{
                view[0].close();
                SynthBus.allow(ui,dKey,"Studio desktop",true);
                view[0]=new CodeView(ui,error::set,null);
                view[0].bindDesktop(reply::set,()->{});
                ui.setContentView(view[0]);
                view[0].load(demo,"{}");
            });
            await(test,()->view[0].ready(),error,"desktop ready");
            test.runOnMainSync(()->view[0].event('I',
                    "1:{\"icons\":[{\"x\":95,\"y\":120}],\"width\":360,\"height\":700,\"time\":1,\"dt\":0.02,\"gesture\":{\"type\":\"empty\"}}"));
            await(test,()->StudioPlayer.written()>idle && reply.get()!=null,error,"desktop starts example");
            test.runOnMainSync(()->view[0].pauseSound(true));
            silent();
            AtomicReference<String> meter=new AtomicReference<>();
            test.runOnMainSync(()->{
                view[0].close();
                view[0]=null;
                SynthBus.observeForTests(meter::set);
                SynthBus.allow(ui,fxKey,"Studio FX",true);
                fx[0]=new CreativeView(ui,effect,false,error::set);
                ui.setContentView(fx[0]);
            });
            await(test,()->fx[0].ready(),error,"effect ready");
            test.runOnMainSync(()->fx[0].touch(.45f,.55f,false,true));
            await(test,()->meter.get()!=null && meter.get().contains("meter"),error,"effect playhead and signal");
            test.runOnMainSync(()->fx[0].setPaused(true));
            silent();
        } finally {
            test.runOnMainSync(()->{
                if (view[0]!=null) view[0].close();
                SynthBus.observeForTests(null);
                if(fx[0]!=null)fx[0].release();
                prefs.edit().putBoolean("muted",muted).putInt("level",level).remove(key)
                        .putString(dKey,old).putString(fxKey,oldFx).apply();
                SynthBus.update(ui);
                ui.finish();
            });
            check(prefs.edit().commit(),"restore audio controls");
        }
    }

    private static void silent() {
        SystemClock.sleep(350);
        long base=StudioPlayer.written();
        SystemClock.sleep(280);
        check(StudioPlayer.written()==base,"playback should stop");
    }
}
