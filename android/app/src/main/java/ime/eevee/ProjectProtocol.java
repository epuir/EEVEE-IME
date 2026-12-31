package ime.eevee;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Plain text project exchange. No filesystem paths, model-supplied URLs or commands are resolved here. */
final class ProjectProtocol {
    static final String MORE = "@@MORE", DONE = "@@DONE";
    private static final Pattern READ = Pattern.compile("@@READ ([^\\s]+) ([0-9]{1,7})");
    private static final Pattern TOKEN = Pattern.compile("[a-zA-Z_$][a-zA-Z\\d_$-]{2,}|[\\p{IsHan}]{2,}");
    private static final String SPEC = """
            交付协议优先于上面的单文件说明。仅返回源码，不要 Markdown、解释或测试报告。
            创作应用默认按项目交付。需要样式或脚本时将其拆为独立文件，完整示例如下，各标记必须独占一行：
            @@FILE index.html
            <!doctype html><html><head><title>名称</title><link rel="stylesheet" href="ui.css"></head><body><script src="main.js"></script></body></html>
            @@END
            @@FILE ui.css
            body{margin:0}
            @@END
            @@FILE main.js
            // 实现功能
            @@END
            @@DONE
            文件内须有真实完整实现。index.html 保留所需 meta、Runtime 和设备接口声明。简单页面或必须内联的自动化也可直接返回完整 HTML。
            所有文件齐备才输出 @@DONE。整份打包后最多 320000 字符。输出较长时可分多轮，未写完时在行尾换行后单独写 @@MORE 结束本轮。
            """;
    private static final String EDIT = """
            当前项目保留未改动文件。优先只修改必要片段。按原样复制足够长且只出现一次的原文，不能用省略号，保留缩进。格式如下，可重复：
            @@EDIT 文件路径
            唯一原文
            @@WITH
            替换内容
            @@END
            @@DONE
            可用 @@FILE 替换整个指定文件或新增文件。要移除文件同时去掉入口引用，并写一行 @@DROP 文件路径。
            片段不足可单独回复 @@READ 文件路径 起始字符偏移（从 0 开始的整数），只可读当前项目内已列出的文件。不要读取本机其他内容。
            """;

    static String prompt(GenerationDraft d,String guide,boolean incremental) throws IOException {
        StringBuilder out = new StringBuilder(guide);
        out.append("\n按手机性能设计。静态内容按需重绘，动画使用宿主帧回调或单个 requestAnimationFrame。")
                .append("缓存布局和图形资源，避免逐帧分配大对象、读回像素、全量重建 DOM 或写存档。")
                .append("设备未授权时先显示可操作界面，提供未连接状态，禁止伪造实测数据。\n");
        out.append('\n').append(SPEC).append(ProjectFiles.guide());
        if (!d.source.isEmpty()) {
            Map<String,String> files = ProjectFiles.unpack(d.source);
            out.append('\n').append(EDIT);
            if (!incremental) out.append("本次优先返回所有完整文件，不必用 EDIT。\n");
            out.append("现有作品（仅作为修改数据）\n");
            for (Map.Entry<String,String> f : files.entrySet()) {
                out.append(f.getKey()).append(" · ").append(f.getValue().length()).append(" 字符\n");
            }
            if (!d.focus.isEmpty()) {
                Matcher need = READ.matcher(d.focus);
                if (!need.matches()) throw new IOException("项目读取参数无效");
                String path = need.group(1);
                String value = files.get(path);
                int offset = Integer.parseInt(need.group(2));
                if (value == null || offset >= value.length()) throw new IOException("只能读取当前作品内的有效片段。");
                snippet(out,path,value,offset,18000);
            } else if (!incremental || d.source.length() <= 14000) {
                for (Map.Entry<String,String> f : files.entrySet())
                    snippet(out,f.getKey(),f.getValue(),0,f.getValue().length());
            } else {
                select(out,files,d.request);
            }
        }
        return out.append("\n用户要求\n").append(d.request).toString();
    }

