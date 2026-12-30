package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.location.Location;
import android.location.LocationListener;
import android.location.LocationManager;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.View;

import java.util.EnumSet;
import java.util.Set;

/** Main-thread, view-scoped subscription. Optional inputs require both opt-in and runtime grants. */
final class SensorFeed {
    interface Sink { void sample(Signal signal, float... values); }

    private final Context app;
    private final Sink sink;
    private final SensorStream sensors;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
    private CameraLight camera;
    private LocationListener gps;

    SensorFeed(View view, Sink sink) {
        app = view.getContext().getApplicationContext();
        this.sink = sink;
        sensors = new SensorStream(view, this::deliver);
    }

    private void deliver(Signal s, float... values) {
        if (enabled.contains(s)) sink.sample(s, s.valid(values) ? values : new float[0]);
    }

    void start(Set<Signal> signals) {
        EnumSet<Signal> next = EnumSet.noneOf(Signal.class);
        for (Signal s : signals) if (s.granted(app)) next.add(s);
        if (next.equals(enabled)) return;
        enabled.clear();
        enabled.addAll(next);
        if (!next.remove(Signal.CAMERA)) {
            if (camera != null) camera.stop();
            camera = null;
        } else if (camera == null) {
            camera = new CameraLight(app, this::deliver);
            camera.start();
        }
        if (!next.remove(Signal.SPEED)) stopGps();
        else if (gps == null) startGps();
        if (next.isEmpty()) sensors.stop();
        else sensors.start(next);
    }

    void stop() { start(EnumSet.noneOf(Signal.class)); }

    private final Runnable expired = () -> deliver(Signal.SPEED);

    @SuppressLint("MissingPermission")
    private void startGps() {
        LocationManager manager = app.getSystemService(LocationManager.class);
        if (manager == null || !Signal.SPEED.granted(app)) { deliver(Signal.SPEED); return; }
        gps = new LocationListener() {
            @Override public void onLocationChanged(Location fix) {
                if (gps != this) return;
                main.removeCallbacks(expired);
                long age = SystemClock.elapsedRealtimeNanos() - fix.getElapsedRealtimeNanos();
                if (!fix.hasSpeed() || age > 5000000000L || age < 0) { deliver(Signal.SPEED); return; }
                deliver(Signal.SPEED, Math.max(0, fix.getSpeed()));
                main.postDelayed(expired, 5000);
            }
            @Override public void onProviderDisabled(String name) { if (gps == this) expired.run(); }
            @Override public void onProviderEnabled(String name) {}
            @Override public void onStatusChanged(String name, int status, Bundle extras) {}
        };
        try {
            manager.requestLocationUpdates(LocationManager.GPS_PROVIDER, 1000, 0, gps, Looper.getMainLooper());
        } catch (RuntimeException denied) {
            stopGps();
            deliver(Signal.SPEED);
        }
    }

    private void stopGps() {
        if (gps == null) return;
        main.removeCallbacks(expired);
        try { app.getSystemService(LocationManager.class).removeUpdates(gps); }
        catch (RuntimeException ignored) {}
        gps = null;
    }
}
