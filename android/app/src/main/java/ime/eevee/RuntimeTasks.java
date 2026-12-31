package ime.eevee;

import android.content.Context;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.WeakHashMap;

/** Terminal projection of a saved Runtime work. Native hosts retain ownership of their resources. */
final class RuntimeTasks {
    private static final WeakHashMap<CodeRunActivity,String> pages = new WeakHashMap<>();
    private static final Set<Runnable> observers = new LinkedHashSet<>();

    static void watch(Runnable listener) { observers.add(listener); }
    static void unwatch(Runnable listener) { observers.remove(listener); }
    static void changed() { for (Runnable listener : new ArrayList<>(observers)) listener.run(); }

    static void register(CodeRunActivity activity, String id) {
        if (id != null && !id.equals(pages.put(activity, id))) changed();
    }

    static void unregister(CodeRunActivity activity) {
        if (pages.remove(activity) != null) changed();
    }

    static List<RuntimeTasks> list(Context c, List<DesktopTask> desktop, List<ProgramWindows> windows) {
        Map<String,RuntimeTasks> result = new LinkedHashMap<>();
        for (String id:AutomationService.ids()) result.put(id,new RuntimeTasks(id));
        for (DesktopTask home : desktop) if (EeveeRuntime.uses(home.source))
            result.computeIfAbsent(home.id, RuntimeTasks::new).home = home;
        for (ProgramWindows program : windows) if (program.runtime)
            result.computeIfAbsent(program.id, RuntimeTasks::new).windows = program;
        for (Map.Entry<CodeRunActivity,String> entry : pages.entrySet()) {
            CodeRunActivity page = entry.getKey();
            if (page != null && !page.isFinishing() && !page.isDestroyed() && CodeBook.load(c, entry.getValue()) != null)
                result.computeIfAbsent(entry.getValue(), RuntimeTasks::new).apps.add(page);
        }
        return new ArrayList<>(result.values());
    }

    final String id;
    DesktopTask home;
    ProgramWindows windows;
    private final List<CodeRunActivity> apps = new ArrayList<>();
    private RuntimeTasks(String id) { this.id = id; }

    boolean hasApp() { return !apps.isEmpty(); }

    boolean paused() {
        if (AutomationService.running(id) && !AutomationService.paused(id)) return false;
        if (home != null && !home.paused || windows != null && !windows.paused) return false;
        for (CodeRunActivity page : apps) if (!page.suspended()) return false;
        return true;
    }

    String label() {
        if (paused()) {
            List<String> targets = new ArrayList<>();
            if (AutomationService.running(id)) targets.add("自动化");
            if (home != null) targets.add(home.layer ? "桌面功能" : "基础场景");
            if (windows != null) targets.add("窗口");
            if (!apps.isEmpty()) targets.add("应用");
            return "Runtime · " + String.join(" / ", targets);
        }
        List<String> parts = new ArrayList<>();
        if (AutomationService.running(id)) parts.add(AutomationService.summary(id));
        if (home != null) parts.add(home.paused ? "桌面暂停" : home.layer ? "桌面功能" : "基础场景");
        if (windows != null) parts.add(windows.paused ? "窗口暂停" : windows.count() + " 窗口");
        if (!apps.isEmpty()) parts.add(apps.get(0).appState());
        return "Runtime · " + String.join(" / ", parts);
    }

    void pause(Context c, boolean value) {
        AutomationService.pause(id,value);
        if (home != null && home.paused != value) home.pause(c, value, "");
        if (windows != null && windows.paused != value) MiniService.control(windows, value, false);
        for (CodeRunActivity page : apps) if (id.equals(pages.get(page))) page.suspendWork(value);
        if (!value && !AutomationService.running(id) && home == null && windows == null && !apps.isEmpty()) c.startActivity(CodeRunActivity.intent(c, id));
        changed();
    }

    static void stop(Context c, String id) {
        for (CodeRunActivity page : new ArrayList<>(pages.keySet())) {
            if (page != null && id.equals(pages.get(page))) {
                pages.remove(page);
                page.stopWork();
            }
        }
        AutomationService.stop(id);
        MiniService.stopProgram(id);
        DesktopTask.stop(c, id);
        changed();
    }
}
