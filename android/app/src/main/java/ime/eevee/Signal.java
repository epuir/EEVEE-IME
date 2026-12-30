package ime.eevee;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.os.Build;

import java.util.EnumSet;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** The complete, numeric drawing API. A signal never represents a general Android handle. */
enum Signal {
    TILT("重力感应", "屏幕向右、向下的倾斜量", null, "tilt", "tiltX tiltY"),
    ACCEL("加速度", "三轴加速度和摇晃强度", null, "accel", "accelX accelY accelZ shake"),
    GYRO("陀螺仪", "绕手机三个轴的旋转速度", null, "gyro", "gyroX gyroY gyroZ"),
    MAGNET("磁场", "三轴磁场强度", null, "magnet", "magnetX magnetY magnetZ"),
    COMPASS("指南针", "屏幕上边缘相对磁北的方位角", null, "compass", "heading"),
    LIGHT("环境光", "周围环境的光照强度", null, "light", "lux"),
    NEAR("距离感应", "听筒附近是否有物体遮挡", null, "proximity", "near"),
    PRESSURE("气压", "当前气压与开启后的相对高度", null, "pressure", "pressure relativeHeight"),
    STEPS("计步", "仅统计本次感应期间的步数", Build.VERSION.SDK_INT >= 29 ?
            Manifest.permission.ACTIVITY_RECOGNITION : null, "steps", "steps"),
    MIC("声音频谱", "麦克风仅在前台分析音量和三段频谱，不保存录音", Manifest.permission.RECORD_AUDIO,
            "mic", "level bass mid treble"),
    BATTERY("电池状态", "电量、充电状态和电池温度", null, "battery", "battery charging batteryTemp"),
    CAMERA("镜头亮度", "前台使用后置相机估算平均亮度，不保存或传出画面", Manifest.permission.CAMERA,
            "camera", "cameraLight"),
    SPEED("移动速度", "前台通过 GPS 获取速度，需精确位置权限，不保存或传出坐标",
            Manifest.permission.ACCESS_FINE_LOCATION, "speed", "speedMps");

    final String title, description, permission, available;
    final String[] fields;
    private final Pattern access;

    Signal(String name, String description, String permission, String key, String fields) {
        this.title = name;
        this.description = description;
        this.permission = permission;
        this.available = key + "Available";
        this.fields = fields.split(" ");
        String names = "(?:" + available + "|" + fields.replace(' ', '|') + ")";
        access = Pattern.compile("(?:\\.\\s*" + names + "\\b|\\[\\s*['\"]" + names + "['\"]\\s*\\])");
    }

    boolean sensitive() { return this == MIC || this == STEPS || this == SPEED || this == CAMERA; }

    boolean supported(Context context) {
        try {
            return switch (this) {
                case CAMERA -> CameraLight.backCamera(context, false) != null;
                case SPEED -> context.getPackageManager().hasSystemFeature(PackageManager.FEATURE_LOCATION_GPS);
                default -> SensorStream.supported(context, this);
            };
        } catch (RuntimeException unavailable) { return false; }
    }

    boolean granted(Context app) {
        return permission == null || app.checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED;
    }

    String[] permissions() {
        if (this == SPEED) return new String[]{Manifest.permission.ACCESS_COARSE_LOCATION, permission};
        return permission == null ? new String[0] : new String[]{permission};
    }

    static EnumSet<Signal> requested(String code) {
        EnumSet<Signal> set = EnumSet.noneOf(Signal.class);
        for (Signal signal : values()) {
            if (signal.access.matcher(code).find()) set.add(signal);
        }
        // Also recognize the common "const {lux, shake} = f" form without parsing or running JS.
        Matcher destructure = Pattern.compile("\\{([^{}]{1,600})\\}\\s*=\\s*f\\b").matcher(code);
        while (destructure.find()) {
            for (String field : destructure.group(1).split(",")) {
                String name = "." + field.trim();
                for (Signal s : values()) if (s.access.matcher(name).lookingAt()) set.add(s);
            }
        }
        return set;
    }

    static int overlayMask(Set<Signal> enabled) {
        int result = 0;
        for (Signal s : enabled) if (!s.sensitive()) result |= 1 << s.ordinal();
        return result;
    }

    static EnumSet<Signal> overlaySignals(CreativeProgram program, int mask) {
        EnumSet<Signal> result = EnumSet.noneOf(Signal.class);
        if (program != null) {
            for (Signal s : program.signals) {
                if (!s.sensitive() && (mask & 1 << s.ordinal()) != 0) result.add(s);
            }
        }
        return result;
    }

    static String names(Set<Signal> signals) {
        StringBuilder text = new StringBuilder();
        for (Signal s : signals) {
            if (text.length() != 0) text.append('、');
            text.append(s.title);
        }
        return text.toString();
    }

    boolean valid(float[] values) {
        if (values == null || fields.length != values.length) return false;
        for (float value : values) if (!Float.isFinite(value)) return false;
        return true;
    }

    String format(float[] v) {
        if (!valid(v)) return "暂无读数";
        return switch (this) {
            case TILT -> fmt("右 %+.2f   下 %+.2f", v[0], v[1]);
            case ACCEL -> fmt("%.1f  %.1f  %.1f m/s²  ·  摇晃 %.0f%%", v[0], v[1], v[2], v[3] * 100);
            case GYRO -> fmt("%.2f  %.2f  %.2f rad/s", v[0], v[1], v[2]);
            case MAGNET -> fmt("%.1f  %.1f  %.1f μT", v[0], v[1], v[2]);
            case COMPASS -> fmt("%.0f°", v[0]);
            case LIGHT -> fmt("%.1f lx", v[0]);
            case NEAR -> v[0] > 0 ? "靠近" : "远离";
            case PRESSURE -> fmt("%.1f hPa  ·  %+.1f m", v[0], v[1]);
            case STEPS -> fmt("%.0f 步", v[0]);
            case MIC -> fmt("音量 %.0f%%  ·  低 %.0f  中 %.0f  高 %.0f", v[0]*100,v[1]*100,v[2]*100,v[3]*100);
            case BATTERY -> fmt("%.0f%%  ·  %s  ·  %.1f ℃", v[0]*100, v[1]>0 ? "充电中" : "未充电", v[2]);
            case CAMERA -> fmt("亮度 %.0f%%", v[0]*100);
            case SPEED -> fmt("%.1f km/h", v[0]*3.6f);
        };
    }

    float level(float[] v) {
        if (!valid(v)) return 0;
        double value = switch (this) {
            case TILT -> Math.hypot(v[0], v[1]);
            case ACCEL -> v[3];
            case GYRO, MAGNET -> Math.hypot(Math.hypot(v[0], v[1]), v[2]) / (this == GYRO ? 5 : 100);
            case COMPASS -> v[0] / 360;
            case LIGHT -> Math.log10(1 + Math.max(0,v[0])) / 5;
            case PRESSURE -> .5 + v[1] / 30;
            case STEPS -> v[0] / 100;
            case SPEED -> v[0] / 20;
            default -> v[0];
        };
        return (float) Math.max(0, Math.min(1, value));
    }

    private static String fmt(String format, Object... args) {
        return String.format(Locale.ROOT, format, args);
    }
}
