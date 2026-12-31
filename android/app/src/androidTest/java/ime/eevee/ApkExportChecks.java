package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;

import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.util.Arrays;
import java.util.zip.ZipFile;

final class ApkExportChecks {
    private static void check(boolean ok, String why) {
        if (!ok) throw new AssertionError("APK: " + why);
    }

    @SuppressWarnings("deprecation")
    private static PackageInfo inspect(Context c, WorkApk work, String label, String fixture) throws Exception {
        return inspect(c, work, label, fixture, work.overlayDefault);
    }

    @SuppressWarnings("deprecation")
    private static PackageInfo inspect(Context c, WorkApk work, String label, String fixture, boolean overlay) throws Exception {
        File file = fixture == null ? File.createTempFile("test-", ".apk", c.getCacheDir())
                : new File(c.getExternalFilesDir(null), fixture + ".apk");
        try {
            Files.write(file.toPath(), work.build(c, label, overlay));
            try (ZipFile zip = new ZipFile(file)) {
                check(zip.size() == (work.kind == WorkApk.Kind.CREATIVE ? 8 : work.isEffect() ? 7 : 8)
                        && zip.getEntry("classes.dex") != null, "player assets only");
                check((zip.getEntry("res/xml/wallpaper.xml") != null) == work.isEffect(), "wallpaper resource");
                check(zip.getEntry("assets/features.json") != null, "capability descriptor");
                check(zip.getEntry("resources.arsc").getMethod() == 0, "stored resource table");
                java.util.zip.ZipEntry document = zip.getEntry(work.isEffect() ? "assets/effect.json" : "assets/work.html");
                check(document != null, "work missing");
                byte[] bytes = new byte[(int)document.getSize()];
                try (java.io.DataInputStream in = new java.io.DataInputStream(zip.getInputStream(document))) {
                    in.readFully(bytes);
                }
                String source = new String(bytes, StandardCharsets.UTF_8);
                check(!source.contains("PRIVATE_STATE") && work.content.equals(source), "isolated data");
            }
            PackageInfo info = c.getPackageManager().getPackageArchiveInfo(file.getPath(),
                    PackageManager.GET_ACTIVITIES | PackageManager.GET_PERMISSIONS | PackageManager.GET_SIGNATURES
                            | PackageManager.GET_SERVICES | PackageManager.GET_META_DATA);
            check(info != null && info.packageName.matches("app\\.eevee\\.work\\.x[a-f0-9]{24}"), "id");
            java.util.List<String> permissions = info.requestedPermissions == null
                    ? java.util.Collections.emptyList() : Arrays.asList(info.requestedPermissions);
            check(permissions.contains("android.permission.SYSTEM_ALERT_WINDOW") == overlay, "overlay opt-in");
            check(permissions.size() == (overlay ? 4 : work.hasRule() ? 3 : 0), "least privilege");
            boolean wallpaper = false, service = false;
            if (info.services != null) for (android.content.pm.ServiceInfo s : info.services) {
                if (s.name.equals("ime.eevee.player.LiveWallpaper"))
                    wallpaper = s.exported && "android.permission.BIND_WALLPAPER".equals(s.permission)
                            && s.metaData.getInt("android.service.wallpaper") != 0;
                else if (s.name.equals("ime.eevee.player.WorkService")) service = !s.exported;
                else throw new AssertionError("unexpected service");
            }
            check(wallpaper == work.isEffect() && service == (overlay || work.hasRule()), "service selection");
            check(label.contentEquals(info.applicationInfo.nonLocalizedLabel), "label");
            check(info.activities.length == 1 && "ime.eevee.player.Player".equals(info.activities[0].name), "activity");
            check(info.signatures.length == 1 && info.applicationInfo.icon != 0, "signer and icon");
            return info;
        } finally {
            if (fixture == null) file.delete();
        }
    }

    private static void reject(Context c, String code) throws Exception {
        String id = CodeBook.create(c, code);
        try {
            WorkApk.load(c, id, false);
            throw new AssertionError("unsupported program allowed");
        } catch (IOException expected) {
            check(!expected.getMessage().isEmpty(), "reason");
        } finally { CodeBook.delete(c, id); }
    }

