package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.graphics.Bitmap;
import android.os.SystemClock;
import android.util.Base64;
import android.webkit.WebView;
import android.widget.FrameLayout;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

/** Exercises the real isolated guest in the device WebView. No internet or hardware permission needed. */
final class CodeViewChecks {
    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError("CodeView: " + detail);
    }

    private static void await(BooleanSupplier done, AtomicReference<String> error, String what) {
        long until = SystemClock.uptimeMillis() + 15000;
        while (!done.getAsBoolean() && error.get() == null && SystemClock.uptimeMillis() < until)
            SystemClock.sleep(50);
        check(done.getAsBoolean(), what + " / " + error.get());
    }

    static void run(Instrumentation test) throws Exception {
        TerminalActivity ui = (TerminalActivity) test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        AtomicReference<String> error = new AtomicReference<>(), saved = new AtomicReference<>();
        AtomicReference<CodeView> current = new AtomicReference<>();
        byte[] bytes;
        try (ByteArrayOutputStream out = new ByteArrayOutputStream()) {
            Bitmap sample = Bitmap.createBitmap(6, 4, Bitmap.Config.ARGB_8888);
            sample.eraseColor(0xffef9978);
            sample.compress(Bitmap.CompressFormat.JPEG, 85, out);
            sample.recycle();
            bytes = out.toByteArray();
        }
        String frame = new JSONObject().put("width", 6).put("height", 4).put("front", true)
                .put("brightness", .65).put("src", "data:image/jpeg;base64," + Base64.encodeToString(bytes, Base64.NO_WRAP))
                .toString();
        String original = new JSONObject().put("tag", "测试</script><script>throw 'unexpected'</script>").toString();
        try {
            test.runOnMainSync(() -> {
                CodeView view = new CodeView(ui, error::set, saved::set);
                current.set(view);
                ui.setContentView(view, new FrameLayout.LayoutParams(-1, -1));
                view.load("""
                        <!doctype html><html><body><button id="press">测试</button>
                        <script>
                        let blocked=false;
                        try { void parent.document.body; } catch(_) { blocked=true; }
                        if(!blocked || window.origin!=='null') throw Error('guest origin');
                        if(window.fetch || window.XMLHttpRequest || window.WebSocket || window.RTCPeerConnection ||
                          navigator.mediaDevices || navigator.geolocation || navigator.clipboard) throw Error('unexpected API');
                        if(!ee.get('tag','').startsWith('测试<'))throw Error('missing state');
                        let source=document.getElementById('press');
                        source.onclick=()=>ee.set('count',ee.get('count',0)+1);
                        source.click();
                        ee.onSensors(s=>{ if(s.lux===17)ee.set('light',s.lux); });
                        ee.onCamera(f=>{
                          if(!f){ee.set('off',true);return;}
                          const ctx=document.createElement('canvas').getContext('2d');
                          ctx.drawImage(f.image,0,0);
                          if(f.image.naturalWidth!==6 || !f.front || ctx.getImageData(1,1,1,1).data[0]<180)
                            throw Error('camera pixels');
                          ee.set('image',true);
                        });
                        </script></body></html>""", original);
                WebView browser = (WebView)view.getChildAt(0);
                check(browser != null && browser.getSettings().getBlockNetworkLoads()
                        && !browser.getSettings().getAllowFileAccess() && !browser.getSettings().getAllowContentAccess()
                        && !browser.getSettings().getDomStorageEnabled(), "offline settings");
                view.sensors("{\"lux\":17}");
                view.camera(frame);
            });
            await(() -> saved.get() != null && saved.get().contains("\"image\":true")
                    && saved.get().contains("\"light\":17"), error, "image and sensor delivery");
            check(new JSONObject(saved.get()).getInt("count") == 1, "DOM, storage and click");
            CodeView view = current.get();
            test.runOnMainSync(() -> { check(view.ready(), "handshake"); view.camera(null); });
            await(() -> saved.get().contains("\"off\":true"), error, "camera disable");

            test.runOnMainSync(() -> view.load("<script>ee.set('s','你'.repeat(88000))</script>", null));
            await(() -> error.get() != null, error, "storage bound");
            check(error.getAndSet(null).contains("256 KiB"), "UTF-8 byte limit");

            test.runOnMainSync(() -> view.load("<!doctype html>\n<script>\nthrow Error('line-check');\n</script>", null));
            await(() -> error.get() != null, error, "line error");
            String problem = error.getAndSet(null);
            check(problem.contains("3 行") && problem.contains("line-check"), problem);

            test.runOnMainSync(() -> view.load("<script>if(ee.get('count')!==1)throw Error('lost');"
                    + "ee.set('restored',true)</script>", saved.get()));
            await(() -> saved.get().contains("\"restored\":true"), error, "restore after error");
            String packed = ProjectEngineChecks.runnableProject();
            test.runOnMainSync(() -> view.load(packed,"{}"));
            await(() -> saved.get()!=null && saved.get().length()>80000, error, "multi-file JS and storage");
            check("rgb(1, 2, 3)".equals(new JSONObject(saved.get()).getString("project")), "bundled CSS");
            for (String name : CodeBook.EXAMPLES) {
                String source = CodeBook.example(ui, name);
                java.util.concurrent.atomic.AtomicBoolean boot = new java.util.concurrent.atomic.AtomicBoolean();
                test.runOnMainSync(() -> {
                    // Pager and shader examples require the same desktop handshake as the launcher.
                    boolean desktop=DesktopTask.uses(source);
                    view.bindDesktop(desktop ? ignored->{} : null,null,false,false);
                    view.load(source, "{}");
                    view.sensors("{\"tiltAvailable\":true,\"tiltX\":0.2,\"tiltY\":0.1,\"micAvailable\":true,\"level\":0.4,\"bass\":0.2,\"treble\":0.5,\"mid\":0.3}");
                    view.camera(frame);
                });
                await(() -> {
                    test.runOnMainSync(() -> boot.set(view.ready()));
                    return boot.get();
                }, error, "load " + name);
                SystemClock.sleep(320);
                test.runOnMainSync(() -> view.camera(null));
                check(error.get()==null, name + " / " + error.get());
            }
            test.runOnMainSync(() -> { view.close(); check(!view.ready() && view.getChildCount()==0, "released"); });
        } finally {
            test.runOnMainSync(() -> {
                if (current.get() != null) current.get().close();
                ui.finish();
            });
        }
    }
}
