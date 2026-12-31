package ime.eevee;

import android.graphics.ImageFormat;
import android.graphics.SurfaceTexture;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.media.MediaRecorder;
import android.util.Range;
import android.util.Size;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;

/** Report actual output formats, independently of whether they can run together. */
final class CameraSpecs {
    final StreamConfigurationMap map;
    final List<Size> preview, jpeg, yuv, raw, video;
    final List<Size> extraJpeg, extraRaw;
    final Range<Integer>[] rates;
    final int sensor;
    final boolean front;

    CameraSpecs(CameraCharacteristics c) {
        map = c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
        if (map == null) throw new IllegalArgumentException("没有相机输出信息");
        preview = sizes(map.getOutputSizes(SurfaceTexture.class));
        yuv = sizes(map.getOutputSizes(ImageFormat.YUV_420_888));
        jpeg = photos(map, ImageFormat.JPEG);
        raw = photos(map, ImageFormat.RAW_SENSOR);
        StreamConfigurationMap maximum = null;
        if (android.os.Build.VERSION.SDK_INT >= 31 && c.getAvailableCaptureRequestKeys()
                .contains(android.hardware.camera2.CaptureRequest.SENSOR_PIXEL_MODE)) {
            maximum = c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP_MAXIMUM_RESOLUTION);
        }
        extraJpeg = mergeMaximum(jpeg, photos(maximum, ImageFormat.JPEG));
        extraRaw = mergeMaximum(raw, photos(maximum, ImageFormat.RAW_SENSOR));
        video = sizes(map.getOutputSizes(MediaRecorder.class));
        rates = c.get(CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES);
        Integer angle = c.get(CameraCharacteristics.SENSOR_ORIENTATION);
        sensor = angle == null ? 0 : angle;
        front = Integer.valueOf(CameraCharacteristics.LENS_FACING_FRONT).equals(c.get(CameraCharacteristics.LENS_FACING));
    }

    private static List<Size> photos(StreamConfigurationMap map, int format) {
        if (map == null || !map.isOutputSupportedFor(format)) return new ArrayList<>();
        List<Size> result = sizes(map.getOutputSizes(format));
        for (Size slow : sizes(map.getHighResolutionOutputSizes(format)))
            if (!result.contains(slow)) result.add(slow);
        result.sort(Comparator.comparingLong(CameraSpecs::area).reversed());
        return result;
    }

    // A size present in both maps can use the normal, faster sensor mode.
    static List<Size> mergeMaximum(List<Size> regular, List<Size> maximum) {
        List<Size> additional = new ArrayList<>();
        for (Size size : maximum) {
            if (!regular.contains(size)) {
                additional.add(size);
                regular.add(size);
            }
        }
        regular.sort(Comparator.comparingLong(CameraSpecs::area).reversed());
        return additional;
    }

    static long area(Size s) { return (long)s.getWidth() * s.getHeight(); }

    static List<Size> sizes(Size[] src) {
        ArrayList<Size> out = new ArrayList<>();
        if (src != null) for (Size s : src) if (s.getWidth()>1 && s.getHeight()>1 && !out.contains(s)) out.add(s);
        out.sort(Comparator.comparingLong(CameraSpecs::area).reversed());
        return out;
    }

    static Size pick(List<Size> sizes, int edge, double ratio) {
        Size best = null;
        double score = Double.MAX_VALUE;
        for (Size s : sizes) {
            double aspect = (double)s.getWidth()/s.getHeight();
            double error = Math.abs(Math.log((double)Math.max(s.getWidth(),s.getHeight())/edge))
                    + (ratio>0 ? 2.5 * Math.abs(Math.log(aspect/ratio)) : 0);
            if (score > error) { best = s; score = error; }
        }
        return best;
    }

    static Size exact(List<Size> sizes, String name) {
        for (Size s : sizes) if (s.toString().equals(name)) return s;
        return null;
    }

    Range<Integer> rate(int target, Size size, boolean movie) {
        if (rates == null) return null;
        long duration = movie ? map.getOutputMinFrameDuration(MediaRecorder.class,size)
                : map.getOutputMinFrameDuration(SurfaceTexture.class,size);
        if (duration > 0) target = Math.min(target,(int)Math.round(1e9/duration));
        Range<Integer> best = null;
        int score = Integer.MAX_VALUE;
        for (Range<Integer> r : rates) {
            int diff = r.getUpper() - target;
            int cost = Math.abs(diff) * 1000 + (diff>0?500:0)
                    + (movie ? Math.abs(r.getLower()-target) : r.getLower());
            if (cost < score) { best=r; score=cost; }
        }
        return best;
    }

    private static JSONArray names(List<Size> sizes) {
        JSONArray out = new JSONArray();
        for (Size s : sizes) out.put(s.toString());
        return out;
    }

    JSONObject capabilities(CameraControls controls) throws JSONException {
        JSONArray ranges = new JSONArray();
        if (rates != null) for (Range<Integer> r : rates)
            ranges.put(new JSONArray().put(r.getLower()).put(r.getUpper()));
        return controls.capabilities().put("preview", names(preview)).put("jpeg", names(jpeg))
                .put("maxJpeg", names(extraJpeg)).put("maxRaw", names(extraRaw))
                .put("raw", names(raw)).put("video", names(video)).put("fpsRanges", ranges);
    }
}
