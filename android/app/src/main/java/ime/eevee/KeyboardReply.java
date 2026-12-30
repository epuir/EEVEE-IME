package ime.eevee;

import android.util.JsonReader;
import android.util.JsonToken;

import java.io.IOException;
import java.io.StringReader;
import java.util.ArrayList;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** A keyboard result is either a single body, selectable drafts, or a question for the user. */
final class KeyboardReply {
    static final String GUIDE = """
            你是伊布输入法的文字助手。用户要在当前应用填写文字。
            代写聊天回复、评论、文案、取名或需要多个可选答案时，默认给三条能独立使用、内容或语气确有差异的候选。
            把最合适的一条放在首位。仅缺风格偏好时直接给出不同成品。用户指定数量时遵照要求，最多十条。避免虚构用户的经历、关系或承诺。
            多条候选仅返回这种 JSON 对象 {"options":[{"label":"简短","text":"第一条正文"},{"label":"自然","text":"第二条正文"},{"label":"轻松","text":"第三条正文"}]}。
            label 是简短的区别说明，text 只有可直接填入的完整正文，不带序号、标签、额外引号或点评。
            如果缺少关键信息，无法写出可用回复，返回 {"question":"需要用户补充的问题","options":[]}。可在 options 给出供用户补充指令的简短选择。
            若要求只给一个、翻译或改写一段原文、回答单一事实、写步骤清单或代码，按要求直接输出单条正文，不使用以上格式。用户明确要多版时提供候选。
            不要给候选或问题添加 Markdown 围栏。没有提供的屏幕内容不可假设。
            """;
    private static final int MAX = 10;
    private static final Pattern ENVELOPE = Pattern.compile("^\\{\\s*\"(?:options|question|scene)\"\\s*:");
    private static final Pattern NUMBERED = Pattern.compile("^(?:\\*\\*)?(\\d{1,2})[、.)）．]\\s*(.+)$");
    private static final Pattern LABEL = Pattern.compile("^(?:\\*\\*)?([^：:*\\n]{1,8})(?:\\*\\*)?[：:](?:\\*\\*)?\\s*(.+)$");
    private static final Pattern STYLE = Pattern.compile(".*(版|型|风|式|简短|礼貌|自然|委婉|直接|轻松|正式|友好|幽默|热情|简洁|真诚)");
    private static final Pattern CHOICES = Pattern.compile("回复|怎么回|如何回|代写|评论|候选|选项|取名|起名|文案|几条|几种|多个版本|[二两三四五六七八九十2-9]版");
    private static final Pattern SINGLE = Pattern.compile("(?:只|仅)(?:要|需)?(?:给我?|给出|写|回复?|返回|提供|推荐)?[一1](?:个|条|种|句|版|位)");
    private static final Pattern WHOLE = Pattern.compile("步骤|清单|教程|流程|代码");
    private static final Pattern JSON_REQUEST = Pattern.compile("json", Pattern.CASE_INSENSITIVE);

    static final class Option {
        final String type, label, text;
        Option(String label, String text) { this("", label, text); }
        Option(String type, String label, String text) {
            this.type = type;
            this.label = label;
            this.text = text;
        }

        String caption() {
            return type.isEmpty() ? label : label.isEmpty() || label.equals(type) ? type : type + " · " + label;
        }
    }

    final String question;
    final List<Option> options;
    final boolean searchTerms;
    private enum Kind { TEXT, SEARCH, CREATOR }
    private final Kind kind;

    private KeyboardReply(String question, List<Option> options) {
        this(question, options, Kind.TEXT);
    }

    private KeyboardReply(String question, List<Option> options, Kind kind) {
        this.question = question;
        this.options = options;
        this.kind = kind;
        this.searchTerms = kind != Kind.TEXT;
    }

    boolean creatorNames() { return kind == Kind.CREATOR; }
    boolean asks() { return !question.isEmpty(); }
    boolean selectable() { return !asks() && options.size() > 1; }
    String body(int index) { return asks() ? null : options.get(index).text; }

    static KeyboardReply single(String body) {
        return new KeyboardReply("", java.util.Collections.singletonList(new Option("", body)));
    }

    private static final Pattern PROSE = Pattern.compile(
            "[。！？?!，；;：{}\\[\\]\\r\\n]|你可以|可以看|可以试试|推荐你|我推荐|搜一下|搜一搜|可以搜|建议搜|搜.*就有|请问|你想|你说的|https?://");

