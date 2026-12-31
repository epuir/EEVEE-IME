package ime.eevee;

import android.graphics.Rect;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CaptureRequest;
import android.hardware.camera2.params.MeteringRectangle;
import android.os.Build;
import android.util.Range;
import android.util.Rational;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

import static android.hardware.camera2.CaptureRequest.*;

/** Validated, incremental controls for one open lens. Use only on the camera thread. */
final class CameraControls {
    private final CameraCharacteristics info;
    private final List<CaptureRequest.Key<?>> keys;
    private final Rect active;
    private final boolean ratioZoom, metering, af, flash, optical, digital, lockAE, lockWB;
    private final float minZoom, maxZoom, maxFocus;
    private final Range<Integer> compensation, sensitivity;
    private final double evStep;
    private final Range<Long> exposure;
    private final Map<String, Integer> whiteBalance = new LinkedHashMap<>(), effects = new LinkedHashMap<>();

    private static final class Settings {
        Float zoom, distance, x, y;
        Integer steps, iso, wb, effect;
        Long exposureNs;
        Boolean torch, stabilize, aeLock, awbLock;
        boolean trigger;
    }

    private Settings options = new Settings();

    CameraControls(CameraCharacteristics info) {
        this.info = info;
        keys = info.getAvailableCaptureRequestKeys();
        active = info.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE);
        Range<Float> ratios = Build.VERSION.SDK_INT >= 30 && keys.contains(CONTROL_ZOOM_RATIO)
                ? info.get(CameraCharacteristics.CONTROL_ZOOM_RATIO_RANGE) : null;
        ratioZoom = ratios != null && ratios.getLower() > 0 && Float.isFinite(ratios.getUpper());
        Float max = info.get(CameraCharacteristics.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM);
        minZoom = ratioZoom ? ratios.getLower() : 1;
        maxZoom = ratioZoom ? ratios.getUpper() : active != null && keys.contains(SCALER_CROP_REGION)
                && max != null && Float.isFinite(max) && max > 1 ? max : 1;

        Rational step = info.get(CameraCharacteristics.CONTROL_AE_COMPENSATION_STEP);
        compensation = keys.contains(CONTROL_AE_EXPOSURE_COMPENSATION) && step != null
                && step.isFinite() && step.doubleValue() > 0
                ? info.get(CameraCharacteristics.CONTROL_AE_COMPENSATION_RANGE) : null;
        evStep = compensation == null || compensation.getLower().equals(compensation.getUpper())
                ? 0 : step.doubleValue();
        Range<Integer> iso = info.get(CameraCharacteristics.SENSOR_INFO_SENSITIVITY_RANGE);
        Range<Long> time = info.get(CameraCharacteristics.SENSOR_INFO_EXPOSURE_TIME_RANGE);
        boolean manual = iso != null && time != null && keys.contains(SENSOR_SENSITIVITY)
                && keys.contains(SENSOR_EXPOSURE_TIME) && keys.contains(CONTROL_AE_MODE)
                && supports(CameraCharacteristics.CONTROL_AE_AVAILABLE_MODES, CONTROL_AE_MODE_OFF)
                && supports(CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES,
                        REQUEST_AVAILABLE_CAPABILITIES_MANUAL_SENSOR);
        sensitivity = manual ? iso : null;
        exposure = manual ? time : null;
        lockAE = keys.contains(CONTROL_AE_LOCK) && Boolean.TRUE.equals(info.get(CameraCharacteristics.CONTROL_AE_LOCK_AVAILABLE));
        lockWB = keys.contains(CONTROL_AWB_LOCK) && Boolean.TRUE.equals(info.get(CameraCharacteristics.CONTROL_AWB_LOCK_AVAILABLE));

