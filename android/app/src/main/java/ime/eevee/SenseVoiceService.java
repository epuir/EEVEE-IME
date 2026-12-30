package ime.eevee;

import android.app.Service;
import android.content.Intent;
import android.os.IBinder;
import android.os.Process;
import com.k2fsa.sherpa.onnx.OfflineModelConfig;
import com.k2fsa.sherpa.onnx.OfflineRecognizer;
import com.k2fsa.sherpa.onnx.OfflineRecognizerConfig;
import com.k2fsa.sherpa.onnx.OfflineStream;

import java.util.Arrays;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;

/** One isolated, permissionless process per utterance. No paths or settings are supplied by the caller. */
public final class SenseVoiceService extends Service {
    private final FutureTask<OfflineRecognizer> engine = new FutureTask<>(() -> {
        OfflineRecognizerConfig config = new OfflineRecognizerConfig();
        config.getFeatConfig().setSampleRate(DictationMic.RATE);
        config.getFeatConfig().setFeatureDim(80);
        OfflineModelConfig model = config.getModelConfig();
        model.setProvider("cpu");
        model.setNumThreads(3);
        model.setDebug(false);
        model.setTokens("sensevoice/tokens.txt");
        model.getSenseVoice().setModel("sensevoice/model.int8.onnx");
        model.getSenseVoice().setLanguage("auto");
        model.getSenseVoice().setUseInverseTextNormalization(true);
        return new OfflineRecognizer(getAssets(), config);
    });

    @Override public IBinder onBind(Intent intent) {
        // Overlap model initialization with recording. No model copies on internal storage.
        new Thread(engine, "SenseVoice load").start();
        return new ISenseVoice.Stub() {
            private float[] samples;
            private int size;
            private boolean finished;

            private void clearSamples() {
                if (samples != null) Arrays.fill(samples, 0f);
                samples = null;
                size = 0;
            }

            @Override public synchronized void accept(float[] pcm, int offset, int totalSamples) {
                if (finished || totalSamples <= 0 || totalSamples > DictationMic.RATE * 30
                        || pcm == null || pcm.length == 0 || pcm.length > ISenseVoice.CHUNK_SAMPLES
                        || offset < 0 || offset > totalSamples - pcm.length) {
                    throw new IllegalArgumentException("Invalid speech chunk");
                }
                // A new snapshot supersedes any interrupted transfer. Allocate exactly its length
                // so decoding does not copy or append the previous preview.
                if (offset == 0) {
                    clearSamples();
                    samples = new float[totalSamples];
                }
                if (size != offset || samples == null || samples.length != totalSamples) {
                    throw new IllegalArgumentException("Unexpected speech offset");
                }
                System.arraycopy(pcm, 0, samples, size, pcm.length);
                Arrays.fill(pcm, 0f);
                size += pcm.length;
            }

            @Override public synchronized String decode(boolean isFinal) {
                if (finished || samples == null || size != samples.length) {
                    throw new IllegalStateException("Incomplete speech snapshot");
                }
                finished = isFinal;
                try {
                    OfflineRecognizer model = engine.get();
                    try {
                        OfflineStream stream = model.createStream();
                        try {
                            stream.acceptWaveform(samples, DictationMic.RATE);
                            model.decode(stream);
                            return model.getResult(stream).getText();
                        } finally { stream.release(); }
                    } finally { if (isFinal) model.release(); }
                } catch (ExecutionException | InterruptedException | LinkageError | RuntimeException failure) {
                    return null;
                } finally {
                    clearSamples();
                }
            }
        };
    }

    @Override public void onDestroy() {
        super.onDestroy();
        // Native model initialization/decoding cannot be interrupted by Thread.interrupt().
        // This manifest-isolated service owns its process exclusively.
        Process.killProcess(Process.myPid());
    }
}
