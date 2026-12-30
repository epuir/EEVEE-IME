package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.pm.PackageManager;

import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.Predicate;

/** The installation baseline is independent of which apps the source launcher has pinned. */
final class HomeInventory {
    private HomeInventory() {}

    static Set<String> keys(List<LocalOpen.App> apps) {
        Set<String> result = new LinkedHashSet<>();
        for (LocalOpen.App app : apps) result.add(app.component.flattenToString());
        return result;
    }

    private static String pkg(String key) {
        ComponentName component = ComponentName.unflattenFromString(key);
        return component == null ? "" : component.getPackageName();
    }

    static Map<String,String> positions(HomeLayout layout) {
        Map<String,String> positions = new HashMap<>();
        if (layout != null) for (int p = -1; p < layout.pages.size(); p++) {
            HomeLayout.Cell[] cells = p < 0 ? layout.dock : layout.pages.get(p);
            for (int i = 0; i < cells.length; i++) if (cells[i] != null) {
                for (String key : cells[i].items)
                    positions.put(key, p + "/" + i + (cells[i].folder() ? "/folder" : ""));
            }
        }
        return positions;
    }

    /** Once someone moves a placeholder into their own folder or slot, it becomes a local edit. */
    static Set<String> unchanged(Set<String> placed, HomeLayout before, HomeLayout after) {
        Set<String> result = new HashSet<>(placed);
        if (!result.isEmpty()) {
            Map<String,String> a = positions(before), b = positions(after);
            result.removeIf(k -> !a.containsKey(k) || !a.get(k).equals(b.get(k)));
        }
        return result;
    }

    static boolean gone(Context app, String pkg) {
        try {
            app.getPackageManager().getApplicationInfo(pkg, PackageManager.MATCH_DISABLED_COMPONENTS
                    | PackageManager.MATCH_UNINSTALLED_PACKAGES);
            return false;
        } catch (PackageManager.NameNotFoundException missing) { return true; }
        catch (RuntimeException unavailable) { return false; }
    }

    static final class Delta {
        final Set<String> known, auto;
        int added, removed, full;
        Delta(Set<String> current, Set<String> auto) {
            known = new HashSet<>(current);
            this.auto = new HashSet<>(auto);
        }
    }

    // Mutates only a private candidate. Never repopulate an intentionally sparse desktop with
    // the entire app drawer, even on a first run, package update, or temporarily missing app.
    static Delta apply(HomeLayout out, Set<String> old, Set<String> current,
                       Set<String> auto, Predicate<String> gone) {
        if (current.isEmpty()) throw new IllegalArgumentException("暂时无法读取应用，已保留原布局。");
        Delta delta = new Delta(current, auto);
        Set<String> installed = new HashSet<>(), previous = new HashSet<>();
        for (String k : current) installed.add(pkg(k));
        for (String k : old) previous.add(pkg(k));
        Map<String,Boolean> missing = new HashMap<>();
        for (String key : old) {
            String name = pkg(key);
            if (!installed.contains(name) && !missing.computeIfAbsent(name, gone::test))
                delta.known.add(key);
        }
        // A disabled package, external storage outage or a package being replaced is not a removal.
        for (int p = -1; p < out.pages.size(); p++) {
            HomeLayout.Cell[] cells = p < 0 ? out.dock : out.pages.get(p);
            for (int i = 0; i < cells.length; i++) {
                HomeLayout.Cell cell = cells[i];
                if (cell == null) continue;
                List<String> kept = new ArrayList<>(cell.items);
                kept.removeIf(key -> {
                    String name = pkg(key);
                    return !installed.contains(name) && missing.computeIfAbsent(name, gone::test);
                });
                if (kept.size() == cell.items.size()) continue;
                delta.removed += cell.items.size() - kept.size();
                cells[i] = kept.isEmpty() ? null : new HomeLayout.Cell(cell.title, kept);
            }
        }
        Set<String> present = positions(out).keySet();
        delta.auto.retainAll(present);
        if (!old.isEmpty()) for (String key : current) {
            if (previous.contains(pkg(key)) || present.contains(key)) continue;
            if (out.add(new HomeLayout.Cell(key), out.pages.size() - 1)) {
                delta.auto.add(key);
                delta.added++;
            } else {
                // Retry once a slot is freed. The drawer is always complete.
                delta.known.remove(key);
                delta.full++;
            }
        }
        return delta;
    }
}
