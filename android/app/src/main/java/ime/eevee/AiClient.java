package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;
import android.util.Base64OutputStream;

import org.json.JSONException;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.function.Consumer;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;
import javax.net.ssl.HttpsURLConnection;
import ime.eevee.AiProfile.Purpose;

import static java.nio.charset.StandardCharsets.UTF_8;

final class AiClient {
    private static final String STORE = "AndroidKeyStore";
    private static final String ALIAS = "ime.eevee.ai.v1";
    private static final int SEARCH_RESPONSE_LIMIT = 4 * 1024 * 1024;
    private static final int IMAGE_BODY_LIMIT = 24 * 1024 * 1024;
    private static final String IMAGES_TOO_LARGE = "附图请求超过 24 MiB，请减少图片或缩小后重试";

    // Interrupting a Future alone cannot reliably wake a blocked HTTPS read.
    private static final class GenerationWatch {
        private static final ScheduledThreadPoolExecutor timer = new ScheduledThreadPoolExecutor(1);
        static {
            timer.setRemoveOnCancelPolicy(true);
            timer.setKeepAliveTime(10, TimeUnit.SECONDS);
            timer.allowCoreThreadTimeOut(true);
        }

        static ScheduledFuture<?> watch(HttpsURLConnection connection) {
            Thread worker = Thread.currentThread();
            return timer.scheduleWithFixedDelay(() -> {
                if (worker.isInterrupted()) connection.disconnect();
            }, 500, 500, TimeUnit.MILLISECONDS);
        }
    }

    private static SharedPreferences settings(Context context) {
        return context.getSharedPreferences("ai", Context.MODE_PRIVATE);
    }

    static AiProfile current(Context context) {
        SharedPreferences prefs = settings(context);
        return saved(context, prefs.getBoolean("useAioa", false));
    }

    // Preserve the pre-AIOA slot, including its original keystore binding, across upgrades.
    static AiProfile saved(Context context, boolean aioa) {
        SharedPreferences prefs = settings(context);
        if (!prefs.contains(aioa ? "aioa.encrypted" : "encrypted")) return null;
        try {
            if (aioa) return new AiProfile(AioaConfig.restore(prefs.getString("aioa.options", "")),
                    prefs.getString("aioa.credential", ""));
            AiProfile.Service service = AiProfile.Service.valueOf(prefs.getString("service", ""));
            if (service == AiProfile.Service.AIOA) return null;
            return new AiProfile(service, prefs.getString("model", ""), prefs.getString("base", ""),
                    prefs.getString("credential", ""));
        } catch (IllegalArgumentException | JSONException invalid) {
            return null;
        }
    }

    static boolean isConfigured(Context context) {
        return current(context) != null;
    }

    // The settings screen and the IME share one process. Serialize profile writes with key lookup.
    static synchronized void save(Context context, AiProfile profile, String key) throws Exception {
        SharedPreferences prefs = settings(context);
        SharedPreferences.Editor editor = prefs.edit();
        boolean aioa = profile.aioa != null;
        String prefix = aioa ? "aioa." : "";
        String issue = profile.keyIssue(key, saved(context, aioa));
        if (issue != null) throw new IllegalArgumentException(issue);
        if (key.isEmpty()) {
            decrypt(prefs, profile);
        } else {
            Cipher cipher = cipher(profile, null);
            editor.putString(prefix + "iv", Base64.encodeToString(cipher.getIV(), Base64.NO_WRAP));
            editor.putString(prefix + "encrypted", Base64.encodeToString(cipher.doFinal(key.getBytes(UTF_8)), Base64.NO_WRAP));
            // Bind checkpoints and conversation history to a key generation, never the key or
            // a hash of it. Saving settings with the password blank deliberately leaves this untouched.
            editor.putString(prefix + "credential", java.util.UUID.randomUUID().toString());
        }
        if (aioa) editor.putString("aioa.options", profile.aioa.options().toString());
        else editor.putString("service", profile.service.name()).putString("model", profile.model)
                .putString("base", profile.base);
        if (!editor.putBoolean("useAioa", aioa).commit()) throw new IOException();
    }

    static synchronized void clear(Context context) throws Exception {
        boolean removed = settings(context).edit().clear().commit();
        KeyStore store = KeyStore.getInstance(STORE);
        store.load(null);
        store.deleteEntry(ALIAS);
        if (!removed) throw new IOException();
    }

