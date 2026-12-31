package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Color;

/** Stable IDs and both sets of palettes match src/SkinCatalog.cs. */
final class Skin {
    enum Mode {
        SYSTEM("跟随系统"), LIGHT("日间"), DARK("黑夜");

        final String title;
        Mode(String title) { this.title = title; }

        boolean dark(int uiMode) {
            return this == DARK || (this == SYSTEM
                    && (uiMode & Configuration.UI_MODE_NIGHT_MASK) == Configuration.UI_MODE_NIGHT_YES);
        }

        void select(Context context) {
            preferences(context).edit().putString("mode", name()).apply();
        }
    }

    static final Skin[] ALL = {
        new Skin(0, "伊布", "一般", R.drawable.skin_0,
                0xFF472B20, 0xFFA24B20, 0xFFFFFAF2, 0xFFFFF7E9, 0xFFF8EAD5, 0xFFDCA76E, 0xFFFFE6B3, 0xFFFFDB91),
        new Skin(1, "水伊布", "水", R.drawable.skin_1,
                0xFF153B54, 0xFF086A91, 0xFFF7FDFF, 0xFFEAF8FF, 0xFFD5F1FE, 0xFF86C7E1, 0xFFBDEFFF, 0xFF93DFFF),
        new Skin(2, "雷伊布", "电", R.drawable.skin_2,
                0xFF453312, 0xFF875500, 0xFFFFFDF4, 0xFFFFF9DE, 0xFFFFF0BB, 0xFFE3B554, 0xFFFFEB92, 0xFFFFDB56),
        new Skin(3, "火伊布", "火", R.drawable.skin_3,
                0xFF542319, 0xFFB3391D, 0xFFFFF9F5, 0xFFFFF0E5, 0xFFFFE1CC, 0xFFEF9671, 0xFFFFD5A4, 0xFFFFB38F),
        new Skin(4, "太阳伊布", "超能力", R.drawable.skin_4,
                0xFF402852, 0xFF804394, 0xFFFEF9FF, 0xFFF8EFFF, 0xFFF0E1FA, 0xFFC9A1E2, 0xFFEFD7FF, 0xFFDBBEFA),
        new Skin(5, "月亮伊布", "恶", R.drawable.skin_5,
                0xFF202C4C, 0xFF414E85, 0xFFF9FAFF, 0xFFECEFFD, 0xFFDFE5FA, 0xFF99A6D3, 0xFFFFF0AD, 0xFFFFDB70),
        new Skin(6, "叶伊布", "草", R.drawable.skin_6,
                0xFF233F30, 0xFF276B43, 0xFFFBFFF4, 0xFFF0F9E5, 0xFFE1F2D6, 0xFF99C687, 0xFFD7F8B4, 0xFFB8E698),
        new Skin(7, "冰伊布", "冰", R.drawable.skin_7,
                0xFF203756, 0xFF295B9A, 0xFFF7FAFF, 0xFFEBF4FF, 0xFFDCEAFF, 0xFF97B9EA, 0xFFC8F4FF, 0xFFAFD2FF),
        new Skin(8, "仙子伊布", "妖精", R.drawable.skin_8,
                0xFF532440, 0xFFA9366B, 0xFFFFFAFC, 0xFFFFF0F5, 0xFFFCE0EE, 0xFFEC9CBB, 0xFFFFD7E9, 0xFFFCB7D5)
    };

