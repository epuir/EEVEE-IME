package ime.eevee;

import android.app.AlertDialog;
import android.content.Intent;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.text.InputFilter;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import static java.nio.charset.StandardCharsets.UTF_8;

public final class TerminalActivity extends Page {
    private static final String[] SAMPLES = {
        "echo '你好，伊布！'\nprintf '苹果\\n梨\\n苹果\\n' | sort | uniq -c\necho '输入 help 查看可用命令'",
        "import sys, math\nprint('你好，伊布！')\nprint('Python', sys.version.split()[0])\nprint('圆周率', round(math.pi, 6))"
    };
    private final String[] drafts = SAMPLES.clone();
    private final Button[] modes = new Button[2];
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private int mode;
    private EditText code, input;
    private TextView result, status;
    private Button run, ask, save, example, load;
    private ScriptRunner job;
    private boolean generating;
    private String output = "";

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        LinearLayout header = row();
        Button back = button("‹", CLAY, SAND, v -> finish());
        back.setContentDescription("返回");
        header.addView(back, dp(48), dp(48));
        flex(header, text("本机终端", 23, INK, true), 14);
        ask = button("AI 写脚本", CLAY, SAND, v -> prompt());
        header.addView(ask);
        add(page, header, 0);
        add(page, text("脚本在隔离进程运行，限时 30 秒。可通过标准输入传入文本。", 14, MUTED, false), 15);
        LinearLayout tabs = row();
        for (int i = 0; i < modes.length; i++) {
            int index = i;
            modes[i] = button(i == 0 ? "Shell" : "Python 3.14", INK, SAND, v -> select(index));
            flex(tabs, modes[i], i * 8);
        }
        add(page, tabs, 15);
        LinearLayout actions = row();
        flex(actions, text("脚本", 16, INK, true), 0);
        example = button("载入示例", CLAY, PAPER, v -> {
            if (code.length() == 0) code.setText(SAMPLES[mode]);
            else new AlertDialog.Builder(this).setTitle("用示例替换当前脚本？")
                .setNegativeButton("取消", null).setPositiveButton("替换", (d, w) -> code.setText(SAMPLES[mode])).show();
        });
        actions.addView(example);
        add(page, actions, 6);
        code = editor("输入要运行的脚本", 5, 12, true);
        code.setFilters(new InputFilter[]{new InputFilter.LengthFilter(ScriptRunner.LIMIT)});
        add(page, code, 0);
        LinearLayout source = row();
        flex(source, text("标准输入", 16, INK, true), 0);
        load = button("导入文本", CLAY, PAPER, v -> startActivityForResult(
                new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                        .setType("*/*").putExtra(Intent.EXTRA_MIME_TYPES,
                                new String[]{"text/*", "application/json", "application/xml"}), 2));
        source.addView(load);
        add(page, source, 4);
        input = editor("可选，可粘贴文本或导入 UTF-8 文件", 1, 5, false);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(ScriptRunner.LIMIT)});
        add(page, input, 0);
        run = button("预览并运行", WHITE, CLAY, v -> {
            if (job != null) job.cancel();
            else preview();
        });
        add(page, run, 14);
        LinearLayout bar = row();
        status = text("输出", 16, INK, true);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        flex(bar, status, 0);
        save = button("另存文本", CLAY, PAPER, v -> startActivityForResult(new Intent(Intent.ACTION_CREATE_DOCUMENT)
                .addCategory(Intent.CATEGORY_OPENABLE).setType("text/plain")
                .putExtra(Intent.EXTRA_TITLE, "EEVEE-output.txt"), 1));
        save.setVisibility(View.GONE);
        bar.addView(save);
        add(page, bar, 16);
        result = text("等待运行", 15, 0xFFFFEACD, false);
        result.setTypeface(Typeface.MONOSPACE);
        result.setTextIsSelectable(true);
        result.setMinLines(3);
        result.setBackground(round(0xFF302720, 15));
        result.setPadding(dp(15), dp(14), dp(15), dp(14));
        add(page, result, 8);
        if (state != null) {
            drafts[0] = state.getString("sh", drafts[0]);
            drafts[1] = state.getString("py", drafts[1]);
            input.setText(state.getString("stdin", ""));
            mode = state.getInt("mode", 0);
        }
        code.setText(drafts[mode]);
        select(mode);
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        drafts[mode] = code.getText().toString();
        state.putString("sh", drafts[0]);
        state.putString("py", drafts[1]);
        state.putString("stdin", input.getText().toString());
        state.putInt("mode", mode);
    }

    private void select(int index) {
        drafts[mode] = code.getText().toString();
        mode = index;
        code.setText(drafts[mode]);
        for (int i = 0; i < modes.length; i++) {
            modes[i].setSelected(i == mode);
            modes[i].setTextColor(i == mode ? WHITE : INK);
            surface(modes[i], i == mode ? SAGE : SAND, 14);
        }
        display("输出", "", "等待运行");
    }

    private void display(String message, String text, String placeholder) {
        status.setText(message);
        output = text;
        result.setText(text.isEmpty() ? placeholder : text);
        save.setVisibility(text.isEmpty() ? View.GONE : View.VISIBLE);
    }

    private void lock(boolean busy) {
        code.setEnabled(!busy);
        input.setEnabled(!busy);
        for (Button tab : modes) tab.setEnabled(!busy);
        ask.setEnabled(!busy);
        example.setEnabled(!busy);
        load.setEnabled(!busy);
        run.setEnabled(!generating);
        run.setText(generating ? "AI 正在生成…" : busy ? "停止运行" : "预览并运行");
    }

    private void preview() {
        String script = code.getText().toString();
        String stdin = input.getText().toString();
        if (script.trim().isEmpty()) { notice("请输入脚本"); return; }
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(code.getWindowToken(), 0);
        new AlertDialog.Builder(this).setTitle("运行 " + modes[mode].getText() + " 脚本？")
            .setMessage(script + "\n\n标准输入 " + stdin.length() + " 字符。请核对脚本，只运行可信内容。")
            .setNegativeButton("返回修改", null)
            .setPositiveButton("确认运行", (dialog, which) -> {
                lock(true);
                display("运行中", "", "正在启动隔离进程…");
                job = new ScriptRunner(this, mode == 1, script, stdin, (exit, text) -> {
                    job = null;
                    if (isFinishing() || isDestroyed()) return;
                    lock(false);
                    display(exit == 0 ? "已完成" : exit == -1 ? "已停止" : "退出码 " + exit, text, "没有输出");
                    scroll.post(() -> scroll.smoothScrollTo(0, Math.max(0, result.getTop() - dp(64))));
                });
                job.start();
            }).show();
    }

    private void prompt() {
        if (!AiClient.isConfigured(this)) {
            startActivity(new Intent(this, AiSettingsActivity.class));
            return;
        }
        String language = mode == 0 ? "内置 Shell（支持 Bash 语法及 cat sort uniq wc grep head tail cut tr seq date uname）" : "Python 3.14";
        EditText request = editor("例如，统计标准输入中出现最多的五个词", 2, 6, false);
        new AlertDialog.Builder(this).setTitle("用 AI 写 " + modes[mode].getText())
            .setMessage("只发送你填写的需求和运行环境说明。生成后可预览替换，不会自动执行。")
            .setView(request).setNegativeButton("取消", null)
            .setPositiveButton("发送需求", (d, w) -> {
                String task = request.getText().toString().trim();
                if (task.isEmpty()) { notice("请填写需求"); return; }
                generating = true;
                lock(true);
                io.execute(() -> {
                    try {
                        String draft = AiClient.ask(getApplicationContext(),
                            "只给出可直接执行的 " + language + " 脚本，不加 Markdown。"
                            + "安卓隔离进程，无网络、不可写文件、无第三方包。通过标准输入读取文本，打印结果。需求：" + task)
                            .trim().replaceFirst("^\\x60{3}[^\\n]*\\n", "").replaceFirst("\\n\\x60{3}$", "");
                        if (draft.isEmpty() || draft.length() > ScriptRunner.LIMIT) throw new IOException("脚本为空或过长");
                        runOnUiThread(() -> {
                            if (isFinishing() || isDestroyed()) return;
                            generating = false;
                            lock(false);
                            new AlertDialog.Builder(this).setTitle("用生成的脚本替换编辑区？")
                                .setMessage(draft).setNegativeButton("放弃", null)
                                .setPositiveButton("填入编辑区", (a, b) -> code.setText(draft)).show();
                        });
                    } catch (IOException e) {
                        runOnUiThread(() -> {
                            if (isFinishing() || isDestroyed()) return;
                            generating = false;
                            lock(false);
                            notice(e.getMessage());
                        });
                    }
                });
            }).show();
    }

    @Override protected void onActivityResult(int request, int code, Intent data) {
        super.onActivityResult(request, code, data);
        if (code != RESULT_OK || data == null || data.getData() == null) return;
        Uri uri = data.getData();
        if (!"content".equals(uri.getScheme())) { notice("请选择系统文件"); return; }
        if (request == 2) {
            io.execute(() -> importText(uri));
            return;
        }
        if (request != 1) return;
        String text = output;
        if (text.isEmpty()) { notice("输出已失效，请重新运行并保存"); return; }
        io.execute(() -> {
            try (OutputStream stream = getContentResolver().openOutputStream(uri, "wt")) {
                if (stream == null) throw new IOException();
                stream.write(text.getBytes(UTF_8));
            } catch (IOException | RuntimeException e) {
                runOnUiThread(() -> notice("无法保存到所选位置"));
                return;
            }
            runOnUiThread(() -> notice("已保存输出"));
        });
    }

    private void importText(Uri uri) {
        try (InputStream stream = getContentResolver().openInputStream(uri)) {
            if (stream == null) throw new IOException();
            InputStreamReader reader = new InputStreamReader(stream, UTF_8.newDecoder());
            char[] buffer = new char[2048];
            StringBuilder text = new StringBuilder();
            for (int n; (n = reader.read(buffer)) != -1;) {
                if (text.length() + n > ScriptRunner.LIMIT) {
                    runOnUiThread(() -> notice("文本超过 24000 字符，未导入"));
                    return;
                }
                text.append(buffer, 0, n);
            }
            if (text.length() > 0 && text.charAt(0) == '\ufeff') text.deleteCharAt(0);
            if (text.indexOf("\u0000") >= 0) throw new IOException();
            runOnUiThread(() -> {
                if (isFinishing() || isDestroyed() || job != null || generating) return;
                if (input.length() == 0) input.setText(text);
                else new AlertDialog.Builder(this).setTitle("用文件内容替换标准输入？")
                        .setNegativeButton("取消", null)
                        .setPositiveButton("替换", (d, w) -> input.setText(text)).show();
            });
        } catch (IOException | RuntimeException e) {
            runOnUiThread(() -> notice("无法读取，请选择 UTF-8 文本文件"));
        }
    }

    private void notice(String message) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show();
    }

    @Override protected void onDestroy() {
        super.onDestroy();
        if (job != null) job.cancel();
        io.shutdownNow();
    }
}
