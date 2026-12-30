package ime.eevee;

import java.io.IOException;
import java.util.Arrays;

/** Deterministic endpoint and PCM checks. No Android microphone or permission required. */
final class DictationMicChecks {
    private static final int FRAME = DictationMic.FRAME;

    static void run() throws IOException {
        checkStopsBeforeOpen(false);
        checkStopsBeforeOpen(true);
        checkHeldPause();
        DictationMic.Utterance audio = new DictationMic.Utterance();
        // A biased quiet input with an isolated pop must time out after seven seconds.
        for (int i = 0; i < 350; i++) {
            Arrays.fill(audio.pcm, audio.count, audio.count + FRAME, (short) 260);
            if (i == 42) audio.pcm[audio.count] = Short.MAX_VALUE;
            if (audio.advance(FRAME) != (i == 349)) throw new AssertionError("Silence timeout");
        }
        if (audio.started() || audio.level() != 0) throw new AssertionError("False speech onset");
        reject(audio);

        audio = new DictationMic.Utterance();
        add(audio, 40, 18);
        add(audio, 3, 1300);
        if (!audio.started() || audio.level() <= 0 || audio.level() > 12) throw new AssertionError("Voice meter");
        reject(audio); // Just 60 ms is too short.
        add(audio, 22, 1300);
        add(audio, 42, 0); // Short pause inside a sentence.
        add(audio, 24, 350);
        add(audio, 64, 0);
        if (!append(audio, 0)) throw new AssertionError("Missing end of speech");
        float[] speech = result(audio);
        if (speech.length != (15 + 25 + 42 + 24 + 15) * FRAME) throw new AssertionError("Speech padding");
        if (speech[15 * FRAME + 20] != 1300 / 32768f) throw new AssertionError("PCM normalization");

        audio = new DictationMic.Utterance();
        add(audio, 12, 2800); // Speech begins immediately.
        audio.pcm[audio.count] = Short.MIN_VALUE;
        audio.pcm[audio.count + 1] = Short.MAX_VALUE;
        if (audio.advance(2)) throw new AssertionError("Early finish");
        float[] manual = result(audio);
        if (manual.length != 12 * FRAME + 2 || manual[manual.length - 2] != -1f
                || manual[manual.length - 1] != 32767 / 32768f) throw new AssertionError("Manual stop cut audio");

        audio = new DictationMic.Utterance();
        add(audio, 1499, 3200);
        if (!append(audio, 3200) || result(audio).length != 30 * 16000) throw new AssertionError("Duration limit");
    }

    private static void checkHeldPause() throws IOException {
        DictationMic.Utterance held = new DictationMic.Utterance(true);
        add(held, 355, 0); // Held space remains ready while the finger is down.
        add(held, 29, 600);
        held.offerPreview(audio -> { throw new AssertionError("Premature partial"); });
        add(held, 1, 600);
        int[] lengths = new int[2];
        held.offerPreview(audio -> false); // Busy decoder must not consume a preview opportunity.
        held.offerPreview(audio -> { lengths[0] = audio.finish().length; return true; });
        add(held, 90, 0);
        held.offerPreview(audio -> { throw new AssertionError("Repeated preview across silence"); });
        add(held, 5, 600);
        held.offerPreview(audio -> { lengths[1] = audio.finish().length; return true; });
        if (lengths[0] == 0 || lengths[1] <= lengths[0]) throw new AssertionError("Missing live text");
        add(held, 1019, 600);
        if (!append(held, 600)) throw new AssertionError("Held dictation exceeded 30s");
    }

    private static void checkStopsBeforeOpen(boolean cancel) {
        DictationMic mic = new DictationMic();
        if (cancel) mic.cancel();
        else mic.stop();
        try {
            mic.record(db -> { throw new AssertionError("Meter after termination"); }, false, audio -> false);
            throw new AssertionError("Unexpected recording");
        } catch (IOException expected) {
            if (!expected.getMessage().contains(cancel ? "取消" : "太短")) throw new AssertionError(expected);
        }
    }

    private static void add(DictationMic.Utterance audio, int frames, int amplitude) {
        for (int i = 0; i < frames; i++) {
            if (append(audio, amplitude)) throw new AssertionError("Early endpoint at sample " + audio.count);
        }
    }

    private static boolean append(DictationMic.Utterance audio, int amplitude) {
        for (int i = 0; i < FRAME; i++) {
            audio.pcm[audio.count + i] = (short) Math.round(amplitude * Math.sin(Math.PI * i / 40));
        }
        if (audio.advance(53)) throw new AssertionError("Partial frame endpoint");
        return audio.advance(FRAME - 53);
    }

    private static float[] result(DictationMic.Utterance audio) {
        try { return audio.finish(); }
        catch (IOException failed) { throw new AssertionError(failed); }
    }

    private static void reject(DictationMic.Utterance audio) {
        try {
            audio.finish();
            throw new AssertionError("Accepted empty or clipped audio");
        } catch (IOException expected) { }
    }
}
