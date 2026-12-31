package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;

import com.android.apksig.ApkSigner;
import com.android.apksig.ApkVerifier;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.security.KeyPairGenerator;
import java.security.KeyStore;
import java.security.MessageDigest;
import java.security.PrivateKey;
import java.security.cert.X509Certificate;
import java.util.Arrays;
import java.util.Collections;
import java.util.EnumSet;
import java.util.regex.Pattern;
import java.util.zip.CRC32;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

/** Immutable snapshot of one work. No preferences, permissions or native libraries from the IME. */
final class WorkApk {
    static final String MIME = "application/vnd.android.package-archive";
    private static final String SIGNER = "ime.eevee.export.v1";
    private static final Pattern DEVICE = Pattern.compile(
            "\\bee\\s*(?:\\??\\.\\s*|\\[\\s*['\"])(?:camera|onCamera|onMusic|onApps|launch|"
                    + "onDesktop|onMessage|createWindow|post)\\b"
                    + "|\\bruntime\\s*(?:\\??\\.\\s*|\\[\\s*['\"])(?:call|emit|on)\\b");
    enum Kind { PAGE, WIDGET, NATIVE, CREATIVE }
    final String title, source, content, id;
    final Kind kind;
    final boolean sound, overlayDefault;
    final String ruleLabel;
    final java.util.Set<Signal> signals;
    private final JSONObject rule;

    private WorkApk(String id, String title, String source, String content, Kind kind,
                    MiniSpec mini, CreativeProgram creative, boolean tiltWind) throws IOException {
        this.id = id;
        this.title = title;
        this.source = source;
        this.content = content;
        this.kind = kind;
        rule = mini == null ? null : MiniExport.rule(mini);
        ruleLabel = rule == null ? "" : mini.describeRule();
        sound = creative != null ? SynthBus.uses(creative.source) :
                mini == null && !isEffect() && SynthBus.uses(source);
        EnumSet<Signal> inputs = EnumSet.noneOf(Signal.class);
        if (tiltWind) inputs.add(Signal.TILT);
        if (creative != null) inputs.addAll(creative.signals);
        if (mini != null && MiniExport.usesBattery(mini)) inputs.add(Signal.BATTERY);
        if (mini == null && !isEffect() && source.contains("onSensors")) {
            inputs.addAll(Signal.requested(source));
            if (inputs.isEmpty()) inputs.add(Signal.TILT);
            if (inputs.stream().allMatch(Signal::sensitive))
                throw new IOException("这个程序需要麦克风、相机、计步或定位。独立版只提供普通运动、环境与电池数据。");
        }
        inputs.removeIf(Signal::sensitive);
        signals = Collections.unmodifiableSet(inputs);
        overlayDefault = isEffect() || (mini != null ? "float".equals(mini.kind) :
                source.contains("eevee-window") || source.contains("ee.window") || source.contains("ee.floating"));
    }

    boolean isEffect() { return kind == Kind.NATIVE || kind == Kind.CREATIVE; }
    boolean hasRule() { return rule != null; }

    private JSONObject features(boolean overlay) throws org.json.JSONException {
        org.json.JSONArray names = new org.json.JSONArray();
        for (Signal s : signals) names.put(s.name());
        return new JSONObject().put("overlay", overlay).put("wallpaper", isEffect())
                .put("sensors", !signals.isEmpty()).put("signals", names)
                .put("sensorLabel", sensorLabel()).put("sound", sound)
                .put("ruleLabel", ruleLabel).put("rule", rule);
    }

    String sensorLabel() {
        return kind == Kind.NATIVE && signals.contains(Signal.TILT) ? "左右倾斜控制风向" : Signal.names(signals);
    }

