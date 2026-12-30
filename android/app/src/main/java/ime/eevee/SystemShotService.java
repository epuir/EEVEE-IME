package ime.eevee;

import android.accessibilityservice.AccessibilityService;
import android.annotation.TargetApi;
import android.content.Intent;
import android.graphics.Bitmap;
import android.hardware.HardwareBuffer;
import android.view.Display;
import android.view.accessibility.AccessibilityEvent;

/** A one-shot capture endpoint for an explicit keyboard preview. No event subscription or node access. */
@TargetApi(30)
public final class SystemShotService extends AccessibilityService {
    private static SystemShotService connected;
    private static final String UNAVAILABLE = "请开启无障碍服务「伊布 · 单次截图」，或点「选图」。";
    private static final String FAILED = "未取得清晰的屏幕画面。若允许手动截图，可截好后点「选图」。";

    @Override protected void onServiceConnected() {
        super.onServiceConnected();
        connected = this;
        ScreenCaptureService.changed();
    }

    @Override public boolean onUnbind(Intent intent) {
        disconnect();
        return super.onUnbind(intent);
    }

    @Override public void onDestroy() {
        disconnect();
        super.onDestroy();
    }

    private void disconnect() {
        if (connected != this) return;
        connected = null;
        ScreenCaptureService.cancelDirect(UNAVAILABLE);
        ScreenCaptureService.changed();
    }

    @Override public void onAccessibilityEvent(AccessibilityEvent event) { }
    @Override public void onInterrupt() {
        ScreenCaptureService.cancelDirect("截图已中断，请重新预览");
    }

    static boolean ready() { return connected != null; }
    static void disable() {
        if (connected != null) connected.disableSelf();
    }

    static void capture(long id, ScreenFrame frame) {
        SystemShotService service = connected;
        if (service == null) {
            ScreenCaptureService.directResult(id, null, UNAVAILABLE);
            return;
        }
        try {
            service.takeScreenshot(Display.DEFAULT_DISPLAY, service.getMainExecutor(), new TakeScreenshotCallback() {
                @Override public void onSuccess(ScreenshotResult shot) {
                    Bitmap preview = null;
                    try (HardwareBuffer buffer = shot.getHardwareBuffer()) {
                        if (connected != service || !ScreenCaptureService.acceptsDirect(id, frame)) {
                            ScreenCaptureService.directResult(id, null, "输入框或屏幕已变化，请重新预览");
                            return;
                        }
                        Bitmap hardware = Bitmap.wrapHardwareBuffer(buffer, shot.getColorSpace());
                        if (hardware != null) {
                            try {
                                Bitmap pixels = hardware.copy(Bitmap.Config.ARGB_8888, false);
                                if (pixels != null) {
                                    try { preview = frame.crop(pixels); }
                                    finally { pixels.recycle(); }
                                }
                            } finally {
                                hardware.recycle();
                            }
                        }
                    } catch (RuntimeException | OutOfMemoryError failure) {
                        ScreenCaptureService.directResult(id, null, FAILED);
                        return;
                    }
                    if (preview == null || ScreenFrame.isBlank(preview)) {
                        if (preview != null) preview.recycle();
                        ScreenCaptureService.directResult(id, null, "截图为空，页面可能受保护。可点「选图」或改用文字。");
                    } else {
                        ScreenCaptureService.directResult(id, preview, null);
                    }
                }

                @Override public void onFailure(int code) {
                    String message = FAILED;
                    if (code == ERROR_TAKE_SCREENSHOT_INTERVAL_TIME_SHORT) message = "截图间隔太短，请稍后再点预览";
                    else if (code == ERROR_TAKE_SCREENSHOT_NO_ACCESSIBILITY_ACCESS) message = UNAVAILABLE;
                    else if (code == ERROR_TAKE_SCREENSHOT_SECURE_WINDOW) message = "此窗口受保护，无法截图。请改用文字。";
                    ScreenCaptureService.directResult(id, null, message);
                }
            });
        } catch (RuntimeException unavailable) {
            ScreenCaptureService.directResult(id, null, FAILED);
        }
    }
}
