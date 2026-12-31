package ime.eevee;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * A project is compiled to the same offline document used by previews, launchers and exports.
 * Only the original resource tag is encoded. The executable text itself is the editable file,
 * so there is no secondary copy of the source to drift out of sync or bypass the host policy.
 * Resource names are keys in a map, never file paths or URLs opened by the host.
 */
final class ProjectFiles {
    static final String INDEX = "index.html";
    private static final String BEGIN = "<!--eevee:file:v1:", END = "<!--/eevee:file:v1-->";
    private static final Pattern COMPONENT = Pattern.compile("[\\p{L}\\p{N}_-][\\p{L}\\p{N}_.-]*");
    private static final Pattern TAG = Pattern.compile("<([a-zA-Z][a-zA-Z0-9:_-]*)(?=[\\s/>])");
    private static final Pattern ATTR = Pattern.compile(
            "\\s+([^\\s/=\"'<>]+)(?:\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s\"'<>]+)))?");
    private static final Pattern SCRIPT_END = Pattern.compile("(?i)</script(?=[\\s/>])");
    private static final Pattern STYLE_END = Pattern.compile("(?i)</style(?=[\\s/>])");
    private static final Pattern RAW_END = Pattern.compile("(?i)</(script|style|title|textarea|xmp|iframe|noscript)\\s*>");

    private ProjectFiles() {}

    static int count(String html) {
        int count = 1, at = 0;
        while ((at = html.indexOf(BEGIN, at)) >= 0) {
            count++;
            at += BEGIN.length();
        }
        return count;
    }

    static String guide() {
        return """
                项目入口为 index.html，可拆分 .css 和 .js 文件。路径用字母、数字、下划线、短横线和点，可用 / 分目录，不用绝对路径或 ..。
                每个附加文件在入口恰好引用一次。示例 <link rel="stylesheet" href="styles/main.css">，在 </body> 前放 <script src="main.js"></script>。
                CSS、JS 文件只写原文，无标签。按依赖顺序引入普通脚本，无外链、import、async 或 defer。运行时会内联到同一离线页面。
                """;
    }

    static boolean validPath(String path) {
        if (INDEX.equals(path)) return true;
        if (path == null || path.length() > 180 || !(path.endsWith(".css") || path.endsWith(".js"))) return false;
        for (String part : path.split("/", -1))
            if (!COMPONENT.matcher(part).matches() || part.endsWith(".")) return false;
        return true;
    }

    static void patch(Map<String,String> files, String path, String before, String after) throws IOException {
        String text = files.get(path);
        if (!validPath(path) || text == null) throw new IOException("要修改的项目文件不存在");
        if (before == null || before.isEmpty() || after == null)
            throw new IOException("请提供非空的原文片段和替换内容");
        int start = text.indexOf(before);
        if (start < 0) throw new IOException(path + " 中找不到原文，请基于当前版本修改");
        if (text.indexOf(before, start + 1) >= 0) throw new IOException(path + " 中原文匹配多处，请多提供几行上下文");
        if ((long) text.length() - before.length() + after.length() > CodeBook.LIMIT) throw tooLarge();
        files.put(path, text.substring(0, start) + after + text.substring(start + before.length()));
    }

    static String pack(Map<String,String> files) throws IOException {
        String html = files.get(INDEX);
        if (html == null || html.trim().isEmpty()) throw new IOException("项目需要 index.html 入口");
        long size = 0;
        for (Map.Entry<String,String> file : files.entrySet()) {
            String value = file.getValue();
            if (!validPath(file.getKey()) || value == null || value.indexOf('\0') >= 0)
                throw new IOException("项目文件路径或正文无效");
            if ((size += value.length()) > CodeBook.LIMIT) throw tooLarge();
            if (value.contains(BEGIN) || value.contains(END)) throw new IOException("文件中含保留的项目分隔符");
        }
        List<Reference> refs = references(html);
        if (refs.isEmpty() && files.size() == 1) return html;
        Map<String,String> unused = new LinkedHashMap<>(files);
        unused.remove(INDEX);
        StringBuilder result = new StringBuilder((int) size);
        int offset = 0;
        for (Reference ref : refs) {
            String content = unused.remove(ref.path);
            if (content == null) throw new IOException((files.containsKey(ref.path) ? "请只引用一次 " : "缺少项目文件 ") + ref.path);
            ref.check(content);
            String tag = html.substring(ref.start, ref.end);
            result.append(html, offset, ref.start).append(BEGIN).append(encode(tag)).append("-->")
                    .append(ref.open).append(content).append(ref.close).append(END);
            if (result.length() > CodeBook.LIMIT) throw tooLarge();
            offset = ref.end;
        }
        if (!unused.isEmpty()) throw new IOException("请在 index.html 中引用 " + unused.keySet().iterator().next());
        result.append(html, offset, html.length());
        if (result.length() > CodeBook.LIMIT) throw tooLarge();
        return result.toString();
    }

