package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.SystemClock;
import android.widget.FrameLayout;

import org.json.JSONObject;

import java.util.concurrent.CopyOnWriteArrayList;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

/** Exercise the real offline Worker and its one-way sound channel without granting audio output. */
final class CreativeSoundChecks {
    private static void check(boolean value, String detail) {
        if (!value) throw new AssertionError("Creative sound: " + detail);
    }

    private static void await(Instrumentation test, CreativeView view, BooleanSupplier ok, String detail) {
        boolean[] ready = {false};
        for (int attempt = 0; attempt < 150; attempt++) {
            test.runOnMainSync(() -> {
                check(view.error() == null, detail + " / " + view.error());
                ready[0] = ok.getAsBoolean();
            });
            if (ready[0]) return;
            SystemClock.sleep(60);
        }
        throw new AssertionError("Creative sound timeout: " + detail);
    }

    static void run(Instrumentation test) throws Exception {
        check(CreativeProgram.prompt("试音").contains("f.sound.play"), "AI contract");
        TerminalActivity ui = (TerminalActivity)test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        CopyOnWriteArrayList<String> received = new CopyOnWriteArrayList<>();
        AtomicReference<CreativeView> ref = new AtomicReference<>();
        try {
            TaskBook.Entry demo = TaskBook.creative(CreativeProgram.parse("""
                    // EEVEE webgl 触摸发声测试
                    function draw(f) {
                      f.gl.clear(f.gl.COLOR_BUFFER_BIT);
                      if(!f.tap) return;
                      if(f.sound.play({id:'x'.repeat(5000)})) throw Error('oversize');
                      f.sound.play({id:'drop',freq:320});
                      f.sound.set('drop',{pan:f.tiltAvailable ? f.tiltX : 0});
                      f.sound.stop('drop');
                      f.sound.stop();
                      for(let i=0;i<100;i++) f.sound.play({freq:450});
                    }
                    """));
            TaskBook.Entry lagoon = CreativeExample.LAGOON.open(ui);
            check(SynthBus.uses(lagoon.creative.source), "lagoon has touch sound");
            test.runOnMainSync(() -> {
                SynthBus.observeForTests(received::add);
                ref.set(new CreativeView(ui, demo, false, error -> {}));
                ui.setContentView(ref.get());
            });
            CreativeView view = ref.get();
            await(test, view, view::ready, "WebGL ready");
            test.runOnMainSync(() -> view.reading(Signal.TILT, -.45f, .2f));
            SystemClock.sleep(140);
            test.runOnMainSync(() -> view.touch(.5f, .4f, false, true));
            await(test, view, () -> received.size() >= 12, "command batch");
            check("play".equals(new JSONObject(received.get(0)).getString("op")), "start");
            JSONObject update = new JSONObject(received.get(1));
            check("set".equals(update.getString("op")) && Math.abs(update.getDouble("pan") + .45) < .001, "tilt");
            check("drop".equals(new JSONObject(received.get(2)).getString("id"))
                    && !new JSONObject(received.get(3)).has("id"), "release one and all");
            test.runOnMainSync(() -> {
                view.setPaused(true);
                view.touch(.3f, .4f, false, true);
                view.soundForeground(false);
                view.setPaused(false);
                view.touch(.3f, .4f, false, true);
            });
            SystemClock.sleep(240);
            check(received.size() == 12, "per-frame quota and suspended sound");
            test.runOnMainSync(() -> {
                view.release();
                received.clear();
                ref.set(new CreativeView(ui, lagoon, true, error -> {}));
                ui.setContentView(ref.get(), new FrameLayout.LayoutParams(-1, -1));
            });
            CreativeView overlay = ref.get();
            await(test, overlay, overlay::ready, "lagoon ready");
            test.runOnMainSync(() -> overlay.touch(.2f, .5f, false, true));
            await(test, overlay, () -> received.size() >= 2, "Canvas touch");
            check(new JSONObject(received.get(0)).getDouble("pan") < 0
                    && "noise".equals(new JSONObject(received.get(1)).getString("wave")), "stereo splash");
        } finally {
            test.runOnMainSync(() -> {
                SynthBus.observeForTests(null);
                if (ref.get() != null) ref.get().release();
                ui.finish();
            });
        }
    }
}
