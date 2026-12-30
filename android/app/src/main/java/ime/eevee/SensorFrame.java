package ime.eevee;

import java.util.EnumMap;
import java.util.Map;

/** Host-owned field names, finite numbers and booleans only. Full snapshots drop revoked readings. */
final class SensorFrame {
    private final Map<Signal, float[]> samples = new EnumMap<>(Signal.class);

    void sample(Signal s, float... v) {
        if (s.valid(v)) samples.put(s, v);
        else samples.remove(s);
    }

    void retain(java.util.Set<Signal> allowed) { samples.keySet().retainAll(allowed); }
    void clear() { samples.clear(); }

    static String defaults() {
        StringBuilder js = new StringBuilder("{");
        for (Signal signal : Signal.values()) write(js, signal, null);
        return js.append('}').toString();
    }

    String values() {
        StringBuilder js = new StringBuilder("{");
        for (Map.Entry<Signal, float[]> pair : samples.entrySet()) write(js, pair.getKey(), pair.getValue());
        return js.append('}').toString();
    }

    /** A strict JSON snapshot for the message port, including explicit revoked flags. */
    String json() {
        org.json.JSONObject result = new org.json.JSONObject();
        try {
            for (Signal s : Signal.values()) {
                if (s == Signal.CAMERA) continue;
                float[] data = samples.get(s);
                result.put(s.available, data != null);
                if (data == null) continue;
                for (int i=0; i<s.fields.length; i++) {
                    String key = s.fields[i];
                    if (key.equals("near") || key.equals("charging")) result.put(key, data[i] > 0);
                    else result.put(key, (double)data[i]);
                }
            }
        } catch (org.json.JSONException unexpected) { return "{}"; }
        return result.toString();
    }

    private static void write(StringBuilder js, Signal signal, float[] v) {
        if (js.length() > 1) js.append(',');
        js.append(signal.available).append(':').append(v != null);
        for (int i = 0; i < signal.fields.length; i++) {
            String field = signal.fields[i];
            float value = v == null ? 0 : v[i];
            js.append(',').append(field).append(':');
            if (field.equals("near") || field.equals("charging")) js.append(value > 0);
            else js.append(value);
        }
    }
}
