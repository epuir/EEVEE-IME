package ime.eevee;

import android.content.Context;
import android.provider.Settings;
import android.widget.Toast;

import java.util.LinkedHashSet;

/** Toggle only the saved overlay that was explicitly picked. Never replace another session. */
final class TileFilter {
    private TileFilter() {}

    private static FilterDesign find(Context c, String id) {
        if (!id.startsWith("filter:")) return null;
        for (FilterDesign design : FilterBook.items(c)) {
            if (id.equals("filter:" + design.title) && design.tone == null && FilterPlan.draws(design))
                return design;
        }
        return null;
    }

    // FilterBook uses editable names as keys. Pin the canonical recipe as a comparison value
    // only. Always reload, check and use the actual saved design at the time of a tap.
    static String revision(Context c, String id) {
        FilterDesign design = find(c, id);
        return design == null ? null : design.encode();
    }

    static String describe(Context c, String id) {
        FilterDesign design = find(c, id);
        if (design == null) return "";
        var sensors = new LinkedHashSet<String>();
        for (FilterDesign.Layer layer : design.layers) {
            if (layer.signal != null && layer.react != 0) sensors.add(layer.signal.title);
        }
        return "强度 " + design.strength + "%" + (sensors.isEmpty() ? "" : "，联动" + String.join("、", sensors)) + "。";
    }

    static boolean matches(WorkTiles.Binding b, FilterPlan plan) {
        return b.mode() == WorkTiles.Mode.FILTER && plan != null && !plan.hasTone()
                && plan.alternate == null && plan.blur == 0 && b.id().equals("filter:" + plan.main.title)
                && b.revision().equals(plan.main.encode());
    }

    // False asks WorkTileService to open the normal preview/permission flow instead.
    static boolean toggle(Context c, WorkTiles.Binding b) {
        FilterPlan current = TaskSession.filters;
        if (current != null && !matches(b, current)) return preview(c, "已保留正在使用的滤镜，请在滤镜中心切换");
        if (current != null && !TaskSession.filtersPaused) {
            TaskSession.filters(null, false);
            return true;
        }
        FilterDesign design = find(c, b.id());
        if (design == null || !b.revision().equals(design.encode()))
            return preview(c, "配方已变化，请在终端重新绑定磁贴");
        if (TouchTrialService.running()) return preview(c, "请先停止全局跟手试用");
        if (!Settings.canDrawOverlays(c)) return preview(c, "请在滤镜中心先允许悬浮窗");
        if (current != null) TaskSession.filters(current, false);
        else try {
            OverlayService.launchFilter(c, new FilterPlan(design, null, 22 * 60, 7 * 60, 0), false);
        } catch (IllegalStateException | SecurityException blocked) {
            return preview(c, "系统未允许快捷启动，请在滤镜中心应用");
        }
        return true;
    }

    private static boolean preview(Context c, String message) {
        Toast.makeText(c, message, Toast.LENGTH_SHORT).show();
        return false;
    }
}
