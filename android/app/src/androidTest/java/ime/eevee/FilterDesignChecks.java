package ime.eevee;

import android.content.Context;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Exercises the same untrusted reply path used for filter generation and revision. */
final class FilterDesignChecks {
    private static final String TINT = "{\"type\":\"tint\"}";

    private static String recipe(String layers) {
        return "{\"title\":\"柔光\",\"strength\":80,\"layers\":[" + layers + "]}";
    }

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError("Filter design " + message);
    }

    private static void reject(String text) {
        try {
            FilterDesign.parse(text);
            throw new AssertionError("Accepted bad filter " + (text == null ? null : text.substring(0, Math.min(100, text.length()))));
        } catch (IOException expected) { /* Invalid recipe. */ }
    }

    static void run(Context context) throws IOException {
        Set<String> names = new HashSet<>(), types = new HashSet<>();
        boolean light = false, tilt = false;
        List<FilterDesign> presets = FilterDesign.presets();
        check(presets.size() >= 9, "varied presets");
        for (FilterDesign preset : presets) {
            check(names.add(preset.title), "distinct titles");
            String json = preset.encode();
            check(FilterDesign.parse(json).encode().equals(json), "round trip " + preset.title);
            for (FilterDesign.Layer layer : preset.layers) {
                types.add(layer.type);
                if (layer.signal == Signal.LIGHT && layer.react < 0) light = true;
                if (layer.signal == Signal.TILT && layer.react != 0) tilt = true;
            }
        }
        check(light && tilt && types.size() == 11, "light, tilt and all drawing styles");
        String fresh = FilterDesign.prompt("晚霞", null, VisualCapabilitiesChecks.full());
        String edit = FilterDesign.prompt("变暖", presets.get(0), VisualCapabilitiesChecks.full());
        check(fresh.endsWith("晚霞") && fresh.contains("普通悬浮窗") && !fresh.contains(presets.get(0).encode())
                && edit.endsWith("变暖") && edit.contains(presets.get(0).encode()), "new vs revision");
        for (String type : FilterDesign.TYPES) {
            FilterDesign.Layer layer = FilterDesign.defaultLayer(type);
            check(type.equals(layer.type) && layer.opacity > 0 && !FilterDesign.label(type).isEmpty()
                    && fresh.contains(type) && types.contains(type), "editor type " + type);
        }
        for (Signal signal : Signal.values()) {
            String recipe = recipe("{\"signal\":\"" + signal.name() + "\",\"type\":\"glow\"}");
            if (signal.sensitive()) {
                reject(recipe);
            } else {
                FilterDesign.Layer layer = FilterDesign.parse(recipe).layers.get(0);
                check(layer.signal == signal && layer.react > 0 && fresh.contains(signal.name()), "signal " + signal);
            }
        }

        String valid = recipe(TINT);
        FilterDesign plain = FilterDesign.parse(valid);
        check(plain.layers.get(0).signal == null && plain.layers.get(0).react == 0, "no sensor by default");
        check(FilterDesign.parse("```JSON\r\n" + valid + "\r\n```").encode().equals(plain.encode()), "fence");
        check(FilterDesign.parse("```\n" + valid + "\n```").encode().equals(plain.encode()), "plain fence");
        String full = """
                {"layers":[{"type":"glass","opacity":0,"size":1,"angle":359,"speed":100,"signal":"TILT",
                "react":-100,"color":"#00aBF5","color2":"#F0bC00"},{"type":"tint","opacity":100,
                "size":100,"speed":0,"angle":0,"react":100,"signal":"LIGHT"}],"title":"光泽","strength":0}
                """;
        FilterDesign parsed = FilterDesign.parse(full);
        FilterDesign.Layer first = parsed.layers.get(0);
        check(parsed.strength == 0 && first.color == 0xff00abf5 && first.color2 == 0xfff0bc00
                && first.size == 1 && first.speed == 100 && first.opacity == 0 && first.angle == 359
                && first.signal == Signal.TILT && first.react == -100 && "tint".equals(parsed.layers.get(1).type),
                "limits, colors, order");
        List<FilterDesign.Layer> copy = new ArrayList<>(parsed.layers);
        FilterDesign snapshot = new FilterDesign("收藏", 100, copy);
        copy.clear();
        check(snapshot.layers.size() == 2, "snapshot after editing");
        String eight = String.join(",", Collections.nCopies(8, TINT));
        check(FilterDesign.parse(recipe(eight)).layers.size() == 8, "eight layers");
        String max = String.join(",", Collections.nCopies(FilterDesign.MAX_LAYERS, TINT));
        FilterDesign layered = FilterDesign.parse(recipe(max));
        check(FilterDesign.parse(layered.encode()).layers.size() == FilterDesign.MAX_LAYERS, "full stack round trip");
        reject(recipe(max + "," + TINT));

        for (String bad : new String[]{null, "", "{}", "[]", valid + valid, valid + " trailing", "```json\n" + valid,
                "```js\n" + valid + "\n```", "{title:'a',strength:1,layers:[]}", recipe(""), recipe("null"),
                recipe("{}"), recipe("{\"type\":\"script\"}"), recipe("{\"type\":\"TINT\"}"),
                recipe("{\"type\":\"t\\int\"}"), valid + '\0',
                valid.replace("柔光", " "), valid.replace("柔光", "https://example.com"),
                valid.replace("柔光", "1234567890123456789012345"), valid.replace("\"柔光\"", "true"),
                valid.replace("\"title\":\"柔光\",", ""), valid.replace("\"strength\":80,", ""),
                valid.replace("80", "\"80\""), valid.replace("80", "101"), valid.replace("80", "-1"),
                valid.replace("80", "1.0"), valid.replace("80", "1e2"), valid.replace("80", "999999999999"),
                valid.replace("80", "80,\"strength\":1"), valid.replace("80", "80,\"code\":{}"),
                valid.substring(0, valid.length() - 1)}) reject(bad);
        for (String field : new String[]{"\"type\":\"rain\"", "\"color\":\"red\"", "\"color2\":\"#FFAA00FF\"",
                "\"color\":-1", "\"color\":\"#fff\"", "\"opacity\":null", "\"opacity\":-1", "\"opacity\":101",
                "\"size\":0", "\"size\":101", "\"speed\":-1", "\"speed\":101", "\"angle\":360", "\"angle\":-1",
                "\"speed\":0.1", "\"speed\":false", "\"speed\":\"1\"", "\"speed\":1,\"speed\":2",
                "\"signal\":1", "\"signal\":\"UNKNOWN\"", "\"signal\":null,\"signal\":\"LIGHT\"",
                "\"react\":-101", "\"react\":101", "\"source\":\"js\"", "\"layers\":[]", "\"color2\":{}"}) {
            reject(recipe("{\"type\":\"tint\"," + field + "}"));
        }
        char[] pad = new char[FilterDesign.MAX_SOURCE];
        Arrays.fill(pad, ' ');
        reject(valid + new String(pad));
        Arrays.fill(pad, 0, 4000, '[');
        reject(recipe(new String(pad, 0, 4000)));
    }
}
