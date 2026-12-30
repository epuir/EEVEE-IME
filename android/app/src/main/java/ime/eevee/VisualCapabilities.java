package ime.eevee;

import android.app.ActivityManager;
import android.app.AlertDialog;
import android.content.Context;
import android.content.pm.PackageManager;
import android.hardware.input.InputManager;
import android.os.Build;
import android.provider.Settings;
import android.webkit.WebView;

import java.util.Collections;
import java.util.EnumSet;
import java.util.Set;

/** One request's local, read-only capability snapshot. No device IDs, samples or bridge calls. */
final class VisualCapabilities {
    final Set<Signal> normal, drawing;
    final boolean enhanced, web, lightweight;
    final int channels;
    private final boolean overlay, passThrough, wallpaper;

    VisualCapabilities(Set<Signal> signals, boolean enhanced, int channels, boolean web,
                       boolean lightweight, boolean overlay, boolean passThrough, boolean wallpaper) {
        EnumSet<Signal> allowed = EnumSet.noneOf(Signal.class);
        allowed.addAll(signals);
        this.drawing = Collections.unmodifiableSet(allowed);
        EnumSet<Signal> ordinary = allowed.clone();
        ordinary.removeIf(Signal::sensitive);
        this.normal = Collections.unmodifiableSet(ordinary);
        this.enhanced = enhanced;
        this.channels = enhanced ? channels : 0;
        this.web = web;
        this.lightweight = lightweight;
        this.overlay = overlay;
        this.passThrough = passThrough;
        this.wallpaper = wallpaper;
    }

    static VisualCapabilities capture(Context app) {
        return capture(app, "", null);
    }

    static VisualCapabilities capture(Context app, String request, CreativeProgram prior) {
        EnumSet<Signal> signals = EnumSet.noneOf(Signal.class);
        for (Signal s : Signal.values()) {
            // Offer optional, foreground-only sources only for explicit requests or existing designs.
            if (s.sensitive() && !(prior != null && prior.signals.contains(s)) && !requested(s, request)) continue;
            if (s.supported(app) && (s.sensitive() || s.granted(app))) signals.add(s);
        }
        boolean web = false, light = true, overlay = false;
        try { web = WebView.getCurrentWebViewPackage() != null; }
        catch (RuntimeException unavailable) { /* Native layers are still available. */ }
        try {
            ActivityManager am = app.getSystemService(ActivityManager.class);
            light = am.isLowRamDevice() || am.getDeviceConfigurationInfo().reqGlEsVersion < 0x20000;
        } catch (RuntimeException unsupported) { /* Prefer simple 2D drawing. */ }
        try { overlay = Settings.canDrawOverlays(app); }
        catch (RuntimeException unsupported) { /* Preview only. */ }
        boolean enhanced = EffectPrefs.enhanced(app);
        return new VisualCapabilities(signals, enhanced, enhanced ? ToneSession.supportedChannels() : 0,
                web, light, overlay, touchThreshold(app) > 0, liveWallpaper(app));
    }

    static boolean liveWallpaper(Context app) {
        try {
            if (!app.getPackageManager().hasSystemFeature(PackageManager.FEATURE_LIVE_WALLPAPER)) return false;
            android.app.WallpaperManager manager = android.app.WallpaperManager.getInstance(app);
            return manager.isWallpaperSupported() && manager.isSetWallpaperAllowed();
        } catch (RuntimeException unavailable) { return false; }
    }

    static float touchThreshold(Context app) {
        if (Build.VERSION.SDK_INT < 31) return 1f;
        try { return app.getSystemService(InputManager.class).getMaximumObscuringOpacityForTouch(); }
        catch (RuntimeException unavailable) { return 0f; }
    }

    static boolean blur(Page ui) {
        if (Build.VERSION.SDK_INT < 31) return false;
        try { return ui.getWindowManager().isCrossWindowBlurEnabled(); }
        catch (RuntimeException unavailable) { return false; }
    }