    private static String term(String candidate) {
        String value = candidate.trim().replaceFirst("^(?:关键词|搜索词|搜索关键词)[：:]\\s*", "")
                .replaceAll("^[“\"「]+|[”\"」]+$", "").trim();
        if (value.isEmpty() || value.length() > 64 || PROSE.matcher(value).find()
                || (value.length() > 28 && value.matches(".*[\\u4e00-\\u9fff].*"))) return "";
        return value;
    }

    // Validate again locally. A provider can ignore the search prompt and return a full reply
    // or an unrelated clarification. Neither belongs in the host's search box.
    static KeyboardReply forEditor(InputScene scene, String instruction, String raw) throws IOException {
        return forEditor(scene, instruction, raw, null);
    }

    static KeyboardReply forEditor(InputScene scene, String instruction, String raw, List<WebPage> sources) throws IOException {
        KeyboardReply result;
        try {
            result = parse(instruction, raw, scene.search());
        } catch (IOException invalid) {
            if (scene != InputScene.UP_SEARCH) throw invalid;
            result = single("");
        }
        if (!scene.search() && !(scene == InputScene.GENERAL && result.searchTerms)) return result;
        InputScene scope = scene.search() ? scene : InputScene.SEARCH;
        String target = SearchIntent.target(scope, instruction);
        if (target.isEmpty() && result.creatorNames() && scope.supports("作者")) target = "作者";
        boolean people = SearchIntent.person(target);
        List<Option> terms = new ArrayList<>();
        if (!result.asks() && !(scene == InputScene.UP_SEARCH && result.kind == Kind.SEARCH)) {
            for (Option item : result.options) {
                String type = item.type.isEmpty() ? target : item.type;
                if (type.equals("用户") && scope.supports("作者") && !scope.supports("用户")) type = "作者";
                if (type.equals("作者") && scope.supports("频道") && !scope.supports("作者")) type = "频道";
                if (type.equals("作者") && scope.supports("开发者") && !scope.supports("作者")) type = "开发者";
                if (!type.isEmpty() && !scope.supports(type)) continue;
                if (!target.isEmpty() && !type.equals(target) && !(SearchIntent.person(type) && people)) continue;
                String value = SearchIntent.person(type) ? CreatorSearch.nickname(item.text) : term(item.text);
                if (value.isEmpty() || !SearchIntent.usable(type, value, instruction, sources)) continue;
                add(terms, type, item.label, value);
            }
        }
        if (terms.isEmpty() && sources != null) throw new IOException("来源中没有合适的候选，请换一批或修改关键词");
        if (people && terms.isEmpty()) {
            if (scene == InputScene.UP_SEARCH) CreatorSearch.addDefaults(instruction, terms);
            if (terms.isEmpty()) throw new IOException("没得到符合条件的账号昵称，请重试或换个描述");
        }
        if (terms.isEmpty() && SearchIntent.exact(target)) throw new IOException("没有找到具体名称，请补充条件或试试联网查找");
        if (terms.isEmpty()) {
            String query = instruction.trim().replaceFirst("^(?:请)?(?:帮我|给我|我想)?(?:搜索一下|搜一下|搜索|搜一搜|查一下|找一下|找找|找|搜|推荐)(?:几个|一些|一下)?\\s*", "");
            query = term(query.replaceFirst("[。！？!?]+$", ""));
            if (query.startsWith("提炼所选图片") || query.equals(scene.shortcut) || query.isEmpty()) {
                throw new IOException("没有得到可用的搜索词，请简短描述想找的内容");
            }
            add(terms, "原关键词", query);
        }
        if (SINGLE.matcher(instruction).find()) terms = java.util.Collections.singletonList(terms.get(0));
        boolean names = people || terms.stream().allMatch(option -> SearchIntent.person(option.type));
        return new KeyboardReply("", terms, names ? Kind.CREATOR : Kind.SEARCH);
    }

    static KeyboardReply parse(String instruction, String raw) throws IOException {
        return parse(instruction, raw, false);
    }

