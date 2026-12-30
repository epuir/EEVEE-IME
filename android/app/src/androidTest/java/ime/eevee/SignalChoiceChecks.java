package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import java.io.IOException;
import java.util.Collections;
import java.util.Set;

import ime.eevee.TaskBook.Entry;

/** Checks only switch state. No permissions are requested and no hardware is opened. */
final class SignalChoiceChecks {
    static void run(Page page) {
        SharedPreferences prefs = page.getSharedPreferences("sensor_choices", Context.MODE_PRIVATE);
        String center = SignalChoices.key(null);
        Set<String> prior = prefs.getStringSet(center, null);
        String taskKey = null;
        try {
            prefs.edit().remove(center).apply();
            Entry task = TaskBook.creative(CreativeProgram.parse("function draw(f){ f.battery; f.level; }"));
            taskKey = SignalChoices.key(task);
            SignalChoices monitor = load(page, null);
            check(!monitor.enabled.contains(Signal.BATTERY), "initial center");
            monitor.choose(Signal.BATTERY, true);
            check(load(page, null).enabled.contains(Signal.BATTERY), "restore center");
            SignalChoices effect = load(page, task);
            check(effect.enabled.contains(Signal.BATTERY) && !effect.enabled.contains(Signal.MIC), "effect defaults");
            effect.choose(Signal.BATTERY, false);
            check(SignalChoices.recoverMask(page, task, -1) == 0, "recovery respects later opt out");
            check(load(page, task.rename("更名").tune(1f, .8f, 0)).enabled.isEmpty(), "remember disabled effect");
            check(load(page, null).enabled.contains(Signal.BATTERY), "separate center");
            check(load(page, task.variant()).enabled.contains(Signal.BATTERY), "isolate copy");
            Entry edited = TaskBook.creative(task.id, CreativeProgram.parse("function draw(f){ f.level; f.battery; }"));
            check(!SignalChoices.key(edited).equals(taskKey), "edited source");
            check(load(page, Entry.decode(task.encode())).enabled.isEmpty(), "history restore");
            monitor.clear();
            check(load(page, null).enabled.isEmpty(), "explicit empty selection");
            if (!Signal.MIC.granted(page)) {
                prefs.edit().putStringSet(taskKey, Collections.singleton(Signal.MIC.name())).apply();
                check(!load(page, task).enabled.contains(Signal.MIC), "permission revoked");
                check(prefs.getStringSet(taskKey, null).isEmpty(), "revoked grant forgotten");
            }
        } catch (IOException ex) {
            throw new AssertionError(ex);
        } finally {
            SharedPreferences.Editor cleanup = prefs.edit();
            if (taskKey != null) cleanup.remove(taskKey);
            if (prior == null) cleanup.remove(center);
            else cleanup.putStringSet(center, prior);
            cleanup.apply();
        }
    }

    private static SignalChoices load(Page page, Entry task) {
        return new SignalChoices(page, task, null, () -> {});
    }

    private static void check(boolean ok, String reason) {
        if (!ok) throw new AssertionError("Sensor choices: " + reason);
    }
}
