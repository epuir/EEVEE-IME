package ime.eevee;

import java.io.IOException;
import java.util.Locale;

import org.json.JSONObject;
import org.json.JSONException;
import ime.eevee.TaskBook.Entry;

/** Revisions keep their runtime. Never send drawing code to the terminal. */
final class EffectChanges {
    static String value(int index, float value) {
        if (index != 2) return String.format(Locale.ROOT, "%.1f×", value);
        int wind = Math.round(value * 10);
        return wind == 0 ? "无风" : (wind < 0 ? "左 " : "右 ") + Math.abs(wind);
    }

    static String summary(Entry task) {
        return (task.sample >= 0 ? TaskBook.NAMES[task.sample] : task.title + "  ·  " + task.hint())
                + "\n速度  " + value(0, task.speed)
                + (task.hasIntensity() ? (task.sample == 1 ? "    亮度  " : "    密度  ") + value(1, task.intensity) : "")
                + (task.hasWind() ? "    风力  " + value(2, task.wind) : "");
    }

    static String prompt(Entry task, String request, boolean revision) {
        return prompt(task, request, revision, null);
    }

    static String prompt(Entry task, String request, boolean revision, VisualCapabilities caps) {
        if (task.creative != null) {
            String context = "\n当前设置\n" + summary(task) + "\n现有特效源码\n" + task.creative.format()
                    + "\n本次要求\n" + request;
            return revision ? CreativeProgram.prompt("在下面的源码基础上修改，保留未要求改变的细节，沿用滑块设置。"
                    + "返回完整新版，不给补丁或省略号。" + context, caps)
                    : (caps == null ? "" : caps.effectGuide(true))
                    + "请用中文简短讨论这个特效的设计与实现，不执行代码。\n" + CreativeProgram.api(caps) + context;
        }
        String guide = caps == null ? "" : caps.effectGuide(false);
        if (task.program != null) {
            return guide + (revision ? "按最新要求修改特效设计，保留未要求改变的图层和细节。返回完整新设计，使用新的简短名称。"
                    + "外部速度、密度和风力滑块会沿用，不写入 JSON。\n" + EffectProgram.rules()
                    : "讨论这幅特效的设计和修改方法，用简短中文回答问题，不执行代码。\n" + EffectProgram.schema())
                    + "\n当前设计\n" + summary(task) + "\n" + task.program.source + "\n用户需求\n" + request;
        }
        return guide + "伊布的手机触控特效，" + task.hint() + "。原版设置\n" + summary(task)
                + "\nspeed 速度和 intensity " + (task.sample == 1 ? "亮度" : "密度")
                + "取值 0.5 到 2，保留一位小数。wind 风力为 -10 到 10 的整数，左负右正，无风为 0。"
                + (task.sample == 1 ? "此效果没有风力，wind 只能为 0。" : "")
                + (revision ? "如果仅修改这些参数，返回仅含 speed、intensity、wind 的 JSON 数值对象，未提到的值保留。"
                        + "若需要其他图形、颜色或运动，请参照原版意境重新设计图层，不能保留原生场景的内部物件。使用下面的格式。\n"
                        + EffectProgram.rules()
                        : "用中文简短回答，可建议重新创作分层特效或调节原有参数，不执行命令。")
                + "\n用户需求\n" + request;
    }

    static Entry parse(Entry base, String answer) throws IOException {
        if (base.creative != null) {
            Entry copy = TaskBook.creative(CreativeProgram.parse(answer));
            return copy.tune(base.speed, base.intensity, base.wind);
        }
        if (base.program != null || answer.contains("\"layers\"")) {
            Entry copy = EffectDesigns.parse(answer);
            return base.program == null ? copy : copy.tune(base.speed, base.intensity, base.wind);
        }
        try {
            String json = answer.trim().replaceFirst("^\\x60{3}(?:json)?\\s*", "").replaceFirst("\\x60{3}$", "");
            JSONObject data = new JSONObject(json);
            float speed = (float)data.getDouble("speed");
            float amount = (float)data.getDouble("intensity");
            float wind = (float)data.getDouble("wind");
            if (data.length() == 3 && speed >= .5f && speed <= 2 && amount >= .5f && amount <= 2
                    && wind >= -10 && wind <= 10 && (base.sample != 1 || wind == 0)) {
                return base.variant().tune(Math.round(speed * 10) / 10f, Math.round(amount * 10) / 10f,
                        Math.round(wind) / 10f);
            }
        } catch (JSONException invalid) { /* Reject malformed model responses. */ }
        throw new IOException("未收到有效的特效参数，请换个说法。");
    }

    static String suggestion(Entry task) {
        if (!task.hasIntensity()) return "快一点";
        return (task.intensity >= 1.5f ? (task.sample == 1 ? "暗" : "稀") : (task.sample == 1 ? "亮" : "密"))
                + "一点，速度保持不变";
    }

    static Entry offline(Entry task, String request) throws IOException {
        String words = request.trim().replaceAll("[，。,！!\\s]", "").replace("速度保持不变", "");
        float rate = task.speed, density = task.intensity, wind = task.wind;
        switch (words) {
            case "更慢": case "慢一点": case "慢一些": rate = Math.max(.5f, rate - .3f); break;
            case "更快": case "快一点": case "快一些": rate = Math.min(2, rate + .3f); break;
            case "密一点": case "亮一点": density = Math.min(2, density + .5f); break;
            case "稀一点": case "暗一点": density = Math.max(.5f, density - .5f); break;
            case "向左吹": wind = -.6f; break;
            case "向右吹": wind = .6f; break;
            case "无风": wind = 0; break;
            default: throw new IOException("离线可试试「慢一点」或「" + suggestion(task) + "」。其他修改可配置 AI 后再生成。");
        }
        if ((!task.hasWind() && words.matches(".*(吹|风).*"))
                || (!task.hasIntensity() && words.matches(".*(亮|暗|密|稀).*"))
                || task.sample == 1 && words.matches(".*(密|稀).*")
                || task.sample != 1 && words.matches(".*(亮|暗).*")) {
            throw new IOException("此特效没有这个参数，请查看原版设置。");
        }
        return task.variant().tune(rate, density, wind);
    }
}