    private static final Skin[] NIGHTS = {
        new Skin(ALL[0], 0xFFFFF1DF, 0xFFFFBD80, 0xFF1E1918, 0xFF28201E, 0xFF372B26, 0xFF89654C, 0xFF513722, 0xFF68452D),
        new Skin(ALL[1], 0xFFE1F7FF, 0xFF73DFFF, 0xFF0D1922, 0xFF142430, 0xFF1B3344, 0xFF416F86, 0xFF16465B, 0xFF20596D),
        new Skin(ALL[2], 0xFFFFF6DC, 0xFFFFDE62, 0xFF1A1914, 0xFF25231B, 0xFF323024, 0xFF84723C, 0xFF4B3E1A, 0xFF605024),
        new Skin(ALL[3], 0xFFFFEDE4, 0xFFFFA583, 0xFF201818, 0xFF2B1F1E, 0xFF3C2926, 0xFF94604F, 0xFF562F27, 0xFF703D2D),
        new Skin(ALL[4], 0xFFF7EBFF, 0xFFDCA7FF, 0xFF191524, 0xFF241D32, 0xFF332840, 0xFF755888, 0xFF462F5C, 0xFF5D3D76),
        new Skin(ALL[5], 0xFFEAF0FF, 0xFFFFDC78, 0xFF101422, 0xFF181E30, 0xFF242E46, 0xFF52648A, 0xFF343E60, 0xFF43507A),
        new Skin(ALL[6], 0xFFE7F8DF, 0xFFA8E68D, 0xFF121B17, 0xFF1A261F, 0xFF25372C, 0xFF547958, 0xFF304B34, 0xFF3C5C3C),
        new Skin(ALL[7], 0xFFE6F3FF, 0xFF99D0FF, 0xFF101924, 0xFF192434, 0xFF23334B, 0xFF4D7099, 0xFF263F61, 0xFF32557A),
        new Skin(ALL[8], 0xFFFFEBF4, 0xFFFFA9D4, 0xFF201621, 0xFF2C1E2C, 0xFF3A283B, 0xFF8A5476, 0xFF522D46, 0xFF6B3958)
    };

    // Match the dark canvas and mint controls already used by the launcher sheets.
    private static final Skin DESKTOP = new Skin(ALL[5], 0xfff5faff, 0xff80f3d0, 0xff0e1b2e,
            0xff192c42, 0xff234755, 0xff426177, 0xff264852, 0xff31545f);

    static Skin panel(Context context) {
        return context instanceof LauncherActivity ? DESKTOP : current(context);
    }

    final int id, image, ink, accent, paper, wash, soft, border, selected, highlight, muted, line;
    final int card, key, onAccent, warning;
    final boolean dark;
    final String name, element;

    private Skin(int id, String name, String element, int image, int ink, int accent, int paper,
                 int wash, int soft, int border, int selected, int highlight) {
        this.id = id;
        this.name = name;
        this.element = element;
        this.image = image;
        this.ink = ink;
        this.accent = accent;
        this.paper = paper;
        this.wash = wash;
        this.soft = soft;
        this.border = border;
        this.selected = selected;
        this.highlight = highlight;
        dark = false;
        card = key = onAccent = Color.WHITE;
        warning = 0xffa43d2d;
        muted = tint(ink, 80);
        line = tint(ink, 13);
    }

    private Skin(Skin day, int ink, int accent, int paper, int wash, int soft, int border,
                 int selected, int highlight) {
        id = day.id;
        name = day.name;
        element = day.element;
        image = day.image;
        dark = true;
        this.ink = ink;
        this.accent = accent;
        this.paper = paper;
        this.wash = wash;
        this.soft = soft;
        this.border = border;
        this.selected = selected;
        this.highlight = highlight;
        card = mix(wash, soft, 32);
        key = blend(ink, 10);
        onAccent = paper;
        warning = 0xffffaa9b;
        muted = blend(ink, 76);
        line = blend(ink, 14);
    }

    int blend(int color, int percent) { return mix(card, color, percent); }

    static int tint(int color, int percent) {
        return mix(Color.WHITE, color, percent);
    }

    private static int mix(int bg, int fg, int percent) {
        return Color.rgb(Color.red(bg) + (Color.red(fg) - Color.red(bg)) * percent / 100,
                Color.green(bg) + (Color.green(fg) - Color.green(bg)) * percent / 100,
                Color.blue(bg) + (Color.blue(fg) - Color.blue(bg)) * percent / 100);
    }

    private static SharedPreferences preferences(Context context) {
        return context.getSharedPreferences("appearance", Context.MODE_PRIVATE);
    }

    static Mode mode(Context context) {
        String value = preferences(context).getString("mode", "");
        if (Mode.DARK.name().equals(value)) return Mode.DARK;
        if (Mode.LIGHT.name().equals(value)) return Mode.LIGHT;
        return Mode.SYSTEM;
    }

    static Skin get(int id, boolean dark) {
        return (dark ? NIGHTS : ALL)[id >= 0 && id < ALL.length ? id : 5];
    }

    static Skin current(Context context) {
        int id = preferences(context).getInt("skin", 5);
        return get(id, mode(context).dark(context.getResources().getConfiguration().uiMode));
    }

    void select(Context context) {
        preferences(context).edit().putInt("skin", id).apply();
    }
}
