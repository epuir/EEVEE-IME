package ime.eevee;

import android.app.PendingIntent;
import android.app.StatusBarManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.graphics.drawable.Icon;
import android.os.Build;
import android.service.quicksettings.Tile;
import android.service.quicksettings.TileService;
import android.widget.Toast;

/** A passive Quick Settings tile. Opening the shade never starts a filter or restores a checkpoint. */
public final class FilterTileService extends TileService {
    private static final String LABEL = "伊布滤镜";
    private static final String MANUAL = "下拉两次打开快捷设置，点「编辑」，找到「伊布滤镜」并添加。";
    private final Runnable refresh = this::render;

    static void requestAdd(Page ui) {
        Context app = ui.getApplicationContext();
        if (Build.VERSION.SDK_INT >= 33) {
            try {
                StatusBarManager bar = ui.getSystemService(StatusBarManager.class);
                if (bar != null) {
                    bar.requestAddTileService(new ComponentName(ui, FilterTileService.class), LABEL,
                            Icon.createWithResource(ui, R.drawable.filter_tile), ui.getMainExecutor(), result -> {
                                String message = switch (result) {
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ADDED -> "已添加「伊布滤镜」";
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED -> "快捷设置已有「伊布滤镜」";
                                    case StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_NOT_ADDED -> "未添加「伊布滤镜」";
                                    default -> MANUAL;
                                };
                                Toast.makeText(app, message, Toast.LENGTH_LONG).show();
                            });
                    return;
                }
            } catch (RuntimeException unavailable) { /* Some panels only support manual editing. */ }
        }
        Toast.makeText(app, MANUAL, Toast.LENGTH_LONG).show();
    }

    @Override public void onStartListening() {
        super.onStartListening();
        TaskSession.watch(refresh);
        render();
    }

    @Override public void onStopListening() {
        TaskSession.unwatch(refresh);
        super.onStopListening();
    }

    @Override public void onDestroy() {
        TaskSession.unwatch(refresh);
        super.onDestroy();
    }

    private void render() {
        Tile tile = getQsTile();
        if (tile == null) return;
        FilterPlan plan = TaskSession.filters;
        boolean active = plan != null && !TaskSession.filtersPaused;
        String action = plan == null ? "打开滤镜中心" : active ? "点按暂停"
                : plan.hasTone() ? "到滤镜中心继续" : "点按继续";
        tile.setState(active ? Tile.STATE_ACTIVE : Tile.STATE_INACTIVE);
        tile.setLabel(LABEL);
        tile.setContentDescription(LABEL + "，" + action);
        if (Build.VERSION.SDK_INT >= 29) tile.setSubtitle(action);
        tile.updateTile();
    }

    @Override public void onClick() {
        super.onClick();
        FilterPlan plan = TaskSession.filters;
        boolean paused = TaskSession.filtersPaused;
        Runnable action = () -> {
            // Never toggle a different session if a trial ended or the user changed filters during unlock.
            if (plan != TaskSession.filters || paused != TaskSession.filtersPaused) return;
            if (plan == null || (paused && plan.hasTone())) openCenter();
            else TaskSession.filters(plan, !paused);
        };
        if (isLocked()) unlockAndRun(action);
        else action.run();
    }

    private void openCenter() {
        Intent open = new Intent(this, FilterCenterActivity.class).addFlags(
                Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_REORDER_TO_FRONT);
        try {
            if (Build.VERSION.SDK_INT >= 34) {
                startActivityAndCollapse(PendingIntent.getActivity(this, 1, open, PendingIntent.FLAG_IMMUTABLE));
            } else openLegacy(open);
        } catch (RuntimeException unavailable) {
            Toast.makeText(this, "请在「伊布终端 → 高级设置」中打开全局滤镜中心", Toast.LENGTH_LONG).show();
        }
    }

    // PendingIntent overload is API 34+. This is only called on earlier versions.
    @android.annotation.SuppressLint("StartActivityAndCollapseDeprecated")
    @SuppressWarnings("deprecation")
    private void openLegacy(Intent open) {
        startActivityAndCollapse(open);
    }
}
