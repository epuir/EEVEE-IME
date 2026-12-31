package ime.eevee;

import android.content.Context;
import android.os.Bundle;
import android.util.AtomicFile;

import org.json.JSONArray;
import org.json.JSONException;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.UUID;

/** Keep large source + undo + unfinished files out of Android's saved-state Binder transaction. */
final class StudioDraft {
    private String id;

    private AtomicFile location(Context context) {
        return new AtomicFile(new File(context.getCacheDir(), "eevee-studio-" + id + ".json"));
    }

    void save(Context context, Bundle out, String source, String previous, ProjectEditor editor) {
        ArrayList<String> values = new ArrayList<>();
        values.add(source);
        values.add(previous);
        if (editor != null) values.addAll(editor.snapshot());
        long size = 0;
        for (String value : values) size += value.length() + 8L;
        if (size <= 96_000) {
            out.putStringArrayList("studio", values);
            forget(context);
            return;
        }
        if (id == null) id = UUID.randomUUID().toString();
        AtomicFile file = location(context);
        FileOutputStream output = null;
        try {
            output = file.startWrite();
            output.write(new JSONArray(values).toString().getBytes(StandardCharsets.UTF_8));
            file.finishWrite(output);
            out.putString("studioId", id);
        } catch (IOException failure) {
            file.failWrite(output);
            // Never fall back to sending an oversized transaction that can crash the task.
            out.putBoolean("studioMissing", true);
        }
    }

    ArrayList<String> restore(Context context, Bundle state) throws IOException {
        String key = state.getString("studioId");
        if (key != null && key.matches("[0-9a-f-]{36}")) id = key;
        ArrayList<String> values = state.getStringArrayList("studio");
        if (values != null) return values;
        if (id == null || state.getBoolean("studioMissing")) throw new IOException();
        try {
            JSONArray data = new JSONArray(new String(location(context).readFully(), StandardCharsets.UTF_8));
            if (data.length() < 2) throw new IOException();
            values = new ArrayList<>(data.length());
            for (int i = 0; i < data.length(); i++) values.add(data.getString(i));
            return values;
        } catch (JSONException malformed) { throw new IOException(malformed); }
    }

    void forget(Context context) {
        if (id != null) location(context).delete();
        id = null;
    }
}
