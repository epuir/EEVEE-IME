package ime.eevee;

import android.content.Context;
import java.io.IOException;

import ime.eevee.TaskBook.Entry;

/** Bundled scenes run through the same drawing engine and editor as generated programs. */
enum CreativeExample {
    SAIL("sail", "晴雨航线", "倾斜掌舵，摇出阵雨", "2d", R.drawable.fx_sail),
    BLOOM("bloom", "声波花庭", "对着麦克风哼唱或轻点", "2d", R.drawable.fx_bloom),
    LAGOON("lagoon", "掌心水族箱", "长按喂鱼，划水掀浪", "2d", R.drawable.fx_lagoon),
    RAIL("rail", "画轨运球", "画出轨道，送球进站", "2d", R.drawable.fx_rail),
    VORTEX("vortex", "引力星环", "拖动黑洞，触发引力波", "webgl", R.drawable.fx_vortex),
    TIDE("tide", "水母潮汐", "划过水面，唤来水母", "2d", R.drawable.fx_tide);

    final String key, title, hint, engine;
    final int image;

    CreativeExample(String key, String title, String hint, String engine, int image) {
        this.key = key;
        this.title = title;
        this.hint = hint;
        this.engine = engine;
        this.image = image;
    }

    Entry open(Context context) throws IOException {
        return TaskBook.creative("fx-" + key, CreativeProgram.of(title, engine,
                CreativeView.asset(context, key + ".js")));
    }

    static CreativeExample match(String command) {
        String text = command.trim().replaceAll("[<>＜＞。！!？?\\s]", "");
        for (CreativeExample sample : values()) if (sample.title.equals(text)) return sample;
        return switch (text) {
            case "水族箱", "玩水族箱", "喂鱼" -> LAGOON;
            case "画轨道", "玩画轨运球" -> RAIL;
            default -> null;
        };
    }
}
