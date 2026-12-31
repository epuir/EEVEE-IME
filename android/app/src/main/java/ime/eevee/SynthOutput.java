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
    private static final int MAX_CHANNELS = 6;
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
        final SynthMixer mix;

        Channel(Event message, int rate) {
            bus = message.bus;
            generation = message.generation;
            mix = new SynthMixer(rate);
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
    private int rate = 48000, block;
    private float[] voice, master;
    private short[] samples;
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
                // Validate before opening any device. Rebuild the first voice only if the
                // newly selected route changed its rate since the previous session.
                Channel next = new Channel(e, rate);
                if (!next.mix.command(command)) return;
                if (output == null) {
                    int previous = rate;
                    open();
                    if (rate != previous) {
                        next = new Channel(e, rate);
                        if (!next.mix.command(command)) return;
                    }
                }
                channels.add(next);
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

    private static AudioTrack track() {
        AudioAttributes attributes = new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build();
        // An unspecified rate lets Android choose the output route's preferred format.
        for (int requested : new int[]{0, 48000, 44100}) {
            AudioTrack next;
            try {
                AudioFormat.Builder format = new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                        .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO);
                if (requested != 0) format.setSampleRate(requested);
                AudioTrack.Builder builder = new AudioTrack.Builder().setAudioAttributes(attributes)
                        .setAudioFormat(format.build()).setTransferMode(AudioTrack.MODE_STREAM)
                        .setBufferSizeInBytes(7680);
                if (requested == 0) builder.setPerformanceMode(AudioTrack.PERFORMANCE_MODE_LOW_LATENCY);
                next = builder.build();
            } catch (IllegalArgumentException | UnsupportedOperationException unsupported) {
                continue;
            }
            if (next.getState() == AudioTrack.STATE_INITIALIZED
                    && next.getSampleRate() >= 8000 && next.getSampleRate() <= 192000) return next;
            next.release();
        }
        throw new IllegalStateException("AudioTrack unavailable");
    }

    private void open() {
        output = track();
        rate = output.getSampleRate();
        int framesPerBlock = Math.round(rate * .005f);
        if (block != framesPerBlock) {
            block = framesPerBlock;
            voice = new float[block*2];
            master = new float[block*2];
            samples = new short[block*2];
        }
        // Aim for 20 ms on fast routes. Larger hardware periods need room for at least
        // one full device read before the underrun feedback has a chance to run.
        buffer = output.getBufferSizeInFrames();
        int initial = Math.max(block * 4, buffer / 3);
        if (buffer > initial) {
            int actual = output.setBufferSizeInFrames(initial);
            if (actual > 0) buffer = actual;
        }
        blocks = underruns = 0;
        output.play();
        current = gain;
    }

    private void render() {
        if (output == null) return;
        Arrays.fill(master, 0);
        boolean sound = false;
        for (int i = channels.size()-1; i >= 0; i--) {
            Channel channel = channels.get(i);
            if (channel.bus.generation() != channel.generation) {
                channels.remove(i);
                continue;
            }
            channel.mix.render(voice, block);
            if (!channel.mix.active()) channels.remove(i);
            if (channel.bus.generation() != channel.generation) continue;
            for (int j = 0; j < master.length; j++) master[j] += voice[j];
            sound = true;
        }
        if (sound) {
            // Short silence at the end drains the last release and keeps rapid taps responsive.
            tail = buffer + rate/8;
        } else if ((tail -= block) <= 0) {
            release();
            return;
        }
        float target = gain;
        float step = (target - current) / block;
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
        if (sound) frames += block;
        if (++blocks % 40 == 0 && buffer < output.getBufferCapacityInFrames()) {
            int missed = output.getUnderrunCount();
            if (missed > underruns) {
                int actual = output.setBufferSizeInFrames(buffer + block * 2);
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
