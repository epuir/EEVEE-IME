package ime.eevee;

import android.content.Context;

/** The player only subscribes to public, non-identifying inputs requested by its own document. */
enum Signal {
    TILT("tilt", "tiltX tiltY"),
    ACCEL("accel", "accelX accelY accelZ shake"),
    GYRO("gyro", "gyroX gyroY gyroZ"),
    MAGNET("magnet", "magnetX magnetY magnetZ"),
    COMPASS("compass", "heading"),
    LIGHT("light", "lux"),
    NEAR("proximity", "near"),
    PRESSURE("pressure", "pressure relativeHeight"),
    BATTERY("battery", "battery charging batteryTemp"),
    // The shared SensorStream and SensorFrame reference these enum constants. Keep their
    // availability flags false regardless of SDK version or the contents of the request.
    STEPS("steps", ""), MIC("mic", ""), CAMERA("camera", ""), SPEED("speed", "");

    final String name, available;
    final String[] fields;

    Signal(String name, String fields) {
        this.name = name;
        available = name + "Available";
        this.fields = fields.isEmpty() ? new String[0] : fields.split(" ");
    }

    boolean supported(Context context) {
        return fields.length != 0 && SensorStream.supported(context, this);
    }

    boolean valid(float[] values) {
        if (fields.length == 0 || values == null || fields.length != values.length) return false;
        for (float value : values) if (!Float.isFinite(value)) return false;
        return true;
    }
}

/** Fail closed if SensorStream ever attempts microphone capture. No recorder is packaged. */
final class SensorMic {
    SensorMic(Context context, android.os.Handler handler, java.util.function.Consumer<float[]> sink) {
        throw new UnsupportedOperationException("No microphone in the standalone player");
    }

    void start() { throw new UnsupportedOperationException(); }
    void stop() {}
}
