package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.Intent;
import android.net.Uri;
import android.provider.DocumentsContract;

import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.util.Arrays;

import static java.nio.charset.StandardCharsets.UTF_8;

/** No real chooser, file write, script binding or ADB connection is needed for these boundary checks. */
final class RuntimeToolsChecks {
    static void run(Instrumentation test) throws Exception {
        char[] chars = new char[RuntimeTools.LIMIT / 3];
        Arrays.fill(chars, '伊');
        String limit = new String(chars) + "xx".substring(0, RuntimeTools.LIMIT % 3);
        check(limit.length() > 8000 && limit.getBytes(UTF_8).length == RuntimeTools.LIMIT, "expanded UTF-8 budget");
        check(limit.equals(RuntimeTools.text(new JSONObject().put("text", limit), "text")), "UTF-8 limit");
        check(limit.equals(read(limit.getBytes(UTF_8))), "file at limit");
        check(read("\ufeff中😀\n".getBytes(UTF_8)).equals("中😀\n"), "BOM and supplementary character");
        check(read(new byte[0]).isEmpty(), "empty file");
        for (byte[] invalid : new byte[][]{(limit + "x").getBytes(UTF_8), new byte[]{0}, {(byte) 0xc3, 0x28}}) {
            try {
                read(invalid);
                throw new AssertionError("Accepted invalid file");
            } catch (IOException expected) { /* rejected */ }
        }
        for (Object invalid : new Object[]{limit + "x", "\u0000", "\ud800", 42, JSONObject.NULL}) {
            try {
                RuntimeTools.text(new JSONObject().put("text", invalid), "text");
                throw new AssertionError("Accepted invalid text");
            } catch (IllegalArgumentException expected) { /* rejected */ }
        }
        check(ToneProvider.readAction("battery") == DeviceAction.BATTERY
                && ToneProvider.readAction("memory") == DeviceAction.MEMORY
                && ToneProvider.readAction("storage") == DeviceAction.STORAGE
                && ToneProvider.readAction("display") == DeviceAction.DISPLAY, "read-only actions");
        for (String invalid : new String[]{null, "", "shell", "timeout_2m", "RESTORE_TIMEOUT", "battery; id"}) {
            try {
                ToneProvider.readAction(invalid);
                throw new AssertionError("Accepted an unapproved device action");
            } catch (IllegalArgumentException expected) { /* rejected */ }
        }
        test.runOnMainSync(RuntimeToolsChecks::lifecycle);
    }

    private static String read(byte[] source) throws IOException {
        return RuntimeTools.readText(new ByteArrayInputStream(source) {
            @Override public synchronized int read(byte[] buffer, int offset, int count) {
                return super.read(buffer, offset, Math.min(17, count));
            }
        });
    }

    private static final class Picker extends Activity {
        boolean focused = true;
        int request, launches;
        Intent intent;

        @Override public boolean hasWindowFocus() { return focused; }
        @Override public void startActivityForResult(Intent intent, int requestCode) {
            this.intent = intent;
            request = requestCode;
            launches++;
        }
    }

    private static void lifecycle() {
        Picker picker = new Picker();
        RuntimeTools first = new RuntimeTools(picker);
        int[] errors = {0};
        java.util.function.BiConsumer<Object, String> reject = (value, error) -> {
            check(value == null && error != null && !error.isEmpty(), "missing rejection");
            errors[0]++;
        };
        picker.focused = false;
        first.request("readText", new JSONObject(), reject);
        picker.focused = true;
        first.request("folder", json("{'name':'Android/data'}"), reject);
        first.request("writeText", json("{'name':'../a.txt','text':'x'}"), reject);
        first.request("script", json("{'language':'adb','code':'id'}"), reject);
        first.request("script", json("{'language':'shell','code':'abc\\u202edef'}"), reject);
        first.request("device", json("{'action':'timeout_30s'}"), reject);
        check(errors[0] == 6 && picker.launches == 0, "invalid requests rejected before UI");

        first.request("readText", new JSONObject(), reject);
        int stale = picker.request;
        check(first.picking() && Intent.ACTION_OPEN_DOCUMENT.equals(picker.intent.getAction())
                && picker.intent.hasCategory(Intent.CATEGORY_OPENABLE), "read chooser");
        first.request("readText", new JSONObject(), reject);
        check(errors[0] == 7 && picker.launches == 1, "one pending request");
        first.close();
        first.close();
        check(!first.picking() && !first.result(stale, Activity.RESULT_OK, new Intent()), "closed picker");

        RuntimeTools second = new RuntimeTools(picker);
        second.request("writeText", json("{'name':'结果.txt','text':'hello'}"), reject);
        check(picker.request != stale && Intent.ACTION_CREATE_DOCUMENT.equals(picker.intent.getAction())
                && "结果.txt".equals(picker.intent.getStringExtra(Intent.EXTRA_TITLE)), "save chooser");
        check(!second.result(stale, Activity.RESULT_CANCELED, null) && second.picking(), "stale result");
        Intent file = new Intent().setData(Uri.parse("file:///tmp/unapproved"));
        check(second.result(picker.request, Activity.RESULT_OK, file) && !second.picking()
                && errors[0] == 8, "non-content URI rejected");
        check(!second.result(picker.request, Activity.RESULT_CANCELED, null), "one result only");

        second.request("folder", json("{'name':'下载/图片'}"), reject);
        Uri location = (Uri) picker.intent.getExtras().get(DocumentsContract.EXTRA_INITIAL_URI);
        check("primary:Download/图片".equals(DocumentsContract.getDocumentId(location)), "folder routing");
        check(second.result(picker.request, Activity.RESULT_CANCELED, null) && !second.picking()
                && errors[0] == 9, "user cancellation");
        second.close();
    }

    private static JSONObject json(String value) {
        try { return new JSONObject(value); }
        catch (org.json.JSONException invalid) { throw new AssertionError(invalid); }
    }

    private static void check(boolean condition, String detail) {
        if (!condition) throw new AssertionError("RuntimeTools: " + detail);
    }
}
