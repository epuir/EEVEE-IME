package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.ImageFormat;
import android.graphics.Rect;
import android.hardware.camera2.CameraAccessException;
import android.hardware.camera2.CameraCaptureSession;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CameraDevice;
import android.hardware.camera2.CameraManager;
import android.hardware.camera2.CaptureRequest;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.hardware.display.DisplayManager;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.util.Size;
import android.view.Display;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.nio.ByteBuffer;
import java.util.Collections;
import java.util.function.Consumer;

/** One foreground, user-started capture. No files, raw CameraDevice handles or Android APIs reach a page. */
final class CodeCamera {
    private final Context app;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Consumer<String> frames, failure;
    private Session active;
    private volatile boolean vision;

    CodeCamera(Context context, Consumer<String> frames, Consumer<String> failure) {
        app = context.getApplicationContext();
        this.frames = frames;
        this.failure = failure;
    }

    static boolean available(Context context, boolean front) {
        try { return find(context.getSystemService(CameraManager.class), front) != null; }
        catch (CameraAccessException | RuntimeException unavailable) { return false; }
    }

    private static String find(CameraManager manager, boolean front) throws CameraAccessException {
        if (manager == null) return null;
        int facing = front ? CameraCharacteristics.LENS_FACING_FRONT : CameraCharacteristics.LENS_FACING_BACK;
        for (String id : manager.getCameraIdList()) {
            CameraCharacteristics info = manager.getCameraCharacteristics(id);
            if (Integer.valueOf(facing).equals(info.get(CameraCharacteristics.LENS_FACING))
                    && size(info) != null) return id;
        }
        return null;
    }

    private static Size size(CameraCharacteristics info) {
        StreamConfigurationMap map = info.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
        if (map == null) return null;
        Size[] choices = map.getOutputSizes(ImageFormat.YUV_420_888);
        if (choices == null) return null;
        Size chosen = null;
        long best = Long.MAX_VALUE;
        for (Size size : choices) {
            long area = (long) size.getWidth() * size.getHeight();
            if (area > 4096L * 2160 || size.getWidth() < 2 || size.getHeight() < 2) continue;
            long score = Math.abs(area - 640 * 480);
            if (score < best) { chosen = size; best = score; }
        }
        return chosen;
    }

    void setVision(boolean enabled) {
        vision = enabled;
        if (active != null) active.revision++;
    }

    void start(boolean front) {
        stop();
        Session session = new Session(front);
        active = session;
        session.thread.start();
        session.worker = new Handler(session.thread.getLooper());
        session.worker.post(session::open);
        main.postDelayed(session.timeout, 8000);
    }

    void stop() {
        Session old = active;
        active = null;
        if (old != null) {
            old.stopped = true;
            main.removeCallbacks(old.timeout);
            old.worker.postAtFrontOfQueue(old::release);
        }
    }

    static int rotation(int sensor, int displayDegrees, boolean front) {
        return (sensor + (front ? displayDegrees : -displayDegrees) + 360) % 360;
    }

    private final class Session {
        final boolean front;
        final HandlerThread thread = new HandlerThread("EEVEE-Camera");
        final Runnable timeout = () -> fail("没有收到相机画面，请检查系统相机开关或重试");
        final ByteArrayOutputStream encoded = new ByteArrayOutputStream(64 * 1024);
        volatile boolean stopped, waiting;
        volatile int revision;
        Handler worker;
        CameraDevice device;
        ImageReader reader;
        Display display;
        int orientation;
        int[] pixels;
        Bitmap bitmap;
        CodeVision detector;
        boolean detectionFailed;
        long next;

        Session(boolean front) { this.front = front; }

        @SuppressLint("MissingPermission")
        void open() {
            if (stopped) return;
            try {
                CameraManager manager = app.getSystemService(CameraManager.class);
                String id = find(manager, front);
                if (id == null) { fail("当前手机没有可用的这个镜头"); return; }
                if (!Signal.CAMERA.granted(app)) { fail("请先允许使用相机"); return; }
                CameraCharacteristics info = manager.getCameraCharacteristics(id);
                Size chosen = size(info);
                if (chosen == null) { fail("没有合适的预览尺寸"); return; }
                Integer angle = info.get(CameraCharacteristics.SENSOR_ORIENTATION);
                orientation = angle == null ? 0 : angle;
                display = app.getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
                reader = ImageReader.newInstance(chosen.getWidth(), chosen.getHeight(), ImageFormat.YUV_420_888, 2);
                reader.setOnImageAvailableListener(this::capture, worker);
                if (stopped) return;
                // Deliver device callbacks to the main looper so a late open is closed even after the worker exits.
                manager.openCamera(id, new CameraDevice.StateCallback() {
                    @Override public void onOpened(CameraDevice camera) {
                        if (stopped || !worker.post(() -> preview(camera))) camera.close();
                    }
                    @Override public void onDisconnected(CameraDevice camera) {
                        camera.close();
                        fail("相机连接已中断");
                    }
                    @Override public void onError(CameraDevice camera, int error) {
                        camera.close();
                        fail("无法打开相机，请检查权限、系统开关或其他应用占用");
                    }
                }, main);
            } catch (CameraAccessException | RuntimeException ex) {
                fail("相机暂时不可用，请检查系统开关或其他应用占用");
            }
        }

