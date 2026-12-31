package ime.eevee;

import android.os.Build;
import android.text.Editable;
import android.text.GetChars;
import android.text.TextWatcher;
import android.text.method.PasswordTransformationMethod;
import android.view.View;
import android.view.ViewGroup;
import android.view.ViewTreeObserver;
import android.view.Window;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.EditText;
import android.widget.TextView;

import java.util.Arrays;
import java.util.HashSet;
import java.util.Set;
import java.util.regex.Pattern;

/** Mask dedicated secrets. Keep reviewable code intact and protect only windows showing likely credentials. */
final class ScreenPrivacy {
    private static final int SECURE = WindowManager.LayoutParams.FLAG_SECURE;
    private static final Pattern CREDENTIAL = Pattern.compile(
            "-----BEGIN [\\w ]{0,32}PRIVATE KEY-----|(?<![a-z0-9])(?:sk-[\\w-]{8,}|gh[pousr]_\\w{20,}|github_pat_\\w+|AKIA[A-Z0-9]{16})"
            + "|https?://[^\\s/@:]+:[^\\s/@]+@"
            + "|\\bbearer[ \\t]+[\\w+/.-]{6,}|\\badb\\s+pair\\s+\\S+\\s+\\d{6}\\b"
            + "|(?:配对码|验证码|授权码)[ \\t]*(?:是|为|[:：=])?[ \\t]*\\d{4,8}(?!\\d)"
            + "|(?:password|passwd|passcode|secret|token|api[ _-]?key|authorization|cookie"
            + "|密码|密钥|验证码|配对码|私钥|助记词|授权码)[\"']?[ \\t]*[:：=][ \\t]*"
            + "(?![=>]|(?:null|undefined|true|false)\\b)[\"']?[^\\s\"'*,;•，。；}]",
            Pattern.CASE_INSENSITIVE);

    static boolean containsCredential(CharSequence text) {
        return text.length() >= 4 && CREDENTIAL.matcher(text).find();
    }

    static void mask(EditText field) {
        field.setSaveEnabled(false);
        field.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        if (Build.VERSION.SDK_INT >= 30) field.setImportantForContentCapture(View.IMPORTANT_FOR_CONTENT_CAPTURE_NO);
        field.setImeOptions(field.getImeOptions() | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING
                | EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_FULLSCREEN);
        // Keep the password input type and the real editable. Never flash the last character,
        // even when the system "show passwords" preference is enabled.
        field.setTransformationMethod(new PasswordTransformationMethod() {
            @Override public CharSequence getTransformation(CharSequence source, View view) {
                return new Dots(source);
            }
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
        });
    }

    private static final class Dots implements CharSequence, GetChars {
        private final CharSequence source;
        Dots(CharSequence source) { this.source = source; }
        @Override public int length() { return source.length(); }
        @Override public char charAt(int i) {
            if (i < 0 || i >= length()) throw new IndexOutOfBoundsException();
            return '•';
        }
        @Override public void getChars(int start, int end, char[] dest, int offset) {
            if (start < 0 || end < start || end > length()) throw new IndexOutOfBoundsException();
            Arrays.fill(dest, offset, offset + end - start, '•');
        }
        @Override public String subSequence(int start, int end) {
            char[] dots = new char[end - start];
            getChars(start, end, dots, 0);
            return new String(dots);
        }
        @Override public String toString() { return subSequence(0, length()); }
    }

    private final Window window;
    private final Set<TextView> sensitive = new HashSet<>();
    private final ViewTreeObserver.OnGlobalLayoutListener visibility = this::refresh;
    private boolean protectedHere;

    ScreenPrivacy(Window window) { this.window = window; }

    // Dialog bodies can hold nested script and stdin reviews or an editable transcript.
    void watchContent(View view) {
        if (view instanceof TextView field) watch(field);
        else if (view instanceof ViewGroup group) {
            for (int i = 0; i < group.getChildCount(); i++) watchContent(group.getChildAt(i));
        }
    }

    void watch(TextView... fields) {
        for (TextView field : fields) {
            if (field.getTransformationMethod() instanceof PasswordTransformationMethod) continue;
            Observer observer = new Observer(field);
            field.addOnAttachStateChangeListener(observer);
            if (field.isAttachedToWindow()) observer.onViewAttachedToWindow(field);
        }
    }

    private final class Observer implements View.OnAttachStateChangeListener, TextWatcher {
        private final TextView field;
        Observer(TextView field) { this.field = field; }

        @Override public void onViewAttachedToWindow(View v) {
            field.addTextChangedListener(this);
            update(field.getText());
        }
        @Override public void onViewDetachedFromWindow(View v) {
            field.removeTextChangedListener(this);
            update("");
        }
        @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
        @Override public void afterTextChanged(Editable s) {}
        @Override public void onTextChanged(CharSequence s, int start, int before, int count) { update(s); }

        private void update(CharSequence text) {
            boolean match = containsCredential(text);
            boolean changed = match ? sensitive.add(field) : sensitive.remove(field);
            if (!changed) return;
            // Only track layout while a matching field exists (e.g. an expandable script).
            ViewTreeObserver tree = window.getDecorView().getViewTreeObserver();
            if (match && sensitive.size() == 1) tree.addOnGlobalLayoutListener(visibility);
            if (sensitive.isEmpty()) tree.removeOnGlobalLayoutListener(visibility);
            refresh();
        }
    }

    private void refresh() {
        boolean protect = false;
        for (TextView field : sensitive) {
            if (field.isShown()) { protect = true; break; }
        }
        if (protect == protectedHere) return;
        protectedHere = protect;
        if (protect) window.addFlags(SECURE);
        else window.clearFlags(SECURE);
    }
}
