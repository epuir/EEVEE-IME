package ime.eevee;

import android.os.Build;
import java.util.Locale;

/** Editable starting points. These do not claim the vendor's private launcher configuration. */
enum HomeStyle {
    XIAOMI("小米 · HyperOS", 4, 6, 5, 16, 56, 12),
    OPPO("OPPO · ColorOS", 4, 6, 5, 17, 54, 12),
    VIVO("vivo · OriginOS", 4, 6, 4, 19, 55, 12),
    HONOR("荣耀 · MagicOS", 4, 6, 5, 14, 52, 13),
    HUAWEI("华为 · EMUI", 4, 6, 4, 13, 53, 13),
    SAMSUNG("三星 · One UI", 4, 5, 5, 21, 54, 12),
    PIXEL("Pixel", 5, 5, 5, 26, 50, 12),
    GENERIC("通用安卓", 4, 5, 4, 16, 52, 12);

    final String title;
    final int cols, rows, dockCount, corner, size, font;

    HomeStyle(String title, int cols, int rows, int dockCount, int corner, int size, int font) {
        this.title = title;
        this.cols = cols;
        this.rows = rows;
        this.dockCount = dockCount;
        this.corner = corner;
        this.size = size;
        this.font = font;
    }

    static HomeStyle detect() { return detect(Build.BRAND, Build.MANUFACTURER); }

    static HomeStyle detect(String brand, String maker) {
        String value = (brand + " " + maker).toLowerCase(Locale.ROOT);
        if (value.matches(".*(xiaomi|redmi|poco).*")) return XIAOMI;
        if (value.matches(".*(oppo|realme|oneplus).*")) return OPPO;
        if (value.matches(".*(vivo|iqoo).*")) return VIVO;
        if (value.contains("honor")) return HONOR;
        if (value.contains("huawei")) return HUAWEI;
        if (value.contains("samsung")) return SAMSUNG;
        if (value.matches(".*(google|pixel).*")) return PIXEL;
        return GENERIC;
    }
}