        Integer afCount = info.get(CameraCharacteristics.CONTROL_MAX_REGIONS_AF);
        Integer aeCount = info.get(CameraCharacteristics.CONTROL_MAX_REGIONS_AE);
        af = active != null && afCount != null && afCount > 0 && keys.contains(CONTROL_AF_REGIONS)
                && keys.contains(CONTROL_AF_MODE) && keys.contains(CONTROL_AF_TRIGGER)
                && supports(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES, CONTROL_AF_MODE_AUTO);
        metering = active != null && aeCount != null && aeCount > 0 && keys.contains(CONTROL_AE_REGIONS);
        Float near = info.get(CameraCharacteristics.LENS_INFO_MINIMUM_FOCUS_DISTANCE);
        maxFocus = near != null && Float.isFinite(near) && near > 0 && keys.contains(LENS_FOCUS_DISTANCE)
                && keys.contains(CONTROL_AF_MODE) && supports(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES,
                        CONTROL_AF_MODE_OFF) ? near : 0;
        flash = Boolean.TRUE.equals(info.get(CameraCharacteristics.FLASH_INFO_AVAILABLE)) && keys.contains(FLASH_MODE);
        optical = keys.contains(LENS_OPTICAL_STABILIZATION_MODE) && supports(
                CameraCharacteristics.LENS_INFO_AVAILABLE_OPTICAL_STABILIZATION, LENS_OPTICAL_STABILIZATION_MODE_ON);
        digital = keys.contains(CONTROL_VIDEO_STABILIZATION_MODE) && supports(
                CameraCharacteristics.CONTROL_AVAILABLE_VIDEO_STABILIZATION_MODES, CONTROL_VIDEO_STABILIZATION_MODE_ON);
        if (keys.contains(CONTROL_AWB_MODE)) {
            int[] modes = info.get(CameraCharacteristics.CONTROL_AWB_AVAILABLE_MODES);
            addMode(whiteBalance, modes, "auto", CONTROL_AWB_MODE_AUTO);
            addMode(whiteBalance, modes, "incandescent", CONTROL_AWB_MODE_INCANDESCENT);
            addMode(whiteBalance, modes, "fluorescent", CONTROL_AWB_MODE_FLUORESCENT);
            addMode(whiteBalance, modes, "warm_fluorescent", CONTROL_AWB_MODE_WARM_FLUORESCENT);
            addMode(whiteBalance, modes, "daylight", CONTROL_AWB_MODE_DAYLIGHT);
            addMode(whiteBalance, modes, "cloudy", CONTROL_AWB_MODE_CLOUDY_DAYLIGHT);
            addMode(whiteBalance, modes, "twilight", CONTROL_AWB_MODE_TWILIGHT);
            addMode(whiteBalance, modes, "shade", CONTROL_AWB_MODE_SHADE);
        }
        if (keys.contains(CONTROL_EFFECT_MODE)) {
            int[] modes = info.get(CameraCharacteristics.CONTROL_AVAILABLE_EFFECTS);
            addMode(effects, modes, "off", CONTROL_EFFECT_MODE_OFF);
            addMode(effects, modes, "mono", CONTROL_EFFECT_MODE_MONO);
            addMode(effects, modes, "negative", CONTROL_EFFECT_MODE_NEGATIVE);
            addMode(effects, modes, "solarize", CONTROL_EFFECT_MODE_SOLARIZE);
            addMode(effects, modes, "sepia", CONTROL_EFFECT_MODE_SEPIA);
            addMode(effects, modes, "posterize", CONTROL_EFFECT_MODE_POSTERIZE);
            addMode(effects, modes, "whiteboard", CONTROL_EFFECT_MODE_WHITEBOARD);
            addMode(effects, modes, "blackboard", CONTROL_EFFECT_MODE_BLACKBOARD);
            addMode(effects, modes, "aqua", CONTROL_EFFECT_MODE_AQUA);
        }
    }

    private boolean supports(CameraCharacteristics.Key<int[]> key, int value) {
        int[] modes = info.get(key);
        if (modes != null) for (int mode : modes) if (mode == value) return true;
        return false;
    }

    private static void addMode(Map<String, Integer> map, int[] modes, String name, int value) {
        if (modes != null) for (int mode : modes) if (mode == value) map.put(name, value);
    }

    JSONObject capabilities() {
        try {
            return new JSONObject().put("zoom", pair(minZoom, maxZoom))
                    .put("ev", compensation == null ? pair(0, 0)
                            : pair(evStep * compensation.getLower(), evStep * compensation.getUpper()))
                    .put("evStep", evStep).put("focus", af).put("metering", metering)
                    .put("iso", sensitivity == null ? pair(0, 0) : pair(sensitivity.getLower(), sensitivity.getUpper()))
                    .put("exposureNs", exposure == null ? pair(0, 0) : pair(exposure.getLower(), exposure.getUpper()))
                    .put("focusDistance", pair(0, maxFocus))
                    .put("wb", new JSONArray(whiteBalance.keySet())).put("effect", new JSONArray(effects.keySet()))
                    .put("torch", flash).put("stabilization", optical || digital)
                    .put("aeLock", lockAE).put("awbLock", lockWB);
        } catch (JSONException malformed) { return new JSONObject(); }
    }

    private static JSONArray pair(Number a, Number b) { return new JSONArray().put(a).put(b); }

    private static double number(JSONObject data, String key) {
        Object value = data.opt(key);
        return value instanceof Number n && Double.isFinite(n.doubleValue()) ? n.doubleValue() : Double.NaN;
    }

    private static float clamp(double value, float low, float high) {
        return (float) Math.min(high, Math.max(low, value));
    }

    static int evSteps(double ev, Range<Integer> bounds, double step) {
        return (int) Math.max(bounds.getLower(), Math.min(bounds.getUpper(), Math.round(ev / step)));
    }

    /** Partial settings. Only an explicit numeric pair may switch AE off. */
    void update(JSONObject data) {
        if (data == null) return;
        if (Boolean.TRUE.equals(data.opt("reset"))) options = new Settings();
        Settings s = options;
        double zoom = number(data, "zoom"), ev = number(data, "ev");
        if (maxZoom > minZoom && Double.isFinite(zoom)) s.zoom = clamp(zoom, minZoom, maxZoom);
        if (evStep > 0 && Double.isFinite(ev)) s.steps = evSteps(ev, compensation, evStep);
        double iso = number(data, "iso"), ns = number(data, "exposureNs");
        if (iso == 0 || ns == 0) {
            s.iso = null;
            s.exposureNs = null;
        } else if (sensitivity != null && iso > 0 && ns > 0) {
            s.iso = sensitivity.clamp((int) Math.min(Integer.MAX_VALUE, Math.round(iso)));
            s.exposureNs = exposure.clamp(Math.round(ns));
        }
        double distance = number(data, "focusDistance");
        if (Double.isFinite(distance) && (maxFocus > 0 || distance < 0)) {
            s.distance = distance < 0 ? null : clamp(distance, 0, maxFocus);
            s.x = s.y = null;
            s.trigger = false;
        }
        double x = number(data, "focusX"), y = number(data, "focusY");
        if ((af || metering) && Double.isFinite(x) && Double.isFinite(y)) {
            s.x = clamp(x, 0, 1);
            s.y = clamp(y, 0, 1);
            if (af) s.distance = null;
            s.trigger = af;
        }
        if (flash && data.opt("torch") instanceof Boolean enabled) s.torch = enabled;
        if (data.opt("stabilization") instanceof Boolean enabled) s.stabilize = enabled;
        if (lockAE && data.opt("aeLock") instanceof Boolean enabled) s.aeLock = enabled;
        if (lockWB && data.opt("awbLock") instanceof Boolean enabled) s.awbLock = enabled;
        if (data.opt("wb") instanceof String wb)
            s.wb = whiteBalance.getOrDefault(wb.toLowerCase(Locale.ROOT), s.wb);
        if (data.opt("effect") instanceof String effect)
            s.effect = effects.getOrDefault(effect.toLowerCase(Locale.ROOT), s.effect);
    }

    long exposureMillis() { return options.exposureNs == null ? 0 : options.exposureNs / 1_000_000L; }

    /** The host submits AF_TRIGGER_START on only one capture, never on the repeating request. */
    boolean triggerFocus() {
        boolean trigger = options.trigger;
        options.trigger = false;
        return trigger;
    }

    /** Apply overrides to a fresh template, leaving all unrequested controls at device defaults. */
    void apply(CaptureRequest.Builder b, boolean still) {
        Settings s = options;
        if (s.zoom != null || s.x != null) {
            Rect field = sensorField(b);
            if (s.zoom != null) {
                if (Build.VERSION.SDK_INT >= 30 && ratioZoom) {
                    // With CONTROL_ZOOM_RATIO, metering coordinates describe the post-zoom view.
                    b.set(CONTROL_ZOOM_RATIO, s.zoom);
                } else if (field != null) {
                    field = crop(field, s.zoom);
                    b.set(SCALER_CROP_REGION, field);
                }
            }
            if (s.x != null && field != null) {
                MeteringRectangle[] area = {region(field, s.x, s.y)};
                if (af) {
                    b.set(CONTROL_AF_MODE, CONTROL_AF_MODE_AUTO);
                    b.set(CONTROL_AF_REGIONS, area);
                }
                if (metering && s.iso == null) b.set(CONTROL_AE_REGIONS, area);
            }
        }
        if (s.distance != null) {
            b.set(CONTROL_AF_MODE, CONTROL_AF_MODE_OFF);
            b.set(LENS_FOCUS_DISTANCE, s.distance);
        }
        if (s.iso != null) {
            b.set(CONTROL_AE_MODE, CONTROL_AE_MODE_OFF);
            b.set(SENSOR_SENSITIVITY, s.iso);
            b.set(SENSOR_EXPOSURE_TIME, s.exposureNs);
        } else {
            if (s.steps != null) b.set(CONTROL_AE_EXPOSURE_COMPENSATION, s.steps);
            if (s.aeLock != null) b.set(CONTROL_AE_LOCK, s.aeLock);
            if (s.torch != null && keys.contains(CONTROL_AE_MODE)
                    && supports(CameraCharacteristics.CONTROL_AE_AVAILABLE_MODES, CONTROL_AE_MODE_ON))
                b.set(CONTROL_AE_MODE, CONTROL_AE_MODE_ON);
        }
        if (s.torch != null) b.set(FLASH_MODE, s.torch ? FLASH_MODE_TORCH : FLASH_MODE_OFF);
        if (s.wb != null) b.set(CONTROL_AWB_MODE, s.wb);
        if (s.awbLock != null && (s.wb == null || s.wb == CONTROL_AWB_MODE_AUTO))
            b.set(CONTROL_AWB_LOCK, s.awbLock);
        if (s.effect != null) b.set(CONTROL_EFFECT_MODE, s.effect);
        if (s.stabilize != null) {
            // Prefer optical stabilization so preview and still retain the same framing.
            if (optical) b.set(LENS_OPTICAL_STABILIZATION_MODE, s.stabilize
                    ? LENS_OPTICAL_STABILIZATION_MODE_ON : LENS_OPTICAL_STABILIZATION_MODE_OFF);
            if (digital) b.set(CONTROL_VIDEO_STABILIZATION_MODE, s.stabilize && !optical && !still
                    ? CONTROL_VIDEO_STABILIZATION_MODE_ON : CONTROL_VIDEO_STABILIZATION_MODE_OFF);
        }
    }

    private Rect sensorField(CaptureRequest.Builder b) {
        boolean raw = Build.VERSION.SDK_INT >= 28 && keys.contains(DISTORTION_CORRECTION_MODE)
                && Integer.valueOf(DISTORTION_CORRECTION_MODE_OFF).equals(b.get(DISTORTION_CORRECTION_MODE));
        Rect array = null;
        if (Build.VERSION.SDK_INT >= 31 && keys.contains(SENSOR_PIXEL_MODE)
                && Integer.valueOf(SENSOR_PIXEL_MODE_MAXIMUM_RESOLUTION).equals(b.get(SENSOR_PIXEL_MODE))) {
            array = info.get(raw ? CameraCharacteristics.SENSOR_INFO_PRE_CORRECTION_ACTIVE_ARRAY_SIZE_MAXIMUM_RESOLUTION
                    : CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE_MAXIMUM_RESOLUTION);
        }
        if (array == null && raw) array = info.get(CameraCharacteristics.SENSOR_INFO_PRE_CORRECTION_ACTIVE_ARRAY_SIZE);
        if (array == null) array = active;
        // Camera2 metering and crop coordinates start at (0,0) relative to the active array.
        return array == null || array.isEmpty() ? null : new Rect(0, 0, array.width(), array.height());
    }

    static Rect crop(Rect field, float ratio) {
        int width = Math.max(1, Math.round(field.width() / ratio));
        int height = Math.max(1, Math.round(field.height() / ratio));
        int x = field.left + (field.width() - width) / 2;
        int y = field.top + (field.height() - height) / 2;
        return new Rect(x, y, x + width, y + height);
    }

    static MeteringRectangle region(Rect field, float x, float y) {
        int side = Math.max(1, Math.min(field.width(), field.height()) / 8);
        int left = Math.max(0, Math.min(field.width() - side, Math.round(x * field.width()) - side / 2));
        int top = Math.max(0, Math.min(field.height() - side, Math.round(y * field.height()) - side / 2));
        return new MeteringRectangle(field.left + left, field.top + top, side, side,
                MeteringRectangle.METERING_WEIGHT_MAX);
    }
}
