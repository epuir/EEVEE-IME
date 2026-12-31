package ime.eevee;

import android.util.JsonReader;
import android.util.JsonToken;

import java.io.IOException;
import java.io.StringReader;
import java.util.Locale;
import java.util.Collections;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Source envelope only. JavaScript must run exclusively in the isolated drawing worker. */
final class CreativeProgram {
    static final int MAX_SOURCE = 240_000;
    static final int MAX_ANSWER = MAX_SOURCE + 1000;
    private static final Pattern HEADER = Pattern.compile("(?i)^//\\s*EEVEE\\s+(\\S+)(?:\\s+(.+))?$");
    private static final Pattern DRAW = Pattern.compile("\\bfunction\\s+draw\\s*\\(");
    private static final Pattern GL = Pattern.compile("\\bgl\\s*\\.|\\bgl_(?:FragColor|Position)\\b");
    private static final Pattern WIND = Pattern.compile("\\bwind\\b");
    private static final Pattern INTENSITY = Pattern.compile("\\bintensity\\b");
    private static final Pattern FENCE = Pattern.compile("(?i)^\\x60{3}(?:js|javascript|json)?\\s*");

    final String title, engine, source;
    final Set<Signal> signals;

    private CreativeProgram(String title, String engine, String source) {
        this.title = title;
        this.engine = engine;
        this.source = source;
        signals = Collections.unmodifiableSet(Signal.requested(source));
    }

    String format() {
        return "// EEVEE " + engine + " " + title + "\n" + source;
    }

    boolean usesTilt() { return signals.contains(Signal.TILT); }
    boolean usesWind() { return WIND.matcher(source).find(); }
    boolean usesIntensity() { return INTENSITY.matcher(source).find(); }

    static CreativeProgram of(String title, String engine, String source) throws IOException {
        if (source == null || source.length() > MAX_SOURCE || source.indexOf(0) != -1) {
            throw new IOException("请提供不超过 " + MAX_SOURCE + " 字符的完整特效代码");
        }
        String body = source.trim();
        if (body.startsWith("<") || body.startsWith("#!") || !DRAW.matcher(body).find()) {
            throw new IOException("请提供包含 function draw(f) 的 JavaScript 画布代码");
        }
        String type = engine == null ? "" : engine.trim().toLowerCase(Locale.ROOT);
        if (type.isEmpty()) type = GL.matcher(body).find() ? "webgl" : "2d";
        if (!"2d".equals(type) && !"webgl".equals(type) && !"webgl2".equals(type)) {
            throw new IOException("绘图引擎请使用 2d、webgl 或 webgl2");
        }
        String name = title == null ? "" : title.trim();
        if (name.isEmpty()) name = "2d".equals(type) ? "画布特效" : "webgl2".equals(type) ? "WebGL 2 特效" : "WebGL 特效";
        if (name.codePointCount(0, name.length()) > 24 || name.matches("(?s).*[\\p{C}\\p{Zl}\\p{Zp}].*")) {
            throw new IOException("请使用不超过 24 个字的单行特效名称");
        }
        return new CreativeProgram(name, type, body);
    }

    static boolean looksLikeCode(String input) {
        if (input == null) return false;
        String text = input.trim();
        if (text.startsWith("{")) return text.contains("\"source\"");
        return text.startsWith("// EEVEE") || text.startsWith("\u0060\u0060\u0060")
                || DRAW.matcher(text).find();
    }

    static CreativeProgram parse(String answer) throws IOException {
        if (answer == null || answer.length() > MAX_ANSWER) throw new IOException("特效内容为空或过长，请精简后重试");
        String text = answer.replace("\r\n", "\n").replace('\r', '\n').trim();
        if (text.startsWith("\u0060\u0060\u0060")) {
            if (!text.endsWith("\u0060\u0060\u0060") || text.length() < 6) {
                throw new IOException("特效代码不完整，请重新生成");
            }
            text = FENCE.matcher(text.substring(0, text.length() - 3)).replaceFirst("").trim();
        }
        if (text.startsWith("{")) return parseObject(text);
        int newline = text.indexOf('\n');
        if (newline > 0) {
            Matcher heading = HEADER.matcher(text.substring(0, newline));
            if (heading.matches()) return of(heading.group(2), heading.group(1), text.substring(newline + 1));
        }
        return of(null, null, text);
    }

    private static CreativeProgram parseObject(String text) throws IOException {
        String title = null, engine = null, source = null;
        try (JsonReader reader = new JsonReader(new StringReader(text))) {
            reader.beginObject();
            while (reader.hasNext()) {
                String field = reader.nextName();
                if (reader.peek() != JsonToken.STRING) throw new IllegalStateException();
                if ("title".equals(field) && title == null) title = reader.nextString();
                else if ("engine".equals(field) && engine == null) engine = reader.nextString();
                else if ("source".equals(field) && source == null) source = reader.nextString();
                else throw new IllegalStateException();
            }
            reader.endObject();
            if (reader.peek() != JsonToken.END_DOCUMENT || source == null) throw new IllegalStateException();
        } catch (IOException | IllegalStateException invalid) {
            throw new IOException("画布 JSON 需要 source 字符串，可另含 title 和 engine");
        }
        return of(title, engine, source);
    }

