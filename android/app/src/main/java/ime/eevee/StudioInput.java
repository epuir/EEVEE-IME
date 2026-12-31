package ime.eevee;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaCodec;
import android.media.MediaExtractor;
import android.media.MediaFormat;
import android.media.MediaRecorder;
import android.os.Build;
import android.os.CancellationSignal;
import android.os.SystemClock;

import java.io.FileDescriptor;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.Arrays;
import java.util.function.BooleanSupplier;
import java.util.function.IntConsumer;

/** Foreground capture and local audio decoding. Only the resulting mono PCM enters the mixer. */
final class StudioInput {
    static StudioSample record(Context app, int limit, CancellationSignal cancel,
                               BooleanSupplier stop, IntConsumer tenths) throws IOException {
        if (limit < 1 || limit > StudioFiles.MAX_SECONDS) throw new IOException();
        int rate = 44100;
        int buffer = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
        if (buffer <= 0 || app.checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                != PackageManager.PERMISSION_GRANTED) throw new IOException();
        cancel.throwIfCanceled();
        AudioRecord mic = new AudioRecord(MediaRecorder.AudioSource.MIC, rate,
                AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT, Math.max(buffer, 16384));
        try {
            if (mic.getState() != AudioRecord.STATE_INITIALIZED) throw new IOException();
            short[] block = new short[2048];
            float[] pcm = new float[rate * limit];
            int count = 0, last = -1;
            cancel.throwIfCanceled();
            if (stop.getAsBoolean()) throw new IOException();
            mic.startRecording();
            if (mic.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING) throw new IOException();
            long received = SystemClock.elapsedRealtime();
            long end = received + limit * 1000L;
            while (count < pcm.length && !stop.getAsBoolean() && SystemClock.elapsedRealtime() < end) {
                cancel.throwIfCanceled();
                int n = mic.read(block, 0, Math.min(pcm.length - count, block.length), AudioRecord.READ_NON_BLOCKING);
                if (n < 0) throw new IOException();
                if (n == 0) {
                    if (SystemClock.elapsedRealtime() - received > 2000) throw new IOException();
                    SystemClock.sleep(8);
                    continue;
                }
                received = SystemClock.elapsedRealtime();
                for (int i = 0; i < n; i++) pcm[count++] = block[i] / 32768f;
                int elapsed = count * 10 / rate;
                if (elapsed != last) {
                    if (Build.VERSION.SDK_INT >= 29) {
                        var config = mic.getActiveRecordingConfiguration();
                        if (config != null && config.isClientSilenced()) throw new IOException();
                    }
                    tenths.accept(last = elapsed);
                }
            }
            mic.stop();
            cancel.throwIfCanceled();
            if (count < rate / 20) throw new IOException();
            return sample(rate, pcm, count);
        } finally {
            mic.release();
        }
    }

    static StudioSample decode(FileDescriptor source, int seconds, CancellationSignal cancel) throws IOException {
        cancel.throwIfCanceled();
        MediaExtractor reader = new MediaExtractor();
        try {
            reader.setDataSource(source);
            for (int i = 0; i < reader.getTrackCount(); i++) {
                MediaFormat format = reader.getTrackFormat(i);
                String mime = format.getString(MediaFormat.KEY_MIME);
                if (mime == null || !mime.startsWith("audio/")) continue;
                reader.selectTrack(i);
                if (MediaFormat.MIMETYPE_AUDIO_RAW.equals(mime)) {
                    Mono mono = new Mono(format, seconds);
                    ByteBuffer bytes = ByteBuffer.allocateDirect(256 * 1024);
                    while (!mono.full()) {
                        cancel.throwIfCanceled();
                        bytes.clear();
                        int n = reader.readSampleData(bytes, 0);
                        if (n < 0) break;
                        bytes.position(0).limit(n);
                        mono.append(bytes);
                        if (!reader.advance()) break;
                    }
                    return mono.finish();
                }
                return decompress(reader, format, mime, seconds, cancel);
            }
            throw new IOException();
        } finally {
            reader.release();
        }
    }

