package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;

/** Isolated grants only. No activity is launched and no real work is touched. */
final class ProgramAppsChecks {
    private static void check(boolean ok, String subject) {
        if (!ok) throw new AssertionError("App shortcuts: " + subject);
    }

    static void run(Context target) {
        Set<String> files = new HashSet<>();
        String prefix = "app_slots_check_" + UUID.randomUUID() + "_";
        Context c = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                files.add(prefix + name);
                return super.getSharedPreferences(prefix + name, mode);
            }
        };
        try {
            String a = CodeBook.create(c, "<html><title>程序 A</title></html>");
            String b = CodeBook.create(c, "<html><title>程序 B</title></html>");
            ProgramApps first = new ProgramApps(c, a);
            ProgramApps second = new ProgramApps(c, b);
            ProgramApps preview = new ProgramApps(c, null);
            check(first.json().equals("[]") && preview.json().equals("[]"), "opt in");
            List<ComponentName> picks = new ArrayList<>();
            ComponentName main = new ComponentName(c, MainActivity.class);
            picks.add(new ComponentName(c, TerminalActivity.class)); // Private, never a launcher.
            picks.add(main);
            picks.add(main);
            for (LocalOpen.App app : LocalOpen.launchers(c)) {
                if (!picks.contains(app.component)) picks.add(app.component);
                if (picks.size() >= 19) break;
            }
            first.save(picks);
            JSONArray apps = new JSONArray(first.json());
            check(apps.length() == Math.min(16, picks.size() - 2), "enabled launchers only, distinct and capped");
            Set<String> handles = new HashSet<>();
            for (int i = 0; i < apps.length(); i++) {
                JSONObject app = apps.getJSONObject(i);
                check(app.length() == 3 && app.getString("id").matches("[0-9a-f]{32}")
                        && handles.add(app.getString("id")) && !app.getString("label").isEmpty()
                        && app.getString("icon").startsWith("data:image/png;base64,iVBOR"), "safe fields");
            }
            check(!apps.getJSONObject(0).getString("label").contains(c.getPackageName()), "no package in label");
            String old = apps.getJSONObject(0).getString("id");
            check(second.json().equals("[]") && preview.json().equals("[]"), "work isolation");
            List<ComponentName> justOne = Collections.singletonList(main);
            second.save(justOne);
            preview.save(justOne);
            check(!second.json().contains(old) && !preview.json().contains(old), "no shared handle");
            check(new ProgramApps(c, null).json().equals("[]"), "preview grants never persisted");
            first.save(justOne);
            ProgramApps otherWindow = new ProgramApps(c, a);
            check(otherWindow.json().contains(old), "same work stable handle");
            first.save(Collections.emptyList());
            check(otherWindow.json().equals("[]"), "revocation across windows");
            first.save(justOne);
            check(!otherWindow.json().contains(old), "revoked handle stays stale");
            ProgramApps.clear(c, a);
            check(first.json().equals("[]") && !second.json().equals("[]"), "clear just one work");
            preview.close();
            check(preview.json().equals("[]"), "preview closed");
            first.close();
            otherWindow.close();
            second.close();
        } catch (IOException | JSONException failure) {
            throw new AssertionError(failure);
        } finally {
            for (String file : files) target.deleteSharedPreferences(file);
        }
    }
}
