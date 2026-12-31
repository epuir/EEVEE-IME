package ime.eevee;

import java.io.IOException;
import java.util.Arrays;

/** Offline checks for AI-authored scenes, including untrusted and truncated replies. */
final class ProgramChecks {
    private static final String DOT = "{\"shape\":\"dot\"}";
    private static final String SINGLE = scene(DOT);

    private static String scene(String layers) {
        return "{\"layers\":[" + layers + "]}";
    }

    private static void require(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }

    private static void reject(String text) {
        try {
            EffectProgram.parse(text);
            throw new AssertionError("Accepted invalid visual scene " + text.substring(0, Math.min(80, text.length())));
        } catch (IOException expected) { /* invalid scene */ }
    }

    static void run() throws Exception {
        EffectProgram simple = EffectProgram.parse(SINGLE);
        require(EffectProgram.parse(EffectDesigns.example(0).program.source).layers[0].trigger.equals("follow"),
                "preserve follow through task and wallpaper serialization");
        String legacy = EffectDesigns.example(0).program.source.replace("\"follow\"", "\"tap\"");
        TaskBook.Entry old = TaskBook.design(EffectProgram.parse(legacy)).tune(1.2f, .8f, -.3f).rename("旧收藏");
        TaskBook.Entry restored = TaskBook.Entry.decode(old.encode());
        require(restored != null && restored.id.equals(old.id) && restored.title.equals(old.title)
                && restored.speed == old.speed && restored.intensity == old.intensity && restored.wind == old.wind
                && restored.program.layers[0].trigger.equals("follow"), "upgrade original ice preset in place");
        String custom = legacy.replace("#F4FDFF", "#AADDFF");
        require(EffectDesigns.restore(custom).source.equals(custom), "preserve user-edited designs");
        reject(scene("{\"shape\":\"crack\",\"trigger\":\"follow\",\"origin\":\"random\"}"));
        EffectProgram.Layer dot = simple.layers[0];
        require(simple.layers.length == 1 && simple.background.length == 2 && !simple.title.isEmpty(), "defaults");
        require(dot.trigger.equals("tap") && dot.origin.equals("touch") && dot.points.length == 0
                && dot.colors.length >= 1 && dot.count > 0 && dot.opacity > 0, "layer defaults");
        String rules = EffectProgram.rules();
        require(EffectProgram.parse(rules.substring(rules.lastIndexOf('\n', rules.trim().length() - 1) + 1))
                .layers.length == 2, "example is a valid program");

        String json = """
                {
                  "title":"星芒与碎片", "background":["#0B0c25","#183355"],
                  "layers":[
                    {"shape":"crack","count":12,"colors":["#F8FBFF"],"size":200,"endSize":200},
                    {"shape":"shard","count":64,"speed":600,"spin":-1080,"gravity":800,"drag":5},
                    {"shape":"polygon","points":[-1,1,0,-1,1,1],"trigger":"drag","origin":"point",
                     "x":0,"y":1,"size":0.1,"endSize":0,"life":0.1,"swirl":1080,"wave":100,"glow":1},
                    {"shape":"ring","trigger":"auto","origin":"top","delay":5,"interval":0.05,"opacity":0.3},
                    {"shape":"heart","trigger":"both","origin":"center","angle":-90,"spread":0}
                  ]
                }
                """;
        EffectProgram p = EffectProgram.parse(json);
        require(p.title.equals("星芒与碎片") && p.background[0] == 0xff0b0c25 && p.layers.length == 5,
                "preserve scene");
        require(p.layers[0].colors[0] == 0xfff8fbff && p.layers[1].spin == -1080
                && p.layers[2].points.length == 6 && p.layers[2].points[0] == -1 && p.layers[3].interval == .05f,
                "preserve motion and geometry");
        require(!p.source.contains("\n") && EffectProgram.parse(p.source).source.equals(p.source), "round trip");

        String full = scene(String.join(",", java.util.Collections.nCopies(EffectProgram.MAX_LAYERS, DOT)));
        require(EffectProgram.parse(full).layers.length == EffectProgram.MAX_LAYERS,
                "extended layer count");
        require(EffectProgram.parse(scene("{\"shape\":\"dot\",\"count\":256}")).layers[0].count==256,
                "expanded emitter capacity");
        for (String bad : new String[]{null, "", "{}", "[]", SINGLE + SINGLE, SINGLE + " trailing",
                "{layers:[{shape:'dot'}]}", "{\"layers\":[]}", "{\"layers\":[null]}",
                "{\"layers\":[{\"shape\":\"dot\"}]", "{\"layers\":[" + DOT + "],\"script\":\"code\"}",
                SINGLE.replace("\"layers\"", "\"title\":\"https://example.com\",\"layers\""),
                SINGLE.replace("\"layers\"", "\"background\":[\"#FF0000\"],\"layers\""),
                scene("{\"shape\":\"dot\",\"shape\":\"heart\"}"), scene("{\"shape\":\"dot,star\"}"),
                scene("{\"shape\":\"polygon\"}"), scene("{\"shape\":\"polygon\",\"points\":[0,0,1,1,2,0]}"),
                scene("{\"shape\":\"polygon\",\"points\":[0,0,1,1,0,1,0]}"),
                scene("{\"shape\":\"crack\",\"count\":33}"), scene("{\"shape\":\"bolt\",\"count\":33}"),
                scene("{\"shape\":\"dot\",\"count\":256},{\"shape\":\"dot\",\"count\":256},"
                        + "{\"shape\":\"dot\",\"count\":53}"),
                scene(String.join(",", java.util.Collections.nCopies(EffectProgram.MAX_LAYERS + 1, DOT)))}) reject(bad);

        for (String bad : new String[]{"\"count\":0", "\"count\":1.5", "\"count\":\"2\"", "\"count\":257",
                "\"trigger\":\"eval\"", "\"origin\":\"url\"", "\"colors\":[]", "\"colors\":[\"#ffffff00\"]",
                "\"colors\":[\"white\"]", "\"points\":[0,1,0,0,1,1]", "\"x\":null", "\"x\":true",
                "\"y\":1.01", "\"speed\":-1", "\"life\":0", "\"size\":1e999", "\"size\":NaN", "\"opacity\":0",
                "\"drag\":6", "\"interval\":0.01", "\"wave\":101", "\"gravity\":801", "\"glow\":-1",
                "\"spin\":\"sin(time)\"", "\"speed\":1,\"speed\":2", "\"url\":\"https://example.com\""}) {
            reject(scene("{\"shape\":\"dot\"," + bad + "}"));
        }
        char[] oversized = new char[EffectProgram.MAX_SOURCE + 1];
        Arrays.fill(oversized, ' ');
        reject(SINGLE + new String(oversized));
        char[] depth = new char[4000];
        Arrays.fill(depth, '[');
        reject("{\"layers\":[" + new String(depth));
    }
}
