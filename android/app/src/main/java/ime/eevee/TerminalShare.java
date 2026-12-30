package ime.eevee;

import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.view.WindowManager;
import android.widget.Toast;

import java.util.regex.Pattern;

/** The user reviews the exact plain text that will be handed to the system chooser. */
final class TerminalShare {
    private static final Pattern SENSITIVE = Pattern.compile(
            "-----BEGIN [\\w ]*PRIVATE KEY-----|\\b(?:sk-[\\w-]{8,}|gh[pousr]_\\w{20,}|github_pat_\\w+|AKIA[A-Z0-9]{16})"
                    + "|\\bbearer\\s+\\S+|(?:password|passwd|passcode|secret|token|api[ _-]?key|authorization|cookie"
                    + "|密码|密钥|验证码|身份证号|银行卡号|私钥|助记词|授权码)[\"'\\x60]?\\s*[:：=]"
                    + "|(?<!\\d)1[3-9]\\d{9}(?!\\d)|[\\w.+-]{1,64}@[\\w.-]+\\.[a-z]{2,}"
                    + "|[\\u202a-\\u202e\\u2066-\\u2069]", Pattern.CASE_INSENSITIVE);

    static boolean sensitive(String text) {
        return DeviceAction.pairingInput(text) || SENSITIVE.matcher(text).find();
    }

    static void preview(Page page, String label, String text) {
        if (sensitive(text)) {
            new AlertDialog.Builder(page).setTitle("请先检查分享内容")
                    .setMessage("检测到可能的密钥、个人信息、调试配对信息或隐藏字符。请先修改作品，移除后再分享。")
                    .setPositiveButton("知道了", null).show();
            return;
        }
        AlertDialog preview = new AlertDialog.Builder(page).setTitle(label)
                .setMessage("只分享下方文本，包含作品里写明的初始值。不会附带运行数据、脚本输入输出或 AI 设置。"
                        + "请确认其中没有密钥或隐私信息，再选择接收应用。\n\n" + text)
                .setNegativeButton("取消", null)
                .setPositiveButton("选择应用", (dialog, which) -> {
                    Intent share = new Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text);
                    try { page.startActivity(Intent.createChooser(share, label)); }
                    catch (ActivityNotFoundException | SecurityException denied) {
                        Toast.makeText(page, "系统暂时无法分享文本", Toast.LENGTH_LONG).show();
                    }
                }).create();
        preview.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        preview.show();
    }

    private TerminalShare() {}
}
