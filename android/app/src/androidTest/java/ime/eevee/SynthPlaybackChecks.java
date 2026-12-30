package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.SystemClock;

import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

/** Opt-in diagnostics for the disposable no-audio emulator. */
final class SynthPlaybackChecks {
    private static void check(boolean value, String reason) {
        if (!value) throw new AssertionError("Synth: " + reason);
    }

    private static void await(Instrumentation test, BooleanSupplier condition, String reason) {
        boolean[] done = {false};
        for (int i = 0; i < 140; i++) {
            test.runOnMainSync(() -> done[0] = condition.getAsBoolean());
            if (done[0]) return;
            SystemClock.sleep(50);
        }
        throw new AssertionError("Synth timeout: " + reason);
    }

    private static void silent() {
        SystemClock.sleep(320);
        long before = SynthOutput.written();
        SystemClock.sleep(260);
        check(before == SynthOutput.written(), "continued to synthesize after suspension");
    }

    static void run(Instrumentation test) {
        TerminalActivity ui = (TerminalActivity)test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        String source = """
                <title>Audio integration</title><script>
                ee.onSensors(s=>{
                  if (ee.sound.enabled) ee.sound.play({id:'sensor',wave:'noise',duration:5,gain:.015,pan:s.tiltX});
                  ee.set('response',s.idx);
                });
                </script>
                """;
        String home = """
                <script>ee.onDesktop(f=>{
                  if (f.gesture && ee.sound.enabled) ee.sound.play({wave:'triangle',freq:380,gain:.01,duration:.08});
                  return [];
                });</script>
                """;
        SharedPreferences prefs = SynthBus.prefs(ui);
        boolean muted = prefs.getBoolean("muted",false);
        int level = prefs.getInt("level",SynthBus.DEFAULT_LEVEL);
        String key = SynthBus.key(source), homeKey = SynthBus.key(home);
        AtomicReference<String> saved = new AtomicReference<>(), error = new AtomicReference<>();
        CodeView[] view = {null};
        try {
            check(!SynthBus.shape("{\"op\":\"play\",\"table\":[[[]]]}")
                    && SynthBus.shape("{\"op\":\"play\",\"table\":[1,0]}"), "flat parameters");
            test.runOnMainSync(() -> {
                prefs.edit().putBoolean("muted", false).putInt("level",20).remove(key).remove(homeKey).apply();
                SynthBus.update(ui);
                view[0] = new CodeView(ui, error::set, saved::set);
                ui.setContentView(view[0]);
                view[0].load(source, "{}");
            });
            await(test, () -> view[0].ready(), "load");
            long start = SynthOutput.written();
            test.runOnMainSync(() -> view[0].sensors("{\"idx\":1,\"tiltX\":-0.6}"));
            await(test, () -> "{\"response\":1}".equals(saved.get()), "silent render");
            check(SynthOutput.written() == start, "default consent");
            test.runOnMainSync(() -> {
                SynthBus.allow(ui, key, "Audio integration", true);
                check(!prefs.contains(SynthBus.key(source + "a")), "revisions must be independent");
                view[0].sensors("{\"idx\":2,\"tiltX\":0.6}");
            });
            await(test, () -> SynthOutput.written() > start + 1000, "sensor to output");
            test.runOnMainSync(() -> {
                prefs.edit().putBoolean("muted", true).apply();
                SynthBus.update(ui);
            });
            silent();
            long mutedAt = SynthOutput.written();
            test.runOnMainSync(() -> {
                prefs.edit().putBoolean("muted", false).apply();
                SynthBus.update(ui);
                view[0].sensors("{\"idx\":3,\"tiltX\":0.2}");
            });
            await(test, () -> SynthOutput.written() > mutedAt + 1000, "unmute");
            test.runOnMainSync(() -> view[0].pauseSound(true));
            silent();
            long pausedAt = SynthOutput.written();
            test.runOnMainSync(() -> {
                view[0].close();
                SynthBus.allow(ui, homeKey, "Desktop integration", true);
                view[0] = new CodeView(ui, error::set, null);
                view[0].bindDesktop(reply -> saved.set(reply), () -> {});
                ui.setContentView(view[0]);
                view[0].load(home, "{}");
            });
            await(test, () -> view[0].ready(), "desktop load");
            test.runOnMainSync(() -> view[0].event('I', "1:{\"gesture\":{\"type\":\"down\"}}"));
            await(test, () -> SynthOutput.written() > pausedAt && "1:[]".equals(saved.get()), "desktop to output");
            test.runOnMainSync(() -> SynthBus.allow(ui, homeKey, "", false));
            silent();
            check(error.get() == null, "sandbox " + error.get());
        } finally {
            test.runOnMainSync(() -> {
                if (view[0] != null) view[0].close();
                prefs.edit().remove(key).remove(homeKey).putBoolean("muted",muted).putInt("level",level).apply();
                SynthBus.update(ui);
                ui.finish();
            });
        }
    }
}
