package ime.eevee;

import android.view.Surface;

// The only destination is a visible decoration surface. No input events or points cross Binder.
interface IIceTrial {
    int attach(in Surface display, IBinder lifetime, int width, int height, int rotation, int left, int top) = 1;
    int heartbeat(boolean pause) = 2;
    void destroy() = 16777114;
}
