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
import java.util.Collections;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.regex.Pattern;

/** Declarative, bounded documents. Neither the model nor imported recipes supply executable code. */
final class MiniSpec {
    static final int LIMIT = 48_000, MAX_BLOCKS = 64;
    static final String[] KINDS = {"app", "float", "widget", "automation"};
    static final String[] NAMES = {"独立应用", "悬浮组件", "桌面组件", "自动化"};
    private static final Pattern KEY = Pattern.compile("[a-zA-Z][a-zA-Z0-9_]{0,23}");
    private static final Pattern CONTROL = Pattern.compile("[\\x00-\\x08\\x0b-\\x1f\\x7f\\u202a-\\u202e\\u2066-\\u2069]");
    final String title, subtitle, kind, source;
    final int color;
    final List<Block> blocks;
    final Rule rule;
    final Map<String, String> initial;

    static String kindName(String type) {
        for (int i = 0; i < KINDS.length; i++) if (KINDS[i].equals(type)) return NAMES[i];
        return "自动";
    }

    static boolean matches(String request) {
        return request.matches("(?is).*(小应用|小工具|小组件|桌面组件|悬浮组件|悬浮球|悬浮窗|自动化|"
                + "记账本|饮水打卡|打卡器|计分板|计数器|番茄钟|专注计时|待办清单|抽签器|随机转盘|widget|"
                + "(?:做|生成|设计|创建).{0,12}(计算器|便利贴|便签|倒计时|喝水提醒)|"
                + "(?:悬浮|桌面).{0,10}(便签|鱼缸|时钟|计时|工具|挂件|宠物|计算器)|(?:每隔|每天|摇晃|充电|电量).{0,30}(提醒|计数|打卡)).*");
    }

    static String suggest(String request) {
        if (request.matches("(?is).*(自动化|每隔|每天.{0,15}提醒|提醒我|喝水提醒|充电时|触发).*")) return "automation";
        if (request.contains("悬浮")) return "float";
        if (request.matches("(?is).*(桌面|小组件|widget).*")) return "widget";
        if (request.contains("独立")) return "app";
        return "";
    }

    static MiniSpec parse(String raw) throws IOException {
        if (raw == null || raw.length() > LIMIT + 40) throw new IOException("小应用设计不能超过 " + LIMIT + " 字");
        String text = raw.trim();
        if (text.startsWith("```") && text.endsWith("```") && text.length() >= 6)
            text = text.substring(3, text.length()-3).replaceFirst("(?i)^json", "").trim();
        if (text.length() > LIMIT || !text.startsWith("{")) throw new IOException("请提供完整的小应用 JSON");
        try (JsonReader reader = new JsonReader(new StringReader(text))) {
            JSONObject object = (JSONObject) read(reader, 0);
            require(reader.peek() == JsonToken.END_DOCUMENT, "请只保留一个设计");
            return new MiniSpec(object);
        } catch (JSONException | IllegalArgumentException | IllegalStateException | ClassCastException e) {
            throw new IOException("小应用格式有误，请检查字段与数值");
        }
    }

    private static Object read(JsonReader reader, int depth) throws IOException, JSONException {
        require(depth <= 5, "设计嵌套过深");
        switch (reader.peek()) {
            case BEGIN_OBJECT:
                reader.beginObject();
                JSONObject obj = new JSONObject();
                while (reader.hasNext()) {
                    String key = reader.nextName();
                    require(key.length() <= 24 && obj.length() < MAX_BLOCKS && !obj.has(key), "字段重复或过多");
                    obj.put(key, read(reader, depth + 1));
                }
                reader.endObject();
                return obj;
            case BEGIN_ARRAY:
                reader.beginArray();
                JSONArray arr = new JSONArray();
                while (reader.hasNext()) {
                    require(arr.length() < MAX_BLOCKS, "列表最多 " + MAX_BLOCKS + " 项");
                    arr.put(read(reader, depth + 1));
                }
                reader.endArray();
                return arr;
            case STRING:
                String value = reader.nextString();
                require(value.length() <= 240 && !CONTROL.matcher(value).find(), "每个文本限 240 字，不可含控制字符");
                return value;
            case NUMBER:
                String n = reader.nextString();
                require(n.matches("-?[0-9]{1,9}"), "数值请用 9 位以内整数");
                return Integer.parseInt(n);
            default: throw new IOException("请省略没有值的字段，开关用 0 或 1");
        }
    }

