package ime.eevee;

import java.io.IOException;
import java.util.Locale;

import org.json.JSONObject;
import org.json.JSONException;
import ime.eevee.TaskBook.Entry;

/** Effect revisions are data only. A model cannot supply code or select another effect. */
final class EffectChanges {
    static String value(int index, float value) {
        if (index != 2) return String.format(Locale.ROOT, "%.1f×", value);
        int wind = Math.round(value * 10);
        return wind == 0 ? "无风" : (wind < 0 ? "左 " : "右 ") + Math.abs(wind);
    }

    static String summary(Entry task) {
        return TaskBook.NAMES[task.sample] + "\n速度  " + value(0, task.speed)
                + (task.sample == 1 ? "    亮度  " : "    密度  ") + value(1, task.intensity)
                + (task.sample == 1 ? "" : "    风力  " + value(2, task.wind));
    }

    static String prompt(Entry task, String request, boolean revision) {
        return "伊布的手机触控特效，" + TaskBook.HINTS[task.sample] + "。原版设置\n" + summary(task)
                + "\nspeed 速度和 intensity " + (task.sample == 1 ? "亮度" : "密度")
                + "取值 0.5 到 2，保留一位小数。wind 风力为 -10 到 10 的整数，左负右正，无风为 0。"
                + (task.sample == 1 ? "此效果没有风力，wind 只能为 0。" : "")
                + (revision ? "根据用户的修改要求，只返回 JSON 对象，键为 speed、intensity、wind，均为数值。未提到的值保留。"
                        : "用中文简短回答，仅讨论以上可调参数，不执行命令。")
                + "\n用户需求\n" + request;
    }

    static Entry parse(Entry base, String answer) throws IOException {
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
        if (task.sample == 1 && words.matches(".*(吹|风|密|稀).*")
                || task.sample != 1 && words.matches(".*(亮|暗).*")) {
            throw new IOException("此特效没有这个参数，请查看原版设置。");
        }
        return task.variant().tune(rate, density, wind);
    }
}
