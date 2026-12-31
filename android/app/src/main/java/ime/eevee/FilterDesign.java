package ime.eevee;

import android.graphics.Color;
import android.util.JsonReader;
import android.util.JsonToken;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.StringReader;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Pattern;

/** A bounded stack of native layers and an optional system color request. */
final class FilterDesign {
    static final String[] TYPES = {"tint", "gradient", "vignette", "grain", "lines", "glow",
            "leak", "rain", "mist", "glass", "scratches"};
    private static final EnumSet<Signal> SIGNALS = EnumSet.of(Signal.TILT, Signal.LIGHT, Signal.NEAR,
            Signal.ACCEL, Signal.GYRO, Signal.MAGNET, Signal.COMPASS, Signal.PRESSURE, Signal.BATTERY);
    private static final Pattern TITLE = Pattern.compile("[\\p{L}\\p{N}\\p{M}\\p{So} ·•_（）()—\\-]+");
    private static final Pattern HEX = Pattern.compile("#[a-fA-F0-9]{6}");
    private static final Pattern INTEGER = Pattern.compile("-?(?:0|[1-9][0-9]{0,2})");
    // Android's JsonReader can accept non-JSON escapes even in strict mode.
    private static final Pattern BAD_ESCAPE = Pattern.compile("\\\\(?![\"\\\\/bfnrt]|u[0-9a-fA-F]{4})");
    private static final Pattern CONTROL = Pattern.compile("[\\x00-\\x08\\x0B\\x0C\\x0E-\\x1F]");
    static final int MAX_SOURCE = 32_768, MAX_LAYERS = 24;

    final String title;
    final int strength;
    final List<Layer> layers;
    final SystemTone tone;

    FilterDesign(String title, int strength, List<Layer> layers) {
        this(title, strength, layers, null);
    }

    FilterDesign(String title, int strength, List<Layer> layers, SystemTone tone) {
        if (!validTitle(title)) throw new IllegalArgumentException("请用 1 至 24 个字命名滤镜");
        if (layers == null || (tone == null && layers.isEmpty()) || layers.size() > MAX_LAYERS) {
            throw new IllegalArgumentException("每个滤镜需要 1 至 " + MAX_LAYERS + " 个图层");
        }
        this.title = title.trim();
        this.strength = range(strength, 0, 100);
        this.tone = tone;
        // The layer editor and preset swatches require a first layer even for a system-only design.
        this.layers = layers.isEmpty()
                ? Collections.singletonList(layer("tint", 0xF39848, 0xFFDDA8, 0, 50, 0, 0))
                : Collections.unmodifiableList(new ArrayList<>(layers));
        if (this.layers.contains(null)) throw new IllegalArgumentException("图层不能为空");
    }

    FilterDesign withTone(SystemTone value) {
        return new FilterDesign(title, strength, layers, value);
    }

    static boolean validTitle(String title) {
        return title != null && !title.trim().isEmpty() && title.codePointCount(0, title.length()) <= 24
                && TITLE.matcher(title).matches();
    }

    static final class Layer {
        final String type;
        final int color, color2, opacity, size, angle, speed, react;
        final Signal signal;

        Layer(String type, int color, int color2, int opacity, int size, int angle, int speed,
              Signal signal, int react) {
            if (!Arrays.asList(TYPES).contains(type)) throw new IllegalArgumentException("不支持的滤镜图层");
            if (signal != null && !SIGNALS.contains(signal)) throw new IllegalArgumentException("滤镜不支持该感应");
            this.type = type;
            this.color = color | 0xff000000;
            this.color2 = color2 | 0xff000000;
            this.opacity = range(opacity, 0, 100);
            this.size = range(size, 1, 100);
            this.angle = range(angle, 0, 359);
            this.speed = range(speed, 0, 100);
            this.signal = signal;
            this.react = range(react, -100, 100);
        }
    }

    private static int range(int value, int min, int max) {
        if (value < min || value > max) throw new IllegalArgumentException("滤镜参数超出范围");
        return value;
    }

    static String label(String type) {
        return switch (type) {
            case "tint" -> "纯色";
            case "gradient" -> "渐变";
            case "vignette" -> "暗角";
            case "grain" -> "颗粒";
            case "lines" -> "扫描线";
            case "glow" -> "光晕";
            case "leak" -> "漏光";
            case "rain" -> "雨滴";
            case "mist" -> "薄雾";
            case "glass" -> "玻璃";
            case "scratches" -> "划痕";
            default -> throw new IllegalArgumentException("不支持的滤镜图层");
        };
    }