    static String api() {
        return api(null);
    }

    static String api(VisualCapabilities caps) {
        StringBuilder signals = new StringBuilder();
        for (Signal s : Signal.values()) {
            if (caps != null && !caps.drawing.contains(s)) continue;
            String units = switch (s) {
                case TILT -> "向右和向下 -1..1";
                case ACCEL -> "含重力 m/s²，摇晃强度 0..1";
                case GYRO -> "rad/s，用 dt 积分";
                case MAGNET -> "μT";
                case COMPASS -> "磁北 0 度";
                case LIGHT -> "lx，可用 log1p 压缩";
                case NEAR -> "布尔";
                case PRESSURE -> "hPa 和相对高度米";
                case BATTERY -> "电量 0..1、充电布尔值、温度 ℃";
                case STEPS -> "本次步数";
                case MIC -> "音量和低中高频 0..1";
                case CAMERA -> "后摄平均亮度 0..1";
                case SPEED -> "速度 m/s，区别于 f.speed";
            };
            signals.append("f.").append(s.available).append(" 对应 f.").append(String.join("、f.", s.fields))
                    .append("（").append(s.title).append("，").append(units);
            if (s.sensitive()) signals.append("，仅限应用内用户主动授权开启");
            signals.append("）。\n");
        }
        return """
                Android 上的离线 Worker 每帧调用顶层 function draw(f) { ... }。允许顶层变量保存状态、辅助函数和自写着色器。
                f.canvas 是 OffscreenCanvas。f.w、f.h 是实际像素宽高，可能随全屏和旋转改变。禁止修改画布尺寸。
                f.t 为累计秒数，f.dt 为帧间隔秒数，均已计入 f.speed。f.x、f.y 为触点像素坐标，初始在中心。f.down 为持续按住，f.tap 只在按下首帧为真。
                f.stroke 是本帧新增的有序单指路径数组，每项 {x,y,phase}，单位像素，phase 为 start、move、end 或 cancel。快速划线请逐点处理，没移动时数组可能为空。持续按住请看 f.down，松手后物体继续运动。
                可同时组合下列实时感应。按需直接写 f.字段名，禁止拼接字段名。每组先检查 Available 布尔值，未开启、无硬件、暂无读数时为假，请用触摸或自动动画替代。数值缺省 0，布尔缺省 false。
                """ + signals + """
                多个信号分别降级，缺一项仍有画面。平滑处理噪声，触发型动作加冷却。不能读取照片、录音、经纬度或控制硬件。
                f.intensity 范围 0.5 到 2，用于密度或强度。f.wind 范围 -1 到 1，用于左右风力。每帧自行清屏。f.overlay 为真时必须保持背景透明，只画稀疏前景。
                引擎 2d 使用 f.ctx 绘制，配平 save 和 restore。webgl 使用 f.gl（WebGL 1），编译和链接着色器仅一次，使用 GLSL ES 1.00，处理 viewport 和分辨率变化。
                webgl2 优先 WebGL 2，检查 f.glVersion===2 后再用 GLSL ES 3.00、实例化或多目标渲染；若为 1，使用独立的 WebGL 1 简化路径。流体等跨帧模拟用交替纹理，预先检查浮点附件扩展与完整性。按 f.quality（0.5~1）调整细节。
                复用粒子、缓冲区和静态图层，避免每帧读回像素、分配大数组或反复创建资源。
                无 DOM、外部库、网络、文件、计时器或原生接口。禁止使用 window、document、import、eval、postMessage 或自行调度帧。限制粒子数量和循环次数。
                按需在 draw(f) 中直接使用 f.sound，按触点、碰撞、感应变化触发声音。持续变化请调节同一个音色，避免每帧重新触发。静音时画面和交互也须正常。
                """ + SynthBus.api("f.sound");
    }

    static String prompt(String command) {
        return prompt(command, null);
    }

    static String prompt(String command, VisualCapabilities caps) {
        return (caps == null ? "" : caps.effectGuide(true)) + """
                请为手机创作完整可交互的 JavaScript 特效。根据需求选择合适的绘图引擎，兼顾构图、层次、动态细节与移动端性能。
                首行严格为 // EEVEE 2d 简短中文名 或 // EEVEE webgl 简短中文名 或 // EEVEE webgl2 简短中文名。第二行起为完整代码，不要 Markdown、HTML、JSON 或解释。
                优先实现用户指定的玩法或视觉效果。除非明确要求光点、粒子或拖尾，避免把交互简化成点击闪光。画出有辨识度的主体、环境和动作细节。
                让手势持续改变场景。比如拖动画出的道路能让车行驶，水波能托动物体，投食后鱼会追赶、吃掉并成长。按题意选合适的规则，不照搬例子。
                游戏要有明确目标、可操作的起点、成功与失败反馈、重试或下一关。物理运动用固定小步长和碰撞响应，限制每帧子步数。非游戏需求不用强加关卡或文字。
                启动即有内容。以短边为参考，适应横竖屏和全屏切换，尺寸变化时保留场景状态。悬浮模式没有真实触点，透明背景上保留传感器交互。
                """ + api(caps) + "\n创作需求\n" + command;
    }
}
