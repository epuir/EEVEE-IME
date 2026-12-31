package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.text.InputType;
import android.text.TextUtils;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;

/** Local dummy strings only. No credential is saved, paired or sent to a service. */
final class ScreenshotChecks {
    static void run(Instrumentation test) throws Exception {
        Page page = (Page) test.startActivitySync(new Intent(test.getTargetContext(), AiSettingsActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            FutureTask<Void> review = new FutureTask<>(() -> {
                check(!secure(page.getWindow()), "AI settings initially capturable");
                EditText key = password(page.page);
                check(key != null, "actual API key field retains password input type");
                masked(key, "sk-testonly12345");
                check(!secure(page.getWindow()), "masked key permits capture");
                key.setText("");
                EditText pin = new EditText(page);
                pin.setInputType(InputType.TYPE_CLASS_NUMBER | InputType.TYPE_NUMBER_VARIATION_PASSWORD);
                ScreenPrivacy.mask(pin);
                masked(pin, "615904");
                return null;
            });
            test.runOnMainSync(review);
            review.get();
            reviewDialog(test, page);
        } finally {
            test.runOnMainSync(page::finish);
            test.waitForIdleSync();
        }

        Page terminal = (Page) test.startActivitySync(new Intent(test.getTargetContext(), TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            test.runOnMainSync(() -> {
                Window window = terminal.getWindow();
                EditText request = terminal.findViewById(R.id.terminal_request);
                String original = request.getText().toString();
                request.setText("帮我说明配对码和 API 密钥的作用");
                check(!secure(window), "credential names are not values");
                request.setText("if (token == null) return;  密码：••••••");
                check(!secure(window), "comparison and masked placeholder");
                request.setText("https://test:dummy@example.com/");
                check(secure(window), "credentials in service URL");
                request.setText("例子sk-testonly12345");
                check(secure(window), "raw key in terminal");
                request.setText("");
                check(!secure(window), "cleared terminal");
                request.setText(original);
            });
        } finally {
            test.runOnMainSync(terminal::finish);
            test.waitForIdleSync();
        }
    }

    private static void reviewDialog(Instrumentation test, Page page) throws Exception {
        FutureTask<FutureTask<Void>> open = new FutureTask<>(() -> openReview(page));
        test.runOnMainSync(open);
        open.get().get(5, TimeUnit.SECONDS);
    }

    private static FutureTask<Void> openReview(Page page) {
        LinearLayout review = new LinearLayout(page);
        EditText code = new EditText(page);
        TextView input = new TextView(page);
        review.addView(code);
        review.addView(input);
        code.setText("echo hello");
        input.setText("配对端口 44000");
        Prompt dialog = new Prompt.Builder(page).setTitle("确认脚本").setMessage("请核对脚本").setView(review).show();
        // show() returns before Android attaches the new window. Wait for a real view callback.
        FutureTask<Void> checks = new FutureTask<>(() -> {
            check(review.isAttachedToWindow(), "review attached");
            verifyReview(page, dialog, review, code, input);
            return null;
        });
        review.post(checks);
        return checks;
    }

    private static void verifyReview(Page page, Prompt dialog, LinearLayout review, EditText code, TextView input) {
        try {
            Window window = dialog.getWindow();
            check(!secure(window), "ordinary script review");
            code.setText("password='dummy'");
            check(secure(window) && !secure(page.getWindow()), "window-scoped protection");
            input.setText("配对码 615904");
            code.setText("echo hello");
            check(secure(window), "other raw field still shown");
            input.setVisibility(View.GONE);
            review.getViewTreeObserver().dispatchOnGlobalLayout();
            check(!secure(window), "collapsed raw field");
            input.setVisibility(View.VISIBLE);
            review.getViewTreeObserver().dispatchOnGlobalLayout();
            check(secure(window), "expanded raw field");
            review.removeView(input);
            check(!secure(window), "detached raw field");
            dialog.setMessage("Authorization: Bearer testonly01234");
            check(secure(window), "late dialog update");
            dialog.setMessage("请核对脚本");
            check(!secure(window), "normal dialog again");
        } finally {
            dialog.dismiss();
        }
    }

    private static void masked(EditText field, String value) {
        check(KeyboardService.isPassword(field.getInputType()), "password type");
        CharSequence visible = field.getTransformationMethod().getTransformation(field.getText(), field);
        for (int i = 0; i < value.length(); ++i) {
            field.getText().append(value.charAt(i));
            check(visible.length() == i + 1 && visible.charAt(i) == '•', "no last character flash");
        }
        char[] drawn = new char[value.length()];
        TextUtils.getChars(visible, 0, visible.length(), drawn, 0);
        check(new String(drawn).matches("•+") && visible.toString().equals(new String(drawn)), "only dots drawn");
        check(value.contentEquals(field.getText()), "actual input preserved");
        field.getText().delete(0, 1);
        check(visible.length() == value.length() - 1 && "••".contentEquals(visible.subSequence(0, 2)), "live mask");
    }

    private static EditText password(View view) {
        if (view instanceof EditText field && KeyboardService.isPassword(field.getInputType())) return field;
        if (view instanceof ViewGroup group) for (int i = 0; i < group.getChildCount(); i++) {
            EditText field = password(group.getChildAt(i));
            if (field != null) return field;
        }
        return null;
    }

    private static boolean secure(Window window) {
        return (window.getAttributes().flags & WindowManager.LayoutParams.FLAG_SECURE) != 0;
    }

    private static void check(boolean ok, String why) {
        if (!ok) throw new AssertionError("Screen privacy: " + why);
    }
}
