package ime.eevee;

import android.content.Context;
import org.json.JSONException;
import org.json.JSONObject;
import ime.eevee.TaskBook.Entry;

/** One local recovery record for a user-started overlay. No screen, touch or sensor samples. */
final class OverlayCheckpoint {
    private static final String KEY = "last_desktop_session";
    final Entry effect;
    final FilterPlan plan;
    final boolean effectPaused, filterPaused;
    final int mask;

    OverlayCheckpoint(Entry effect, FilterPlan plan, boolean effectPaused, boolean filterPaused, int mask) {
        if ((effect == null && plan == null) || (effect != null && (!effect.visual() || !effect.script.isEmpty()))) {
            throw new IllegalArgumentException("Expected a visual session");
        }
        this.effect = effect;
        this.plan = plan;
        this.effectPaused = effect != null && effectPaused;
        this.filterPaused = plan != null && filterPaused;
        this.mask = effect == null ? 0 : Signal.overlayMask(Signal.overlaySignals(effect.creative, mask));
    }

    String encode() {
        try {
            return new JSONObject().put("effect", effect == null ? null : effect.encode())
                    .put("plan", plan == null ? null : plan.encode()).put("mask", mask)
                    .put("effectPaused", effectPaused).put("filterPaused", filterPaused).toString();
        } catch (JSONException impossible) { throw new IllegalStateException(impossible); }
    }

    static OverlayCheckpoint decode(String raw) {
        if (raw == null) return null;
        try {
            JSONObject state = new JSONObject(raw);
            Entry item = state.has("effect") ? Entry.decode(state.getString("effect")) : null;
            FilterPlan plan = state.has("plan") ? FilterPlan.decode(state.getString("plan")) : null;
            if ((state.has("effect") && item == null) || (state.has("plan") && plan == null)) return null;
            return new OverlayCheckpoint(item, plan, state.getBoolean("effectPaused"),
                    state.getBoolean("filterPaused"), state.getInt("mask"));
        } catch (JSONException | IllegalArgumentException invalid) { return null; }
    }

    void save(Context context) {
        EffectPrefs.store(context).edit().putString(KEY, encode()).apply();
    }

    static void forget(Context context) {
        EffectPrefs.store(context).edit().remove(KEY).apply();
    }

    static OverlayCheckpoint read(Context context) {
        return decode(EffectPrefs.store(context).getString(KEY, null));
    }

    String description() {
        return (effect == null ? "" : effect.title + (effectPaused ? "（暂停）" : ""))
                + (effect != null && plan != null ? " + " : "")
                + (plan == null ? "" : plan.now().title + (filterPaused ? "（暂停）" : ""));
    }
}
