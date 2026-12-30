package ime.eevee;

import android.graphics.Bitmap;
import android.graphics.Color;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import static java.nio.charset.StandardCharsets.UTF_8;

final class KeyboardImagesChecks {
    static void run() throws Exception {
        KeyboardImages draft = new KeyboardImages();
        List<Bitmap> originals = new ArrayList<>();
        try {
            for (int i = 0; i < 10; i++) {
                Bitmap photo = Bitmap.createBitmap(64 + i, 104, Bitmap.Config.ARGB_8888);
                photo.eraseColor(Color.rgb(20 * i, 100, 30));
                originals.add(photo);
            }
            Bitmap shot = originals.get(0);
            draft.append(Collections.singletonList(shot), false);
            draft.append(originals.subList(1, 3), true);
            if (draft.size() != 3 || draft.selected() != 1 || draft.get(0).gallery || !draft.get(1).gallery) {
                throw new AssertionError("Appending photos replaced the screenshot or lost source information");
            }
            draft.move(2, 0);
            draft.select(2);
            draft.removeSelected();
            if (draft.selected() != 1 || !draft.snapshot().equals(Arrays.asList(originals.get(2), shot))) {
                throw new AssertionError("Wrong item removed after dragging across a screenshot");
            }
            draft.append(originals.subList(3, 10), true);
            draft.move(8, 0);
            List<Bitmap> snapshot = draft.snapshot();
            if (snapshot.size() != 9 || snapshot.get(0) != originals.get(9) || snapshot.get(2) != shot) {
                throw new AssertionError("Wrong mixed attachment order");
            }
            try {
                draft.append(Collections.singletonList(originals.get(1)), false);
                throw new AssertionError("Allowed a tenth attachment");
            } catch (IllegalArgumentException expected) {
                if (!draft.snapshot().equals(snapshot)) throw new AssertionError("Rejected batch changed the draft");
            }
            draft.removeSelected();
            draft.clear();
            if (!draft.empty() || snapshot.size() != 9) throw new AssertionError("Draft leaked into the next editor");
            AiProfile profile = new AiProfile(AiProfile.Service.OPENAI, "vision", "");
            byte[] request = AiClient.imageBody(profile, "按编号读图", snapshot, InputScene.GENERAL);
            JSONArray parts = new JSONObject(new String(request, UTF_8)).getJSONArray("input")
                    .getJSONObject(0).getJSONArray("content");
            if (parts.length() != 10 || !parts.getJSONObject(3).getString("image_url").equals(AiClient.jpegData(shot))) {
                throw new AssertionError("The screenshot and gallery batch were not submitted together");
            }
            if (KeyboardImages.scaleFor(1200, 2670, 1) != 1 || KeyboardImages.scaleFor(1200, 2670, 9) >= 1
                    || KeyboardImages.scaleFor(64, 104, 9) != 1) throw new AssertionError("Unexpected image sampling");
        } finally {
            KeyboardImages.discardUnpublished(originals);
        }
        for (Bitmap b : originals) if (!b.isRecycled()) throw new AssertionError("Undelivered image was retained");
    }
}