    static WorkApk effect(TaskBook.Entry task) throws IOException {
        if (task == null || !task.visual()) throw new IOException("找不到这份特效。");
        String review = task.creative != null ? task.creative.format()
                : task.program != null ? task.program.source : TaskBook.NAMES[task.sample];
        check(review);
        if (SynthBus.workstation(review))
            throw new IOException("此特效使用多轨编曲，请在伊布终端中运行。");
        try {
            JSONObject params = new JSONObject().put("speed", task.speed)
                    .put("intensity", task.intensity).put("wind", task.wind);
            boolean tiltWind = task.creative == null && task.program == null && (task.sample == 0 || task.sample == 3);
            if (task.creative != null) {
                params.put("mode", "creative").put("webgl", !"2d".equals(task.creative.engine))
                        .put("webgl2", "webgl2".equals(task.creative.engine))
                        .put("sensorDefaults", new JSONObject(SensorFrame.defaults()))
                        .put("source64", android.util.Base64.encodeToString(
                                task.creative.source.getBytes(StandardCharsets.UTF_8), android.util.Base64.NO_WRAP));
            } else {
                params.put("mode", "native").put("sample", task.sample).put("tiltWind", tiltWind);
                if (task.program != null) params.put("design", task.program.source);
            }
            return new WorkApk("effect:" + task.id, task.title,
                    review + "\n\n速度 " + task.speed + " · 强度 " + task.intensity + " · 风力 " + task.wind,
                    params.toString(), task.creative == null ? Kind.NATIVE : Kind.CREATIVE, null, task.creative, tiltWind);
        } catch (org.json.JSONException invalid) {
            throw new IOException("特效参数无效，请修改后再导出。", invalid);
        }
    }

    // Called on the UI thread because MiniStore owns a main-thread document cache.
    static WorkApk load(Context context, String id, boolean mini) throws IOException {
        if (mini) {
            MiniSpec spec = MiniStore.load(context, id);
            if (spec == null) throw new IOException("找不到这份小应用。");
            check(spec.source);
            return new WorkApk("mini:" + id, spec.title, spec.source, MiniExport.html(spec),
                    "app".equals(spec.kind) || spec.rule != null ? Kind.PAGE : Kind.WIDGET, spec, null, false);
        }
        String code = CodeBook.load(context, id);
        if (code == null) throw new IOException("找不到这份程序。");
        check(code);
        if (SpeechSpec.uses(code))
            throw new IOException("离线语音模型随伊布提供，请在伊布终端内运行此作品。");
        if (AutomationSpec.marked(code))
            throw new IOException("后台程序依赖伊布自动化引擎，请在伊布终端内保存和运行。");
        if (SynthBus.workstation(code))
            throw new IOException("工作站依赖伊布音频引擎。请在作品里导出 WAV，采样和编曲不会打入独立 APK。");
        if (DesktopTask.uses(code))
            throw new IOException("这份作品依赖伊布桌面的图标和绘制接口。请先改成能在应用内独立显示的页面。");
        if (DEVICE.matcher(code).find())
            throw new IOException("独立版支持单个悬浮窗，暂不支持多窗口、相机、其他应用或跨任务接口。");
        return new WorkApk("code:" + id, CodeBook.title(code), code, CodeBook.parse(code, false), Kind.PAGE, null, null, false);
    }

    private static void check(String text) throws IOException {
        if (TerminalShare.sensitive(text))
            throw new IOException("检测到可能的密钥、个人信息、配对信息或隐藏字符。请检查并移除后再导出。");
    }

    static String name(String value) throws IOException {
        String clean = value.trim();
        if (clean.isEmpty() || clean.length() > 40 || clean.matches("(?s).*[\\p{Cc}\\p{Cf}\\\\/:*?\"<>|].*"))
            throw new IOException("请输入应用名称，最多 40 个字符，不含特殊文件名符号。");
        check(clean);
        return clean;
    }

