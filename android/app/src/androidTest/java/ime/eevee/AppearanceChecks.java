package ime.eevee;

import android.content.res.Configuration;
import android.graphics.Color;

/** No preferences are written, including when DeviceChecks runs on a personal device. */
final class AppearanceChecks {
    static void run() {
        for (int flag : new int[]{Configuration.UI_MODE_NIGHT_NO, Configuration.UI_MODE_NIGHT_YES,
                Configuration.UI_MODE_NIGHT_UNDEFINED}) {
            int config = Configuration.UI_MODE_TYPE_NORMAL | flag;
            if (Skin.Mode.SYSTEM.dark(config) != (flag == Configuration.UI_MODE_NIGHT_YES)
                    || Skin.Mode.LIGHT.dark(config) || !Skin.Mode.DARK.dark(config))
                throw new AssertionError("appearance mode " + config);
        }
        for (Skin day : Skin.ALL) {
            Skin night = Skin.get(day.id, true);
            if (day.dark || !night.dark || day != Skin.get(day.id, false) || night != Skin.get(day.id, true)
                    || day.id != night.id || day.image != night.image || !day.name.equals(night.name))
                throw new AssertionError("skin identity " + day.name);
            for (int bg : new int[]{night.paper, night.card, night.soft, night.wash, night.selected, night.key}) {
                if (Color.luminance(bg) > .14f) throw new AssertionError("bright surface " + day.name);
                readable(night, night.ink, bg);
                readable(night, night.accent, bg);
            }
            readable(night, night.muted, night.card);
            readable(night, night.muted, night.key);
            readable(night, night.warning, night.card);
            readable(night, night.onAccent, night.accent);
            readable(day, day.onAccent, day.accent);
        }
        if (Skin.get(-1, true).id != 5 || Skin.get(Skin.ALL.length, false).id != 5)
            throw new AssertionError("skin preference fallback");
    }

    private static void readable(Skin skin, int fg, int bg) {
        float a = Color.luminance(fg), b = Color.luminance(bg);
        float ratio = (Math.max(a, b) + .05f) / (Math.min(a, b) + .05f);
        if (ratio < 4.5f) throw new AssertionError(skin.name + " contrast " + ratio);
    }
}