    private static Cipher cipher(AiProfile profile, byte[] iv) throws GeneralSecurityException, IOException {
        KeyStore store = KeyStore.getInstance(STORE);
        store.load(null);
        SecretKey key = (SecretKey) store.getKey(ALIAS, null);
        if (key == null && iv == null) {
            KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
            generator.init(new KeyGenParameterSpec.Builder(ALIAS,
                    KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
            key = generator.generateKey();
        }
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        if (iv == null) cipher.init(Cipher.ENCRYPT_MODE, key);
        else cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, iv));
        // A modified service or endpoint invalidates the credential, even if prefs were edited.
        cipher.updateAAD((profile.service.name() + "\n" + profile.endpoint).getBytes(UTF_8));
        return cipher;
    }

    private static String decrypt(SharedPreferences prefs, AiProfile profile) throws Exception {
        String prefix = profile.aioa == null ? "" : "aioa.";
        Cipher cipher = cipher(profile, Base64.decode(prefs.getString(prefix + "iv", ""), Base64.NO_WRAP));
        return new String(cipher.doFinal(Base64.decode(prefs.getString(prefix + "encrypted", ""), Base64.NO_WRAP)), UTF_8);
    }

    static List<AioaCatalog.Option> catalog(Context context, String key, String kind) throws IOException {
        if (key.isEmpty()) {
            synchronized (AiClient.class) {
                AiProfile stored = saved(context, true);
                if (stored == null) throw new IOException("请先填写 AIOA API 密钥");
                try { key = decrypt(settings(context), stored); }
                catch (Exception failure) { throw new IOException("请重新填写 AIOA API 密钥"); }
            }
        }
        return AioaCatalog.load(key, kind);
    }

    /** Scene is a fixed enum. An image requires the existing explicit preview and send step. */
    static String askKeyboard(Context context, String instruction, AiProfile expected, Bitmap screenshot, InputScene scene)
            throws IOException {
        return writeKeyboard(context, instruction, expected,
                screenshot == null ? null : Collections.singletonList(screenshot), scene, null, null);
    }

    static String writeKeyboard(Context context, String instruction, AiProfile expected, List<Bitmap> images,
                                InputScene scene, OwnerMemory.Turn preference, PersonaBook.Role role) throws IOException {
        if (images != null) {
            if (expected == null) throw new IOException("请重新确认图片和 AI 服务");
            checkImageCount(images);
        }
        return ask(context, instruction, expected, null, ChatActivity.MAX_QUESTION, images, Purpose.TEXT, scene,
                images == null ? preference : null, null, role);
    }

    private static void checkImageCount(List<Bitmap> images) throws IOException {
        if (images == null || images.isEmpty() || images.size() > AiProfile.MAX_IMAGES) {
            throw new IOException("请选择 1 至 " + AiProfile.MAX_IMAGES + " 张图片");
        }
    }

    static String jpegData(Bitmap screenshot) throws IOException {
        return jpegData(screenshot, 90);
    }

    private static String jpegData(Bitmap screenshot, int quality) throws IOException {
        if (screenshot == null || screenshot.isRecycled()) throw new IOException("图片已失效，请重新选择");
        if (Thread.currentThread().isInterrupted()) throw new IOException("已取消");
        // Encode the cropped preview directly into the data URL, without a second JPEG buffer.
        ByteArrayOutputStream data = new ByteArrayOutputStream();
        data.write("data:image/jpeg;base64,".getBytes(UTF_8));
        try (OutputStream encoder = new Base64OutputStream(data, Base64.NO_WRAP)) {
            if (!screenshot.compress(Bitmap.CompressFormat.JPEG, quality, encoder)) {
                throw new IOException("图片压缩失败，请重新选择");
            }
        }
        return data.toString("US-ASCII");
    }

    /** Chat pins its displayed model before queuing to avoid forwarding history after a service switch. */
    static AiProfile.Turn chat(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior,
                              OwnerMemory.Turn preference, Consumer<String> progress) throws IOException {
        AioaTransport.Display display = new AioaTransport.Display(progress);
        String answer = ask(context, instruction, expected, prior, ChatActivity.MAX_QUESTION, null, Purpose.TEXT,
                InputScene.GENERAL, preference, display, null);
        return new AiProfile.Turn(instruction, answer, display.summary);
    }

