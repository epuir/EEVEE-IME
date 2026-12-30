package ime.eevee;

import android.content.Context;
import android.content.res.AssetFileDescriptor;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import org.tensorflow.lite.Interpreter;

import java.io.FileInputStream;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.nio.channels.FileChannel;
import java.util.HashMap;
import java.util.Map;

/**
 * Offline, camera-worker-only inference. Only locations are estimated; no identity or embeddings.
 * Shapes, anchor layout, and crop geometry correspond to the pinned Google MediaPipe models.
 */
final class CodeVision implements AutoCloseable {
    private Model face, palm, landmarks;

    CodeVision(Context context) throws IOException {
        try {
            face = new Model(context, "blaze_face_short_range", 128);
            palm = new Model(context, "hand_detector", 192);
            landmarks = new Model(context, "hand_landmarks_detector", 224);
        } catch (IOException | RuntimeException | LinkageError failed) {
            close();
            throw failed;
        }
    }

    @Override public void close() {
        if (face != null) face.close();
        if (palm != null) palm.close();
        if (landmarks != null) landmarks.close();
    }

    void recognize(Bitmap frame, JSONObject packet) throws JSONException {
        int w = frame.getWidth(), h = frame.getHeight();
        JSONArray faces = new JSONArray(), hands = new JSONArray();
        float[] box = face.detect(frame, 16);
        if (box != null) {
            float x = unit((box[0] - box[2] / 2) / w), y = unit((box[1] - box[3] / 2) / h);
            float right = unit((box[0] + box[2] / 2) / w), bottom = unit((box[1] + box[3] / 2) / h);
            if (right > x && bottom > y) {
                faces.put(new JSONObject().put("x", x).put("y", y).put("width", right - x).put("height", bottom - y)
                        .put("eyes", new JSONArray().put(point(box[4] / w, box[5] / h)).put(point(box[6] / w, box[7] / h)))
                        .put("nose", point(box[8] / w, box[9] / h)).put("mouth", point(box[10] / w, box[11] / h)));
            }
        }
        float[] hand = palm.detect(frame, 18);
        if (hand != null) detectLandmarks(frame, hand, hands);
        packet.put("faces", faces).put("hands", hands);
    }

    private void detectLandmarks(Bitmap frame, float[] box, JSONArray hands) throws JSONException {
        // Wrist to middle MCP gives the up direction for an upright hand crop.
        float ux = box[8] - box[4], uy = box[9] - box[5];
        float length = (float) Math.hypot(ux, uy);
        if (length < 1) return;
        ux /= length;
        uy /= length;
        float size = Math.max(box[2], box[3]);
        float cx = box[0] + ux * size * .5f, cy = box[1] + uy * size * .5f;
        float step = size * 2.6f / landmarks.side;
        float mid = landmarks.side / 2f;
        // Map crop pixels back to the mirrored, upright image. Invert once to sample the crop.
        Matrix toImage = new Matrix(), toCrop = new Matrix();
        toImage.setValues(new float[] {
            -uy * step, -ux * step, cx + mid * step * (uy + ux),
             ux * step, -uy * step, cy + mid * step * (uy - ux),
             0, 0, 1
        });
        if (!toImage.invert(toCrop)) return;
        landmarks.run(frame, toCrop);
        if (!(landmarks.score.get(0) >= .6f)) return;
        float[] xy = new float[42];
        for (int i = 0; i < 21; i++) {
            xy[2 * i] = landmarks.regression.get(3 * i);
            xy[2 * i + 1] = landmarks.regression.get(3 * i + 1);
        }
        toImage.mapPoints(xy);
        int w = frame.getWidth(), h = frame.getHeight();
        JSONArray points = new JSONArray();
        for (int i = 0; i < 21; i++) {
            float z = landmarks.regression.get(3 * i + 2) * step / (.4f * w);
            points.put(point(xy[2 * i] / w, xy[2 * i + 1] / h).put("z", z));
        }
        hands.put(new JSONObject().put("points", points).put("gesture", gesture(xy)));
    }

    // Coarse pose hints. The 21 points are also available for custom gesture rules.
    private static String gesture(float[] xy) {
        double span = distance(xy, 0, 9);
        if (span < 3) return "other";
        int extended = 0;
        for (int tip = 8; tip <= 20; tip += 4) {
            if (distance(xy, 0, tip) > 1.13 * distance(xy, 0, tip - 2))
                extended |= 1 << ((tip - 8) / 4);
        }
        if (extended == 0 && distance(xy, 0, 8) < span) return "fist";
        if (distance(xy, 4, 8) < span * .32) return "pinch";
        return switch (extended) {
            case 15 -> "open";
            case 1 -> "point";
            case 0 -> "fist";
            default -> "other";
        };
    }