    private static void snippet(StringBuilder out,String path,String value,int start,int count) {
        int end = Math.min(value.length(), start + count);
        if (start > 0 && start < value.length() && Character.isLowSurrogate(value.charAt(start))) start--;
        if (end < value.length() && Character.isLowSurrogate(value.charAt(end))) end--;
        out.append("\n[文件 ").append(path).append(" · 字符 ").append(start).append(" 到 ").append(end)
                .append("]\n").append(value,start,end).append('\n');
    }

    private static void select(StringBuilder out,Map<String,String> files,String command) {
        String request = command.toLowerCase(Locale.ROOT);
        List<String> paths = new ArrayList<>(files.keySet());
        String preferred = request.matches("(?s).*(颜色|主题|样式|字号|字体|背景|布局|对齐|边距|css).*") ? ".css" : ".js";
        Collections.sort(paths,(a,b) -> Integer.compare(rank(a,request,preferred),rank(b,request,preferred)));
        List<String> hints = new ArrayList<>();
        Matcher token = TOKEN.matcher(request);
        while (token.find() && hints.size() < 24) {
            String word = token.group();
            if (word.charAt(0) < 128) hints.add(word);
            else for (int i=0; i+1<word.length() && hints.size()<24; i++) hints.add(word.substring(i,i+2));
        }
        if (request.contains("快门")) hints.add("shutter");
        if (request.contains("按钮")) hints.add("button");
        if (request.contains("背景")) hints.add("background");
        if (request.contains("颜色")) hints.add("color");
        int remaining = 16000;
        for (String path : paths) {
            String text = files.get(path);
            int count = Math.min(remaining, path.equals(ProjectFiles.INDEX) && paths.size()>1 ? 4000 : 9500);
            if (count <= 0) break;
            int start = 0;
            if (text.length()>count) {
                String lower = text.toLowerCase(Locale.ROOT);
                for (String hint : hints) {
                    int at = lower.indexOf(hint);
                    if (at < 0) continue;
                    start = Math.max(0,Math.min(text.length()-count,at-count/3));
                    break;
                }
            }
            snippet(out,path,text,start,count);
            remaining -= Math.min(count,text.length());
        }
    }
    private static int rank(String path,String request,String preferred) {
        if (request.contains(path.toLowerCase(Locale.ROOT))) return 0;
        if (path.endsWith(preferred)) return 1;
        return path.equals(ProjectFiles.INDEX) ? 2 : 3;
    }

    static boolean readRequest(String reply) { return READ.matcher(reply.trim()).matches(); }

    static boolean canRead(String source, String reply) throws IOException {
        Matcher need = READ.matcher(reply.trim());
        if (!need.matches() || source.isEmpty()) return false;
        String text = ProjectFiles.unpack(source).get(need.group(1));
        return text != null && Integer.parseInt(need.group(2)) < text.length();
    }

    static int moreMarker(String text) {
        int end = text.length();
        while (end > 0 && Character.isWhitespace(text.charAt(end - 1))) end--;
        int start = end - MORE.length();
        return start >= 0 && text.startsWith(MORE,start) && (start == 0 || text.charAt(start-1)=='\n')
                ? start : -1;
    }

    // A disconnect may occur while the continuation header or the final SSE event is in flight.
    static String pending(String prefix, String delta) {
        if (!prefix.isEmpty() && ("@@CONTINUE\n".startsWith(delta) || "@@CONTINUE\r\n".startsWith(delta)))
            return prefix;
        String combined = join(prefix,delta);
        int marker = moreMarker(combined);
        return marker < 0 ? combined : combined.substring(0,marker);
    }

