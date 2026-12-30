package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.Bundle;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyPairGenerator;
import java.security.KeyStore;
import java.security.PrivateKey;
import java.security.cert.Certificate;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

import javax.security.auth.x500.X500Principal;

import io.github.muntashirakon.adb.AbsAdbConnectionManager;
import io.github.muntashirakon.adb.AdbStream;

/** Local device tools, color and the private HOME importer share one queue in :device_bridge. */
final class DeviceBridge {
    private static final String HOST = "127.0.0.1";
    private static final String STORE = "AndroidKeyStore";
    private static final String ALIAS = "eevee_local_adb";
    private static final String END = "__EEVEE_EXIT__";
    private static final ExecutorService NETWORK = Executors.newSingleThreadExecutor();
    static final ExecutorService OPERATIONS = Executors.newSingleThreadExecutor();
    private static volatile Client active;
    private static volatile boolean retired;

    private DeviceBridge() {}

    private static SharedPreferences prefs(Context app) {
        return app.getSharedPreferences("local_adb", Context.MODE_PRIVATE);
    }

    private static KeyStore store() throws GeneralSecurityException, IOException {
        KeyStore keys = KeyStore.getInstance(STORE);
        keys.load(null);
        return keys;
    }

    static boolean paired(Context app) {
        if (retired || !prefs(app).getBoolean("paired", false)) return false;
        try { return store().containsAlias(ALIAS); }
        catch (GeneralSecurityException | IOException ignored) { return false; }
    }

    static int lastPort(Context app) { return prefs(app).getInt("port", 0); }
    static boolean connected() {
        Client client = active;
        return client != null && client.isConnected();
    }

    static boolean validPort(int port) {
        // Android wireless debugging uses dynamically allocated ports, never the legacy TCP port.
        return port >= 1024 && port <= 65535 && port != 5555;
    }

    static boolean needsRestart() { return retired; }

    private static final class Client extends AbsAdbConnectionManager {
        private final PrivateKey key;
        private final Certificate certificate;

        Client(boolean create) throws GeneralSecurityException, IOException {
            KeyStore keys = store();
            if (create && !keys.containsAlias(ALIAS)) {
                KeyPairGenerator generator = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_RSA, STORE);
                generator.initialize(new KeyGenParameterSpec.Builder(ALIAS,
                        KeyProperties.PURPOSE_SIGN | KeyProperties.PURPOSE_VERIFY | KeyProperties.PURPOSE_DECRYPT)
                        .setKeySize(2048)
                        .setCertificateSubject(new X500Principal("CN=EEVEE local"))
                        // Conscrypt supplies the padded TLS signature block to the hardware key.
                        .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                        .setDigests(KeyProperties.DIGEST_SHA256, KeyProperties.DIGEST_SHA384,
                                KeyProperties.DIGEST_SHA512, KeyProperties.DIGEST_NONE)
                        .setSignaturePaddings(KeyProperties.SIGNATURE_PADDING_RSA_PKCS1,
                                KeyProperties.SIGNATURE_PADDING_RSA_PSS)
                        .build());
                generator.generateKeyPair();
            }
            key = (PrivateKey) keys.getKey(ALIAS, null);
            certificate = keys.getCertificate(ALIAS);
            if (key == null || certificate == null) throw new GeneralSecurityException();
            setHostAddress(HOST);
            setApi(Build.VERSION.SDK_INT);
            setTimeout(7, TimeUnit.SECONDS);
            setThrowOnUnauthorised(true);
        }