    private static KeyboardReply parse(String instruction, String raw, boolean search) throws IOException {
        String text = raw.trim();
        if (text.isEmpty()) throw invalid();
        String json = text;
        if (text.startsWith("~~~") || text.startsWith("\u0060\u0060\u0060")) {
            String fence = text.substring(0, 3);
            int line = text.indexOf('\n');
            if (line > 0 && line < text.length() - 3 && text.endsWith(fence)) {
                json = text.substring(line + 1, text.length() - 3).trim();
            }
        }
        boolean single = !search && SINGLE.matcher(instruction).find();
        boolean choices = search || CHOICES.matcher(instruction).find();
        if (!choices && JSON_REQUEST.matcher(instruction).find()) return single(text);
        if (ENVELOPE.matcher(json).find()) {
            KeyboardReply result = read(json);
            return single && !result.asks()
                    ? new KeyboardReply("", java.util.Collections.singletonList(result.options.get(0)), result.kind)
                    : result;
        }
        if (choices && !WHOLE.matcher(instruction).find()) {
            KeyboardReply list = numbered(text);
            if (list != null) return single ? single(list.body(0)) : list;
        }
        return single(text);
    }

    // Read a shallow schema only. Never let transport fields, labels or a question reach commitText.
    private static KeyboardReply read(String json) throws IOException {
        List<Option> options = new ArrayList<>();
        String question = "";
        Kind kind = Kind.TEXT;
        try (JsonReader reader = new JsonReader(new StringReader(json))) {
            reader.beginObject();
            while (reader.hasNext()) {
                String key = reader.nextName();
                if (key.equals("scene")) {
                    kind = switch (reader.nextString()) {
                        case "search" -> Kind.SEARCH;
                        case "creator" -> Kind.CREATOR;
                        default -> Kind.TEXT;
                    };
                } else if (key.equals("question")) {
                    question = reader.nextString().trim();
                } else if (key.equals("options")) {
                    reader.beginArray();
                    while (reader.hasNext()) {
                        String type = "", label = "", body = "";
                        if (reader.peek() == JsonToken.STRING) {
                            body = reader.nextString();
                        } else {
                            reader.beginObject();
                            while (reader.hasNext()) {
                                switch (reader.nextName()) {
                                    case "text" -> body = reader.nextString();
                                    case "label" -> label = reader.nextString();
                                    case "type" -> {
                                        if (reader.peek() == JsonToken.STRING) type = SearchIntent.type(reader.nextString());
                                        else reader.skipValue();
                                    }
                                    default -> reader.skipValue();
                                }
                            }
                            reader.endObject();
                        }
                        add(options, type, label, body);
                    }
                    reader.endArray();
                } else reader.skipValue();
            }
            reader.endObject();
            if (reader.peek() != JsonToken.END_DOCUMENT || (question.isEmpty() && options.isEmpty())) throw invalid();
        } catch (IOException | IllegalArgumentException | IllegalStateException bad) {
            throw invalid();
        }
        return new KeyboardReply(question, options, kind);
    }

    // Some compatible providers ignore the JSON instruction. Split only a complete sequence
    // of numbered answers, never ordinary paragraphs or a set of steps in an explanation.
    private static KeyboardReply numbered(String text) {
        List<Option> options = new ArrayList<>();
        int next = 1;
        boolean intro = false;
        for (String line : text.split("\\n")) {
            line = line.trim();
            if (line.isEmpty()) continue;
            Matcher row = NUMBERED.matcher(line);
            if (!row.matches()) {
                if (next == 1 && !intro && (line.endsWith("：") || line.endsWith(":"))) {
                    intro = true;
                    continue;
                }
                return null;
            }
            if (next > MAX || !Integer.toString(next).equals(row.group(1))) return null;
            next++;
            String body = row.group(2).trim();
            Matcher label = LABEL.matcher(body);
            if (label.matches() && (body.startsWith("**") || STYLE.matcher(label.group(1)).matches())) {
                add(options, label.group(1), label.group(2));
            } else add(options, "", body);
        }
        return options.size() > 1 ? new KeyboardReply("", options) : null;
    }

    private static void add(List<Option> options, String label, String text) {
        add(options, "", label, text);
    }

    private static void add(List<Option> options, String type, String label, String text) {
        text = text.trim();
        if (text.isEmpty() || options.size() >= MAX) return;
        for (Option option : options) if (option.text.equals(text)) return;
        label = label.trim();
        if (label.length() > 12 || label.contains("\n")) label = "";
        options.add(new Option(type, label, text));
    }

    private static IOException invalid() {
        return new IOException("回复选项不完整，请重试或指定「只给一条」");
    }
}
