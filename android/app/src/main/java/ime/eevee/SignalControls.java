package ime.eevee;

import android.content.Intent;
import android.os.Bundle;
import android.widget.LinearLayout;
import android.widget.Switch;

import java.util.Collections;
import java.util.EnumMap;
import java.util.Map;

import ime.eevee.TaskBook.Entry;

/** The settings are local to this drawing. Only ordinary sensors can reach the overlay. */
final class SignalControls {
    final SignalChoices choices;
    private final EffectStage scene;
    private final Entry task;
    private final Map<Signal, Switch> switches = new EnumMap<>(Signal.class);
    private final Map<Signal, Boolean> availability = new EnumMap<>(Signal.class);
    private boolean resumed;

    SignalControls(TaskDetailActivity page, EffectStage scene, Entry task, Bundle state) {
        this.scene = scene;
        this.task = task;
        choices = new SignalChoices(page, task, state, this::sync);
        if (scene.view instanceof CreativeView view) view.onSensorStatus(this::status);
        LinearLayout box = page.column();
        page.card(box);
        box.setPadding(page.dp(12), page.dp(8), page.dp(12), page.dp(9));
        LinearLayout top = page.row();
        page.flex(top, page.text("感应控制", 16, page.INK, true), 0);
        top.addView(page.button("传感器中心", page.CLAY, page.WASH, v ->
                page.startActivity(new Intent(page, SensorCenterActivity.class))));
        box.addView(top);
        page.add(box, page.text("开关按特效单独记住。关闭后不再自动开启。", 12, page.MUTED, false), 3);
        for (Signal s : task.creative.signals) {
            boolean supported = s.supported(page);
            Switch control = new Switch(page);
            String label = supported ? s.title : s.title + " · 设备不支持";
            control.setText(label);
            control.setTextColor(supported ? page.INK : page.MUTED);
            control.setTextSize(14);
            control.setMinHeight(page.dp(44));
            control.setSwitchPadding(page.dp(8));
            control.setEnabled(supported);
            control.setFilterTouchesWhenObscured(true);
            choices.bind(control, s);
            switches.put(s, control);
            page.add(box, control, 0);
            if (s.sensitive()) page.add(box, page.text(s.description + "。仅限应用内。", 12, page.MUTED, false), 0);
        }
        page.add(page.page, box, 8);
    }

    private void status(Signal signal, boolean valid) {
        if (Boolean.valueOf(valid).equals(availability.put(signal, valid))) return;
        String label = valid ? signal.title + " · 已接入" : signal.title + " · 暂无读数";
        switches.get(signal).setText(label);
    }

    private void sync() {
        for (Signal s : switches.keySet()) {
            Switch control = switches.get(s);
            boolean on = choices.enabled.contains(s);
            control.setChecked(on);
            if (!on) availability.remove(s);
            if (control.isEnabled() && !availability.containsKey(s))
                control.setText(on ? s.title + " · 等待读数" : s.title);
        }
        if (resumed) scene.enableSensors(choices.enabled);
    }

    void resume(boolean active) {
        resumed = active;
        if (active) {
            choices.refresh();
            sync();
        } else {
            scene.enableSensors(Collections.emptySet());
            availability.clear();
            for (Signal s : choices.enabled) switches.get(s).setText(s.title);
        }
    }

    void leave() {
        resume(false);
        choices.leave();
    }

    int mask() { return Signal.overlayMask(choices.enabled); }

    String desktopNotice() {
        String shared = Signal.names(Signal.overlaySignals(task.creative, mask()));
        String message = shared.isEmpty() ? "桌面将使用自动演示。" : "桌面将使用" + shared + "。";
        return "\n\n" + message + "麦克风、相机、定位和计步仅限应用内。";
    }
}