    private static double distance(float[] xy, int a, int b) {
        return Math.hypot(xy[a * 2] - xy[b * 2], xy[a * 2 + 1] - xy[b * 2 + 1]);
    }

    private static float unit(float value) { return Math.min(1f, Math.max(0f, value)); }

    private static JSONObject point(float x, float y) throws JSONException {
        return new JSONObject().put("x", unit(x)).put("y", unit(y));
    }

    private static final class Model {
        final Interpreter model;
        final int side;
        final Bitmap tile;
        final Canvas canvas;
        final Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG);
        final int[] colors;
        final Object[] inputs;
        final Map<Integer, Object> outputs = new HashMap<>();
        final FloatBuffer rgb, regression, score;

        Model(Context context, String name, int dimension) throws IOException {
            side = dimension;
            try (AssetFileDescriptor fd = context.getAssets().openFd("codevision/" + name + ".tflite");
                    FileInputStream file = fd.createInputStream()) {
                ByteBuffer bytes = file.getChannel().map(FileChannel.MapMode.READ_ONLY, fd.getStartOffset(), fd.getLength());
                model = new Interpreter(bytes, new Interpreter.Options().setNumThreads(2));
            }
            tile = Bitmap.createBitmap(side, side, Bitmap.Config.ARGB_8888);
            canvas = new Canvas(tile);
            colors = new int[side * side];
            ByteBuffer image = direct(model.getInputTensor(0).numBytes());
            rgb = image.asFloatBuffer();
            inputs = new Object[]{image};
            ByteBuffer values = direct(model.getOutputTensor(0).numBytes());
            ByteBuffer logits = direct(model.getOutputTensor(1).numBytes());
            outputs.put(0, values);
            outputs.put(1, logits);
            regression = values.asFloatBuffer();
            score = logits.asFloatBuffer();
        }

        private static ByteBuffer direct(int bytes) {
            return ByteBuffer.allocateDirect(bytes).order(ByteOrder.nativeOrder());
        }

        void run(Bitmap frame, Matrix transform) {
            canvas.drawColor(Color.BLACK);
            canvas.drawBitmap(frame, transform, paint);
            tile.getPixels(colors, 0, side, 0, 0, side, side);
            // BlazeFace expects [-1,1], both hand models expect [0,1].
            float scale = side == 128 ? 2f / 255 : 1f / 255;
            float offset = side == 128 ? -1 : 0;
            rgb.clear();
            for (int color : colors) {
                rgb.put(((color >> 16) & 255) * scale + offset);
                rgb.put(((color >> 8) & 255) * scale + offset);
                rgb.put((color & 255) * scale + offset);
            }
            for (Object b : outputs.values()) ((ByteBuffer) b).rewind();
            model.runForMultipleInputsOutputs(inputs, outputs);
        }

        float[] detect(Bitmap frame, int fields) {
            int w = frame.getWidth(), h = frame.getHeight();
            float scale = (float) side / Math.max(w, h);
            float dx = (side - w * scale) / 2, dy = (side - h * scale) / 2;
            Matrix fit = new Matrix();
            fit.setScale(scale, scale);
            fit.postTranslate(dx, dy);
            run(frame, fit);
            // Keep the strongest detection above sigmoid(.6) ~= 0.65, one target per type.
            int best = -1;
            float top = .6f;
            for (int i = 0; i < score.capacity(); i++) {
                if (score.get(i) > top) { top = score.get(i); best = i; }
            }
            if (best == -1) return null;
            // The SSD heads share two anchors per stride-8 cell and six per stride-16 cell.
            int first = (side / 8) * (side / 8) * 2;
            int stride = best < first ? 8 : 16;
            int cell = best < first ? best / 2 : (best - first) / 6;
            float ax = (cell % (side / stride) + .5f) * stride - dx;
            float ay = (cell / (side / stride) + .5f) * stride - dy;
            float[] decoded = new float[fields];
            for (int j = 0; j < fields; j += 2) {
                decoded[j] = (regression.get(best * fields + j) + (j == 2 ? 0 : ax)) / scale;
                decoded[j+1] = (regression.get(best * fields + j + 1) + (j == 2 ? 0 : ay)) / scale;
            }
            return decoded[2] > 1 && decoded[3] > 1 ? decoded : null;
        }

        void close() {
            model.close();
            tile.recycle();
        }
    }
}
