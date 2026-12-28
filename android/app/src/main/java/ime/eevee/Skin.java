package ime.eevee;

import android.content.Context;
import android.graphics.Color;

/** Stable IDs and day palettes match src/SkinCatalog.cs. */
final class Skin {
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

    final int id, image, ink, accent, paper, wash, soft, border, selected, highlight, muted, line;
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
        muted = tint(ink, 80);
        line = tint(ink, 13);
    }

    static int tint(int color, int percent) {
        return Color.rgb(255 - (255 - Color.red(color)) * percent / 100,
                255 - (255 - Color.green(color)) * percent / 100,
                255 - (255 - Color.blue(color)) * percent / 100);
    }

    static Skin current(Context context) {
        int id = context.getSharedPreferences("appearance", Context.MODE_PRIVATE).getInt("skin", 5);
        return ALL[id >= 0 && id < ALL.length ? id : 5];
    }

    void select(Context context) {
        context.getSharedPreferences("appearance", Context.MODE_PRIVATE).edit().putInt("skin", id).apply();
    }
}