        @SuppressWarnings("deprecation")
        void preview(CameraDevice camera) {
            if (stopped) { camera.close(); return; }
            device = camera;
            try {
                CaptureRequest.Builder request = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                request.addTarget(reader.getSurface());
                camera.createCaptureSession(Collections.singletonList(reader.getSurface()),
                        new CameraCaptureSession.StateCallback() {
                            @Override public void onConfigured(CameraCaptureSession session) {
                                if (stopped) { session.close(); return; }
                                try { session.setRepeatingRequest(request.build(), null, worker); }
                                catch (CameraAccessException | RuntimeException error) { fail("相机预览中断"); }
                            }
                            @Override public void onConfigureFailed(CameraCaptureSession session) {
                                fail("相机不支持本次预览配置");
                            }
                        }, worker);
            } catch (CameraAccessException | RuntimeException ex) { fail("无法启动相机预览"); }
        }

        void capture(ImageReader source) {
            if (stopped) return;
            long now = SystemClock.uptimeMillis();
            int version = revision;
            boolean recognize = vision;
            float brightness;
            try (Image image = source.acquireLatestImage()) {
                if (image == null || waiting || now < next) return;
                next = now + (recognize ? 180 : 125);
                int turn = rotation(orientation, display == null ? 0 : display.getRotation() * 90, front);
                brightness = convert(image, turn);
            } catch (RuntimeException badFrame) { fail("无法读取相机画面"); return; }
            if (stopped) return;
            try {
                encoded.reset();
                if (!bitmap.compress(Bitmap.CompressFormat.JPEG, 74, encoded)) {
                    fail("相机画面编码失败");
                    return;
                }
                JSONObject packet = new JSONObject().put("width", bitmap.getWidth()).put("height", bitmap.getHeight())
                        .put("front", front).put("brightness", brightness)
                        .put("src", "data:image/jpeg;base64," + Base64.encodeToString(encoded.toByteArray(), Base64.NO_WRAP))
                        .put("faces", new JSONArray()).put("hands", new JSONArray());
                if (recognize && !detectionFailed) {
                    try {
                        if (detector == null) detector = new CodeVision(app);
                        detector.recognize(bitmap, packet);
                    } catch (RuntimeException | LinkageError | java.io.IOException error) {
                        detectionFailed = true;
                        closeVision();
                    }
                } else if (!recognize) {
                    closeVision();
                    detectionFailed = false;
                }
                packet.put("vision", recognize && !detectionFailed);
                if (recognize && detectionFailed) packet.put("visionError", "本机识别暂不可用，画面仍可使用");
                if (stopped) return;
                String frame = packet.toString();
                waiting = true;
                main.post(() -> {
                    waiting = false;
                    if (stopped || version != revision) return;
                    main.removeCallbacks(timeout);
                    main.postDelayed(timeout, 8000);
                    frames.accept(frame);
                });
            } catch (JSONException | RuntimeException error) { fail("无法处理相机画面"); }
        }

        // Read flexible YUV planes with independent strides, rotating into a reusable upright RGB buffer.
        private float convert(Image image, int turn) {
            Rect crop = image.getCropRect();
            int longEdge = Math.max(crop.width(), crop.height());
            int w = crop.width() * 480 / Math.max(480, longEdge) & ~1;
            int h = crop.height() * 480 / Math.max(480, longEdge) & ~1;
            int width = turn % 180 == 0 ? w : h;
            int height = turn % 180 == 0 ? h : w;
            if (bitmap == null || bitmap.getWidth() != width || bitmap.getHeight() != height) {
                if (bitmap != null) bitmap.recycle();
                bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
                pixels = new int[w * h];
            }
            Image.Plane[] p = image.getPlanes();
            ByteBuffer y = p[0].getBuffer(), u = p[1].getBuffer(), v = p[2].getBuffer();
            int yStride = p[0].getPixelStride(), uStride = p[1].getPixelStride(), vStride = p[2].getPixelStride();
            int sum = 0;
            for (int row = 0; row < h; row++) {
                int sy = crop.top + row * crop.height() / h;
                int y0 = y.position() + sy * p[0].getRowStride();
                int u0 = u.position() + (sy / 2) * p[1].getRowStride();
                int v0 = v.position() + (sy / 2) * p[2].getRowStride();
                for (int col = 0; col < w; col++) {
                    int sx = crop.left + col * crop.width() / w;
                    int luma = y.get(y0 + sx * yStride) & 255;
                    int cb = (u.get(u0 + sx / 2 * uStride) & 255) - 128;
                    int cr = (v.get(v0 + sx / 2 * vStride) & 255) - 128;
                    int base = Math.max(0, luma - 16) * 298 + 128;
                    int r = channel(base + 409 * cr);
                    int g = channel(base - 100 * cb - 208 * cr);
                    int b = channel(base + 516 * cb);
                    int dx = switch (turn) { case 90 -> h-1-row; case 180 -> w-1-col; case 270 -> row; default -> col; };
                    int dy = switch (turn) { case 90 -> col; case 180 -> h-1-row; case 270 -> w-1-col; default -> row; };
                    if (front) dx = width - 1 - dx;
                    pixels[dy * width + dx] = 0xff000000 | r << 16 | g << 8 | b;
                    sum += luma;
                }
            }
            bitmap.setPixels(pixels, 0, width, 0, 0, width, height);
            return sum / (255f * w * h);
        }

        private int channel(int value) { return Math.max(0, Math.min(255, value >> 8)); }

        private void fail(String reason) {
            main.post(() -> {
                if (active != this) return;
                stop();
                failure.accept(reason);
            });
        }

        private void closeVision() {
            if (detector != null) detector.close();
            detector = null;
        }

        private void release() {
            try {
                if (device != null) device.close();
                if (reader != null) reader.close();
                if (bitmap != null) bitmap.recycle();
                closeVision();
            } finally {
                thread.quitSafely();
            }
        }
    }
}
