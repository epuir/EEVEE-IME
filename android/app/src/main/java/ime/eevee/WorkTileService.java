package ime.eevee;

import android.app.PendingIntent;
import android.content.Intent;
import android.content.SharedPreferences;
import android.os.Build;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/** Each manifest component is one user-selected shortcut. Listening never runs a work. */
public abstract class WorkTileService extends TileService {
    public static final class Slot1 extends WorkTileService {}
    public static final class Slot2 extends WorkTileService {}
    public static final class Slot3 extends WorkTileService {}
    static final List<Class<? extends WorkTileService>> SERVICES =
            Arrays.asList(Slot1.class, Slot2.class, Slot3.class);
    private static final Set<WorkTileService> listening = new LinkedHashSet<>();

    private final int slot = SERVICES.indexOf(getClass()) + 1;
    private final SharedPreferences.OnSharedPreferenceChangeListener listener = (p, key) -> render();
    private WorkTiles.Binding displayed;
    private final Runnable filterChange = () -> {
        if (displayed != null && displayed.mode() == WorkTiles.Mode.FILTER) render();
    };

    static void refresh() {
        for (WorkTileService service : new ArrayList<>(listening)) service.render();
    }

    @Override public void onStartListening() {
        super.onStartListening();
        listening.add(this);
        TaskSession.watch(filterChange);
        WorkTiles.prefs(this).registerOnSharedPreferenceChangeListener(listener);
        render();
    }

    private void release() {
        listening.remove(this);
        TaskSession.unwatch(filterChange);
        WorkTiles.prefs(this).unregisterOnSharedPreferenceChangeListener(listener);
    }

    @Override public void onStopListening() {
        release();
        super.onStopListening();
    }

    @Override public void onDestroy() {
        release();
        super.onDestroy();
    }

    private void render() {
        Tile tile = getQsTile();
        if (tile == null) return;
        displayed = WorkTiles.read(this, slot);
        String hint = displayed.empty() ? "点按选择作品" : "伊布作品 " + slot;
        boolean active = false;
        if (displayed.mode() == WorkTiles.Mode.TRIGGER && displayed.codeId() != null) {
            String id = displayed.codeId();
            if (!AutomationService.running(id)) hint = "未开启 · 点按管理";
            else if (AutomationService.paused(id)) hint = "已暂停 · 点按管理";
            else {
                active = AutomationService.tileActive(id);
                String state = AutomationService.tileText(id);
                hint = state == null || isLocked() ? "" : WorkTiles.display(state, 24);
                if (hint.isEmpty()) hint = "点按触发";
            }
        } else if (displayed.mode() == WorkTiles.Mode.FILTER) {
            active = TileFilter.matches(displayed, TaskSession.filters) && !TaskSession.filtersPaused;
            hint = active ? "点按关闭滤镜" : "点按应用滤镜";
        }
        tile.setState(active ? Tile.STATE_ACTIVE : Tile.STATE_INACTIVE);
        tile.setLabel(displayed.label());
        tile.setContentDescription(displayed.label() + "，" + hint);
        if (Build.VERSION.SDK_INT >= 29) tile.setSubtitle(hint);
        tile.updateTile();
    }

    @Override public void onClick() {
        super.onClick();
        WorkTiles.Binding selected = displayed == null ? WorkTiles.read(this, slot) : displayed;
        FilterPlan current = TaskSession.filters;
        boolean paused = TaskSession.filtersPaused;
        Runnable action = () -> {
            // A replacement made during unlock must never launch under the old label.
            if (!selected.equals(WorkTiles.read(this, slot))) return;
            if (selected.mode() == WorkTiles.Mode.TRIGGER && selected.codeId() != null) {
                String id = selected.codeId();
                if (AutomationSpec.hasTile(CodeBook.load(this, id)) && AutomationService.triggerTile(this, id, slot)) {
                    render();
                    return;
                }
                Toast.makeText(this, "请先在作品中开启或继续自动化", Toast.LENGTH_SHORT).show();
            } else if (selected.mode() == WorkTiles.Mode.FILTER) {
                if (current != TaskSession.filters || paused != TaskSession.filtersPaused) return;
                if (TileFilter.toggle(this, selected)) return;
            }
            Intent open = WorkTiles.open(this, selected.id());
            if (open == null) {
                if (!selected.empty()) WorkTiles.delete(this, selected.id());
                open = new Intent(this, TerminalActivity.class).putExtra("manageWorkTiles", true);
            }
            launch(open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        };
        if (isLocked()) unlockAndRun(action);
        else action.run();
    }

    @android.annotation.SuppressLint("StartActivityAndCollapseDeprecated")
    @SuppressWarnings("deprecation")
    private void launch(Intent open) {
        try {
            if (Build.VERSION.SDK_INT >= 34) {
                int flags = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_CANCEL_CURRENT | PendingIntent.FLAG_ONE_SHOT;
                startActivityAndCollapse(PendingIntent.getActivity(this, slot, open, flags));
            } else startActivityAndCollapse(open);
        } catch (RuntimeException unavailable) {
            Toast.makeText(this, "暂时无法启动，请在伊布终端打开作品", Toast.LENGTH_LONG).show();
        }
    }
}
