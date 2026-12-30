package ime.eevee;

import android.app.Activity;
import android.content.ComponentName;
import android.content.Context;
import android.content.pm.LauncherApps;
import android.content.pm.LauncherApps.ShortcutQuery;
import android.content.pm.ShortcutInfo;
import android.os.Process;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.concurrent.ForkJoinPool;
import java.util.function.Consumer;

/** App-published actions for the native icon menu only. Never expose labels or IDs to a scene. */
final class LauncherShortcuts {
    private LauncherShortcuts() {}

    static void load(Activity owner, LocalOpen.App item, Consumer<List<Entry>> ready) {
        Context app = owner.getApplicationContext();
        ForkJoinPool.commonPool().execute(() -> {
            List<Entry> entries = query(app, item.component);
            owner.runOnUiThread(() -> {
                if (!owner.isFinishing() && !owner.isDestroyed()) ready.accept(entries);
            });
        });
    }

    private static LauncherApps host(Context context) {
        if (!DesktopTask.isHome(context)) return null;
        LauncherApps apps = context.getSystemService(LauncherApps.class);
        return apps != null && apps.hasShortcutHostPermission() ? apps : null;
    }

    private static List<Entry> query(Context app, ComponentName component) {
        try {
            LauncherApps apps = host(app);
            if (apps == null) return Collections.emptyList();
            ShortcutQuery query = new ShortcutQuery().setPackage(component.getPackageName())
                    .setActivity(component)
                    .setQueryFlags(ShortcutQuery.FLAG_MATCH_MANIFEST | ShortcutQuery.FLAG_MATCH_DYNAMIC);
            List<ShortcutInfo> found = apps.getShortcuts(query, Process.myUserHandle());
            if (found == null || found.isEmpty()) return Collections.emptyList();
            List<ShortcutInfo> available = new ArrayList<>();
            for (ShortcutInfo info : found) {
                if (info != null && info.isEnabled() && component.equals(info.getActivity())
                        && component.getPackageName().equals(info.getPackage())
                        && Process.myUserHandle().equals(info.getUserHandle())) available.add(info);
            }
            available.sort(Comparator.comparingInt((ShortcutInfo s) -> s.isDeclaredInManifest() ? 0 : 1)
                    .thenComparingInt(ShortcutInfo::getRank));
            List<Entry> entries = new ArrayList<>();
            for (ShortcutInfo info : available) {
                CharSequence title = info.getShortLabel();
                if (title == null) title = info.getLongLabel();
                if (title == null) continue;
                String label = title.toString().replaceAll("[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]", "").trim();
                if (label.isEmpty()) continue;
                if (label.codePointCount(0, label.length()) > 32)
                    label = label.substring(0, label.offsetByCodePoints(0, 31)) + "…";
                entries.add(new Entry(label, info.getPackage(), info.getId()));
                if (entries.size() == 5) break;
            }
            return entries;
        } catch (RuntimeException unavailable) {
            // The launcher role, user unlock state or package may change during lookup.
            return Collections.emptyList();
        }
    }

    static final class Entry {
        final String label;
        private final String pkg, id;

        private Entry(String label, String pkg, String id) {
            this.label = label;
            this.pkg = pkg;
            this.id = id;
        }

        void launch(Activity owner) {
            if (owner.isFinishing() || owner.isDestroyed()) return;
            try {
                LauncherApps apps = host(owner);
                if (apps != null) {
                    apps.startShortcut(pkg, id, null, null, Process.myUserHandle());
                    return;
                }
            } catch (RuntimeException unavailable) {
                // A dynamic shortcut may have disappeared since the menu opened.
            }
            Toast.makeText(owner, "该快捷方式已不可用，请重新长按图标", Toast.LENGTH_SHORT).show();
        }
    }
}
