package ime.eevee;

import android.content.Context;
import android.os.BatteryManager;

import org.json.JSONException;
import org.json.JSONObject;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.ThreadLocalRandom;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** State shared by this installation's views of one mini app. Kept separate from the AI design. */
final class MiniState {
    private static final Pattern REF = Pattern.compile("\\{([a-zA-Z][a-zA-Z0-9_]{0,23})\\}");
    private final Map<String, String> initial;
    private final boolean batteryEnabled;
    private final Context app;
    private JSONObject values;
    private long sampledAt;
    private String battery = "—";

    MiniState(Context c, MiniSpec spec, String saved) {
        this(c, spec.initial, saved, true);
    }

    MiniState(Context c, Map<String, String> initial, String saved, boolean batteryEnabled) {
        app = c.getApplicationContext();
        this.initial = initial;
        this.batteryEnabled = batteryEnabled;
        try { values = new JSONObject(saved == null ? "{}" : saved); }
        catch (JSONException invalid) { values = new JSONObject(); }
    }

    String encode() { return values.toString(); }

    void clear() { values = new JSONObject(); }

    String get(String key) {
        if (key.equals("battery")) {
            if (!batteryEnabled) return "—";
            long now = android.os.SystemClock.elapsedRealtime();
            if (sampledAt == 0 || now - sampledAt > 15000) {
                sampledAt = now;
                try {
                    int level = app.getSystemService(BatteryManager.class).getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY);
                    battery = level >= 0 && level <= 100 ? String.valueOf(level) : "—";
                } catch (RuntimeException unavailable) { battery = "—"; }
            }
            return battery;
        }
        if (key.equals("time") || key.equals("date"))
            return new SimpleDateFormat(key.equals("time") ? "HH:mm" : "MM 月 dd 日", Locale.CHINA).format(new Date());
        return values.optString(key, initial.getOrDefault(key, ""));
    }

    int number(String key) {
        try { return Integer.parseInt(get(key).trim()); }
        catch (NumberFormatException missing) { return 0; }
    }

    void set(String key, String value) {
        try {
            int n = Math.min(value.length(), 240);
            if (n > 0 && Character.isHighSurrogate(value.charAt(n-1))) n--;
            values.put(key, value.substring(0, n));
        } catch (JSONException impossible) { throw new AssertionError(impossible); }
    }

    String format(String text) {
        Matcher m = REF.matcher(text);
        StringBuilder out = new StringBuilder();
        int from = 0;
        while (m.find() && out.length() < 480) {
            out.append(text, from, m.start());
            String value = get(m.group(1));
            out.append(value.isEmpty() ? "0" : value);
            from = m.end();
        }
        out.append(text.substring(from));
        return out.length() > 480 ? out.substring(0, 479) + "…" : out.toString();
    }

    boolean running(String key) { return values.optLong("@" + key) > System.currentTimeMillis(); }

    long remaining(MiniSpec.Block b) {
        long end = values.optLong("@" + b.key);
        return end > 0 ? Math.max(0, end - System.currentTimeMillis())
                : values.optLong("~" + b.key, b.value * 1000L);
    }

    void resetTimer(String key) {
        values.remove("@" + key);
        values.remove("~" + key);
    }

    String display(MiniSpec.Block b) {
        return switch (b.type) {
            case "metric", "text" -> format(b.text);
            case "clock" -> new SimpleDateFormat("HH:mm:ss", Locale.ROOT).format(new Date());
            case "battery" -> get("battery") + "%";
            case "input" -> get(b.key);
            case "toggle" -> number(b.key) == 0 ? "关" : "开";
            case "timer" -> {
                long s = (remaining(b) + 999) / 1000;
                yield s >= 3600 ? String.format(Locale.ROOT, "%d:%02d:%02d", s/3600, s/60%60, s%60)
                        : String.format(Locale.ROOT, "%02d:%02d", s/60, s%60);
            }
            case "button" -> format(b.label);
            default -> String.valueOf(number(b.key));
        };
    }

    void act(MiniSpec.Block b) {
        String key = b.key;
        switch (b.action) {
            case "add" -> set(key, Long.toString(Math.max(-999999999L, Math.min(999999999L, (long) number(key) + b.value))));
            case "set" -> set(key, b.text.isEmpty() ? Integer.toString(b.value) : format(b.text));
            case "reset" -> { values.remove(key); resetTimer(key); }
            case "toggle" -> set(key, number(key) == 0 ? "1" : "0");
            case "random" -> set(key, Integer.toString(ThreadLocalRandom.current().nextInt(b.value, b.max + 1)));
            case "cycle" -> set(key, b.options.get((b.options.indexOf(get(key)) + 1) % b.options.size()));
            case "pick" -> set(key, b.options.get(ThreadLocalRandom.current().nextInt(b.options.size())));
            case "calc" -> set(key, MiniMath.calculate(b.text, this));
            case "timer" -> {
                boolean pause = running(key);
                long left = remaining(b);
                resetTimer(key);
                if (pause) set("~" + key, String.valueOf(left));
                else set("@" + key, String.valueOf(System.currentTimeMillis() + (left > 0 ? left : b.value * 1000L)));
            }
        }
    }
}