    static String discuss(Context context, String prompt, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        return ask(context, prompt, expected, prior, Math.max(ScriptRunner.LIMIT, CreativeProgram.MAX_SOURCE) + 128_000,
                null, Purpose.TEXT);
    }

    static String script(Context context, String prompt, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        return ask(context, prompt, expected, prior, ScriptRunner.LIMIT + 128_000, null, Purpose.SCRIPT);
    }

    static String design(Context context, String prompt, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        return ask(context, prompt, expected, prior, 192_000, null, Purpose.DESIGN);
    }

    static FilterCompatibility filter(Context context, String instruction, AiProfile expected, FilterDesign base,
                                      VisualCapabilities caps)
            throws IOException {
        if (expected == null) throw new IOException("请先设置 AI 服务");
        String answer = ask(context, FilterDesign.prompt(instruction, base, caps), expected,
                java.util.Collections.emptyList(), 192_000, null, Purpose.FILTER);
        return FilterCompatibility.adapt(FilterDesign.parse(answer), caps.normal, caps.channels);
    }

    static MiniSpec mini(Context context, String instruction, String kind, MiniSpec base, AiProfile expected)
            throws IOException {
        if (expected == null) throw new IOException("请先设置 AI 服务");
        String answer = ask(context, MiniDesign.prompt(context, instruction, kind, base), expected,
                java.util.Collections.emptyList(), 192_000, null, Purpose.MINI);
        return MiniDesign.checked(answer, kind, Signal.ACCEL.supported(context));
    }

    static String code(Context context, String request, String source, AiProfile expected) throws IOException {
        return code(context, request, source, expected, null);
    }

    /** Streaming services can report received character counts on the worker, never partial code. */
    static String code(Context context, String request, String source, AiProfile expected,
                       Consumer<Integer> progress) throws IOException {
        return ProjectEngine.generate(context, request, source, expected, progress);
    }

    /** One explicit generation step. Deltas are checkpoint-only; the complete answer is authoritative. */
    static String generateText(Context context, String prompt, AiProfile expected, Purpose purpose,
                               Consumer<String> delta) throws IOException {
        if (expected == null) throw new IOException("请先设置 AI 服务");
        return ask(context, prompt, expected, Collections.emptyList(), CodeBook.LIMIT * 2 + 128_000,
                null, purpose, InputScene.GENERAL, null, new AioaTransport.Display(delta, true), null);
    }

    static String validateCode(Context context, String request, String source, String response) throws IOException {
        String code = CodeBook.parse(response, true);
        if (source.isEmpty() && AutomationGuide.requested(request) && !AutomationSpec.marked(code))
            throw new IOException("模型没有返回可用的后台自动化脚本，请重新生成。");
        if (source.isEmpty() && SpeechSpec.requested(request) && !SpeechSpec.uses(code))
            throw new IOException("模型未接入伊布离线朗读，请重新生成。");
        // A brief mentioning both a window and the home screen can be a
        // conversion to one bounded widget, with no runtime bridge required.
        boolean runtime = !CodeBook.widgetPrompt(request, source) && EeveeRuntime.requested(request);
        if ((runtime || EeveeRuntime.uses(source)) && !EeveeRuntime.uses(code))
            throw new IOException("模型缺少 EEVEE Runtime 声明，请重试。原程序已保留。");
        if (CodeBook.desktopPrompt(request, source) || DesktopTask.uses(source) || DesktopTask.uses(code)
                || DesktopTask.requested(request) && runtime)
            return DesktopTask.generated(context,request,source,code);
        return code;
    }

    static String creative(Context context, String prompt, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        if (prior == null || expected == null) throw new IOException("请重新确认特效使用的 AI 服务");
        return ask(context, prompt, expected, prior, CreativeProgram.MAX_SOURCE + 128_000, null, Purpose.CREATIVE);
    }

    private static String ask(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior,
                              int limit, List<Bitmap> images, Purpose purpose) throws IOException {
        return ask(context, instruction, expected, prior, limit, images, purpose, InputScene.GENERAL, null);
    }

