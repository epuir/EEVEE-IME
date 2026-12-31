package ime.eevee;

import android.graphics.Bitmap;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import ime.eevee.AiProfile.Service;

import static java.nio.charset.StandardCharsets.UTF_8;

/** Exercise exactly the bytes that would be uploaded, without opening a connection. */
final class MultiImageRequestChecks {
    static void run() throws Exception {
        List<Bitmap> photos = new ArrayList<>();
        try {
            for (int n = 0; n < AiProfile.MAX_IMAGES; n++) {
                Bitmap photo = Bitmap.createBitmap(30 + n, 48, Bitmap.Config.ARGB_8888);
                photo.eraseColor(0xff334455 + (n << 20));
                photos.add(photo);
            }
            Collections.swap(photos, 0, 8);
            for (Service service : Service.values()) {
                AiProfile profile = new AiProfile(service, service == Service.CUSTOM ? "vision" : service.model,
                        "https://example.org/v1");
                checkRequest(profile, photos);
                List<Bitmap> pair = photos.subList(2, 4);
                checkRequest(profile, pair);
                try {
                    profile.requestParts("reply", Collections.singletonList(new AiProfile.Turn("private", "turn")),
                            Arrays.asList("a", "b"), AiProfile.Purpose.TEXT, InputScene.GENERAL, null);
                    throw new AssertionError("Image batch included prior chat");
                } catch (JSONException expected) {
                    // Visual requests are isolated from history.
                }
            }
            AiProfile model = new AiProfile(Service.OPENAI, Service.OPENAI.model, "");
            invalid(model, Collections.emptyList());
            invalid(model, Collections.nCopies(AiProfile.MAX_IMAGES + 1, photos.get(0)));
            invalid(model, Arrays.asList(photos.get(0), null));
            photos.get(1).recycle();
            invalid(model, photos);
        } finally {
            for (Bitmap photo : photos) if (!photo.isRecycled()) photo.recycle();
        }
    }

    private static void invalid(AiProfile model, List<Bitmap> batch) throws Exception {
        try {
            AiClient.imageBody(model, "test", batch, InputScene.GENERAL);
            throw new AssertionError("Invalid batch was accepted");
        } catch (IOException expected) {
            // Never silently remove an invalid attachment.
        }
    }

    private static void checkRequest(AiProfile profile, List<Bitmap> photos) throws Exception {
        String prompt = "结合这些图片\n回复最后的问题";
        byte[] bytes = AiClient.imageBody(profile, prompt, photos, InputScene.GENERAL);
        JSONObject body = new JSONObject(new String(bytes, UTF_8));
        boolean responses = profile.service == Service.OPENAI || profile.service == Service.AIOA;
        JSONArray messages = body.getJSONArray(responses ? "input" : "messages");
        if (messages.length() != (responses ? 1 : 2)) throw new AssertionError("Unexpected history");
        JSONObject user = messages.getJSONObject(messages.length() - 1);
        JSONArray parts = user.getJSONArray("content");
        if (!"user".equals(user.getString("role")) || parts.length() != photos.size() + 1
                || !parts.getJSONObject(0).getString("text").endsWith(prompt)) {
            throw new AssertionError("Missing prompt or image");
        }
        for (int n = 0; n < photos.size(); n++) {
            JSONObject part = parts.getJSONObject(n + 1);
            String url = responses ? part.getString("image_url") : part.getJSONObject("image_url").getString("url");
            if (!part.getString("type").equals(responses ? "input_image" : "image_url")
                    || !url.equals(AiClient.jpegData(photos.get(n)))) {
                throw new AssertionError("Wrong image type, contents or order for " + profile.service + " / " + n);
            }
        }
        if (profile.request("text only").contains("base64")) throw new AssertionError("Image leaked to later request");
    }
}
