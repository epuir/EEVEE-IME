package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.ImageFormat;
import android.hardware.camera2.CameraAccessException;
import android.hardware.camera2.CameraCaptureSession;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CameraDevice;
import android.hardware.camera2.CameraManager;
import android.hardware.camera2.CaptureRequest;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Size;

import java.nio.ByteBuffer;
import java.util.Collections;

/** A single explicit foreground session. Only mean luminance crosses the camera thread boundary. */
final class CameraLight {
    static String backCamera(Context app, boolean torch) {
        CameraManager manager = app.getSystemService(CameraManager.class);
        if (manager != null) try {
            for (String id : manager.getCameraIdList()) {
                CameraCharacteristics info = manager.getCameraCharacteristics(id);
                if (Integer.valueOf(CameraCharacteristics.LENS_FACING_BACK).equals(
                        info.get(CameraCharacteristics.LENS_FACING)) && (!torch ||
                        Boolean.TRUE.equals(info.get(CameraCharacteristics.FLASH_INFO_AVAILABLE)))) return id;
            }
        } catch (CameraAccessException | RuntimeException ignored) {}
        return null;
    }

    private final Context app;
    private final SensorFeed.Sink sink;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final HandlerThread thread = new HandlerThread("SceneBrightness");
    private Handler worker;
    private CameraDevice device;
    private ImageReader reader;
    private volatile boolean stopped;
    private boolean opening;
    private long next;

    CameraLight(Context app, SensorFeed.Sink sink) {
        this.app = app;
        this.sink = sink;
    }

    void start() {
        thread.start();
        worker = new Handler(thread.getLooper());
        worker.post(this::open);
    }

    @SuppressLint("MissingPermission")
    private void open() {
        if (stopped) { close(); return; }
        try {
            CameraManager manager = app.getSystemService(CameraManager.class);
            String id = backCamera(app, false);
            if (id == null || !Signal.CAMERA.granted(app)) { fail(); return; }
            StreamConfigurationMap map = manager.getCameraCharacteristics(id)
                    .get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
            Size chosen = null;
            for (Size size : map.getOutputSizes(ImageFormat.YUV_420_888)) {
                if (chosen == null || size.getWidth() * size.getHeight() < chosen.getWidth() * chosen.getHeight()) {
                    chosen = size;
                }
            }
            if (chosen == null) { fail(); return; }
            reader = ImageReader.newInstance(chosen.getWidth(), chosen.getHeight(), ImageFormat.YUV_420_888, 2);
            reader.setOnImageAvailableListener(this::measure, worker);
            manager.openCamera(id, new CameraDevice.StateCallback() {
                @Override public void onOpened(CameraDevice camera) {
                    opening = false;
                    device = camera;
                    if (stopped) close();
                    else preview(camera);
                }
                @Override public void onError(CameraDevice camera, int code) { onDisconnected(camera); }
                @Override public void onDisconnected(CameraDevice camera) {
                    opening = false;
                    camera.close();
                    fail();
                }
            }, worker);
            opening = true;
        } catch (CameraAccessException | RuntimeException failed) { fail(); }
    }

    @SuppressWarnings("deprecation")
    private void preview(CameraDevice camera) {
        try {
            CaptureRequest.Builder capture = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
            capture.addTarget(reader.getSurface());
            camera.createCaptureSession(Collections.singletonList(reader.getSurface()),
                    new CameraCaptureSession.StateCallback() {
                        @Override public void onConfigured(CameraCaptureSession session) {
                            if (stopped) { session.close(); return; }
                            try { session.setRepeatingRequest(capture.build(), null, worker); }
                            catch (CameraAccessException | RuntimeException error) { fail(); }
                        }
                        @Override public void onConfigureFailed(CameraCaptureSession session) { fail(); }
                    }, worker);
        } catch (CameraAccessException | RuntimeException error) { fail(); }
    }

    private void measure(ImageReader source) {
        if (stopped) return;
        try (Image image = source.acquireLatestImage()) {
            long now = SystemClock.uptimeMillis();
            if (image == null || now < next) return;
            next = now + 150;
            Image.Plane plane = image.getPlanes()[0];
            ByteBuffer y = plane.getBuffer();
            int total = 0, count = 0;
            for (int row = 0; row < image.getHeight(); row += Math.max(1, image.getHeight() / 24)) {
                for (int col = 0; col < image.getWidth(); col += Math.max(1, image.getWidth() / 32)) {
                    total += y.get(row * plane.getRowStride() + col * plane.getPixelStride()) & 255;
                    count++;
                }
            }
            float intensity = Math.round(100f * total / count / 255f) / 100f;
            main.post(() -> { if (!stopped) sink.sample(Signal.CAMERA, intensity); });
        } catch (RuntimeException failure) { fail(); }
    }

    void stop() {
        stopped = true;
        worker.post(this::close);
    }

    private void fail() {
        main.post(() -> { if (!stopped) sink.sample(Signal.CAMERA); });
        close();
    }

    private void close() {
        if (device != null) device.close();
        if (reader != null) reader.close();
        device = null;
        reader = null;
        // If openCamera is still pending we must receive and close its device.
        if (!opening) thread.quitSafely();
    }
}