    private static StudioSample decompress(MediaExtractor reader, MediaFormat format, String mime,
                                          int seconds, CancellationSignal cancel) throws IOException {
        MediaCodec codec = MediaCodec.createDecoderByType(mime);
        try {
            codec.configure(format, null, null, 0);
            codec.start();
            MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
            boolean eof = false;
            Mono mono = null;
            long last = SystemClock.elapsedRealtime();
            while (mono == null || !mono.full()) {
                cancel.throwIfCanceled();
                if (SystemClock.elapsedRealtime() - last > 5000) throw new IOException();
                int input = eof ? -1 : codec.dequeueInputBuffer(5000);
                if (input >= 0) {
                    ByteBuffer packet = codec.getInputBuffer(input);
                    int n = reader.readSampleData(packet, 0);
                    if (n < 0) {
                        eof = true;
                        codec.queueInputBuffer(input, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM);
                    } else {
                        codec.queueInputBuffer(input, 0, n, reader.getSampleTime(), 0);
                        reader.advance();
                    }
                }
                int output = codec.dequeueOutputBuffer(info, 5000);
                if (output == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED && mono != null) throw new IOException();
                if (output < 0) continue;
                try {
                    if (info.size > 0 && (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) == 0) {
                        if (mono == null) mono = new Mono(codec.getOutputFormat(output), seconds);
                        ByteBuffer data = codec.getOutputBuffer(output);
                        data.position(info.offset).limit(info.offset + info.size);
                        mono.append(data);
                        last = SystemClock.elapsedRealtime();
                    }
                    if ((info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) break;
                } finally {
                    codec.releaseOutputBuffer(output, false);
                }
            }
            if (mono == null) throw new IOException();
            return mono.finish();
        } finally {
            codec.release();
        }
    }

    private static StudioSample sample(int rate, float[] data, int count) throws IOException {
        if (count == 0) throw new IOException();
        return new StudioSample(rate, count == data.length ? data : Arrays.copyOf(data, count));
    }

    private static final class Mono {
        final int channels, encoding, rate, group;
        final float[] data;
        int count, pending;
        float sum;

        Mono(MediaFormat format, int seconds) throws IOException {
            int sourceRate = format.getInteger(MediaFormat.KEY_SAMPLE_RATE);
            channels = format.getInteger(MediaFormat.KEY_CHANNEL_COUNT);
            if (sourceRate < 8000 || sourceRate > 192000 || channels < 1 || channels > 8
                    || seconds < 1 || seconds > StudioFiles.MAX_SECONDS) throw new IOException();
            encoding = format.containsKey(MediaFormat.KEY_PCM_ENCODING)
                    ? format.getInteger(MediaFormat.KEY_PCM_ENCODING) : AudioFormat.ENCODING_PCM_16BIT;
            group = (sourceRate + 47999) / 48000;
            rate = sourceRate / group;
            data = new float[rate * seconds];
        }

        boolean full() { return count == data.length; }

        // Average channels and high-rate input frames, carrying groups across codec buffers.
        void append(ByteBuffer bytes) throws IOException {
            bytes.order(ByteOrder.LITTLE_ENDIAN);
            while (bytes.hasRemaining() && !full()) {
                float value = switch (encoding) {
                    case AudioFormat.ENCODING_PCM_8BIT -> ((bytes.get() & 255) - 128) / 128f;
                    case AudioFormat.ENCODING_PCM_16BIT -> bytes.getShort() / 32768f;
                    case AudioFormat.ENCODING_PCM_FLOAT -> bytes.getFloat();
                    default -> throw new IOException();
                };
                if (!Float.isFinite(value)) throw new IOException();
                sum += Math.max(-1f, Math.min(1f, value));
                if (++pending == channels * group) {
                    data[count++] = sum / pending;
                    pending = 0;
                    sum = 0;
                }
            }
        }

        StudioSample finish() throws IOException { return sample(rate, data, count); }
    }
}
