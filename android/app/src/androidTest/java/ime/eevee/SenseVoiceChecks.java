package ime.eevee;

import android.app.Instrumentation;

import java.io.DataInputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Arrays;
import java.util.Locale;

/** Exercise the genuine shipped decoder with fixed 16 kHz PCM WAVs from the test APK only. */
final class SenseVoiceChecks {
    static void run(Instrumentation test) throws Exception {
        if (!SenseVoice.clean("<|zh|><|NEUTRAL|><|Speech|> 你好 ").equals("你好")) {
            throw new AssertionError("SenseVoice tags");
        }
        String chinese = recognize(test, "zh");
        if (!chinese.matches(".*时间.*早上.*下午.*") || chinese.indexOf("时间") != chinese.lastIndexOf("时间")) {
            throw new AssertionError("Bad Chinese speech sample: " + chinese);
        }
        // The quantized model sometimes substitutes "code" for the final "gold".
        // Require the whole sentence in order and tolerate one word substitution.
        String english = recognize(test, "en").replaceAll("[.,!?]", "").replace("fifty", "50");
        String[] expected = "the tribal chieftain called for the boy and presented him with 50 pieces of gold".split(" ");
        String[] words = english.split("\\s+");
        if (words.length != expected.length) throw new AssertionError("Incomplete English sample: " + english);
        int errors = 0;
        for (int i = 0; i < words.length; i++) if (!words[i].equals(expected[i])) errors++;
        if (errors > 1) throw new AssertionError("Bad English speech sample: " + english);
    }

    private static String recognize(Instrumentation test, String name) throws Exception {
        DictationMic.Utterance utterance = new DictationMic.Utterance();
        try (DataInputStream input = new DataInputStream(test.getContext().getAssets().open("speech/" + name + ".wav"))) {
            byte[] header = new byte[44];
            input.readFully(header);
            ByteBuffer wave = ByteBuffer.wrap(header).order(ByteOrder.LITTLE_ENDIAN);
            if (wave.getInt(24) != 16000 || wave.getShort(22) != 1 || wave.getShort(34) != 16
                    || wave.getInt(36) != 0x61746164) throw new IOException("Unexpected speech fixture format");
            byte[] samples = new byte[wave.getInt(40)];
            input.readFully(samples);
            ByteBuffer.wrap(samples).order(ByteOrder.LITTLE_ENDIAN).asShortBuffer()
                    .get(utterance.pcm, 0, samples.length / 2);
            while (utterance.count < samples.length / 2) {
                if (utterance.advance(Math.min(DictationMic.FRAME, samples.length / 2 - utterance.count))) break;
            }
        }
        float[] pcm = utterance.finish();
        SenseVoice recognizer = new SenseVoice(test.getTargetContext());
        test.runOnMainSync(() -> {
            if (!recognizer.start()) throw new AssertionError("Could not bind isolated speech service");
        });
        try {
            // Use overlapping, multi-transaction snapshots on the same binding as the final decode.
            // Each result can revise earlier words, but must never accumulate a previous snapshot.
            for (int quarter : new int[]{2, 3}) {
                String preview = recognizer.preview(Arrays.copyOf(pcm, pcm.length * quarter / 4));
                if (preview.isEmpty() || preview.contains("<|")) {
                    throw new AssertionError("Bad " + name + " preview: " + preview);
                }
                if (name.equals("zh") && quarter == 3 && (preview.indexOf("时间") < 0
                        || preview.indexOf("时间") != preview.lastIndexOf("时间"))) {
                    throw new AssertionError("Missing or repeated Chinese preview: " + preview);
                }
            }
            String result = recognizer.decode(pcm).toLowerCase(Locale.ROOT);
            if (result.isEmpty() || result.contains("<|")) {
                throw new AssertionError("Bad " + name + " sample recognition: " + result);
            }
            return result;
        } finally { test.runOnMainSync(recognizer::close); }
    }
}