    private static String ask(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior,
                              int limit, List<Bitmap> images, Purpose purpose, InputScene scene,
                              OwnerMemory.Turn preference) throws IOException {
        return ask(context, instruction, expected, prior, limit, images, purpose, scene, preference, null, null);
    }

    private static String ask(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior,
                              int limit, List<Bitmap> images, Purpose purpose, InputScene scene,
                              OwnerMemory.Turn preference, AioaTransport.Display display, PersonaBook.Role role) throws IOException {
        if (instruction == null || instruction.trim().isEmpty() || instruction.length() > limit) {
            throw new IOException("请输入 1 至 " + limit + " 字的指令");
        }
        AiProfile profile;
        String key;
        synchronized (AiClient.class) {
            profile = current(context);
            if (profile == null) throw new IOException("请先设置 AI 服务");
            if ((prior != null || images != null || expected != null) && !profile.sameModel(expected)) {
                throw new IOException("服务或模型已更改，请核对后重新发送");
            }
            try {
                key = decrypt(settings(context), profile);
            } catch (Exception unavailable) {
                throw new IOException("无法读取密钥，请重新保存 AI 设置");
            }
        }
        // Style is user data, never part of system instructions, history, or the editor's draft.
        if (role != null && purpose == Purpose.TEXT && prior == null && !scene.search()) instruction = role.prompt(instruction);
        return send(EngineSettings.get(context), profile, key, instruction, prior, images, purpose, scene, preference, display,
                () -> profile.sameModel(current(context)));
    }

    /** Test exactly the unsaved form shown in the confirmation dialog. */
    static void testConnection(Context context, AiProfile profile, String key) throws IOException {
        synchronized (AiClient.class) {
            String issue = profile.keyIssue(key, saved(context, profile.aioa != null));
            if (issue != null) throw new IOException(issue);
            if (key.isEmpty()) {
                try {
                    key = decrypt(settings(context), profile);
                } catch (Exception unavailable) {
                    throw new IOException("无法读取密钥，请重新填写");
                }
            }
        }
        send(EngineSettings.get(context), profile, key, "请仅回复 OK", java.util.Collections.emptyList(), null, Purpose.TEXT, InputScene.GENERAL,
                null, null, () -> true);
    }

    // Finish every attachment locally before opening a connection. Never send a partial batch on failure.
    static byte[] imageBody(AiProfile profile, String instruction, List<Bitmap> images, InputScene scene)
            throws IOException, JSONException {
        return imageBody(profile, instruction, images, scene, null);
    }

    private static byte[] imageBody(AiProfile profile, String instruction, List<Bitmap> images, InputScene scene,
                                    EngineSettings settings) throws IOException, JSONException {
        checkImageCount(images);
        try {
            // Compress only if the full-quality, already-cropped batch exceeds the byte budget.
            // Re-encode locally before opening the connection, never send a subset or retry a POST.
            for (int quality : new int[]{90, 76, 58}) {
                byte[] body = encodeBatch(profile, instruction, images, scene, settings, quality);
                if (body != null) return body;
            }
            throw new IOException(IMAGES_TOO_LARGE);
        } catch (OutOfMemoryError insufficient) {
            throw new IOException("可用内存不足，请减少图片后重试");
        }
    }

    private static byte[] encodeBatch(AiProfile profile, String instruction, List<Bitmap> images, InputScene scene,
                                      EngineSettings settings, int quality) throws IOException, JSONException {
        int remaining = IMAGE_BODY_LIMIT;
        List<String> urls = new ArrayList<>(images.size());
        for (Bitmap image : images) {
            String url = jpegData(image, quality);
            remaining -= url.length();
            if (remaining < 0) return null;
            urls.add(url);
        }
        byte[] body = profile.requestParts(instruction, null, urls, Purpose.TEXT, scene, null,
                settings != null && settings.stream, settings != null && settings.thinking,
                settings != null ? settings.tokens : 0, false).getBytes(UTF_8);
        return body.length <= IMAGE_BODY_LIMIT ? body : null;
    }