    static LinkedHashMap<String,String> unpack(String html) throws IOException {
        LinkedHashMap<String,String> files = new LinkedHashMap<>();
        files.put(INDEX, html);
        if (!html.contains(BEGIN) && !html.contains(END)) return files;
        StringBuilder index = new StringBuilder();
        int offset = 0, pos;
        while ((pos = html.indexOf(BEGIN, offset)) >= 0) {
            index.append(html, offset, pos);
            int marker = html.indexOf("-->", pos + BEGIN.length());
            if (marker < 0) throw damaged();
            String tag;
            try {
                String label = html.substring(pos + BEGIN.length(), marker);
                tag = new String(Base64.getDecoder().decode(label), StandardCharsets.UTF_8);
                if (!encode(tag).equals(label)) throw damaged();
            } catch (IllegalArgumentException bad) { throw damaged(); }
            List<Reference> refs = references(tag);
            if (refs.size() != 1) throw damaged();
            Reference ref = refs.get(0);
            if (ref.start != 0 || ref.end != tag.length() || files.containsKey(ref.path)
                    || !html.startsWith(ref.open, marker + 3)) throw damaged();
            int from = marker + 3 + ref.open.length();
            int end = html.indexOf(END, from);
            if (end < from + ref.close.length() || !html.startsWith(ref.close, end - ref.close.length())) throw damaged();
            String content = html.substring(from, end - ref.close.length());
            if (content.contains(BEGIN)) throw damaged();
            ref.check(content);
            files.put(ref.path, content);
            index.append(tag);
            offset = end + END.length();
        }
        index.append(html, offset, html.length());
        if (index.indexOf(END) != -1) throw damaged();
        files.put(INDEX, index.toString());
        return files;
    }

    private static String encode(String text) {
        return Base64.getEncoder().encodeToString(text.getBytes(StandardCharsets.UTF_8));
    }

    private static IOException tooLarge() { return new IOException("打包后的项目不能超过 " + CodeBook.LIMIT + " 字符"); }
    private static IOException damaged() { return new IOException("项目的文件标记不完整，已保留原源码"); }

    static void add(Map<String,String> files, String path) throws IOException {
        if (!validPath(path) || INDEX.equals(path)) throw new IOException("请输入相对路径，如 main.js 或 styles/main.css");
        if (files.containsKey(path)) throw new IOException("项目中已有同名文件");
        String html = files.get(INDEX);
        if (html.trim().isEmpty()) html = "<!doctype html>\n<html>\n<head>\n<title>我的程序</title>\n</head>\n<body>\n</body>\n</html>";
        boolean linked = false;
        for (Reference ref : references(html)) if (ref.path.equals(path)) linked = true;
        if (!linked) {
            boolean js = path.endsWith(".js");
            String line = js ? "<script src=\"" + path + "\"></script>" : "<link rel=\"stylesheet\" href=\"" + path + "\">";
            int position = findClose(html, js ? "body" : "head");
            if (position < 0 && js) position = findClose(html, "html");
            if (position < 0 && !js) {
                // Short legacy documents often omit <head>. Keep the doctype and <html>
                // at the start of the document so the result is still a recognizable app.
                Matcher root = Pattern.compile("(?i)<html(?=[\\s>])").matcher(html);
                if (root.find()) position = afterTag(html, root.end());
                else if (html.regionMatches(true, 0, "<!doctype", 0, 9))
                    position = afterTag(html, 9);
            }
            if (position < 0) position = js ? html.length() : 0;
            html = html.substring(0, position) + line + "\n" + html.substring(position);
        }
        if (html.length() > CodeBook.LIMIT) throw tooLarge();
        files.put(INDEX, html);
        files.put(path, "");
    }

    static void remove(Map<String,String> files, String path) throws IOException {
        if (INDEX.equals(path) || !files.containsKey(path)) throw new IOException("不能删除入口文件");
        String html = files.get(INDEX);
        StringBuilder index = new StringBuilder();
        int offset = 0;
        for (Reference ref : references(html)) {
            if (!path.equals(ref.path)) continue;
            index.append(html, offset, ref.start);
            offset = ref.end;
        }
        files.put(INDEX, index.append(html, offset, html.length()).toString());
        files.remove(path);
    }

