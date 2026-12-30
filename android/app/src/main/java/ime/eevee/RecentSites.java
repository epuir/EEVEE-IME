package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.Base64;

import org.json.JSONArray;

import java.net.URI;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.util.ArrayList;
import java.util.List;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

/** Opt-in history of public pages opened in EEVEE. Browser observation never writes here. */
final class RecentSites {
    private static final int LIMIT = 20;
    private static final String STORE = "AndroidKeyStore";
    private static boolean unreadable;

    private RecentSites() {}

    private static SharedPreferences settings(Context context) {
        return context.getSharedPreferences("recent_sites", Context.MODE_PRIVATE);
    }

    private static String alias(Context context) {
        return context.getPackageName() + ".ime.eevee.recent_sites.v1";
    }

    static synchronized boolean enabled(Context context) {
        try {
            return settings(context).getBoolean("enabled", false);
        } catch (RuntimeException unavailable) {
            return false;
        }
    }

    static synchronized boolean unreadable() { return unreadable; }

    static synchronized boolean enable(Context context, boolean value) {
        if (!value) return erase(context, false);
        if (enabled(context)) return true;
        WebMemory.invalidatePending();
        try {
            // Enabling starts a new history and never imports the two short-term pages.
            unreadable = false;
            return settings(context).edit().clear().putBoolean("enabled", true).commit();
        } catch (RuntimeException unavailable) {
            return false;
        }
    }

    static synchronized boolean clear(Context context) {
        return erase(context, enabled(context));
    }

    private static boolean erase(Context context, boolean keepEnabled) {
        WebMemory.invalidatePending();
        try {
            SharedPreferences.Editor edit = settings(context).edit().clear();
            if (keepEnabled) edit.putBoolean("enabled", true);
            if (!edit.commit()) return false;
            unreadable = false;
        } catch (RuntimeException unavailable) {
            return false;
        }
        try {
            KeyStore keys = KeyStore.getInstance(STORE);
            keys.load(null);
            keys.deleteEntry(alias(context));
        } catch (Exception unavailable) {
            // The ciphertext is already gone, even if the key store cannot be accessed.
        }
        return true;
    }

    private static WebPage entry(String rawTitle, String rawUrl, String excluded) {
        String url = WebMemory.publicUrl(rawUrl, excluded);
        if (url == null || WebMemory.sensitiveTitle(rawTitle)) return null;
        String title = WebPage.limit(rawTitle.replaceAll("[\\p{Cc}\\p{Cf}\\s]+", " "), 120);
        if (WebMemory.sensitiveTitle(title)) return null;
        // A browser may display the full address as its title, including tracking values.
        if (title.isEmpty() || title.contains("://") || (title.contains("?") && title.contains("="))) {
            title = URI.create(url).getHost();
        }
        return new WebPage(title, url, "");
    }

    static synchronized boolean remember(Context context, WebPage page) {
        if (page == null || !enabled(context)) return false;
        WebPage item;
        try {
            item = entry(page.title, page.url, WebMemory.exclusions(context));
        } catch (RuntimeException unavailable) {
            // Never record a page if the exclusion rules cannot be read.
            return false;
        }
        if (item == null) return false;
        List<WebPage> pages = list(context);
        if (unreadable) return false;
        if (!pages.isEmpty() && pages.get(0).url.equals(item.url) && pages.get(0).title.equals(item.title)) return true;
        pages.removeIf(old -> old.url.equals(item.url));
        pages.add(0, item);
        if (pages.size() > LIMIT) pages.remove(LIMIT);
        return save(context, pages);
    }

    static synchronized boolean forget(Context context, String url) {
        String canonical = WebMemory.publicUrl(url, "");
        if (canonical == null || !enabled(context)) return false;
        List<WebPage> pages = list(context);
        if (unreadable) return false;
        if (!pages.removeIf(old -> old.url.equals(canonical))) return true;
        WebMemory.invalidatePending();
        return save(context, pages);
    }

    static synchronized boolean purgeExcluded(Context context) {
        if (!enabled(context)) return true;
        List<WebPage> kept = list(context);
        return !unreadable && save(context, kept);
    }

    static synchronized List<WebPage> list(Context context) {
        List<WebPage> pages = new ArrayList<>();
        unreadable = false;
        if (!enabled(context)) return pages;
        try {
            SharedPreferences prefs = settings(context);
            if (!prefs.contains("data") && !prefs.contains("iv")) return pages;
            String data = prefs.getString("data", "");
            String nonce = prefs.getString("iv", "");
            if (data.isEmpty() || data.length() > 200000 || nonce.length() != 16) throw new IllegalArgumentException();
            byte[] iv = Base64.decode(nonce, Base64.NO_WRAP);
            if (iv.length != 12) throw new IllegalArgumentException();
            byte[] plain = cipher(context, iv).doFinal(Base64.decode(data, Base64.NO_WRAP));
            JSONArray rows = new JSONArray(new String(plain, StandardCharsets.UTF_8));
            if (rows.length() > LIMIT) throw new IllegalArgumentException();
            String excluded = WebMemory.exclusions(context);
            for (int i = 0; i < rows.length(); i++) {
                JSONArray row = rows.getJSONArray(i);
                WebPage item = entry(row.getString(0), row.getString(1), excluded);
                if (item != null) pages.add(item);
            }
        } catch (Exception invalid) {
            // A failed read must never cause the next visit to overwrite the old list.
            unreadable = true;
            pages.clear();
        }
        return pages;
    }

    private static boolean save(Context context, List<WebPage> pages) {
        if (pages.isEmpty()) return clear(context);
        try {
            JSONArray rows = new JSONArray();
            for (WebPage page : pages) rows.put(new JSONArray().put(page.title).put(page.url));
            Cipher cipher = cipher(context, null);
            byte[] encoded = cipher.doFinal(rows.toString().getBytes(StandardCharsets.UTF_8));
            return settings(context).edit()
                    .putString("data", Base64.encodeToString(encoded, Base64.NO_WRAP))
                    .putString("iv", Base64.encodeToString(cipher.getIV(), Base64.NO_WRAP)).commit();
        } catch (Exception unavailable) {
            return false;
        }
    }

    private static Cipher cipher(Context context, byte[] iv) throws Exception {
        KeyStore keys = KeyStore.getInstance(STORE);
        keys.load(null);
        String alias = alias(context);
        SecretKey key = (SecretKey) keys.getKey(alias, null);
        if (key == null && iv == null) {
            KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, STORE);
            generator.init(new KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build());
            key = generator.generateKey();
        }
        if (key == null) throw new GeneralSecurityException();
        Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
        if (iv == null) cipher.init(Cipher.ENCRYPT_MODE, key);
        else cipher.init(Cipher.DECRYPT_MODE, key, new GCMParameterSpec(128, iv));
        return cipher;
    }
}
