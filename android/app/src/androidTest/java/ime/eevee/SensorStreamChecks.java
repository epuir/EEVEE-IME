package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.BatteryManager;
import android.view.Surface;

/** Synthetic readings only. Running these checks never enables a sensor or opens a microphone. */
final class SensorStreamChecks {
    static void run(Context target) {
        float[] flat = {1, 0, 0, 0, 1, 0, 0, 0, 1};
        check(SensorStream.heading(flat, Surface.ROTATION_0) == 0, "north");
        check(SensorStream.heading(flat, Surface.ROTATION_90) == 90, "east");
        check(SensorStream.heading(flat, Surface.ROTATION_180) == 180, "south");
        check(SensorStream.heading(flat, Surface.ROTATION_270) == 270, "west");
        check(Float.isNaN(SensorStream.heading(new float[9], Surface.ROTATION_0)), "vertical");

        SensorStream.Motion motion = new SensorStream.Motion();
        check(motion.shake(0, 0, 9.8f) == 0 && motion.shake(.1f, .1f, 9.7f) == 0, "stationary");
        check(motion.shake(30, 0, 9.8f) == 1, "bounded shake");
        for (int i = 0; i < 80; i++) motion.shake(0, 0, 9.8f);
        check(motion.shake(0, 0, 9.8f) < .01f, "motion decays");
        motion.reset();
        check(motion.shake(9.8f, 0, 0) == 0, "new baseline");

        Intent state = new Intent(Intent.ACTION_BATTERY_CHANGED)
                .putExtra(BatteryManager.EXTRA_LEVEL, 150).putExtra(BatteryManager.EXTRA_SCALE, 200)
                .putExtra(BatteryManager.EXTRA_TEMPERATURE, 316)
                .putExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_CHARGING);
        float[] battery = SensorStream.batteryValues(state);
        check(battery.length == 3 && battery[0] == .75f && battery[1] == 1
                && Math.abs(battery[2] - 31.6f) < .001f, "battery units");
        state.putExtra(BatteryManager.EXTRA_SCALE, 0);
        check(SensorStream.batteryValues(state).length == 0, "unavailable battery");
        check(SensorStream.supported(target, Signal.MIC)
                == target.getPackageManager().hasSystemFeature(PackageManager.FEATURE_MICROPHONE), "mic hardware");
        check(new SensorMic.Bands().analyze(new short[SensorMic.FRAME])[0] == 0, "silence");
        tone(100, 1);
        tone(800, 2);
        tone(4500, 3);
    }

    private static void tone(int frequency, int expected) {
        short[] frame = new short[SensorMic.FRAME];
        for (int i = 0; i < frame.length; i++) {
            frame[i] = (short) (16000 * Math.sin(2 * Math.PI * frequency * i / SensorMic.RATE));
        }
        SensorMic.Bands bands = new SensorMic.Bands();
        bands.analyze(frame);
        float[] levels = bands.analyze(frame);
        check(levels.length == 4 && levels[0] > .5f, "sound level");
        for (int i = 0; i < levels.length; i++) {
            check(levels[i] >= 0 && levels[i] <= 1, "level bounds");
            if (i > 0 && i != expected) check(levels[i] < levels[expected], "dominant frequency " + frequency);
        }
    }

    private static void check(boolean ok, String name) {
        if (!ok) throw new AssertionError("Sensor stream: " + name);
    }
}