    private static void require(boolean ok, String reason) throws IOException {
        if (!ok) throw new IOException(reason);
    }

    private static void fields(JSONObject obj, String allowed) throws IOException {
        for (Iterator<String> it = obj.keys(); it.hasNext();) {
            String name = it.next();
            require(name.matches(allowed), "不支持字段「" + name + "」");
        }
    }

    private static String str(JSONObject obj, String key, String fallback, int max) throws IOException {
        if (!obj.has(key)) return fallback;
        Object value = obj.opt(key);
        require(value instanceof String && ((String) value).length() <= max, key + " 应为 " + max + " 字以内文本");
        return ((String) value).trim();
    }

    private static int integer(JSONObject obj, String key, int fallback) throws IOException {
        if (!obj.has(key)) return fallback;
        require(obj.opt(key) instanceof Integer, key + " 应为整数");
        return obj.optInt(key);
    }

    private static boolean validKey(String key) {
        return KEY.matcher(key).matches() && !key.matches("time|date|battery");
    }

    private MiniSpec(JSONObject obj) throws IOException, JSONException {
        fields(obj, "title|subtitle|kind|color|blocks|initial|rule");
        title = str(obj, "title", "", 26);
        subtitle = str(obj, "subtitle", "", 72);
        require(!title.isEmpty() && !title.contains("\n"), "请设置一个简短的标题");
        kind = str(obj, "kind", "app", 12);
        require(kind.matches("app|float|widget|automation"), "请选择小应用类型");
        String accent = str(obj, "color", "#436659", 7);
        require(accent.matches("#[A-Fa-f0-9]{6}"), "颜色格式应为 #RRGGBB");
        color = Color.parseColor(accent);
        Map<String, String> seed = new HashMap<>();
        if (obj.has("initial")) {
            JSONObject values = obj.getJSONObject("initial");
            for (Iterator<String> it = values.keys(); it.hasNext();) {
                String name = it.next();
                require(validKey(name) && (values.opt(name) instanceof String || values.opt(name) instanceof Integer),
                        "初始数据需使用英文变量名，值为文本或整数");
                seed.put(name, values.optString(name));
            }
        }
        initial = Collections.unmodifiableMap(seed);
        List<Block> contents = new ArrayList<>();
        JSONArray items = obj.getJSONArray("blocks");
        require(items.length() >= 1 && items.length() <= MAX_BLOCKS, "需要 1 至 " + MAX_BLOCKS + " 个组件");
        for (int i = 0; i < items.length(); i++) contents.add(new Block(items.getJSONObject(i), false));
        blocks = Collections.unmodifiableList(contents);
        rule = obj.has("rule") ? new Rule(obj.getJSONObject("rule")) : null;
        require(!kind.equals("automation") || rule != null, "自动化需要 rule 触发条件");
        source = obj.toString();
        require(source.length() <= LIMIT, "设计过长，请减少组件");
    }

    String describeRule() {
        if (rule == null) return "";
        if (rule.action == null) return rule.describe("");
        String name = rule.action.key;
        for (Block b : blocks) {
            if (b.key.equals(name) && !b.label.isEmpty() && b.type.matches("metric|progress|input|toggle|timer")) {
                name = "「" + b.label + "」";
                break;
            }
        }
        return rule.describe(name);
    }

    static final class Block {
        final String type, label, text, key, action;
        final int value, max;
        final List<String> options;