    private static Layer layer(String type, int color, int color2, int opacity, int size, int angle, int speed) {
        return new Layer(type, color, color2, opacity, size, angle, speed, null, 0);
    }

    static Layer defaultLayer(String type) {
        return switch (type) {
            case "tint" -> layer(type, 0xF39848, 0xFFDDA8, 38, 50, 0, 0);
            case "gradient" -> layer(type, 0x327AA6, 0xA1F8DB, 46, 50, 112, 0);
            case "vignette" -> layer(type, 0x120F23, 0x41314B, 72, 50, 0, 0);
            case "grain" -> layer(type, 0xFFF4DC, 0x21182B, 45, 30, 0, 0);
            case "lines" -> layer(type, 0x052E2A, 0x94FFD0, 60, 28, 0, 0);
            case "glow" -> layer(type, 0xFFF5AC, 0xFF9787, 72, 64, 310, 14);
            case "leak" -> layer(type, 0xFE6139, 0xFFC762, 82, 55, 168, 16);
            case "rain" -> layer(type, 0xDBF6FF, 0x799CCD, 78, 44, 8, 28);
            case "mist" -> layer(type, 0xE6FFF8, 0xB6C7E5, 72, 70, 6, 15);
            case "glass" -> layer(type, 0xE4FFF8, 0xAFE8F2, 74, 52, 20, 0);
            case "scratches" -> layer(type, 0xFFEDC8, 0x35221D, 52, 58, 89, 12);
            default -> throw new IllegalArgumentException("不支持的滤镜图层");
        };
    }

    private static FilterDesign preset(String title, int strength, Layer... layers) {
        return new FilterDesign(title, strength, Arrays.asList(layers));
    }

    private static final List<FilterDesign> PRESETS = Collections.unmodifiableList(Arrays.asList(
            preset("琥珀夜读", 86,
                    defaultLayer("tint"),
                    new Layer("tint", 0x351708, 0x763412, 55, 50, 0, 0, Signal.LIGHT, -92),
                    layer("vignette", 0x281607, 0x492108, 61, 36, 0, 0)),
            preset("海盐微光", 78,
                    defaultLayer("gradient"),
                    new Layer("glow", 0xF8FFE8, 0x6CFBE5, 84, 72, 235, 0, Signal.TILT, 75),
                    layer("grain", 0xEFFFE9, 0x193A5A, 30, 18, 0, 0)),
            preset("雨夜车窗", 86,
                    layer("gradient", 0x101733, 0x376485, 58, 50, 90, 0),
                    layer("glow", 0xFFB780, 0xDC4687, 67, 42, 45, 12),
                    defaultLayer("rain"), defaultLayer("vignette")),
            preset("银幕旧梦", 84,
                    layer("tint", 0xA77239, 0xF9D992, 42, 50, 0, 0),
                    layer("vignette", 0x29140A, 0x552610, 83, 62, 0, 0),
                    layer("grain", 0xFFF7D0, 0x241A11, 55, 44, 0, 18),
                    defaultLayer("scratches")),
            preset("落日漏光", 83,
                    layer("gradient", 0x6E438F, 0xF68B52, 50, 50, 74, 0),
                    defaultLayer("leak"), defaultLayer("glow"), defaultLayer("grain")),
            preset("薄荷玻璃", 76,
                    layer("gradient", 0x86EDBD, 0x5487DE, 38, 50, 35, 0),
                    defaultLayer("glass"),
                    layer("glow", 0xEDFFFA, 0x65FFE3, 54, 34, 315, 0)),
            preset("极光漫游", 89,
                    layer("tint", 0x0B194E, 0x36337C, 46, 50, 0, 0),
                    layer("leak", 0x763CFF, 0xD261F7, 77, 76, 325, 18),
                    new Layer("glow", 0x34FFBF, 0x38B9F8, 85, 83, 208, 24, Signal.GYRO, 80)),
            preset("青磷扫描", 82,
                    layer("tint", 0x108A66, 0x4ADFA1, 35, 50, 0, 0),
                    defaultLayer("lines"),
                    layer("vignette", 0x061713, 0x1C443A, 80, 62, 0, 0),
                    layer("grain", 0x91FFD2, 0x0A1909, 36, 17, 0, 14)),
            preset("山岚晨雾", 77,
                    layer("gradient", 0x557374, 0xFFCC9C, 42, 50, 80, 0),
                    layer("glow", 0xFFE7A2, 0xF2A377, 65, 47, 262, 0),
                    defaultLayer("mist")),
            preset("月下墨蓝", 90,
                    layer("gradient", 0x0D1638, 0x1C3152, 60, 50, 105, 0),
                    layer("vignette", 0x03081C, 0x192751, 78, 54, 0, 0))
    ));

