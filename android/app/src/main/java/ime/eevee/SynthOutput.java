package ime.eevee;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.os.SystemClock;

import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.concurrent.ArrayBlockingQueue;

/** A single streaming output for all visible scenes. The UI never waits on the audio device. */
final class SynthOutput {
    private static final int RATE = 48000, BLOCK = 240, MAX_CHANNELS = 6;
    private static final ArrayBlockingQueue<Event> pending = new ArrayBlockingQueue<>(96);
    private static final class Event {
        final SynthBus bus;
        final int generation;
        final String json;
        final long time;

        Event(SynthBus bus, String json, long now) {
            this.bus = bus;
            generation = bus.generation();
            this.json = json;
            time = now;
        }
    }

    private static final class Channel {
        final SynthBus bus;
        final int generation;
        final SynthMixer mix = new SynthMixer(RATE);

        Channel(Event message) {
            bus = message.bus;
            generation = message.generation;
        }
    }

    private static volatile float gain;
    private static volatile long retryAt;
    private static volatile long frames;
    private static boolean started;

    static void level(int volume) { gain = Math.max(0, Math.min(100, volume)) * .0075f; }
    static long written() { return frames; }
    static boolean unavailable() { return SystemClock.elapsedRealtime() < retryAt; }

    // Called on the main thread. Invalidation also silences commands already on the audio thread.
    static void cancel(SynthBus bus) {
        pending.removeIf(e -> e.bus == bus);
    }

    static void offer(SynthBus bus, String json, long now) {
        if (now < retryAt || gain == 0) return;
        if (!started) {
            started = true;
            new Thread(new SynthOutput()::run, "EEVEE-Synth").start();
        }
        pending.offer(new Event(bus, json, now));
    }

    private final ArrayList<Channel> channels = new ArrayList<>(MAX_CHANNELS);
    private final float[] voice = new float[BLOCK*2], master = new float[BLOCK*2];
    private final short[] samples = new short[BLOCK*2];
    private AudioTrack output;
    private float current;
    private int tail, buffer, underruns, blocks;

    private void apply(Event e) {
        if (e.generation != e.bus.generation() || SystemClock.elapsedRealtime() - e.time > 300) return;
        try {
            JSONObject command = new JSONObject(e.json);
            for (int i = 0; i < channels.size(); i++) {
                Channel channel = channels.get(i);
                if (channel.bus == e.bus && e.generation == channel.generation) {
                    channel.mix.command(command);
                    return;
                }
            }
            if (channels.size() < MAX_CHANNELS && "play".equals(command.opt("op"))) {
                Channel next = new Channel(e);
                if (next.mix.command(command)) channels.add(next);
            }
        } catch (JSONException invalid) { /* Never pass malformed input to the mixer. */ }
    }

    private void run() {
        android.os.Process.setThreadPriority(android.os.Process.THREAD_PRIORITY_AUDIO);
        for (;;) {
            try {
                if (output == null && channels.isEmpty()) apply(pending.take());
                for (int n = 0; n < 24; n++) {
                    Event e = pending.poll();
                    if (e == null) break;
                    apply(e);
                }
                render();
            } catch (InterruptedException stopped) {
                release();
                return;
            } catch (RuntimeException failure) {
                retryAt = SystemClock.elapsedRealtime() + 3000;
                SynthBus.reportFailure();
                release();
                channels.clear();
                pending.clear();
            }
        }
    }

    private void open() {
        int stereo = AudioFormat.CHANNEL_OUT_STEREO, pcm = AudioFormat.ENCODING_PCM_16BIT;
        int bytes = Math.max(BLOCK*4*3, AudioTrack.getMinBufferSize(RATE, stereo, pcm));
        output = new AudioTrack.Builder().setAudioAttributes(new AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                .build()).setAudioFormat(new AudioFormat.Builder().setEncoding(pcm)
                .setChannelMask(stereo).setSampleRate(RATE).build())
                .setTransferMode(AudioTrack.MODE_STREAM).setBufferSizeInBytes(bytes)
                .setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY).build();
        // Aim for 20 ms on fast routes. Larger hardware periods need room for at least
        // one full device read before the underrun feedback has a chance to run.
        buffer = output.getBufferSizeInFrames();
        int initial = Math.max(BLOCK * 4, buffer / 3);
        if (buffer > initial) {
            int actual = output.setBufferSizeInFrames(initial);
            if (actual > 0) buffer = actual;
        }
        blocks = underruns = 0;
        output.play();
        current = gain;
    }

    private void render() {
        Arrays.fill(master, 0);
        boolean sound = false;
        for (int i = channels.size()-1; i >= 0; i--) {
            Channel channel = channels.get(i);
            if (channel.bus.generation() != channel.generation) {
                channels.remove(i);
                continue;
            }
            channel.mix.render(voice, BLOCK);
            if (!channel.mix.active()) channels.remove(i);
            if (channel.bus.generation() != channel.generation) continue;
            for (int j = 0; j < master.length; j++) master[j] += voice[j];
            sound = true;
        }
        if (sound) {
            if (output == null) open();
            // Short silence at the end drains the last release and keeps rapid taps responsive.
            tail = buffer + RATE/8;
        } else if (output == null || (tail -= BLOCK) <= 0) {
            release();
            return;
        }
        float target = gain;
        float step = (target - current) / BLOCK;
        for (int i = 0; i < samples.length; i++) {
            if ((i & 1) == 0) current += step;
            float v = master[i] * current;
            samples[i] = (short)(32767 * v / (1 + Math.abs(v)));
        }
        current = target;
        for (int offset = 0; offset < samples.length;) {
            int count = output.write(samples, offset, samples.length-offset, AudioTrack.WRITE_BLOCKING);
            if (count <= 0) throw new IllegalStateException("AudioTrack unavailable");
            offset += count;
        }
        if (sound) frames += BLOCK;
        if (++blocks % 40 == 0 && buffer < output.getBufferCapacityInFrames()) {
            int missed = output.getUnderrunCount();
            if (missed > underruns) {
                int actual = output.setBufferSizeInFrames(buffer + BLOCK * 2);
                if (actual > 0) buffer = actual;
            }
            underruns = missed;
        }
    }

    private void release() {
        if (output == null) return;
        try { output.release(); } catch (RuntimeException ignored) { /* Device disconnected. */ }
        output = null;
    }
}