    private static int findClose(String html, String tag) {
        int last = -1;
        Matcher matcher = Pattern.compile("(?i)</" + tag + "\\s*>").matcher(html);
        while (matcher.find()) last = matcher.start();
        return last;
    }

    private static final class Reference {
        final int start, end;
        final String path, open, close;

        Reference(int start, int end, String url, String extra, boolean script) throws IOException {
            this.start = start;
            this.end = end;
            path = url.startsWith("./") ? url.substring(2) : url;
            if (!validPath(path) || !path.endsWith(script ? ".js" : ".css"))
                throw new IOException("只支持项目内的相对路径 " + (script ? ".js" : ".css") + " 文件");
            open = (script ? "<script" : "<style") + extra + ">";
            close = script ? "</script>" : "</style>";
        }

        void check(String body) throws IOException {
            if ((path.endsWith(".js") ? SCRIPT_END : STYLE_END).matcher(body).find())
                throw new IOException(path + " 含 HTML 结束标签，请转义字符串中的斜杠");
        }
    }

    // Only inspect tags in HTML text, never literal tags inside comments, attributes or JS.
    // The untrusted document still executes solely in the existing sandbox with its CSP.
    private static List<Reference> references(String html) throws IOException {
        List<Reference> refs = new ArrayList<>();
        Matcher tag = TAG.matcher(html), close = RAW_END.matcher(html);
        int i = 0;
        while ((i = html.indexOf('<', i)) >= 0) {
            if (html.startsWith("<!--", i)) {
                int end = html.indexOf("-->", i + 4);
                if (end < 0) break;
                i = end + 3;
                continue;
            }
            if (!tag.region(i, html.length()).lookingAt()) { i++; continue; }
            String name = tag.group(1).toLowerCase(Locale.ROOT);
            int begin = i, attrs = tag.end();
            i = afterTag(html, attrs);
            int openingEnd = i;
            boolean script = name.equals("script");
            if (script || name.equals("style") || name.equals("title") || name.equals("textarea")
                    || name.equals("iframe") || name.equals("noscript") || name.equals("xmp")) {
                close.region(i, html.length());
                int closeAt = -1;
                while (close.find()) if (name.equalsIgnoreCase(close.group(1))) {
                    closeAt = close.end();
                    break;
                }
                if (closeAt < 0) throw new IOException("请补全 " + name + " 结束标签");
                i = closeAt;
            }
            if (!script && !name.equals("link")) continue;
            int end = openingEnd - 1;
            if (!script && html.charAt(end - 1) == '/') end--;
            Map<String,String> fields = new HashMap<>();
            StringBuilder extra = new StringBuilder();
            Matcher attr = ATTR.matcher(html);
            int p = attrs;
            while (p < end) {
                if (!attr.region(p, end).lookingAt()) {
                    if (html.substring(p, end).trim().isEmpty()) break;
                    throw new IOException("请检查 " + name + " 标签中的属性或引号");
                }
                String key = attr.group(1).toLowerCase(Locale.ROOT);
                String value = attr.group(2) != null ? attr.group(2) : attr.group(3) != null ? attr.group(3)
                        : attr.group(4) != null ? attr.group(4) : "";
                if (fields.put(key, value) != null) throw new IOException("请删除 " + name + " 上重复的属性");
                if (!(script ? key.equals("src") : key.equals("href") || key.equals("rel"))) extra.append(attr.group());
                p = attr.end();
            }
            if (script && fields.containsKey("src")) {
                if (!html.substring(openingEnd, close.start()).trim().isEmpty()) throw new IOException("引用脚本时 script 标签内应留空");
                refs.add(new Reference(begin, i, fields.get("src"), extra.toString(), true));
            } else if (!script && "stylesheet".equalsIgnoreCase(fields.getOrDefault("rel", "").trim())) {
                refs.add(new Reference(begin, i, fields.getOrDefault("href", ""), extra.toString(), false));
            }
        }
        return refs;
    }

    private static int afterTag(String text, int start) throws IOException {
        char quote = 0;
        for (int i = start; i < text.length(); i++) {
            char c = text.charAt(i);
            if (quote != 0) {
                if (c == quote) quote = 0;
            } else if (c == '"' || c == '\'') quote = c;
            else if (c == '>') return i + 1;
        }
        throw new IOException("请检查 index.html 中未闭合的标签");
    }
}