        @Override protected PrivateKey getPrivateKey() { return key; }
        @Override protected Certificate getCertificate() { return certificate; }
        @Override protected String getDeviceName() { return "EEVEE-local"; }
    }

    private static <T> T timed(Callable<T> work, String failed) throws IOException {
        if (retired) throw new IOException("请重新打开本机 ADB。");
        Future<T> task = NETWORK.submit(work);
        try {
            return task.get(12, TimeUnit.SECONDS);
        } catch (TimeoutException | InterruptedException stopped) {
            retired = true;
            active = null;
            task.cancel(true);
            if (stopped instanceof InterruptedException) Thread.currentThread().interrupt();
            throw new IOException("操作超时，请核对无线调试端口后重新打开本机 ADB。");
        } catch (ExecutionException problem) {
            if (problem.getCause() instanceof GeneralSecurityException) {
                throw new IOException("系统密钥服务无法使用本机凭据，请解锁后重试或重新配对。");
            }
            if (problem.getCause() instanceof LinkageError) {
                throw new IOException("此系统无法加载无线调试组件。");
            }
            throw new IOException(failed);
        }
    }

    static void pair(Context app, int port, String pin) throws IOException {
        if (!validPort(port) || pin == null || !pin.matches("[0-9]{6}")) {
            throw new IOException("请核对配对端口和 6 位配对码。");
        }
        disconnect();
        boolean ok = timed(() -> new Client(true).pair(HOST, port, pin),
                "配对失败。请保持系统配对弹窗打开，使用弹窗中的新端口与配对码。");
        if (!ok || !prefs(app).edit().putBoolean("paired", true).remove("port").commit()) {
            throw new IOException("配对记录未保存，请重新配对。");
        }
    }

    static void connect(Context app, int port) throws IOException {
        if (!validPort(port) || !paired(app)) throw new IOException("请先配对并核对连接端口。");
        disconnect();
        active = timed(() -> {
            Client next = new Client(false);
            boolean ready = false;
            try {
                ready = next.connect(HOST, port) && "2000".equals(read(next, "id -u").trim());
                if (!ready) throw new IOException();
                return next;
            } finally {
                if (!ready) next.disconnect();
            }
        }, "连接失败。请使用无线调试首页的连接端口。若系统已忘记伊布，请重新配对。");
        // A just-finished pairing page can leave this process reclaimable immediately.
        if (!prefs(app).edit().putInt("port", port).commit()) {
            disconnect();
            throw new IOException("连接端口未保存，请重新连接本机。");
        }
    }

    static String execute(Context app, DeviceAction action) throws IOException {
        Client current = active;
        if (action == null || current == null || !connected()) throw new IOException("请先连接本机。");
        return action.perform(app, command -> {
            if (current != active) throw new IOException("本机连接已断开。");
            return timed(() -> read(current, command), "设备操作失败，请检查无线调试连接和系统限制。");
        });
    }

    static Bundle color(Context app, String operation, int saturation, int warmth, boolean grayLink, boolean warmthLink)
            throws IOException {
        Bundle result = new Bundle();
        result.putBoolean("ok", true);
        if (ToneProvider.RESTORE.equals(operation) && !ToneSettings.pending(app)) {
            result.putString("text", "没有待恢复的系统调色");
            return result;
        }
        if (!paired(app)) throw new IOException("未找到可用的配对记录。请在「本机 ADB」完成配对并连接。");
        if (!validPort(lastPort(app))) throw new IOException(
                "已配对，还需连接一次。请在「本机 ADB」填写无线调试首页的连接端口，配对端口不能用于连接。");
        boolean temporary = !connected();
        if (temporary) connect(app, lastPort(app));
        try {
            Client current = active;
            ToneSettings settings = new ToneSettings(app, command -> {
                if (current == null || current != active) throw new IOException("本机连接已断开");
                return timed(() -> read(current, command), "系统未允许此项调色，或无线调试已断开。");
            });
            String text = switch (operation) {
                case ToneProvider.CHECK -> {
                    settings.verifyUser();
                    yield "本机 ADB 已连接";
                }
                case ToneProvider.PROBE -> settings.probe();
                case ToneProvider.APPLY -> settings.apply(saturation, warmth, grayLink, warmthLink);
                case ToneProvider.RESTORE -> settings.restore();
                default -> throw new IOException("不支持的调色操作");
            };
            result.putString("text", text);
            result.putInt("channels", settings.channels());
            return result;
        } finally {
            if (temporary) disconnect();
        }
    }

    // A closed stream without a complete exit marker must not be treated as a successful write.
    private static String read(Client client, String command) throws IOException, InterruptedException {
        return read(client,command,49152);
    }

    private static String read(Client client, String command, int limit) throws IOException, InterruptedException {
        try (AdbStream stream = client.openStream("shell:" + command + "; echo " + END + "$?")) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] data = new byte[4096];
            while (out.size() < limit) {
                int n = stream.read(data, 0, data.length);
                if (n <= 0) break;
                out.write(data, 0, n);
                if (data[n - 1] == '\n') {
                    String text = out.toString(StandardCharsets.UTF_8.name()).replace("\r", "");
                    if (text.endsWith(END + "0\n")) return text.substring(0, text.length() - END.length() - 2);
                    if (text.contains(END)) break;
                }
            }
            throw new IOException();
        }
    }

    // No command strings cross Binder. The HOME reader only exports, checks focus,
    // takes a single in-memory PNG or performs one horizontal gesture.
    static String homeExport(Context app, String pkg) throws IOException {
        String authority = HomeExport.authority(app,pkg);
        if (authority==null) return null;
        Client current=active;
        if (current==null) throw new IOException("本机 ADB 已断开。");
        try {
            String out=timed(() -> read(current,"content call --user " + (android.os.Process.myUid()/100000) +
                    " --uri content://" + authority +
                    " --method EXPORT_LAYOUT_XML", 256*1024),"桌面未提供布局导出。");
            return HomeSource.exportXml(out);
        } catch (IOException e) {
            if (!connected()) throw e;
            return null;
        }
    }

    static boolean homeFocused(android.content.ComponentName expected) throws IOException {
        Client current=active;
        if (current==null) throw new IOException("本机 ADB 已断开。");
        return HomeSource.focused(timed(() -> read(current,
                "dumpsys window displays | grep -E 'mCurrentFocus=|mFocusedApp='"),
                "无法确认原桌面处于前台。"), expected, android.os.Process.myUid()/100000);
    }

    static void homeMove(int width, int height, boolean rtl, boolean first) throws IOException {
        Client current=active;
        if (current==null) throw new IOException("本机 ADB 已断开。");
        String swipe=first ? "input keyevent KEYCODE_HOME" : HomeSource.gesture(width,height,rtl);
        timed(() -> {
            String text=read(current,swipe);
            if (!text.trim().isEmpty()) throw new IOException();
            return true;
        },"系统没有允许自动翻页。可以改用选择截图。");
    }

    static int homeFrame(ByteBuffer output) throws IOException {
        Client current=active;
        if (current==null) throw new IOException("本机 ADB 已断开。");
        return timed(() -> {
            try (AdbStream stream=current.openStream("exec:screencap -p")) {
                byte[] chunk=new byte[32768];
                while (output.hasRemaining()) {
                    int n=stream.read(chunk,0,Math.min(output.remaining(),chunk.length));
                    if (n<=0) break;
                    output.put(chunk,0,n);
                    if (HomeSource.completePng(output)) return output.position();
                }
                throw new IOException();
            }
        },"系统未能提供完整桌面画面，请检查调试连接或改用选择截图。");
    }

    static void disconnect() {
        Client previous = active;
        active = null;
        if (previous == null) return;
        try { timed(() -> { previous.disconnect(); return null; }, "断开失败。"); }
        catch (IOException ignored) { retired = true; }
    }

    static void forget(Context app) throws IOException {
        disconnect();
        try {
            store().deleteEntry(ALIAS);
            if (!prefs(app).edit().clear().commit()) throw new IOException();
            // libadb caches the TLS context. Retire this private process before using a new identity.
            retired = true;
        } catch (GeneralSecurityException | IOException failure) {
            throw new IOException("凭据清除失败，请在无线调试中忘记伊布。");
        }
    }
}
