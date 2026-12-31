package ime.eevee;

import android.graphics.Color;
import android.util.JsonReader;
import android.util.JsonToken;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.StringReader;
import java.util.regex.Pattern;

/** Bounded scene data. Only the renderer interprets it, never a shell or script runtime. */
final class EffectProgram {
    static final int MAX_SOURCE = 32_768, MAX_LAYERS = 32;
    private static final Pattern HEX = Pattern.compile("#[a-fA-F0-9]{6}");
    private static final Pattern NUMBER = Pattern.compile("-?(?:0|[1-9][0-9]*)(?:\\.[0-9]+)?(?:[eE][+-]?[0-9]+)?");
    private static final Pattern TITLE = Pattern.compile("[\\p{L}\\p{N}\\p{M}\\p{So} ·•_（）()—\\-]+");
    private static final String SHAPES = "dot,spark,star,heart,ring,shard,crack,petal,bolt,polygon";
    private static final String TRIGGERS = "tap,drag,both,follow,auto";
    private static final String ORIGINS = "touch,point,top,bottom,random,center";
    private static final String NUMBERS = "count,x,y,size,endSize,life,speed,gravity,angle,spread,spin,"
            + "swirl,wave,glow,opacity,delay,interval,drag";

    final String title, source;
    final int[] background;
    final Layer[] layers;

    boolean hasTouchOrigin() {
        for (Layer layer : layers) {
            if (!layer.trigger.equals("auto") && layer.origin.equals("touch") && layer.opacity > 0) return true;
        }
        return false;
    }

    static String schema() {
        return """
                这是伊布原生绘制的触控特效。用 1 至 32 层组合出新的画面，可自由设计造型、触发、配色、运动和时间顺序。
                顶层字段为 title（简短中文名，最多 24 字）、background（两个 #RRGGBB 渐变色，悬浮时透明）、layers（必填的图层数组）。
                每层仅 shape 必填，支持 dot 圆点、spark 火花、star 星、heart 心、ring 波纹、shard 碎片、crack 裂纹、petal 花瓣、bolt 闪电、polygon 自定义多边形。
                仅 polygon 必须提供 points，一维数组 [x1,y1,x2,y2,...]，3 至 16 个顶点，每个值 -1 到 1。colors 为 1 至 6 个 #RRGGBB 字符串的数组。
                trigger 可用 tap 点按（默认）、drag 滑动留痕、both 点按和滑动、follow 按住并随手指移动、auto 循环。origin 可用 touch 触点（默认）、point 指定点、top 顶边、bottom 底边、random 随机、center 居中。
                follow 仅用 touch，松手后在最后位置继续播放。若要紧贴手指，请设 speed 和 gravity 为 0。
                point 的 x、y 是从左上起算的宽高比例 0..1。画布参考宽 320 高 200。应用内及壁纸可跟随触点，其他应用上仅能响应无坐标点按。
                每层 count 为 1..256 的整数（crack、bolt 最多 32），所有层合计不超过 512。size 为初始半径 0.1..200，endSize 为结束半径 0..200，裂纹用长度。
                life 寿命 0.1..10 秒，delay 延时 0..5 秒。仅 auto 可写 interval，单位秒，范围 0.05..10，默认 0.45，其他触发方式省略此字段。
                speed 初速 0..600 单位/秒，gravity 重力 -800..800，正值向下，drag 阻尼 0..5。
                angle 发射角 -360..360 度，右为 0、上为 -90。spread 总散射角 0..360（默认 360）。spin 自转、swirl 速度转向均为 -1080..1080 度/秒。
                wave 摆幅 0..100，glow 辉光和 opacity 不透明度 0..1。数值直接写数字，不加引号或单位。不要加入其他字段、表达式、链接、代码或外部资源。
                """;
    }

    static String rules() {
        return schema() + """
                按用户需求只输出一个完整 JSON 对象，省略无需调整的字段，不加说明或 Markdown。优先使用有层次的配色、大小差异和错开的出场时间。
                格式示例
                {"title":"星河涟漪","background":["#11182D","#342250"],"layers":[{"shape":"ring","colors":["#A3E9FF"],"endSize":78},{"shape":"star","count":18,"size":7,"endSize":0,"swirl":90,"delay":0.06,"colors":["#FFD58F","#EDB7FF"]}]}
                """;
    }

    static EffectProgram parse(String source) throws IOException {
        return parse(source, false);
    }