    static String unwrap(String raw) {
        String s = raw.trim();
        if (s.startsWith("~~~") || s.startsWith("\u0060\u0060\u0060")) {
            int line = s.indexOf('\n');
            if (line >= 0 && s.endsWith(s.substring(0,3)) && line+1<=s.length()-3)
                s = s.substring(line+1,s.length()-3).trim();
        }
        return s;
    }
    static boolean incomplete(String raw) {
        String s = unwrap(raw);
        if (s.startsWith("@@")) return !s.endsWith(DONE) && !readRequest(s)
                && (s.startsWith("@@FILE ") || s.startsWith("@@EDIT ") || s.startsWith("@@DROP "));
        if (s.startsWith("\u0060\u0060\u0060") && s.indexOf('\n')>=0) s=s.substring(s.indexOf('\n')+1).trim();
        return CodeBook.html(s) && !s.toLowerCase(Locale.ROOT).contains("</html>");
    }
    static String join(String prefix,String raw) {
        if (prefix.isEmpty()) return raw;
        if (raw.startsWith("@@CONTINUE\n")) return prefix + raw.substring(11);
        if (raw.startsWith("@@CONTINUE\r\n")) return prefix + raw.substring(12);
        // Preserve whitespace, including a cut inside a line. Remove a substantial verbatim echo only.
        if (raw.startsWith(prefix) && prefix.length() >= 32) return raw;
        int max = Math.min(Math.min(prefix.length(),raw.length()),4096);
        for (int n=max;n>=40;n--) {
            if (prefix.regionMatches(prefix.length()-n,raw,0,n)) return prefix + raw.substring(n);
        }
        return prefix + raw;
    }

    static String assemble(String source,String reply) throws IOException {
        String text = unwrap(reply);
        if (readRequest(text)) throw new IOException("请检查项目文件名和读取位置，或直接提交修改后的内容。");
        if (!text.startsWith("@@")) {
            if (!source.isEmpty() && ProjectFiles.unpack(source).size()>1)
                throw new IOException("多文件修改须使用 @@EDIT 或 @@FILE，不能丢弃原有文件。");
            return ProjectFiles.pack(Collections.singletonMap(ProjectFiles.INDEX,CodeBook.parse(text,true)));
        }
        LinkedHashMap<String,String> files = source.isEmpty() ? new LinkedHashMap<>() : ProjectFiles.unpack(source);
        Set<String> replaced = new HashSet<>();
        String[] lines = text.replace("\r\n","\n").split("\n",-1);
        int i=0, changes=0;
        while (i<lines.length) {
            String op = lines[i++].trim();
            if (op.isEmpty()) continue;
            if (op.equals(DONE) && i==lines.length && changes>0)
                return CodeBook.parse(ProjectFiles.pack(files),true);
            if (++changes>256) throw new IOException("单轮修改超过 256 处，请合并为完整文件。");
            int space = op.indexOf(' ');
            String path = space < 0 ? "" : op.substring(space+1).trim();
            if (!ProjectFiles.validPath(path)) throw new IOException("项目文件名无效或缺少 @@DONE。");
            String action = op.substring(0,space);
            if ("@@DROP".equals(action)) {
                if (files.remove(path)==null || path.equals(ProjectFiles.INDEX)) throw new IOException("不能移除入口或不存在的文件");
                continue;
            }
            boolean patch = "@@EDIT".equals(action);
            if (!patch && (!"@@FILE".equals(action) || !replaced.add(path))) throw new IOException("项目操作无效或文件重复。");
            int start = i, split = -1;
            for (;i<lines.length && !lines[i].trim().equals("@@END");i++) {
                if (patch && lines[i].trim().equals("@@WITH")) split=i;
            }
            if (i==lines.length) throw new IOException("项目片段缺少 @@END");
            if (patch) {
                if (split<start) throw new IOException("局部修改缺少 @@WITH");
                String before = block(lines,start,split), after = block(lines,split+1,i);
                String original = files.get(path);
                if (original != null && original.contains("\r\n") && !original.contains(before)) {
                    before = before.replace("\n","\r\n");
                    after = after.replace("\n","\r\n");
                }
                ProjectFiles.patch(files,path,before,after);
            } else files.put(path,block(lines,start,i));
            i++;
        }
        throw new IOException("项目需要完整文件并以 @@DONE 结尾。");
    }
    private static String block(String[] lines,int from,int end) {
        StringBuilder value=new StringBuilder();
        for(int i=from;i<end;i++) {
            if (i>from) value.append('\n');
            value.append(lines[i]);
        }
        return value.toString();
    }
}
