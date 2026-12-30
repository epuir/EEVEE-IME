package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.os.SystemClock;

import org.json.JSONObject;

import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.BooleanSupplier;

/** Real multi-window service test. Opt in only on an isolated emulator prepared for overlays. */
final class WindowChecks {
    static void bounds() throws Exception {
        ProgramWindows.Bounds b = new ProgramWindows.Bounds();
        b.apply(new JSONObject("{\"anchor\":\"left\",\"width\":26,\"height\":116,\"radius\":14}"), 400,800);
        check(b.left == 0 && b.top == 342 && b.w == 26 && b.h == 116 && b.corner == 13, "collapsed");
        b.apply(new JSONObject("{\"anchor\":\"right\",\"width\":204,\"height\":404}"), 400,800);
        check(b.left == 196 && b.top == 198, "expand");
        b.apply(new JSONObject("{\"x\":10000,\"y\":-5000,\"width\":9999,\"height\":9999}"), 800,400);
        check(b.left >= 0 && b.left+b.w <= 800 && b.top == 0 && b.w*b.h <= 800*400*.54, "clamp");
        check(ProgramWindows.valid("side-2") && !ProgramWindows.valid("../x") && !ProgramWindows.valid(""), "name");
    }

    private static void check(boolean ok, String label) {
        if (!ok) throw new AssertionError("window checks: " + label);
    }

    private static void await(Instrumentation test, BooleanSupplier ready, String label) {
        long end = SystemClock.uptimeMillis()+10000;
        AtomicBoolean done = new AtomicBoolean();
        do {
            test.runOnMainSync(() -> done.set(ready.getAsBoolean()));
            if (done.get()) return;
            SystemClock.sleep(80);
        } while (SystemClock.uptimeMillis()<end);
        throw new AssertionError("window timeout: " + label);
    }

    static String run(Instrumentation test) throws Exception {
        Context c = test.getTargetContext();
        MainActivity ui = (MainActivity) test.startActivitySync(
                new Intent(c, MainActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        String id = CodeBook.create(c, """
                <!doctype html><html><title>Multi window test</title><script>
                if(ee.floating){
                  if(ee.windowId==='main'){
                    ee.window({anchor:'left',width:26,height:116});
                    ee.onMusic(m=>{if(m.status==='live'&&!ee.get('live',false))ee.set('live',true)});
                    ee.onWindow(b=>{if(b.width===26&&b.left===0)ee.set('bounds',true)});
                    ee.onMessage(m=>{if(m.data==='ok')ee.set(m.from,true)});
                    ee.log('started');
                    ee.set('runs',ee.get('runs',0)+1);
                    ee.createWindow('one',{anchor:'right',width:100,height:100});
                    ee.createWindow('two',{anchor:'top',width:100,height:60});
                    ee.createWindow('extra',{});
                  }else{
                    ee.post('main','ok');
                    ee.createWindow('escape',{});
                  }
                }
                </script></html>
                """);
        String other = CodeBook.create(c, CodeBook.example(c, "sidebar"));
        try {
            test.runOnMainSync(() -> check(MiniService.startProgram(ui,id,0,true), "start"));
            await(test, () -> {
                String s = CodeBook.data(c,id);
                return s.contains("\"one\":true") && s.contains("\"two\":true") && s.contains("\"bounds\":true");
            }, "two children and bounds");
            test.runOnMainSync(() -> {
                ProgramWindows job = MiniService.program(id);
                check(job.count()==3 && job.logs().contains("started"), "logs and window quota");
                check(MiniService.startProgram(ui,other,0,false), "second session");
            });
            await(test, () -> MiniService.program(other)!=null && MiniService.program(other).count()==1, "sidebar");
            diagnosticTone();
            String status = CodeBook.data(c,id).contains("\"live\":true") ? "output mix reached JS" : "no live output mix";
            test.runOnMainSync(() -> {
                ProgramWindows job = MiniService.program(id);
                MiniService.control(job,true,false);
                check(job.paused && job.count()==0 && MiniService.program(other).visible(), "pause isolation");
                MiniService.control(job,false,false);
            });
            await(test, () -> CodeBook.data(c,id).contains("\"runs\":2"), "resume from save");
            test.runOnMainSync(() -> MiniService.control(MiniService.program(id),false,true));
            await(test, () -> CodeBook.data(c,id).contains("\"runs\":3"), "restart");
            test.runOnMainSync(() -> {
                CodeBook.delete(c,id);
                check(MiniService.program(id)==null && MiniService.program(other)!=null, "delete active program");
                MiniService.stopProgram(other);
                check(MiniService.programs().isEmpty(), "stop");
            });
            return status;
        } finally {
            test.runOnMainSync(() -> {
                CodeBook.delete(c,id);
                CodeBook.delete(c,other);
                ui.finish();
            });
            test.waitForIdleSync();
        }
    }

    // A single low-level test tone, not a recording. Only the disposable, no-audio AVD runs this test.
    static void diagnosticTone() {
        final int rate = 48000;
        short[] samples = new short[rate*2];
        for (int i=0; i<samples.length; i++) samples[i]=(short)(1800*Math.sin(2*Math.PI*i*150/rate));
        AudioTrack track = new AudioTrack.Builder().setAudioAttributes(new AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_MEDIA).build()).setAudioFormat(new AudioFormat.Builder()
                .setSampleRate(rate).setEncoding(AudioFormat.ENCODING_PCM_16BIT).setChannelMask(AudioFormat.CHANNEL_OUT_MONO)
                .build()).setTransferMode(AudioTrack.MODE_STATIC).setBufferSizeInBytes(2*samples.length).build();
        try {
            track.write(samples,0,samples.length);
            track.play();
            SystemClock.sleep(1800);
        } finally { track.release(); }
    }
}
