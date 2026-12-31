package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;

import java.util.EnumSet;
import java.util.HashSet;
import java.util.Set;

/** Native preferences only. A work cannot read or write these through ee.set or exports. */
final class CodeDeviceMemory {
    record Choice(EnumSet<Signal> signals, int lens, String cameraId, boolean vision,
                  boolean audio) {
        Choice {
            signals = signals.clone();
            signals.remove(Signal.CAMERA);
            if (lens != 1 && lens != 2 || cameraId == null || cameraId.isEmpty()) {
                lens = 0;
                cameraId = null;
                vision = audio = false;
            }
            if (audio) signals.remove(Signal.MIC);
        }

        boolean empty() { return signals.isEmpty() && lens == 0; }

        Choice available(Context c) {
            EnumSet<Signal> granted = signals.clone();
            granted.removeIf(s -> !s.granted(c) || !s.supported(c));
            boolean camera = lens != 0 && Signal.CAMERA.granted(c)
                    && CodeCamera.lenses(c, lens == 2).contains(cameraId);
            return new Choice(granted, camera ? lens : 0, cameraId, vision,
                    audio && Signal.MIC.granted(c));
        }
    }

    private final Context app;
    final String workId;
    private final String key, source;
    private String revision;
    private Choice temporary;

    CodeDeviceMemory(Context c, String id, String source, String example) {
        app = c.getApplicationContext();
        workId = id;
        this.source = source;
        String scope = id;
        // Only the unchanged offline example has a stable scope. Edited drafts stay in this activity.
        if (id == null && example != null) {
            try {
                if (source.equals(CodeBook.example(app, example))) scope = "sample:" + example;
            } catch (java.io.IOException removed) { /* Behave as a new draft. */ }
        }
        key = scope;
    }

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("code_device_choices_v1", Context.MODE_PRIVATE);
    }

    boolean persistent() { return key != null; }
    private boolean current() { return workId == null || source.equals(CodeBook.load(app, workId)); }

    private String revision() {
        if (revision == null) revision = SynthBus.key(source);
        return revision;
    }

    Choice read() {
        if (!current()) return null;
        if (!persistent()) return temporary;
        Set<String> flags = prefs(app).getStringSet(key, null);
        if (flags == null || !flags.contains(revision())) return null;
        EnumSet<Signal> signals = EnumSet.noneOf(Signal.class);
        for (Signal s : Signal.values()) if (flags.contains(s.name())) signals.add(s);
        int lens = flags.contains("back") ? 1 : flags.contains("front") ? 2 : 0;
        String cameraId = null;
        for (String value : flags) if (value.startsWith("id:")) cameraId = value.substring(3);
        Choice choice = new Choice(signals, lens, cameraId, flags.contains("vision"),
                flags.contains("audio"));
        return choice.empty() ? null : choice;
    }

    void remember(Choice choice) {
        if (!current()) return;
        if (choice != null && choice.empty()) choice = null;
        if (!persistent()) { temporary = choice; return; }
        if (choice == null) { clear(app, key); return; }
        Set<String> flags = new HashSet<>();
        flags.add(revision());
        for (Signal s : choice.signals) flags.add(s.name());
        if (choice.lens != 0) {
            flags.add(choice.lens == 2 ? "front" : "back");
            flags.add("id:" + choice.cameraId);
            if (choice.vision) flags.add("vision");
            if (choice.audio) flags.add("audio");
        }
        prefs(app).edit().putStringSet(key, flags).apply();
    }

    static void clear(Context c, String id) {
        if (id != null) prefs(c).edit().remove(id).apply();
    }
}
