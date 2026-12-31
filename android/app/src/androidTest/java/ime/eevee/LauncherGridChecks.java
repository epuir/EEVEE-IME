package ime.eevee;

import android.content.ComponentName;
import android.content.Intent;

import java.util.Arrays;
import java.util.Collections;
import java.util.List;

import ime.eevee.LocalOpen.App;

/** Offline inventory logic. Never change the device's home or start an external activity. */
final class LauncherGridChecks {
    static void run() {
        App one = new App("相机", new ComponentName("org.example", "org.example.Camera"));
        App two = new App("相册", new ComponentName("org.example", "org.example.Albums"));
        App three = new App("Clock", new ComponentName("com.android.deskclock", "com.android.deskclock.Clock"));
        List<App> inventory = Arrays.asList(one, two, three);
        List<App> sorted = LauncherAppsStore.arrange(inventory, Arrays.asList(three.component.flattenToString(),
                "app.removed/.Old", two.component.flattenToString()));
        check(sorted.equals(Arrays.asList(three, two, one)), "component ranking with stale pin");
        check(inventory.get(0) == one, "drawer keeps original order");
        List<App> moved = LauncherAppsStore.relocate(inventory, 0, 5);
        check(moved.equals(Arrays.asList(null, two, three, null, null, one)), "drop into empty slot");
        check(LauncherGrid.identical(moved, LauncherAppsStore.restore(inventory, LauncherAppsStore.encode(moved))),
                "preserve empty slots on reload");
        check(LauncherAppsStore.relocate(moved, 5, 0).equals(inventory), "trim trailing gaps");
        check(LauncherAppsStore.relocate(inventory, 0, 2).equals(Arrays.asList(three,two,one)),
                "swap without editing inventory");
        int[] path = LauncherReorder.route(0, 2, 4, i -> true);
        List<App> page = Arrays.asList(null, null, null, null, one, two, three);
        LauncherReorder.apply(page, 4, path);
        check(page.equals(Arrays.asList(null,null,null,null,two,three,one)), "insert on later page");
        LauncherReorder.apply(page, 4, LauncherReorder.route(2, 0, 4, i -> true));
        check(page.subList(4,7).equals(inventory), "reverse insertion");
        check(Arrays.equals(LauncherReorder.route(9,1,4,i -> true), new int[]{9,5,1}), "slide up a column");
        check(Arrays.equals(LauncherReorder.route(0,6,4,i -> i!=1), new int[]{0,4,5,6}), "bend around widget");
        check(Arrays.equals(LauncherReorder.route(0,3,4,i -> i!=2), new int[]{0,3}), "preserve gap");
        check(LauncherAppsStore.restore(Arrays.asList(one,three), LauncherAppsStore.encode(moved))
                .equals(Arrays.asList(null,null,three,null,null,one)), "removed app leaves empty slot");
        check(LauncherAppsStore.restore(inventory, LauncherAppsStore.encode(Arrays.asList(two,two,one)))
                .equals(Arrays.asList(two,null,one,three)), "unique placements with new installation");
        check(LauncherAppsStore.arrange(inventory, Collections.singletonList(three.component.flattenToString()))
                .equals(Arrays.asList(three, one, two)), "unpinned order");
        check(LauncherAppsStore.filter(inventory, "  相册 ").equals(Collections.singletonList(two)), "label");
        check(LauncherAppsStore.filter(inventory, "ExAMple").equals(Arrays.asList(one, two)), "package");
        check(LauncherAppsStore.filter(inventory, "时钟").equals(Collections.singletonList(three)), "alias");
        check(LauncherAppsStore.filter(inventory, "none").isEmpty(), "no match");
        check(!LauncherGrid.identical(inventory, sorted), "changed order");
        check(LauncherGrid.identical(inventory, Arrays.asList(new App(one.label, one.component), two, three)),
                "same components keep motion");
        check(!LauncherGrid.identical(inventory, Arrays.asList(new App("新相机", one.component), two, three)),
                "label refreshed");
        Intent launch = two.intent();
        check(two.component.equals(launch.getComponent()) && Intent.ACTION_MAIN.equals(launch.getAction())
                && launch.hasCategory(Intent.CATEGORY_LAUNCHER), "target comes from the native component");
    }

    private static void check(boolean value, String test) {
        if (!value) throw new AssertionError("Launcher grid: " + test);
    }
}
