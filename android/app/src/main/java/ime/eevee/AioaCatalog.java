package ime.eevee;

import android.os.SystemClock;
import android.util.JsonReader;
import android.util.JsonToken;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.StringReader;
import java.net.HttpURLConnection;
import java.net.SocketTimeoutException;
import java.net.URL;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

/** Only authenticated list reads. No prompt, conversation or other provider's endpoint. */
final class AioaCatalog {
    private static final int LIMIT = 1024 * 1024;
    private static final String TIMEOUT = "读取 AIOA 列表超时，请刷新重试。";

    static final class Option {
        final String id, name, description;
        final boolean enabled;

        Option(String id, String name, String description, boolean enabled) {
            this.id = id;
            this.name = name;
            this.description = description;
            this.enabled = enabled;
        }

        @Override public String toString() { return name; }
    }

    static String keyIssue(String key) {
        if (key == null || key.trim().isEmpty()) return "请填写 AIOA API 密钥。";
        if (!key.matches("[!-~]{1,2048}") || key.startsWith("$") || "AIOA_API_KEY".equalsIgnoreCase(key)
                || (key.startsWith("%") && key.endsWith("%")))
            return "请只填写 AIOA API Key，不含 Bearer 前缀或变量名。";
        return null;
    }

    static boolean validId(String kind, String id) {
        if (id == null || id.isEmpty() || id.length() > 512 || !id.trim().equals(id)) return false;
        for (int i = 0; i < id.length(); i++) if (Character.isISOControl(id.charAt(i))) return false;
        if ("experts".equals(kind)) return id.matches("expert_[0-9a-f]{32}");
        if ("connectors".equals(kind))
            return id.matches("[a-z][a-z0-9-]*|team-mcp:[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}");
        return "models".equals(kind);
    }

    interface Opener { HttpURLConnection open(URL url) throws IOException; }

    static List<Option> load(String key, String kind) throws IOException {
        return load(key, kind, url -> (HttpURLConnection) url.openConnection());
    }

    static List<Option> load(String key, String kind, Opener opener) throws IOException {
        String issue = keyIssue(key);
        if (issue != null) throw new IOException(issue);
        if (!"models".equals(kind) && !"connectors".equals(kind) && !"experts".equals(kind))
            throw new IOException("未知的 AIOA 列表。");
        long deadline = SystemClock.elapsedRealtime() + 20000;
        HttpURLConnection connection = null;
        try {
            check(deadline);
            connection = opener.open(new URL("https://api-aioa.tuyoo.com/v1/" + kind));
            connection.setInstanceFollowRedirects(false);
            connection.setUseCaches(false);
            connection.setConnectTimeout(10000);
            connection.setReadTimeout(10000);
            connection.setRequestMethod("GET");
            connection.setRequestProperty("Authorization", "Bearer " + key);
            connection.setRequestProperty("Accept", "application/json");
            int status = connection.getResponseCode();
            check(deadline);
            if (status != 200) {
                String hint = status == 401 ? "请检查密钥是否正确或已过期。" : status == 403 ? "账号没有读取权限。"
                        : status == 429 ? "请求过于频繁，请稍后刷新。" : status >= 300 && status < 400 ? "已拒绝跳转。"
                        : "暂时无法读取，请稍后刷新。";
                throw new CatalogError("AIOA HTTP " + status + " · " + hint);
            }
            String tooLarge = "AIOA 列表过大，请联系服务管理员。";
            if (connection.getContentLengthLong() > LIMIT) throw new CatalogError(tooLarge);
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            try (InputStream in = connection.getInputStream()) {
                byte[] buf = new byte[8192];
                for (int n; (n = in.read(buf)) != -1;) {
                    check(deadline);
                    if (bytes.size() + n > LIMIT) throw new CatalogError(tooLarge);
                    bytes.write(buf, 0, n);
                }
            }
            check(deadline);
            String json = StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes.toByteArray())).toString();
            List<Option> options = parse(json, kind, key);
            check(deadline);
            return options;
        } catch (CatalogError safe) {
            throw safe;
        } catch (SocketTimeoutException timeout) {
            throw new IOException(TIMEOUT);
        } catch (IOException | RuntimeException ignored) {
            throw new IOException("未能读取 AIOA 列表，请检查网络后刷新。");
        } finally {
            if (connection != null) connection.disconnect();
        }
    }

    private static void check(long deadline) throws CatalogError {
        if (Thread.currentThread().isInterrupted()) throw new CatalogError("已取消读取 AIOA 列表。");
        if (SystemClock.elapsedRealtime() >= deadline) throw new CatalogError(TIMEOUT);
    }

    private static final class CatalogError extends IOException {
        CatalogError(String message) { super(message); }
    }

    private static List<Option> parse(String json, String kind, String key) throws CatalogError {
        // JsonReader avoids coercing arbitrary objects or numbers into selectable IDs.
        try (JsonReader reader = new JsonReader(new StringReader(json))) {
            List<Option> options = new ArrayList<>();
            Set<String> ids = new HashSet<>();
            boolean found = false;
            reader.beginObject();
            while (reader.hasNext()) {
                String field = reader.nextName();
                if (field.equals("error")) throw new IOException();
                if (!field.equals("data")) {
                    reader.skipValue();
                    continue;
                }
                if (found) throw new IOException();
                found = true;
                reader.beginArray();
                while (reader.hasNext()) {
                    Option option = row(reader, kind, key);
                    if (!validId(kind, option.id) || !ids.add(option.id)) throw new IOException();
                    options.add(option);
                }
                reader.endArray();
            }
            reader.endObject();
            if (!found || reader.peek() != JsonToken.END_DOCUMENT) throw new IOException();
            return options;
        } catch (IOException | RuntimeException ignored) {
            throw new CatalogError("AIOA 列表格式有误，请刷新重试。");
        }
    }

    private static Option row(JsonReader reader, String kind, String key) throws IOException {
        String id = "", name = "", title = "", description = "";
        boolean enabled = false;
        Set<String> fields = new HashSet<>();
        reader.beginObject();
        while (reader.hasNext()) {
            String field = reader.nextName();
            if (!fields.add(field)) throw new IOException();
            switch (field) {
                case "id" -> id = text(reader, key);
                case "name" -> {
                    if (kind.equals("models")) reader.skipValue();
                    else name = text(reader, key).trim();
                }
                case "title" -> {
                    if (kind.equals("experts")) title = text(reader, key).trim();
                    else reader.skipValue();
                }
                case "description" -> description = text(reader, key).trim();
                case "enabled" -> enabled = reader.nextBoolean();
                default -> reader.skipValue();
            }
        }
        reader.endObject();
        if (name.isEmpty()) name = title.isEmpty() ? id : title;
        else if (!title.isEmpty() && !title.equals(name)) name += " · " + title;
        return new Option(id, name, description, enabled);
    }

    private static String text(JsonReader reader, String key) throws IOException {
        if (reader.peek() == JsonToken.NULL) {
            reader.nextNull();
            return "";
        }
        if (reader.peek() != JsonToken.STRING) throw new IOException();
        String value = reader.nextString();
        if (value.equals(key) || (key.length() >= 8 && value.contains(key))) throw new IOException();
        return value;
    }
}