    @SuppressWarnings("deprecation")
    static void run(Instrumentation test, boolean fixtures) throws Exception {
        Context c = test.getTargetContext();
        reject(c, "<html>api_key='test'</html>");
        reject(c, CodeBook.example(c,"gesture"));
        reject(c, CodeBook.example(c,"pulse"));
        reject(c, CodeBook.example(c,"sidebar"));
        String packed = ProjectEngineChecks.runnableProject();
        String project = CodeBook.create(c,packed);
        try {
            WorkApk work = WorkApk.load(c,project,false);
            check(packed.equals(work.content),"multi-file project export source");
            inspect(c,work,"多文件时钟",null);
        } finally { CodeBook.delete(c,project); }
        String id = CodeBook.create(c, CodeBook.example(c,"ledger"));
        WorkApk[] mini = new WorkApk[3];
        try {
            CodeBook.save(c, id, "{\"ledger\":\"PRIVATE_STATE\"}");
            WorkApk app = WorkApk.load(c, id, false);
            PackageInfo first = inspect(c, app, "口袋账本", fixtures ? "ledger" : null);
            PackageInfo second = inspect(c, app, "记账本 🌱", fixtures ? "update" : null);
            check(first.packageName.equals(second.packageName) && second.versionCode > first.versionCode
                    && Arrays.equals(first.signatures, second.signatures), "upgrade");
            test.runOnMainSync(() -> {
                try {
                    String key = MiniStore.create(c, MiniSpec.parse(MiniDesign.EXAMPLES[1]));
                    try { mini[0] = WorkApk.load(c, key, true); }
                    finally { if (!fixtures) MiniStore.delete(c, key); }
                    for (int i = 1; i <= 2; i++) {
                        String design = i == 1 ? MiniDesign.EXAMPLES[4] :
                                MiniDesign.EXAMPLES[5].replace("1800", "10");
                        String other = MiniStore.create(c, MiniSpec.parse(design));
                        try { mini[i] = WorkApk.load(c, other, true); }
                        finally { if (!fixtures) MiniStore.delete(c, other); }
                    }
                } catch (IOException failure) { throw new AssertionError(failure); }
            });
            check(mini[0].kind == WorkApk.Kind.WIDGET, "widget warning");
            PackageInfo widget = inspect(c, mini[0], "喝水计划", fixtures ? "water" : null);
            check(!widget.packageName.equals(first.packageName), "unique apps");
            check(mini[1].overlayDefault && mini[2].hasRule(), "overlay and rules");
            inspect(c, mini[1], "专注一刻", fixtures ? "focus" : null);
            inspect(c, mini[2], "提醒测试", fixtures ? "timer" : null);
            for (String example : new String[]{"gravity", "synth"}) {
                String key = CodeBook.create(c, CodeBook.example(c, example));
                try {
                    WorkApk sensor = WorkApk.load(c, key, false);
                    check(sensor.signals.contains(Signal.TILT) && sensor.sound == example.equals("synth"), "sensors/sound");
                    if (fixtures) inspect(c, sensor, sensor.title, example);
                } finally { if (!fixtures) CodeBook.delete(c, key); }
            }
            TaskBook.Entry design = EffectDesigns.example(0).tune(1.2f, 1, 0);
            WorkApk nativeApp = WorkApk.effect(TaskBook.Entry.decode(design.encode()));
            check(nativeApp.kind == WorkApk.Kind.NATIVE && nativeApp.content.contains("1.2"), "native effect parameters");
            inspect(c, nativeApp, "触点碎裂", fixtures ? "crack" : null);
            inspect(c, nativeApp, "仅壁纸", null, false);
            TaskBook.Entry interactive = CreativeExample.RAIL.open(c);
            WorkApk canvas = WorkApk.effect(interactive);
            check(canvas.kind == WorkApk.Kind.CREATIVE && canvas.content.contains("source64"), "worker effect");
            inspect(c, canvas, "画轨运球", fixtures ? "rail" : null);
            WorkApk rain = WorkApk.effect(TaskBook.sample(0));
            check(rain.signals.contains(Signal.TILT) && new org.json.JSONObject(rain.content).getBoolean("tiltWind")
                    && nativeApp.signals.isEmpty(), "only weather scenes use tilt wind");
            if (fixtures) {
                TaskBook.save(c, false, design);
                TaskBook.save(c, false, interactive);
                inspect(c, rain, "窗沿接雨", "rain");
                inspect(c, WorkApk.effect(CreativeExample.VORTEX.open(c)), "引力星环", "vortex");
                inspect(c, WorkApk.effect(CreativeExample.LAGOON.open(c)), "掌心水族箱", "lagoon");
            }
        } finally {
            if (!fixtures) CodeBook.delete(c, id);
        }
    }
}
