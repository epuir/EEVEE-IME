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
