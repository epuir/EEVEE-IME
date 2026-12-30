package ime.eevee;

import android.view.Surface;

/** Map a device-axis vector into the active display's coordinates. */
final class TiltInput {
    private TiltInput() {}

    static float horizontal(int rotation, float x, float y) {
        return switch (rotation) {
            case Surface.ROTATION_90 -> y;
            case Surface.ROTATION_180 -> x;
            case Surface.ROTATION_270 -> -y;
            default -> -x;
        };
    }
}
