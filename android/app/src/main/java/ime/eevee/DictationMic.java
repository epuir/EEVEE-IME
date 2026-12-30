package ime.eevee;

import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.os.SystemClock;

import java.io.IOException;
import java.util.Arrays;

/** One utterance. Only the recording thread ever opens, reads or releases the microphone. */
final class DictationMic {
    interface Level { void update(float db); }
    interface Preview { boolean offer(Utterance audio) throws IOException; }

    static final int RATE = 16000;
    static final int FRAME = RATE / 50; // 20 ms of mono PCM
    private static final int CHANNEL = AudioFormat.CHANNEL_IN_MONO;
    private static final int FORMAT = AudioFormat.ENCODING_PCM_16BIT;
    private volatile boolean stopped, cancelled;

    void stop() { stopped = true; }
    void cancel() { cancelled = true; }

    private void checkCancelled() throws IOException {
        if (cancelled || Thread.currentThread().isInterrupted()) throw new IOException("已取消听写");
    }

    // The IME asks for RECORD_AUDIO before scheduling record(). Handle revocation during startup too.
    @android.annotation.SuppressLint("MissingPermission")
    private AudioRecord open() throws IOException {
        int min = AudioRecord.getMinBufferSize(RATE, CHANNEL, FORMAT);
        if (min <= 0) throw new IOException("设备不支持 16 kHz 单声道录音");
        int bytes = Math.max(min * 2, FRAME * 2 * 10);
        for (int source : new int[]{MediaRecorder.AudioSource.VOICE_RECOGNITION, MediaRecorder.AudioSource.MIC}) {
            checkCancelled();
            if (stopped) break;
            AudioRecord mic = null;
            boolean ready = false;
            try {
                mic = new AudioRecord(source, RATE, CHANNEL, FORMAT, bytes);
                if (mic.getState() != AudioRecord.STATE_INITIALIZED || stopped) continue;
                checkCancelled();
                mic.startRecording();
                ready = mic.getRecordingState() == AudioRecord.RECORDSTATE_RECORDING;
                if (ready) return mic;
            } catch (IllegalArgumentException | IllegalStateException unavailable) {
                // Some devices expose only the default microphone source.
            } finally {
                if (mic != null && !ready) mic.release();
            }
        }
        throw new IOException("无法启动麦克风，请检查权限和麦克风开关，或关闭其他录音应用");
    }

    float[] record(Level level, boolean held, Preview preview) throws IOException {
        checkCancelled();
        if (stopped) throw new IOException("录音太短，请再说一次");
        Utterance audio = new Utterance(held);
        try {
            AudioRecord mic = open();
            try {
                long start = SystemClock.elapsedRealtime(), lastData = start;
                int nextMeter = FRAME * 5;
                while (!stopped) {
                    checkCancelled();
                    long now = SystemClock.elapsedRealtime();
                    if (now - start >= 30000 || (!held && now - start >= 7000 && !audio.started())) break;
                    int read = mic.read(audio.pcm, audio.count, FRAME - audio.count % FRAME, AudioRecord.READ_NON_BLOCKING);
                    if (read < 0) throw new IOException("麦克风连接中断，请重试");
                    if (read == 0) {
                        if (now - lastData > 2000) throw new IOException("未收到声音，请检查麦克风是否可用");
                        SystemClock.sleep(6);
                        continue;
                    }
                    lastData = now;
                    if (audio.advance(read)) break;
                    if (audio.count >= nextMeter) {
                        nextMeter += FRAME * 5;
                        if (!cancelled) level.update(audio.level());
                        if (!stopped && !cancelled) audio.offerPreview(preview);
                    }
                }
            } finally {
                // release() also stops an active recording, before conversion or inference.
                mic.release();
            }
            checkCancelled();
            float[] result = audio.finish();
            checkCancelled();
            return result;
        } catch (SecurityException denied) {
            throw new IOException("请允许伊布使用麦克风，并检查手机的麦克风开关", denied);
        } catch (IllegalArgumentException | IllegalStateException failed) {
            throw new IOException("录音失败，请检查麦克风后重试", failed);
        } finally {
            Arrays.fill(audio.pcm, (short) 0);
        }
    }

    /** Energy gate on complete frames. Reads can be shorter than a frame. */
    static final class Utterance {
        private static final int PAD = RATE * 3 / 10;
        private final boolean held;
        private int lastPreview, lastPreviewVoice;
        final short[] pcm = new short[RATE * 30];
        int count;
        private int first = -1, last, consecutive, voiced;
        private double rms, noise = 40;

        Utterance() { this(false); }
        Utterance(boolean held) { this.held = held; }

        boolean started() { return first >= 0; }

        // Skip silence and stale snapshots. If inference is busy, try the newest audio next tick.
        void offerPreview(Preview preview) throws IOException {
            if (voiced < 5 || last <= lastPreviewVoice || count - Math.max(first, lastPreview) < RATE * 3 / 5) return;
            if (preview.offer(this)) {
                lastPreview = count;
                lastPreviewVoice = last;
            }
        }

        float level() {
            return (float) Math.min(12, 5 * Math.log10(Math.max(1, rms / 24)));
        }

        boolean advance(int samples) {
            count += samples;
            if (count % FRAME != 0) return false;
            // Measure AC energy so a DC bias cannot keep the microphone open.
            double sum = 0, squares = 0;
            for (int i = count - FRAME; i < count; i++) {
                int s = pcm[i];
                sum += s;
                squares += s * s;
            }
            rms = Math.sqrt(Math.max(0, (squares - sum * sum / FRAME) / FRAME));
            if (count == FRAME) noise = Math.min(120, rms);
            double threshold = started() ? Math.max(65, noise * 1.65) : Math.max(100, noise * 2.4);
            if (rms >= threshold) {
                consecutive++;
                if (!started() && consecutive == 3) {
                    first = count - 3 * FRAME;
                    voiced = 2;
                }
                if (started()) {
                    last = count;
                    voiced++;
                }
            } else {
                consecutive = 0;
                noise += .08 * (rms - noise);
            }
            return count >= pcm.length || (!held && (started() ? count - last >= RATE * 13 / 10 : count >= RATE * 7));
        }

        float[] finish() throws IOException {
            if (!started()) throw new IOException("没有听到说话声，请靠近麦克风再试");
            if (voiced < 5) throw new IOException("录音太短，请再说一次");
            int from = Math.max(0, first - PAD);
            int end = Math.min(count, last + PAD);
            float[] samples = new float[end - from];
            for (int i = 0; i < samples.length; i++) samples[i] = pcm[from + i] / 32768f;
            return samples;
        }
    }
}