    static EffectProgram parseGenerated(String source) throws IOException {
        return parse(source, true);
    }

    private static EffectProgram parse(String source, boolean generated) throws IOException {
        if (source == null || source.isEmpty() || source.length() > MAX_SOURCE) {
            throw new IOException("特效内容为空或过长，请精简后重试");
        }
        try (JsonReader reader = new JsonReader(new StringReader(source))) {
            reader.setLenient(false);
            JSONObject root = readObject(reader, true);
            if (reader.peek() != JsonToken.END_DOCUMENT) throw invalid();
            if (generated) normalizeIntervals(root.getJSONArray("layers"));
            return new EffectProgram(root);
        } catch (JSONException | IllegalStateException | IllegalArgumentException
                 | android.util.MalformedJsonException | java.io.EOFException bad) {
            throw invalid();
        }
    }

    // Only repair typed model output, before validation and serialization. Imports stay strict.
    private static void normalizeIntervals(JSONArray layers) throws JSONException {
        for (int i = 0; i < layers.length(); i++) {
            JSONObject layer = layers.getJSONObject(i);
            if (!layer.has("interval")) continue;
            double seconds = layer.getDouble("interval");
            if (!"auto".equals(layer.optString("trigger")) || seconds <= 0) layer.remove("interval");
            else layer.put("interval", Math.max(.05, Math.min(10, seconds)));
        }
    }

    private EffectProgram(JSONObject root) throws IOException, JSONException {
        title = root.optString("title", "自定义特效").trim();
        if (title.isEmpty() || title.codePointCount(0, title.length()) > 24 || !TITLE.matcher(title).matches()) {
            throw new IOException("特效名称请用 1 至 24 个字");
        }
        background = colors(root, "background", new int[]{0xff0d172f, 0xff2e2654});
        JSONArray list = root.getJSONArray("layers");
        layers = new Layer[list.length()];
        int count = 0;
        boolean visible = false;
        for (int i = 0; i < layers.length; i++) {
            layers[i] = new Layer(list.getJSONObject(i));
            count += layers[i].count;
            if (layers[i].opacity > 0) visible = true;
        }
        if (count > 512) throw new IOException("特效粒子过多，各层 count 合计最多 512");
        if (!visible) throw new IOException("所有图层均为透明，请提高不透明度");
        source = root.toString();
        if (source == null || source.length() > MAX_SOURCE) throw invalid();
    }

    /** Read only the exact two object levels and their bounded arrays. No recursive skip of unknown keys. */
    private static JSONObject readObject(JsonReader reader, boolean root) throws IOException, JSONException {
        reader.beginObject();
        JSONObject data = new JSONObject();
        while (reader.hasNext()) {
            String key = reader.nextName();
            if (data.has(key)) throw invalid();
            if (root ? key.equals("title") : member("shape,trigger,origin", key)) {
                data.put(key, readString(reader));
            } else if (root ? key.equals("background") : key.equals("colors")) {
                JSONArray palette = new JSONArray();
                reader.beginArray();
                while (reader.hasNext()) {
                    if (palette.length() >= (root ? 2 : 6)) throw invalid();
                    String color = readString(reader);
                    if (!HEX.matcher(color).matches()) throw new IOException("请用 #RRGGBB 格式的颜色");
                    palette.put(color);
                }
                reader.endArray();
                if (palette.length() < (root ? 2 : 1)) throw invalid();
                data.put(key, palette);
            } else if (root && key.equals("layers")) {
                JSONArray list = new JSONArray();
                reader.beginArray();
                while (reader.hasNext()) {
                    if (list.length() >= MAX_LAYERS) throw new IOException("特效最多支持 " + MAX_LAYERS + " 个图层");
                    list.put(readObject(reader, false));
                }
                reader.endArray();
                if (list.length() == 0) throw new IOException("特效至少需要 1 个图层");
                data.put(key, list);
            } else if (!root && key.equals("points")) {
                JSONArray points = new JSONArray();
                reader.beginArray();
                while (reader.hasNext()) {
                    if (points.length() >= 32) throw invalid();
                    points.put(readNumber(reader));
                }
                reader.endArray();
                data.put(key, points);
            } else if (!root && member(NUMBERS, key)) {
                data.put(key, readNumber(reader));
            } else throw new IOException("特效含有不支持的字段，请重新生成");
        }
        reader.endObject();
        return data;
    }

