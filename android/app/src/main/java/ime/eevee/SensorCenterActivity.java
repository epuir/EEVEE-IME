package ime.eevee;

import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.drawable.GradientDrawable;
import android.hardware.Sensor;
import android.hardware.SensorManager;
import android.os.Build;
import android.os.Bundle;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.EnumMap;
import java.util.List;
import java.util.Locale;

/** Local, foreground-only preview. Only the chosen roles, never samples, go into a draft. */
public final class SensorCenterActivity extends Page {
    private SignalChoices choices;
    private final EnumMap<Signal, Meter> meters = new EnumMap<>(Signal.class);
    private SensorFeed feed;
    private LinearLayout monitor, inventory;
    private Button liveTab, listTab, create, clear;
    private TextView poseText, angles, privateSensors;
    private SensorPlots.Attitude phone;
    private boolean listing, active;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("传感器中心").addView(button("硬件测试", CLAY, WASH,
                v -> startActivity(new Intent(this, HardwareActivity.class))));
        feed = new SensorFeed(page, this::sample);
        choices = new SignalChoices(this, null, state, this::sync);
        listing = state != null && state.getBoolean("listing");

        LinearLayout tabs = row();
        tabs.setBackground(round(SAND, 13));
        tabs.setPadding(dp(4), dp(4), dp(4), dp(4));
        liveTab = button("实时感应", CLAY, CARD, v -> show(false));
        listTab = button("设备清单", CLAY, SAND, v -> show(true));
        flex(tabs, liveTab, 0);
        flex(tabs, listTab, 0);
        add(page, tabs, 14);
        monitor = column();
        inventory = column();
        add(page, monitor, 0);
        add(page, inventory, 0);
        dashboard();
        section("运动与方向", Signal.TILT, Signal.ACCEL, Signal.GYRO, Signal.MAGNET, Signal.COMPASS);
        section("环境与电池", Signal.LIGHT, Signal.NEAR, Signal.PRESSURE, Signal.BATTERY);
        section("按需授权", Signal.MIC, Signal.STEPS, Signal.CAMERA, Signal.SPEED);
        add(monitor, button("管理系统权限", CLAY, WASH, v -> choices.settings()), 12);
        show(listing);
    }

    private void dashboard() {
        LinearLayout hero = row();
        GradientDrawable sky = new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                new int[]{WASH, skin.blend(BORDER, 54)});
        sky.setCornerRadius(dp(17));
        hero.setBackground(sky);
        hero.setPadding(dp(15), dp(10), dp(10), dp(10));
        LinearLayout info = column();
        info.addView(text("手机姿态", 13, CLAY, true));
        poseText = text("", 20, INK, true);
        angles = text("", 13, MUTED, false);
        add(info, poseText, 5);
        add(info, angles, 5);
        flex(hero, info, 0);
        phone = new SensorPlots.Attitude(this);
        int size = dp(Math.min(126, getResources().getConfiguration().screenWidthDp / 3));
        hero.addView(phone, size, size);
        add(monitor, hero, 14);

        LinearLayout controls = row();
        clear = button("全部关闭", CLAY, WASH, v -> choices.clear());
        create = button("带到终端", ON_ACCENT, CLAY, v -> compose());
        controls.addView(clear);
        flex(controls, create, 10);
        add(monitor, controls, 12);
        privateSensors = text("", 13, CLAY, true);
        add(monitor, privateSensors, 6);
        add(monitor, text("这里会记住开关，离开页面即停止采集。选「仅本次」的项目不会记住。创作草稿不含读数。", 13, MUTED, false), 9);
    }

    private void section(String title, Signal... signals) {
        add(monitor, text(title, 17, INK, true), 18);
        for (Signal signal : signals) meters.put(signal, new Meter(signal));
    }

    private void show(boolean list) {
        listing = list;
        surface(liveTab, list ? SAND : CARD, 10);
        surface(listTab, list ? CARD : SAND, 10);
        liveTab.setSelected(!list);
        listTab.setSelected(list);
        inventory.setVisibility(list ? View.VISIBLE : View.GONE);
        monitor.setVisibility(list ? View.GONE : View.VISIBLE);
        scroll.scrollTo(0, 0);
        if (list) choices.leave();
        if (active) {
            sync();
            if (list) inventory();
        }
    }

    private void sync() {
        page.removeCallbacks(tick);
        for (Meter meter : meters.values()) meter.refresh();
        java.util.EnumSet<Signal> foreground = choices.enabled.clone();
        foreground.removeIf(s -> !s.sensitive());
        privateSensors.setVisibility(foreground.isEmpty() ? View.GONE : View.VISIBLE);
        String notice = "前台已开启 · " + Signal.names(foreground);
        privateSensors.setText(notice);
        clear.setEnabled(!choices.enabled.isEmpty());
        create.setEnabled(!choices.enabled.isEmpty());
        create.setAlpha(choices.enabled.isEmpty() ? .55f : 1f);
        create.setText(choices.enabled.isEmpty() ? "先开启感应" : "带 " + choices.enabled.size() + " 项到终端");
        if (!choices.enabled.contains(Signal.TILT)) pose(null);
        if (active && !listing && !choices.enabled.isEmpty()) {
            feed.start(choices.enabled.clone());
            page.postDelayed(tick, 125);
        } else stop();
    }

    private void stop() {
        page.removeCallbacks(tick);
        feed.stop();
        for (Meter meter : meters.values()) meter.reset();
        pose(null);
    }

    private void sample(Signal signal, float... values) {
        if (!active || listing || !choices.enabled.contains(signal)) return;
        Meter meter = meters.get(signal);
        if (meter == null) return;
        meter.values = values.clone();
        meter.changed = true;
        if (signal == Signal.TILT && values.length >= 2) phone.setTilt(values[0], values[1], true);
    }

    // Use a shared time axis for both on-change sensors and continuous streams.
    private final Runnable tick = new Runnable() {
        @Override public void run() {
            if (!active || listing || choices.enabled.isEmpty()) return;
            for (Signal signal : choices.enabled) meters.get(signal).plot();
            page.postDelayed(this, 125);
        }
    };

    private void pose(float[] values) {
        if (values == null || values.length < 2) {
            phone.setTilt(0, 0, false);
            boolean supported = meters.get(Signal.TILT).toggle.isEnabled();
            boolean enabled = choices.enabled.contains(Signal.TILT);
            poseText.setText(!supported ? "暂无姿态数据" : !enabled ? "重力感应已关"
                    : values == null ? "等待读数" : "暂无读数");
            angles.setText(!supported ? "可尝试下方其他项目" : enabled ? "倾斜手机查看变化" : "可在下方开启");
            return;
        }
        float x = values[0], y = values[1];
        String direction = (Math.abs(x) < .13f ? "" : x > 0 ? "右" : "左")
                + (Math.abs(y) < .13f ? "" : y > 0 ? "下" : "上");
        poseText.setText(direction.isEmpty() ? "接近水平" : "向" + direction + "倾斜");
        angles.setText(String.format(Locale.ROOT, "%s %.0f°   %s %.0f°",
                x < 0 ? "向左" : "向右", Math.toDegrees(Math.asin(Math.min(1, Math.abs(x)))),
                y < 0 ? "向上" : "向下", Math.toDegrees(Math.asin(Math.min(1, Math.abs(y))))));
    }

    private final class Meter {
        final Signal signal;
        final Switch toggle;
        final TextView status, reading;
        final SensorPlots.Trace trace;
        final LinearLayout details;
        float[] values;
        boolean changed;

        Meter(Signal signal) {
            this.signal = signal;
            LinearLayout box = column(), line = row();
            card(box);
            box.setPadding(dp(13), dp(5), dp(12), dp(11));
            flex(line, text(signal.title, 15, INK, true), 0);
            status = text("", 12, CLAY, false);
            line.addView(status);
            toggle = new Switch(SensorCenterActivity.this);
            toggle.setContentDescription(signal.title);
            toggle.setFilterTouchesWhenObscured(signal.sensitive());
            toggle.setMinHeight(dp(46));
            toggle.setPadding(dp(9), 0, 0, 0);
            int[][] states = {{android.R.attr.state_checked}, {}};
            toggle.setTrackTintList(new ColorStateList(states, new int[]{BORDER, skin.line}));
            toggle.setThumbTintList(new ColorStateList(states, new int[]{CLAY, skin.blend(MUTED, 46)}));
            choices.bind(toggle, signal);
            line.addView(toggle);
            box.addView(line);
            add(box, text(signal.description, 13, MUTED, false), 0);
            details = row();
            reading = text("", 14, CLAY, true);
            if (signal.fields.length > 1 && signal != Signal.TILT) reading.setMinLines(2);
            flex(details, reading, 0);
            trace = new SensorPlots.Trace(SensorCenterActivity.this);
            int width = Math.min(94, getResources().getConfiguration().screenWidthDp / 4);
            details.addView(trace, dp(width), dp(42));
            add(box, details, 6);
            add(monitor, box, 8);
        }

        void refresh() {
            boolean supported = signal.supported(SensorCenterActivity.this);
            boolean granted = signal.granted(SensorCenterActivity.this);
            if (!supported || !granted) choices.enabled.remove(signal);
            boolean checked = choices.enabled.contains(signal);
            toggle.setEnabled(supported);
            toggle.setChecked(checked);
            status.setText(!supported ? "设备未提供" : !granted ? "需授权" : checked ? "已开启"
                    : signal.permission == null ? "免授权" : "已授权");
            status.setTextColor(checked ? CLAY : MUTED);
            details.setVisibility(checked ? View.VISIBLE : View.GONE);
            if (!checked || values == null) reset();
        }

        void reset() {
            changed = false;
            values = null;
            trace.clear();
            reading.setText("等待读数…");
        }

        void plot() {
            if (values == null) return;
            if (changed) {
                changed = false;
                if (signal == Signal.TILT) pose(values);
                if (values.length == 0) {
                    reading.setText("暂无数据，请检查系统开关或重试");
                    trace.clear();
                    return;
                }
                reading.setText(signal.format(values));
            }
            if (values.length > 0) trace.push(signal.level(values));
        }
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(code, permissions, results);
        if (code == SignalChoices.PERMISSION) choices.permissionResult(results);
    }

    private void compose() {
        if (choices.enabled.isEmpty()) return;
        StringBuilder draft = new StringBuilder("画一片有远近层次的海底森林，鱼群在海草间穿梭。");
        for (Signal signal : choices.enabled) {
            draft.append(signal.title).append(switch (signal) {
                case TILT -> "控制海草倒向";
                case ACCEL -> "感到摇晃时激起一串气泡";
                case GYRO -> "控制水流旋转";
                case MAGNET -> "让珊瑚随磁场强度改变颜色";
                case COMPASS -> "决定鱼群前进方向";
                case LIGHT -> "控制水面的明暗";
                case NEAR -> "被遮挡时让小鱼躲进石缝";
                case PRESSURE -> "按相对高度改变水深";
                case STEPS -> "每走一步长出一簇新海草";
                case MIC -> "用低频音量驱动水母收缩";
                case BATTERY -> "用剩余电量控制发光珊瑚数量";
                case CAMERA -> "按后摄亮度改变光束强度";
                case SPEED -> "控制海底景物流动速度";
            }).append("。");
        }
        draft.append("无读数时支持手指滑动。");
        String command = draft.toString();
        Intent brief = TerminalCompose.open(this, command).putExtra("sensor_prompt", command);
        android.content.ComponentName owner = getCallingActivity();
        if (owner != null && TerminalActivity.class.getName().equals(owner.getClassName())) {
            setResult(RESULT_OK, brief);
            finish();
        } else startActivity(brief);
    }

    private void inventory() {
        inventory.removeAllViews();
        SensorManager manager = getSystemService(SensorManager.class);
        List<Sensor> sensors = new ArrayList<>();
        if (manager != null) {
            try { sensors.addAll(manager.getSensorList(Sensor.TYPE_ALL)); }
            catch (RuntimeException unavailable) {
                add(inventory, text("系统暂未返回设备清单，可稍后刷新。", 14, MUTED, false), 10);
            }
            try {
                for (Sensor sensor : manager.getDynamicSensorList(Sensor.TYPE_ALL)) {
                    if (!sensors.contains(sensor)) sensors.add(sensor);
                }
            } catch (RuntimeException unavailable) {
                // Some vendors expose only the static sensor list.
            }
        }
        LinearLayout heading = row();
        flex(heading, text(Build.MODEL + " · " + sensors.size() + " 项", 16, INK, true), 0);
        heading.addView(button("刷新", CLAY, WASH, v -> inventory()));
        add(inventory, heading, 12);
        add(inventory, text("清单包含系统公开的硬件和虚拟传感器。量程以各传感器的原生单位显示。厂商私有项仅列出信息，可用于特效的项目见「实时感应」。", 13, MUTED, false), 8);
        for (Sensor sensor : sensors) {
            LinearLayout box = column();
            card(box);
            box.setPadding(dp(13), dp(11), dp(13), dp(11));
            boolean vendor = sensor.getType() >= Sensor.TYPE_DEVICE_PRIVATE_BASE;
            String type = sensor.getStringType();
            String label = type == null || type.isEmpty() ? "类型 " + sensor.getType()
                    : type.replace("android.sensor.", "");
            box.addView(text(sensor.getName(), 15, INK, true));
            add(box, text((vendor ? "厂商私有 · " : "") + label + "  ·  " + sensor.getVendor()
                    + "  v" + sensor.getVersion(), 12, CLAY, false), 4);
            add(box, text(String.format(Locale.ROOT, "最大量程 %.4g    分辨率 %.4g", sensor.getMaximumRange(),
                    sensor.getResolution()), 13, MUTED, false), 5);
            add(inventory, box, 8);
        }
    }

    @Override protected void onResume() {
        super.onResume();
        active = true;
        choices.refresh();
        sync();
        if (listing) inventory();
    }

    @Override protected void onPause() {
        active = false;
        stop();
        super.onPause();
    }

    @Override protected void onStop() {
        choices.leave();
        super.onStop();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putBoolean("listing", listing);
        choices.saveState(out);
    }
}