    static List<FilterDesign> presets() { return PRESETS; }

    static FilterDesign parse(String text) throws IOException {
        if (text == null || text.isEmpty() || text.length() > MAX_SOURCE) {
            throw new IOException("滤镜配方为空或过长，请精简后重试");
        }
        if (CONTROL.matcher(text).find() || BAD_ESCAPE.matcher(text).find()) throw invalid();
        text = text.trim();
        if (text.startsWith("```") && text.endsWith("```") && text.length() >= 6) {
            text = text.substring(3, text.length() - 3).trim().replaceFirst("(?i)^json\\s*", "");
        }
        try (JsonReader reader = new JsonReader(new StringReader(text))) {
            reader.setLenient(false);
            String title = null;
            int strength = -1;
            SystemTone tone = null;
            List<Layer> layers = new ArrayList<>();
            Set<String> fields = new HashSet<>();
            reader.beginObject();
            while (reader.hasNext()) {
                String key = reader.nextName();
                if (!fields.add(key)) throw invalid();
                switch (key) {
                    case "title" -> title = string(reader);
                    case "strength" -> strength = integer(reader);
                    case "system" -> tone = readTone(reader);
                    case "layers" -> {
                        reader.beginArray();
                        while (reader.hasNext()) {
                            if (layers.size() >= MAX_LAYERS) throw new IOException("滤镜最多支持 " + MAX_LAYERS + " 个图层");
                            layers.add(readLayer(reader));
                        }
                        reader.endArray();
                    }
                    default -> throw invalid();
                }
            }
            reader.endObject();
            if (reader.peek() != JsonToken.END_DOCUMENT) throw invalid();
            return new FilterDesign(title, strength, layers, tone);
        } catch (IllegalStateException | IllegalArgumentException | JSONException
                 | android.util.MalformedJsonException | java.io.EOFException bad) {
            throw invalid();
        }
    }

    private static SystemTone readTone(JsonReader reader) throws IOException {
        int saturation = -1, warmth = 0, react = 0;
        Signal signal = null;
        Set<String> fields = new HashSet<>();
        reader.beginObject();
        while (reader.hasNext()) {
            String key = reader.nextName();
            if (!fields.add(key)) throw invalid();
            switch (key) {
                case "saturation" -> saturation = range(integer(reader), 0, 100);
                case "warmth" -> warmth = range(integer(reader), 1, 100);
                case "signal" -> {
                    if (reader.peek() == JsonToken.NULL) reader.nextNull();
                    else signal = Signal.valueOf(string(reader));
                }
                case "react" -> react = integer(reader);
                default -> throw invalid();
            }
        }
        reader.endObject();
        if (signal == null && react != 0) throw invalid();
        if (signal != null && !fields.contains("react")) react = 60;
        return new SystemTone(saturation, warmth, signal, react);
    }

    // Read only scalar values. A nested array or object is rejected without traversing it.
    private static Layer readLayer(JsonReader reader) throws IOException, JSONException {
        JSONObject data = new JSONObject();
        reader.beginObject();
        while (reader.hasNext()) {
            String key = reader.nextName();
            if (data.has(key)) throw invalid();
            switch (key) {
                case "type" -> data.put(key, string(reader));
                case "color", "color2" -> {
                    String hex = string(reader);
                    if (!HEX.matcher(hex).matches()) throw new IOException("请用 #RRGGBB 格式的颜色");
                    data.put(key, Color.parseColor(hex));
                }
                case "opacity", "size", "angle", "speed", "react" -> data.put(key, integer(reader));
                case "signal" -> {
                    if (reader.peek() == JsonToken.NULL) {
                        reader.nextNull();
                        data.put(key, JSONObject.NULL);
                    } else {
                        data.put(key, string(reader));
                    }
                }
                default -> throw invalid();
            }
        }
        reader.endObject();
        Layer d = defaultLayer(data.getString("type"));
        Signal signal = data.isNull("signal") ? null : Signal.valueOf(data.getString("signal"));
        return new Layer(d.type, data.optInt("color", d.color), data.optInt("color2", d.color2),
                data.optInt("opacity", d.opacity), data.optInt("size", d.size), data.optInt("angle", d.angle),
                data.optInt("speed", d.speed), signal, data.optInt("react", signal == null ? 0 : 60));
    }