    private static boolean member(String options, String key) {
        return !key.isEmpty() && key.indexOf(',') < 0 && ("," + options + ",").contains("," + key + ",");
    }

    private static String readString(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.STRING) throw invalid();
        return reader.nextString();
    }

    private static double readNumber(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.NUMBER) throw invalid();
        String text = reader.nextString();
        if (text.length() > 32 || !NUMBER.matcher(text).matches()) {
            throw invalid();
        }
        double value = Double.parseDouble(text);
        if (!Double.isFinite(value)) throw invalid();
        return value;
    }

    private static int[] colors(JSONObject data, String key, int[] fallback) throws JSONException {
        JSONArray a = data.optJSONArray(key);
        if (a == null) return fallback;
        int[] colors = new int[a.length()];
        for (int i = 0; i < colors.length; i++) colors[i] = Color.parseColor(a.getString(i));
        return colors;
    }

    private static IOException invalid() {
        return new IOException("特效格式不完整或有误，请重新生成");
    }

    private static float number(JSONObject data, String key, float fallback, double min, double max) throws IOException {
        double value = data.optDouble(key, fallback);
        if (!(value >= min && value <= max)) {
            if ("interval".equals(key)) throw new IOException("自动播放间隔 interval 应为 0.05 到 10 秒，省略时为 0.45 秒");
            throw new IOException("特效参数 " + key + " 应在 " + min + " 到 " + max + " 之间");
        }
        return (float) value;
    }

    static final class Layer {
        final String shape, trigger, origin;
        final int[] colors;
        final int count;
        final float x, y, size, endSize, life, speed, gravity, angle, spread, spin, swirl, wave,
                glow, opacity, delay, interval, drag;
        final float[] points;

        private Layer(JSONObject data) throws IOException, JSONException {
            shape = data.getString("shape");
            trigger = data.optString("trigger", "tap");
            origin = data.optString("origin", "touch");
            if (!member(SHAPES, shape) || !member(TRIGGERS, trigger) || !member(ORIGINS, origin)) {
                throw new IOException("暂不支持这个形状、触发方式或起点，请重新生成");
            }
            if (trigger.equals("follow") && !origin.equals("touch")) {
                throw new IOException("跟手图层的起点应为 touch");
            }
            boolean line = shape.equals("crack") || shape.equals("bolt");
            boolean ring = shape.equals("ring");
            colors = colors(data, "colors", new int[]{0xffa6f2ff, 0xfffcfaff, 0xffb693ff});
            double n = data.optDouble("count", ring ? 1 : line ? 8 : 14);
            if (!(n >= 1 && n <= (line ? 32 : 256) && n == Math.rint(n))) {
                throw new IOException("请检查每层粒子数量，裂纹和闪电最多 32，其他形状最多 256");
            }
            count = (int)n;
            x = number(data, "x", .5f, 0, 1);
            y = number(data, "y", .5f, 0, 1);
            size = number(data, "size", line ? 90 : 5, .1, 200);
            endSize = number(data, "endSize", line ? 110 : ring ? 56 : 0, 0, 200);
            life = number(data, "life", 1.3f, .1, 10);
            speed = number(data, "speed", line || ring ? 0 : 90, 0, 600);
            gravity = number(data, "gravity", 0, -800, 800);
            angle = number(data, "angle", -90, -360, 360);
            spread = number(data, "spread", 360, 0, 360);
            spin = number(data, "spin", shape.equals("shard") ? 180 : 0, -1080, 1080);
            swirl = number(data, "swirl", 0, -1080, 1080);
            wave = number(data, "wave", 0, 0, 100);
            glow = number(data, "glow", .3f, 0, 1);
            opacity = number(data, "opacity", 1, 0, 1);
            delay = number(data, "delay", 0, 0, 5);
            interval = number(data, "interval", .45f, .05, 10);
            drag = number(data, "drag", 0, 0, 5);
            if (shape.equals("polygon") != data.has("points")) throw invalid();
            JSONArray vertices = data.optJSONArray("points");
            points = new float[vertices == null ? 0 : vertices.length()];
            if (vertices != null) {
                if (points.length < 6 || points.length % 2 != 0) throw invalid();
                for (int i = 0; i < points.length; i++) {
                    double value = vertices.getDouble(i);
                    if (Math.abs(value) > 1) throw invalid();
                    points[i] = (float)value;
                }
            }
        }
    }
}