    Bitmap icon(String name) {
        int[] colors = {0xff374b97, 0xff00796b, 0xff955136, 0xff75489c, 0xff226899};
        int base = colors[Math.floorMod(id.hashCode(), colors.length)];
        Bitmap out = Bitmap.createBitmap(192, 192, Bitmap.Config.ARGB_8888);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        Canvas canvas = new Canvas(out);
        p.setShader(new LinearGradient(20, 0, 125, 192, base + 0x252526, base, Shader.TileMode.CLAMP));
        canvas.drawRoundRect(4,4,188,188,46,46,p);
        p.setShader(null);
        p.setColor(0x30ffffff);
        canvas.drawCircle(149, 42, 17, p);
        canvas.drawCircle(41, 145, 10, p);
        p.setColor(0xffffffff);
        p.setTypeface(Typeface.DEFAULT_BOLD);
        p.setTextAlign(Paint.Align.CENTER);
        p.setTextSize(92);
        String first = name.substring(0, name.offsetByCodePoints(0, 1));
        canvas.drawText(first, 96, 96 - (p.ascent() + p.descent()) / 2, p);
        return out;
    }

    private static byte[] asset(Context c, String path) throws IOException {
        try (InputStream in = c.getAssets().open(path); ByteArrayOutputStream out = new ByteArrayOutputStream()) {
            byte[] block = new byte[8192];
            for (int n; (n = in.read(block)) != -1;) out.write(block, 0, n);
            return out.toByteArray();
        }
    }

    private static void put(ZipOutputStream zip, String path, byte[] data) throws IOException {
        ZipEntry entry = new ZipEntry(path);
        if ("resources.arsc".equals(path)) {
            // First entry: 30-byte header + 14-byte name = 4-byte aligned uncompressed data.
            CRC32 crc = new CRC32();
            crc.update(data);
            entry.setMethod(ZipEntry.STORED);
            entry.setSize(data.length);
            entry.setCompressedSize(data.length);
            entry.setCrc(crc.getValue());
        }
        zip.putNextEntry(entry);
        zip.write(data);
        zip.closeEntry();
    }

    private void assemble(Context c, String label, String appId, int version, File output, boolean overlay) throws Exception {
        String profile = isEffect() ? (overlay ? "effects" : "wall") : overlay ? "floating" : hasRule() ? "rule" : "plain";
        String dir = "player/" + profile + "/";
        JSONObject slots = new JSONObject(new String(asset(c, dir + "slots.json"), StandardCharsets.UTF_8));
        byte[] xml = asset(c, dir + "AndroidManifest.xml.bin");
        byte[] table = asset(c, dir + "resources.arsc.bin");
        byte[] pkg = appId.getBytes(StandardCharsets.UTF_16LE);
        byte[] titleBytes = label.getBytes(StandardCharsets.UTF_16LE);
        int pos = slots.getInt("label"), space = slots.getInt("capacity");
        if (pkg.length != slots.getInt("size") || titleBytes.length > space) throw new IOException("导出模板不匹配");
        System.arraycopy(pkg, 0, xml, slots.getInt("package"), pkg.length);
        System.arraycopy(pkg, 0, table, slots.getInt("table"), pkg.length);
        // The compiled UTF-16 string pool uses offsets. Keep the reserved slot and its terminator.
        Arrays.fill(xml, pos, pos + space, (byte) 0);
        System.arraycopy(titleBytes, 0, xml, pos, titleBytes.length);
        ByteBuffer.wrap(xml).order(ByteOrder.LITTLE_ENDIAN)
                .putShort(pos - 2, (short) (titleBytes.length / 2)).putInt(slots.getInt("version"), version);
        ByteArrayOutputStream image = new ByteArrayOutputStream();
        if (!icon(label).compress(Bitmap.CompressFormat.PNG, 100, image)) throw new IOException("图标生成失败");
        try (ZipOutputStream zip = new ZipOutputStream(new FileOutputStream(output))) {
            put(zip, "resources.arsc", table);
            put(zip, "AndroidManifest.xml", xml);
            put(zip, "res/drawable-nodpi-v4/icon.png", image.toByteArray());
            put(zip, "classes.dex", asset(c, "player/classes.dex.bin"));
            put(zip, "assets/features.json", features(overlay).toString().getBytes(StandardCharsets.UTF_8));
            if (isEffect()) {
                put(zip, "res/xml/wallpaper.xml", asset(c, dir + "wallpaper.xml.bin"));
                if (kind == Kind.CREATIVE) put(zip, "assets/effects/stage.html", asset(c, "effects/stage.html"));
                put(zip, "assets/effect.json", content.getBytes(StandardCharsets.UTF_8));
            } else {
                put(zip, "assets/code/host.html", asset(c, "code/host.html"));
                put(zip, "assets/code/physics.js", asset(c, "code/physics.js"));
                put(zip, "assets/work.html", content.getBytes(StandardCharsets.UTF_8));
            }
        }
    }

