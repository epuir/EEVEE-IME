package ime.eevee;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Compile-only preflight. An approved managed task may separately opt into TrialService. */
final class ProjectSyntax {
    private static native int compile(byte[] bytes);
    private static final Pattern START = Pattern.compile("(?i)<!--|<script\\b([^>]{0,4096})>");
    private static final Pattern END = Pattern.compile("(?i)</script\\s*>");
    private static final Pattern TYPE = Pattern.compile("(?i)\\btype\\s*=\\s*['\"]?([^'\"\\s>]*)");

    static void javascript(String body,String name) throws IOException {
        if (body.trim().isEmpty()) return;
        try {
            System.loadLibrary("eeveeautomation");
            int at = compile(body.getBytes(StandardCharsets.UTF_8));
            if (at == -1) throw new IOException("离线代码检查资源不足");
            if (at >= 0) throw new IOException(name + (at>0 ? " 第 " + at + " 行" : "")
                    + " JavaScript 语法有误。请检查引号、括号和变量声明。");
        } catch (LinkageError missing) {
            throw new IOException("此设备无法加载语法检查引擎");
        }
    }

    static void html(String html) throws IOException {
        Matcher open = START.matcher(html), close = END.matcher(html);
        int pos = 0, count = 0;
        while (open.find(pos)) {
            if (open.group(1)==null) {
                int end = html.indexOf("-->",open.end());
                if (end<0) throw new IOException("HTML 注释没有闭合");
                pos = end + 3;
                continue;
            }
            if (!close.find(open.end())) throw new IOException("script 标签没有闭合");
            pos = close.end();
            if (++count>128) throw new IOException("请合并过多的 script 标签");
            Matcher type = TYPE.matcher(open.group(1));
            if (type.find() && !type.group(1).matches("(?i)(?:(?:application|text)/(?:java|ecma)script)?")) continue;
            javascript(html.substring(open.end(),close.start()),"第 " + count + " 段脚本");
        }
        if (AutomationSpec.marked(html)) {
            org.json.JSONObject empty = new org.json.JSONObject();
            javascript(AutomationSpec.parse(html).program(empty,empty),"自动化脚本");
        }
    }
}
