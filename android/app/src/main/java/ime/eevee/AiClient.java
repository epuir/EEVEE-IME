package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;

import org.json.JSONException;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.List;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;
import javax.net.ssl.HttpsURLConnection;

import static java.nio.charset.StandardCharsets.UTF_8;

final class AiClient {
    private static final String STORE = "AndroidKeyStore";
    private static final String ALIAS = "ime.eevee.ai.v1";
    private static final int RESPONSE_LIMIT = 1024 * 1024;

    private static SharedPreferences settings(Context context) {
        return context.getSharedPreferences("ai", Context.MODE_PRIVATE);
    }

    static AiProfile current(Context context) {
        SharedPreferences prefs = settings(context);
        if (!prefs.contains("encrypted")) return null;
        try {
            return new AiProfile(AiProfile.Service.valueOf(prefs.getString("service", "")),
                    prefs.getString("model", ""), prefs.getString("base", ""));
        } catch (IllegalArgumentException invalid) {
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
        String issue = profile.keyIssue(key, current(context));
        if (issue != null) throw new IllegalArgumentException(issue);
        if (key.isEmpty()) {
            decrypt(prefs, profile);
        } else {
            Cipher cipher = cipher(profile, null);
            editor.putString("iv", Base64.encodeToString(cipher.getIV(), Base64.NO_WRAP));
            editor.putString("encrypted", Base64.encodeToString(cipher.doFinal(key.getBytes(UTF_8)), Base64.NO_WRAP));
        }
        if (!editor.putString("service", profile.service.name()).putString("model", profile.model)
                .putString("base", profile.base).commit()) throw new IOException();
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
        Cipher cipher = cipher(profile, Base64.decode(prefs.getString("iv", ""), Base64.NO_WRAP));
        return new String(cipher.doFinal(Base64.decode(prefs.getString("encrypted", ""), Base64.NO_WRAP)), UTF_8);
    }

    /** Blocking. Only receives the instruction explicitly submitted by the user. */
    static String ask(Context context, String instruction) throws IOException {
        return ask(context, instruction, null, null);
    }

    /** Chat pins its displayed model before queuing to avoid forwarding history after a service switch. */
    static String ask(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        return ask(context, instruction, expected, prior, 8000);
    }

    static String discuss(Context context, String prompt, AiProfile expected, List<AiProfile.Turn> prior)
            throws IOException {
        return ask(context, prompt, expected, prior, ScriptRunner.LIMIT + 8000);
    }

    private static String ask(Context context, String instruction, AiProfile expected, List<AiProfile.Turn> prior,
                              int limit) throws IOException {
        if (instruction == null || instruction.trim().isEmpty() || instruction.length() > limit) {
            throw new IOException("请输入 1 至 " + limit + " 字的指令");
        }
        AiProfile profile;
        String key;
        synchronized (AiClient.class) {
            profile = current(context);
            if (profile == null) throw new IOException("请先设置 AI 服务");
            if (prior != null && !profile.sameModel(expected)) throw new IOException("模型已更改，请核对后重新发送");
            try {
                key = decrypt(settings(context), profile);
            } catch (Exception unavailable) {
                throw new IOException("无法读取密钥，请重新保存 AI 设置");
            }
        }
        return send(profile, key, instruction, prior);
    }

    /** Test exactly the unsaved form shown in the confirmation dialog. */
    static void testConnection(Context context, AiProfile profile, String key) throws IOException {
        synchronized (AiClient.class) {
            String issue = profile.keyIssue(key, current(context));
            if (issue != null) throw new IOException(issue);
            if (key.isEmpty()) {
                try {
                    key = decrypt(settings(context), profile);
                } catch (Exception unavailable) {
                    throw new IOException("无法读取密钥，请重新填写");
                }
            }
        }
        send(profile, key, "请仅回复 OK", null);
    }

    private static String send(AiProfile profile, String key, String instruction, List<AiProfile.Turn> prior)
            throws IOException {
        HttpsURLConnection connection = null;
        try {
            byte[] data = profile.request(instruction, prior).getBytes(UTF_8);
            if (Thread.currentThread().isInterrupted()) throw new IOException();
            connection = (HttpsURLConnection) new URL(profile.endpoint).openConnection();
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(10000);
            connection.setReadTimeout(60000);
            connection.setRequestMethod("POST");
            connection.setRequestProperty("Content-Type", "application/json; charset=utf-8");
            connection.setRequestProperty("Authorization", "Bearer " + key);
            connection.setDoOutput(true);
            connection.setFixedLengthStreamingMode(data.length);
            try (OutputStream stream = connection.getOutputStream()) {
                stream.write(data);
            }
            int status = connection.getResponseCode();
            if (status < 200 || status >= 300) throw new HttpError(status);
            try (InputStream stream = connection.getInputStream()) {
                return parseStream(profile, stream);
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
            if (connection != null) connection.disconnect();
        }
    }

    private static String parseStream(AiProfile profile, InputStream in) throws IOException, JSONException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        for (int n; (n = in.read(buffer)) != -1;) {
            if (Thread.currentThread().isInterrupted()) throw new IOException();
            if (out.size() + n > RESPONSE_LIMIT) throw new JSONException("Overflow");
            out.write(buffer, 0, n);
        }
        return profile.parse(new String(out.toByteArray(), UTF_8));
    }

    private static final class HttpError extends IOException {
        private static final long serialVersionUID = 1L;

        HttpError(int status) {
            super(status == 401 || status == 403 ? "密钥无效或无权使用该模型"
                    : status == 429 ? "请求过于频繁或额度不足"
                    : status >= 300 && status < 400 ? "已拦截重定向，请填写最终服务地址"
                    : "AI 服务请求失败（HTTP " + status + "）");
        }
    }
}