    private static KeyStore.PrivateKeyEntry signer() throws Exception {
        KeyStore store = KeyStore.getInstance("AndroidKeyStore");
        store.load(null);
        if (!store.containsAlias(SIGNER)) {
            KeyPairGenerator generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, "AndroidKeyStore");
            generator.initialize(new KeyGenParameterSpec.Builder(SIGNER, KeyProperties.PURPOSE_SIGN)
                    .setKeySize(2048).setDigests(KeyProperties.DIGEST_SHA256)
                    .setSignaturePaddings(KeyProperties.SIGNATURE_PADDING_RSA_PKCS1).build());
            generator.generateKeyPair();
        }
        return (KeyStore.PrivateKeyEntry) store.getEntry(SIGNER, null);
    }

    private String applicationId(X509Certificate cert) throws Exception {
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        digest.update(cert.getEncoded());
        byte[] hash = digest.digest(id.getBytes(StandardCharsets.UTF_8));
        StringBuilder result = new StringBuilder("app.eevee.work.x");
        for (int i = 0; i < 12; i++) result.append(Integer.toHexString(256 + (hash[i] & 255)).substring(1));
        return result.toString();
    }

    byte[] build(Context c, String title) throws Exception {
        return build(c, title, overlayDefault);
    }

    byte[] build(Context c, String title, boolean overlay) throws Exception {
        String label = name(title);
        synchronized (WorkApk.class) {
            KeyStore.PrivateKeyEntry entry = signer();
            X509Certificate cert = (X509Certificate) entry.getCertificate();
            PrivateKey key = entry.getPrivateKey();
            String appId = applicationId(cert);
            android.content.SharedPreferences versions = c.getSharedPreferences("work_apk_versions", Context.MODE_PRIVATE);
            int version = versions.getInt(appId, 0) + 1;
            File unsigned = File.createTempFile("work-", ".unsigned", c.getCacheDir());
            try {
                assemble(c, label, appId, version, unsigned, overlay);
                File signed = File.createTempFile("work-", ".apk", c.getCacheDir());
                try {
                    ApkSigner.SignerConfig config = new ApkSigner.SignerConfig.Builder("WORK", key,
                            Collections.singletonList(cert)).build();
                    new ApkSigner.Builder(Collections.singletonList(config))
                            .setInputApk(unsigned).setOutputApk(signed).setMinSdkVersion(26)
                            .setV1SigningEnabled(false).setV2SigningEnabled(true)
                            .setV3SigningEnabled(false).setV4SigningEnabled(false).build().sign();
                    ApkVerifier.Result result = new ApkVerifier.Builder(signed).setMinCheckedPlatformVersion(26)
                            .setMaxCheckedPlatformVersion(35).build().verify();
                    if (!result.isVerified() || !result.getSignerCertificates().contains(cert))
                        throw new IOException("安装包签名校验失败");
                    if (!versions.edit().putInt(appId, version).commit()) throw new IOException("无法更新作品版本");
                    return Files.readAllBytes(signed.toPath());
                } finally { signed.delete(); }
            } finally { unsigned.delete(); }
        }
    }
}
