package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Collections;

import ime.eevee.AiProfile.Service;

/** Offline coverage of the exact JPEG and both image request formats. */
final class VisionChecks {
    static void run() throws Exception {
        Bitmap preview = Bitmap.createBitmap(37, 51, Bitmap.Config.ARGB_8888);
        preview.eraseColor(0xff336699);
        String image = AiClient.jpegData(preview);
        check(!preview.isRecycled());
        String prefix = "data:image/jpeg;base64,";
        check(image.startsWith(prefix) && !image.contains("\n"));
        byte[] jpeg = Base64.decode(image.substring(prefix.length()), Base64.NO_WRAP);
        Bitmap decoded = BitmapFactory.decodeByteArray(jpeg, 0, jpeg.length);
        check(decoded != null && decoded.getWidth() == 37 && decoded.getHeight() == 51);
        decoded.recycle();
        preview.recycle();
        try {
            AiClient.jpegData(preview);
            throw new AssertionError("Recycled preview accepted");
        } catch (IOException expected) {
            // An expired attachment must not be sent as a text-only request.
        }

        String prompt = "回复“用哪款？”\n一句话";
        AiProfile shown = new AiProfile(Service.CUSTOM, "vision", "https://example.org/v1");
        check(!shown.sameModel(new AiProfile(Service.CUSTOM, "vision", "https://other.example/v1")));
        check(!shown.sameModel(new AiProfile(Service.CUSTOM, "changed", shown.base)));
        for (Service service : Service.values()) {
            AiProfile profile = new AiProfile(service, service == Service.CUSTOM ? "vision" : service.model,
                    "https://example.org/v1");
            boolean aioa = service == Service.AIOA;
            boolean responses = service == Service.OPENAI || aioa;
            JSONObject body = new JSONObject(profile.request(prompt, null, image));
            if (aioa) check(!body.has("model") && body.getBoolean("stream")
                    && body.getJSONArray("connectors").length() == 0 && body.length() == 3);
            else check(body.getString("model").equals(profile.model));
            JSONArray messages = body.getJSONArray(responses ? "input" : "messages");
            check(messages.length() == (responses ? 1 : 2));
            if (aioa) {
                check(!body.has("instructions") && !body.has("messages"));
                check(profile.endpoint.equals("https://api-aioa.tuyoo.com/v1/responses"));
            } else if (responses) {
                check(!body.getBoolean("store") && !body.has("messages"));
                check(body.getString("instructions").contains("截图"));
            } else {
                check(!body.getBoolean("stream") && !body.has("input"));
                check(messages.getJSONObject(0).getString("role").equals("system"));
                check(messages.getJSONObject(0).getString("content").contains("截图"));
                if (service == Service.DEEPSEEK) {
                    check(body.getJSONObject("thinking").getString("type").equals("disabled"));
                }
            }
            JSONObject user = messages.getJSONObject(messages.length() - 1);
            check(user.getString("role").equals("user"));
            JSONArray parts = user.getJSONArray("content");
            check(parts.length() == 2);
            check(parts.getJSONObject(0).getString("type").equals(responses ? "input_text" : "text"));
            String text = parts.getJSONObject(0).getString("text");
            if (aioa) check(text.contains("截图") && text.endsWith("本轮输入（按上述规则处理）\n" + prompt));
            else check(text.equals(prompt));
            JSONObject attachment = parts.getJSONObject(1);
            check(attachment.getString("type").equals(responses ? "input_image" : "image_url"));
            check(image.equals(responses ? attachment.getString("image_url")
                    : attachment.getJSONObject("image_url").getString("url")));
            check(!profile.request(prompt).contains("base64"));
            try {
                profile.request(prompt, Collections.singletonList(new AiProfile.Turn("private", "old")), image);
                throw new AssertionError("Screenshot request included chat history");
            } catch (JSONException expected) {
                // Screenshot and chat history are separate request modes.
            }
        }
    }

    private static void check(boolean ok) {
        if (!ok) throw new AssertionError("Screenshot request check failed");
    }
}
