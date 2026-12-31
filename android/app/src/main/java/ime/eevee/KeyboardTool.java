package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;

/** A single order for the menu and its three pinned shortcuts. Persist stable keys, never positions. */
enum KeyboardTool {
    ASSIST("AI 助手", R.drawable.home_ai),
    EMOJI("表情", R.drawable.tool_smile), // Keep the existing saved toolbar key.
    VOICE("语音", R.drawable.keyboard_mic),
    REPLY("智能帮回", R.drawable.tool_reply),
    PERSONA("人设", R.drawable.tool_persona),
    POLISH("润色", R.drawable.tool_polish),
    TRANSLATE("翻译", R.drawable.tool_translate),
    ASK("AI 问答", R.drawable.home_chat),
    WEB("网页搜索", R.drawable.home_web),
    TERMINAL("伊布终端", R.drawable.home_terminal),
    CLIP("剪贴板", R.drawable.tool_clip),
    SWITCH("切换键盘", R.drawable.home_keyboard);

    static final int PINNED = 3;
    final String title;
    final int icon;

    KeyboardTool(String title, int icon) {
        this.title = title;
        this.icon = icon;
    }

    static List<KeyboardTool> defaults() { return new ArrayList<>(Arrays.asList(values())); }

    static SharedPreferences settings(Context context) {
        return context.getSharedPreferences("keyboard_toolbar", Context.MODE_PRIVATE);
    }

    static List<KeyboardTool> read(SharedPreferences prefs) {
        LinkedHashSet<KeyboardTool> order = new LinkedHashSet<>();
        for (String key : prefs.getString("order", "").split(",")) {
            if (key.isEmpty()) continue;
            try { order.add(valueOf(key)); }
            catch (IllegalArgumentException removed) { /* Ignore retired actions. */ }
        }
        order.addAll(defaults());
        return new ArrayList<>(order);
    }

    static void save(SharedPreferences prefs, List<KeyboardTool> order) {
        if (order.size() != values().length || !order.containsAll(defaults())) return;
        StringBuilder keys = new StringBuilder();
        for (KeyboardTool tool : order) {
            if (keys.length() > 0) keys.append(',');
            keys.append(tool.name());
        }
        prefs.edit().putString("order", keys.toString()).apply();
    }
}
