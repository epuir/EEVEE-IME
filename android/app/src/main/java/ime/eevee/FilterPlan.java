package ime.eevee;

import org.json.JSONException;
import org.json.JSONObject;
import java.io.IOException;
import java.util.Calendar;
import java.util.Locale;

/** A local-time schedule. Only a user action may install a plan in the running service. */
final class FilterPlan {
    static final int MAX_BLUR = 8;
    final FilterDesign main, alternate;
    final int start, end, blur;

    FilterPlan(FilterDesign main, FilterDesign alternate, int start, int end, int blur) {
        if (main == null || start < 0 || end < 0 || start >= 1440 || end >= 1440
                || start == end || blur < 0 || blur > MAX_BLUR) throw new IllegalArgumentException();
        this.main = main;
        this.alternate = alternate;
        this.start = start;
        this.end = end;
        this.blur = blur;
    }

    FilterDesign at(int minute) {
        boolean inside = start < end ? minute >= start && minute < end : minute >= start || minute < end;
        return inside && alternate != null ? alternate : main;
    }

    FilterDesign now() {
        Calendar time = Calendar.getInstance();
        return at(60 * time.get(Calendar.HOUR_OF_DAY) + time.get(Calendar.MINUTE));
    }

    boolean hasTone() {
        return main.tone != null || (alternate != null && alternate.tone != null);
    }

    String toneSummary() {
        String text = main.tone == null ? "" : "\n主配方 · " + main.tone.summary();
        if (alternate != null && alternate.tone != null) text += "\n定时配方 · " + alternate.tone.summary();
        return text;
    }

    // Keep overlay edits and the schedule. A tone-only session needs no invisible window.
    FilterPlan withoutTone() {
        if (!hasTone()) return this;
        if (blur == 0 && !draws(main) && !draws(alternate)) return null;
        return new FilterPlan(main.withTone(null), alternate == null ? null : alternate.withTone(null),
                start, end, blur);
    }

    // Trial is limited to the current overlay. Never write system settings or switch on a schedule.
    FilterPlan trial() {
        FilterDesign current = now();
        return blur > 0 || draws(current)
                ? new FilterPlan(current.withTone(null), null, start, end, blur) : null;
    }

    static boolean draws(FilterDesign design) {
        if (design == null || design.strength == 0) return false;
        for (FilterDesign.Layer layer : design.layers) if (layer.opacity > 0) return true;
        return false;
    }

    static String clock(int n) { return String.format(Locale.ROOT, "%02d:%02d", n / 60, n % 60); }

    String encode() {
        try {
            JSONObject obj = new JSONObject().put("main", main.encode()).put("start", start)
                    .put("end", end).put("blur", blur);
            if (alternate != null) obj.put("alternate", alternate.encode());
            return obj.toString();
        } catch (JSONException impossible) { throw new IllegalStateException(impossible); }
    }

    static FilterPlan decode(String raw) {
        if (raw == null || raw.length() > 48000) return null;
        try {
            JSONObject obj = new JSONObject(raw);
            return new FilterPlan(FilterDesign.parse(obj.getString("main")),
                    obj.has("alternate") ? FilterDesign.parse(obj.getString("alternate")) : null,
                    obj.getInt("start"), obj.getInt("end"), obj.getInt("blur"));
        } catch (JSONException | IOException | IllegalArgumentException invalid) { return null; }
    }
}
