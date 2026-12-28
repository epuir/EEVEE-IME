package ime.eevee;

import android.content.Context;
import java.io.IOException;
import java.util.Locale;
import java.util.List;
import ime.eevee.TaskBook.Entry;

/** Never attach input or runtime output to a model request. */
final class TaskRequests {
    static final String RULES = "安卓隔离环境，限时 30 秒。只能处理标准输入、打印文本结果。"
            + "没有网络、可写文件、GUI、第三方包或外部程序。支持 Python 3.14 标准库或内置 Shell。"
            + "Shell 支持变量、循环和管道，外部命令仅有 cat sort uniq wc grep head tail cut tr seq sleep date uname。"
            + "不支持 awk、sed，文件应通过标准输入读取。";
    static String title(String value) {
        String title = value.trim().replaceAll("\\s+", " ");
        int count = title.codePointCount(0, title.length());
        return count <= 18 ? title : title.substring(0, title.offsetByCodePoints(0, 17)) + "…";
    }

    static String prompt(String request, Entry previous, boolean generate) {
        return RULES + (generate ? "\n请给出一个可运行脚本。第一行仅写 Python 或 Shell，从第二行开始写完整脚本。"
                + "不用 Markdown。如果需求超出能力，第一行写「无法执行」，下一行说明原因。"
                : "\n请针对以下脚本回答问题，简明说明思路和限制。")
                + (previous == null ? "" : "\n已有脚本（" + previous.kind + "）\n" + previous.script)
                + "\n用户需求\n" + request;
    }

    static Entry generate(Context context, String request, AiProfile profile, Entry previous,
                          List<AiProfile.Turn> prior) throws IOException {
        String response = AiClient.discuss(context, prompt(request, previous, true), profile, prior);
        return parse(response, previous == null ? title(request) : title(previous.title) + " · 新版");
    }

    static Entry parse(String reply, String name) throws IOException {
        String text = reply.trim().replace("\r\n", "\n");
        int line = text.indexOf('\n');
        if (line < 1) throw new IOException("没有收到完整脚本，请换个说法。");
        String first = text.substring(0, line).trim().replace("\u0060", "").toLowerCase(Locale.ROOT);
        String code = text.substring(line + 1).trim()
                .replaceFirst("^\\x60{3}[^\\n]*\\n", "").replaceFirst("\\n?\\x60{3}$", "").trim();
        String lang;
        if (first.equals("python") || first.equals("python3")) lang = TaskBook.PYTHON;
        else if (first.equals("shell") || first.equals("sh") || first.equals("bash")) lang = TaskBook.SHELL;
        else if (first.contains("无法执行")) throw new IOException(code.isEmpty() ? "当前环境无法完成这个任务" : code);
        else throw new IOException("无法识别脚本类型，请指明使用 Shell 或 Python。");
        if (code.isEmpty() || code.length() > ScriptRunner.LIMIT || code.indexOf(0) >= 0) {
            throw new IOException("脚本为空、过长或包含无效字符");
        }
        return TaskBook.draft(name, lang, code);
    }
}
