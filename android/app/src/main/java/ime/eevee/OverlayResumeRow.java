package ime.eevee;

import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.LinearLayout;
import android.widget.Toast;

/** Recovery after an interruption always requires a tap in the app. */
@android.annotation.SuppressLint("ViewConstructor") // Constructed in code by the host Page only.
final class OverlayResumeRow extends LinearLayout {
    private final Page ui;
    private final Runnable redraw = this::render;
    private final Runnable changed = () -> post(redraw);

    OverlayResumeRow(Page ui) {
        super(ui);
        this.ui = ui;
        setOrientation(VERTICAL);
        setVisibility(GONE);
        ui.card(this);
        setPadding(ui.dp(12), ui.dp(10), ui.dp(12), ui.dp(10));
        ui.add(ui.page, this, 10);
    }

    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        ToneSession.watch(changed);
        TaskSession.watch(changed);
        render();
    }

    @Override protected void onDetachedFromWindow() {
        TaskSession.unwatch(changed);
        ToneSession.unwatch(changed);
        removeCallbacks(redraw);
        super.onDetachedFromWindow();
    }

    @Override protected void onWindowVisibilityChanged(int visibility) {
        super.onWindowVisibilityChanged(visibility);
        if (visibility == VISIBLE && isAttachedToWindow()) render();
    }

    private void render() {
        removeAllViews();
        setVisibility(GONE);
        if (!isAttachedToWindow() || getWindowVisibility() != VISIBLE || TouchTrialService.running()) return;
        if (!(ui instanceof FilterCenterActivity) && ToneSettings.pending(ui)
                && (TaskSession.filters == null || !TaskSession.filters.hasTone())) {
            setVisibility(VISIBLE);
            ui.add(this, ui.text("上次的系统调色还没有恢复。请保持无线调试连接。", 14, ui.INK, true), 0);
            android.widget.Button restore = ui.button(ToneSession.restoring() ? "正在恢复…" : "一键恢复原色",
                    ui.ON_ACCENT, ui.CLAY, v -> ToneSession.restoreNow(ui));
            restore.setEnabled(!ToneSession.restoring());
            ui.add(this, restore, 5);
        }
        if (TaskSession.hasOverlay()) {
            if (!Settings.canDrawOverlays(ui)) {
                setVisibility(VISIBLE);
                ui.add(this, ui.text("悬浮窗暂不可用，桌面效果正在等待权限恢复。", 14, ui.INK, true), 0);
                ui.add(this, ui.button("去设置", ui.CLAY, ui.WASH, v -> settings()), 6);
            }
            return;
        }
        if (TaskSession.effect != null) return;
        OverlayCheckpoint last = OverlayCheckpoint.read(ui);
        if (last == null) return;
        setVisibility(VISIBLE);
        ui.add(this, ui.text("上次桌面效果已中断", 15, ui.INK, true), 0);
        ui.add(this, ui.text(last.description(), 14, ui.MUTED, false), 3);
        boolean allowed = Settings.canDrawOverlays(ui);
        if (!allowed) ui.add(this, ui.text("请先允许伊布显示在其他应用上层。", 13, ui.MUTED, false), 5);
        LinearLayout actions = ui.row();
        ui.flex(actions, ui.button("忽略", ui.CLAY, ui.WASH, v -> {
            if (!TaskSession.hasOverlay()) OverlayCheckpoint.forget(ui);
            render();
        }), 0);
        ui.flex(actions, ui.button(allowed ? "恢复桌面效果" : "去设置", ui.ON_ACCENT, ui.CLAY, v -> {
            if (TaskSession.hasOverlay() || TaskSession.effect != null) { render(); return; }
            try {
                if (!allowed || !Settings.canDrawOverlays(ui)) settings();
                else if (last.plan != null && last.plan.hasTone()) {
                    if (!EffectPrefs.enhanced(ui)) {
                        Toast.makeText(ui, "上次使用了系统调色，请先在滤镜中心切换到 ADB 增强。", Toast.LENGTH_LONG).show();
                        return;
                    }
                    new android.app.AlertDialog.Builder(ui).setTitle("恢复桌面效果和系统调色？")
                            .setMessage(last.description() + FilterCenterActivity.toneNotice(last.plan))
                            .setNegativeButton("取消", null)
                            .setPositiveButton("确认恢复", (d, w) -> FilterCenterActivity.checkBridge(ui, () -> {
                                try { OverlayService.recover(ui); }
                                catch (IllegalStateException | SecurityException denied) {
                                    Toast.makeText(ui, "无法恢复桌面效果，请检查权限", Toast.LENGTH_LONG).show();
                                }
                            }, null))
                            .show().getButton(android.app.AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
                } else OverlayService.recover(ui);
            } catch (RuntimeException blocked) {
                Toast.makeText(ui, "请检查悬浮窗权限后重试", Toast.LENGTH_LONG).show();
            }
        }), 8);
        ui.add(this, actions, 8);
    }

    private void settings() {
        try {
            Intent settings = new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
            if (Build.VERSION.SDK_INT < 30) settings.setData(Uri.parse("package:" + ui.getPackageName()));
            ui.startActivity(settings);
        } catch (RuntimeException unavailable) {
            Toast.makeText(ui, "请在系统设置里检查伊布的悬浮窗权限", Toast.LENGTH_LONG).show();
        }
    }
}