        Block(JSONObject b, boolean automated) throws IOException, JSONException {
            fields(b, "type|label|text|key|action|value|max|options");
            type = str(b, "type", automated ? "button" : "", 12);
            require(type.matches("text|metric|progress|button|toggle|input|clock|battery|timer|art"), "不支持组件「" + type + "」");
            label = str(b, "label", "", 54);
            key = str(b, "key", "count", 24);
            require(validKey(key), "变量名需以字母开头，仅含字母、数字和下划线，请避开 time、date、battery");
            text = str(b, "text", type.equals("metric") ? "{" + key + "}" : type.equals("art") ? "fish" : "", 240);
            value = integer(b, "value", type.equals("timer") ? 1500 : 1);
            max = integer(b, "max", type.equals("progress") ? 100 : 6);
            require(max > 0 && max <= 10000000, "max 需在 1 至 10000000 之间");
            String fallback = switch (type) {
                case "timer" -> "timer";
                case "toggle" -> "toggle";
                case "art" -> "add";
                default -> "";
            };
            action = str(b, "action", fallback, 16);
            require(action.isEmpty() || action.matches("add|set|toggle|reset|pick|cycle|random|timer|calc"), "不支持动作「" + action + "」");
            if (type.equals("button")) require(!action.isEmpty() && (automated || !label.isEmpty()), "按钮需要 label 和 action");
            else require(action.equals(fallback) || type.equals("art") && !action.isEmpty(), "该组件不支持此动作");
            if (type.equals("text")) require(!text.isEmpty(), "文字组件缺少 text");
            if (type.equals("art")) require(text.matches("fish|plant|orbit"), "互动图案可选 fish、plant、orbit");
            if (action.equals("timer")) require(value >= 1 && value <= 86400, "倒计时需为 1 至 86400 秒");
            if (action.equals("random")) require(value >= -10000000 && value <= max, "随机数范围有误");
            if (action.equals("calc")) MiniMath.validate(text);
            List<String> choices = new ArrayList<>();
            if (b.has("options")) {
                JSONArray array = b.getJSONArray("options");
                for (int i = 0; i < array.length(); i++) {
                    Object option = array.opt(i);
                    require(option instanceof String && !((String) option).trim().isEmpty() && ((String) option).length() <= 72,
                            "每个选项需为 1 至 72 字");
                    choices.add((String) option);
                }
            }
            if (action.matches("pick|cycle")) require(choices.size() >= 2, "抽签或切换至少需要两个选项");
            options = Collections.unmodifiableList(choices);
        }

        String describe(String name) {
            return switch (action) {
                case "add" -> name + (value < 0 ? " 减少 " + -(long)value : " 增加 " + value);
                case "set" -> "设置 " + name + " 为 " + (text.isEmpty() ? value : text);
                case "toggle" -> "切换 " + name;
                case "reset" -> "重置 " + name;
                case "random" -> "随机取数 " + value + " 至 " + max;
                case "pick" -> "随机抽取一项";
                case "cycle" -> "切换到下一项";
                case "timer" -> "开始或暂停 " + value + " 秒计时";
                case "calc" -> name + " = " + text;
                default -> "";
            };
        }
    }

    static final class Rule {
        final String trigger, message;
        final int value;
        final Block action;
        Rule(JSONObject obj) throws IOException, JSONException {
            fields(obj, "trigger|value|message|action");
            trigger = str(obj, "trigger", "", 15);
            value = integer(obj, "value", -1);
            message = str(obj, "message", "", 100);
            boolean valid = switch (trigger) {
                case "interval" -> value >= 10 && value <= 86400;
                case "daily" -> value >= 0 && value < 1440;
                case "batteryLow" -> value >= 1 && value < 100;
                case "charging", "unplugged", "shake" -> true;
                default -> false;
            };
            require(valid, "触发条件无效，请检查间隔秒数、每日分钟数或电量百分比");
            action = obj.has("action") ? new Block(obj.getJSONObject("action"), true) : null;
            require(action != null || !message.isEmpty(), "自动化需要一条提醒或一个本地动作");
            require(action == null || !action.action.isEmpty(), "自动化动作不能为空");
        }

        String describe(String name) {
            String when = switch (trigger) {
                case "interval" -> "每隔 " + (value % 60 == 0 ? (value / 60) + " 分钟" : value + " 秒");
                case "daily" -> "每天 " + String.format(java.util.Locale.ROOT, "%02d:%02d", value / 60, value % 60);
                case "charging" -> "接入电源时";
                case "unplugged" -> "拔掉电源时";
                case "batteryLow" -> "电量降到 " + value + "% 时";
                default -> "亮屏解锁后摇动手机时";
            };
            return when + (action == null ? "" : "，" + action.describe(name)) + (message.isEmpty() ? "" : "\n提醒「" + message + "」");
        }
    }
}