    private static boolean requested(Signal s, String request) {
        return switch (s) {
            case CAMERA -> request.matches("(?is).*(相机|摄像|镜头亮度|后摄|camera).*");
            case STEPS -> request.matches("(?is).*(计步|步数|steps).*");
            case MIC -> request.matches("(?is).*(麦克风|音量|频谱|声音|声控|音乐|节拍|mic|audio).*");
            case SPEED -> request.matches("(?is).*(车速|移动速度|骑行|跑速|GPS).*");
            default -> false;
        };
    }

    void show(Page ui) {
        String color = !enhanced ? "通用模式不连接 ADB，系统灰度请到「显示与亮度」设置。"
                : channels == 0 ? "暂无可用于 AI 的系统调色项，请在 ADB 增强中点「检测」。"
                : "系统调色\n" + ToneSession.capabilities();
        String details = "普通感应\n" + (normal.isEmpty() ? "暂无可用感应" : Signal.names(normal))
                + "\n\n跨应用显示   " + (!passThrough ? "无法核实触摸穿透，仅预览" : overlay ? "已授权，建议先试用 10 秒" : "未授权，可先预览")
                + "\n动态壁纸   " + (wallpaper ? "系统支持" : "当前不可用")
                + "\n跨窗口柔焦   " + (blur(ui) ? "当前可用" : "当前不可用")
                + "\nAI 特效   " + (!web ? "原生粒子图层" : lightweight ? "优先轻量 2D" : "自由绘制与粒子图层")
                + "\n修改系统设置   " + (DisplayControls.canWrite(ui) ? "已授权，仅手动调整亮度" : "未授权，不影响滤镜")
                + "\n\n" + color + "\n\n生成时重新检测。未开启感应或暂时没有读数时，使用基础画面。";
        new AlertDialog.Builder(ui).setTitle("本机能力").setMessage(details)
                .setPositiveButton("知道了", null).show();
    }

    String scene() {
        return (!overlay || !passThrough ? "当前用应用内预览，保留透明悬浮显示所需的画面结构。" : "兼顾应用内预览与透明悬浮显示。")
                + (lightweight ? "设备优先轻量绘制，减少图层和动态物体。" : "")
                + "不读取其他应用画面或触点，不要求额外授权、命令或系统设置。\n";
    }

    String effectGuide(boolean creative) {
        return scene() + (creative
                ? (lightweight ? "只用 2d 引擎。" : "优先 2d，复杂着色需求才用 webgl。")
                    + (wallpaper ? "可适配动态壁纸。" : "不依赖动态壁纸。")
                    + "只使用以下 API 中列出的感应。无感应时自动运动，应用内可触摸控制。\n"
                : "仅用原生图层协议，不添加传感器字段。无触点时保持自动动画。\n");
    }

    String filterGuide() {
        StringBuilder result = new StringBuilder(scene());
        if (normal.isEmpty()) result.append("没有可用感应，省略 signal 和 react，用静态效果或 speed 动画。\n");
        else {
            result.append("signal 可省略或从以下选择一个大写值。");
            for (Signal s : normal) result.append(s.name()).append(' ').append(s.title).append("，");
            result.append("react 为 -100..100，默认 60，正值随读数增大而增强，负值反向。没有所需感应时保留基础画面。\n");
        }
        if (channels == 0) return result.append("仅生成可见图层，禁止输出 system，不要假装能做全屏灰度或改变系统颜色。\n").toString();
        result.append("可选顶层 system 对象，仅系统调色可用空 layers。至少指定一项已检测的调色字段。");
        if ((channels & ToneSettings.COLOR) != 0) result.append("saturation 0..100，0 为灰度，100 为正常。");
        else if ((channels & ToneSettings.GRAY_SWITCH) != 0) result.append("saturation 只能为 0，灰度仅开关。");
        if ((channels & ToneSettings.HEAT) != 0) result.append("warmth 1..100，越大越暖。");
        else if ((channels & ToneSettings.PAPER_SWITCH) != 0) result.append("warmth 建议 100，护眼仅开关，联动时数值控制触发时机。");
        if (!normal.isEmpty()) result.append("system 可独立指定上述 signal 和 react，增强时饱和度降低、暖度升高。");
        return result.append("系统调色需要用户确认。\n").toString();
    }
}