    private static String string(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.STRING) throw invalid();
        return reader.nextString();
    }

    private static int integer(JsonReader reader) throws IOException {
        if (reader.peek() != JsonToken.NUMBER) throw invalid();
        String value = reader.nextString();
        if (!INTEGER.matcher(value).matches()) throw invalid();
        return Integer.parseInt(value);
    }

    private static IOException invalid() {
        return new IOException("滤镜配方格式有误，请检查图层和参数后重试");
    }

    private static String hex(int color) {
        return String.format(Locale.ROOT, "#%06X", color & 0xffffff);
    }

    String encode() {
        try {
            JSONArray list = new JSONArray();
            for (Layer layer : layers) {
                list.put(new JSONObject().put("type", layer.type)
                        .put("color", hex(layer.color)).put("color2", hex(layer.color2))
                        .put("opacity", layer.opacity).put("size", layer.size)
                        .put("angle", layer.angle).put("speed", layer.speed)
                        .put("signal", layer.signal == null ? JSONObject.NULL : layer.signal.name())
                        .put("react", layer.react));
            }
            JSONObject recipe = new JSONObject().put("title", title).put("strength", strength).put("layers", list);
            if (tone != null) {
                JSONObject system = new JSONObject();
                if (tone.saturation >= 0) system.put("saturation", tone.saturation);
                if (tone.warmth > 0) system.put("warmth", tone.warmth);
                if (tone.signal != null) system.put("signal", tone.signal.name()).put("react", tone.react);
                recipe.put("system", system);
            }
            return recipe.toString();
        } catch (JSONException impossible) {
            throw new IllegalStateException(impossible);
        }
    }

    static String prompt(String request, FilterDesign base, VisualCapabilities caps) {
        if (base != null) {
            // A saved recipe may refer to hardware or system controls the current device cannot use.
            try { base = FilterCompatibility.adapt(base, caps.normal, caps.channels).design; }
            catch (IOException noVisibleLayer) { base = null; }
        }
        return """
                为伊布设计 Android 全局滤镜。普通悬浮窗在其他应用上方绘制半透明图层，触摸穿透，无法获取触点或屏幕内容。
                悬浮窗无法重映射底图颜色、锐化下层像素或控制系统模糊与亮度。用叠色和纹理近似所需氛围，保持文字清晰。
                只返回一个完整 JSON 对象，不加说明、代码、链接、Markdown 或额外字段。所有数值均为十进制整数。
                顶层必填 title（简短中文名，1 至 24 字）、strength（悬浮图层总强度 0..100，建议 70..90）、layers（1 至 24 层，后盖前）。优先用少量图层表现，避免多层高速动画。
                每层必填 type。可选 tint 纯色、gradient 渐变、vignette 暗角、grain 颗粒、lines 扫描线、glow 光晕、
                leak 漏光、rain 雨滴、mist 薄雾、glass 玻璃反光、scratches 划痕。
                每层其余字段可省略。color 和 color2 均为 #RRGGBB 字符串，分别为主色和辅色，颗粒建议一明一暗。
                opacity 强度 0..100，纯色建议 25..55，渐变 35..60，暗角 60..85，纹理 30..55，光效、雨雾与玻璃 50..85。
                size 1..100，越大则范围越大或线距越宽。angle 0..359 度，渐变从左向右为 0、向下为 90，光晕和漏光靠右为 0、靠下为 90。
                扫描线与划痕水平为 0、竖直为 90，雨滴竖直为 0，玻璃建议 20。speed 0..100，静止用 0，微动用 10..30。
                """ + caps.filterGuide() + (base == null ? "按需求从头设计。" :
                "请修改下面的配方，以本机能力为限，保留其余细节，返回完整新版。\n" + base.encode())
                + "\n用户需求\n" + request;
    }
}