    private static String send(EngineSettings settings, AiProfile profile, String key, String instruction,
                               List<AiProfile.Turn> prior,
                               List<Bitmap> images, Purpose purpose, InputScene scene, OwnerMemory.Turn preference,
                               AioaTransport.Display display, java.util.function.BooleanSupplier current) throws IOException {
        try {
            byte[] data = images == null
                    ? profile.requestParts(instruction, prior, null, purpose, scene, preference, settings.stream,
                            settings.thinking, settings.tokens, display != null && display.segment).getBytes(UTF_8)
                    : imageBody(profile, instruction, images, scene, settings);
            if (!current.getAsBoolean()) throw new IOException("服务或模型已更改，请核对后重新发送");
            return AioaTransport.send(profile, key, data, images != null, purpose, display, current, settings);
        } catch (JSONException invalid) {
            throw new IOException("无法准备 AI 请求");
        }
    }

    /** Only built-in profiles can use hosted search. A query never carries prior turns or images. */
    static String search(Context context, AiProfile expected, String body) throws IOException {
        String key;
        synchronized (AiClient.class) {
            AiProfile current = current(context);
            if (current == null || !current.sameModel(expected) || !current.service.hostedSearch()) {
                throw new IOException("搜索服务已更改，请核对后重新搜索");
            }
            try {
                key = decrypt(settings(context), current);
            } catch (Exception unavailable) {
                throw new IOException("无法读取密钥，请重新保存 AI 设置");
            }
        }
        String endpoint = expected.service == AiProfile.Service.DEEPSEEK
                ? "https://api.deepseek.com/v1/tools/search" : expected.endpoint;
        return postSearch(endpoint, key, body.getBytes(UTF_8), EngineSettings.get(context));
    }

    private static String postSearch(String endpoint, String key, byte[] data, EngineSettings settings)
            throws IOException {
        HttpsURLConnection connection = null;
        ScheduledFuture<?> watch = null;
        try {
            if (Thread.currentThread().isInterrupted()) throw new IOException();
            connection = (HttpsURLConnection) new URL(endpoint).openConnection();
            watch = GenerationWatch.watch(connection);
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(30_000);
            connection.setReadTimeout(settings.idleMinutes * 60_000);
            connection.setRequestMethod("POST");
            connection.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            connection.setRequestProperty("Authorization", "Bearer " + key);
            connection.setDoOutput(true);
            connection.setFixedLengthStreamingMode(data.length);
            try (OutputStream stream = connection.getOutputStream()) {
                if (Thread.currentThread().isInterrupted()) throw new IOException();
                stream.write(data);
            }
            int status = connection.getResponseCode();
            if (status < 200 || status >= 300) throw new HttpError(status, false);
            try (InputStream stream = connection.getInputStream()) {
                return readSearch(stream);
            }
        } catch (HttpError safe) {
            throw safe;
        } catch (SocketTimeoutException timeout) {
            throw new IOException("AI 请求超时，请稍后重试");
        } catch (JSONException invalid) {
            throw new IOException("回复不完整或格式不兼容，请检查模型与接口");
        } catch (Exception failure) {
            // Never surface raw provider responses, URLs or transport exceptions to the keyboard.
            throw new IOException("无法连接 AI 服务，请检查网络和地址");
        } finally {
            if (watch != null) watch.cancel(false);
            if (connection != null) connection.disconnect();
        }
    }

    private static String readSearch(InputStream in) throws IOException, JSONException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        for (int n; (n = in.read(buffer)) != -1;) {
            if (Thread.currentThread().isInterrupted()) throw new IOException();
            if (out.size() + n > SEARCH_RESPONSE_LIMIT) throw new JSONException("Overflow");
            out.write(buffer, 0, n);
        }
        return new String(out.toByteArray(), UTF_8);
    }

    private static final class HttpError extends IOException {
        private static final long serialVersionUID = 1L;

        HttpError(int status, boolean withScreen) {
            super(status == 401 || status == 403 ? "密钥无效或无权使用该模型"
                    : status == 429 ? "请求过于频繁或额度不足"
                    : status >= 300 && status < 400 ? "已拦截重定向，请填写最终服务地址"
                    : withScreen && status == 413 ? "图片过大，请减少图片或缩小后重试"
                    : withScreen && (status == 400 || status == 415 || status == 422)
                    ? "附图请求被拒绝，请检查模型是否支持图片及当前张数（HTTP " + status + "）"
                    : "AI 服务请求失败（HTTP " + status + "）");
        }
    }
}
