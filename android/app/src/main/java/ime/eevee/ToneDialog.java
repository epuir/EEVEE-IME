package ime.eevee;

import android.app.AlertDialog;
import android.graphics.ColorMatrix;
import android.graphics.ColorMatrixColorFilter;
import android.graphics.Paint;
import android.view.View;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.EnumSet;
import java.util.List;
import java.util.Objects;
import java.util.function.Consumer;

/** Draft editor. Both the example image and the sensor preview stay inside the dialog. */
final class ToneDialog {
    private final FilterCenterActivity ui;
    private final LinearLayout fields;
    private final FrameLayout scene;
    private final TextView caption;
    private final SensorFeed feed;
    private final Paint paint = new Paint();
    private final AlertDialog dialog;
    private int saturation = 55, warmth = 50, react = 70;
    private boolean adjustColor, adjustWarmth;
    private Signal signal;
    private SystemTone shown;
    private float[] reading;

    static void show(FilterCenterActivity ui, FilterDesign design, Consumer<FilterDesign> save) {
        new ToneDialog(ui, design, save);
    }

    static void preview(View surface, SystemTone tone) {
        if (tone == null) surface.setLayerType(View.LAYER_TYPE_NONE, null);
        else {
            Paint tint = new Paint();
            tint.setColorFilter(filter(tone));
            surface.setLayerType(View.LAYER_TYPE_HARDWARE, tint);
        }
    }

    // Approximate the display's warmth curve without assuming a particular panel's calibration.
    private static ColorMatrixColorFilter filter(SystemTone tone) {
        ColorMatrix matrix = new ColorMatrix();
        if (tone.saturation >= 0) matrix.setSaturation(tone.saturation / 100f);
        if (tone.warmth > 0) {
            float amount = tone.warmth / 100f;
            ColorMatrix warm = new ColorMatrix();
            warm.setScale(1, 1 - .22f * amount, 1 - .57f * amount, 1);
            matrix.postConcat(warm);
        }
        return new ColorMatrixColorFilter(matrix);
    }

    private ToneDialog(FilterCenterActivity ui, FilterDesign design, Consumer<FilterDesign> save) {
        this.ui = ui;
        LinearLayout panel = ui.column();
        panel.setPadding(ui.dp(16), ui.dp(8), ui.dp(16), 0);
        ScrollView scroll = new ScrollView(ui) {
            @Override public void onWindowFocusChanged(boolean focused) {
                super.onWindowFocusChanged(focused);
                watch(focused);
            }
        };
        LinearLayout content = ui.column();
        scroll.addView(content);
        // Keep the example visible while adjusting sliders, except on short landscape windows.
        LinearLayout header = ui.getResources().getConfiguration().screenHeightDp < 500 ? content : panel;
        ScreenFilterView layers = new ScreenFilterView(ui);
        scene = ui.addScene(header, layers, 104);
        layers.setFilter(design);
        layers.setActive(true);
        caption = ui.text("仅预览原有图层", 13, ui.CLAY, true);
        ui.add(header, caption, 6);
        feed = new SensorFeed(scene, (sensor, values) -> {
            if (sensor == signal) {
                reading = values;
                draw();
            }
        });
        LinearLayout presets = ui.row();
        preset(presets, "黑白", new SystemTone(0, 0, null, 0));
        preset(presets, "夜读", new SystemTone(68, 52, null, 0));
        preset(presets, "暗处变暖", new SystemTone(-1, 80, Signal.LIGHT, -90));
        ui.add(content, presets, 6);
        fields = ui.column();
        ui.add(content, fields, 6);
        ui.add(content, ui.text("点「保留」只更新配方。确认应用到全屏后，系统调色才会生效。", 13, ui.MUTED, false), 6);
        ui.add(panel, scroll, 0);
        AlertDialog.Builder builder = new AlertDialog.Builder(ui).setTitle("ADB 增强调色").setView(panel)
                .setNegativeButton("取消", null)
                .setPositiveButton("保留", (d, w) -> save.accept(design.withTone(tone())));
        if (design.tone != null) {
            builder.setNeutralButton("移除调色", (d, w) -> save.accept(design.withTone(null)));
        }
        dialog = builder.create();
        dialog.setOnDismissListener(d -> {
            feed.stop();
            layers.release();
        });
        dialog.show();
        select(design.tone);
    }

    private void preset(LinearLayout row, String title, SystemTone tone) {
        Button preset = ui.button(title, ui.CLAY, ui.WASH, v -> select(tone));
        preset.setPadding(ui.dp(4), 0, ui.dp(4), 0);
        ui.flex(row, preset, row.getChildCount() == 0 ? 0 : 5);
    }

    private void select(SystemTone tone) {
        adjustColor = tone != null && tone.saturation >= 0;
        adjustWarmth = tone != null && tone.warmth > 0;
        if (adjustColor) saturation = tone.saturation;
        if (adjustWarmth) warmth = tone.warmth;
        signal = tone == null ? null : tone.signal;
        react = signal == null ? 70 : tone.react;
        reading = null;
        controls();
    }

    private SystemTone tone() {
        if (!adjustColor && !adjustWarmth) return null;
        return new SystemTone(adjustColor ? saturation : -1, adjustWarmth ? warmth : 0, signal, react);
    }

    private void controls() {
        fields.removeAllViews();
        toggle("调整饱和度", adjustColor, on -> adjustColor = on);
        if (adjustColor) ui.add(fields, FilterLayerDialog.slider(ui, "饱和度", 0, 100, saturation,
                n -> { saturation = n; draw(); }), 0);
        toggle("开启夜间暖色", adjustWarmth, on -> adjustWarmth = on);
        if (adjustWarmth) ui.add(fields, FilterLayerDialog.slider(ui, "暖度", 1, 100, warmth,
                n -> { warmth = n; draw(); }), 0);
        if (adjustColor || adjustWarmth) {
            String label = signal == null ? "选择联动传感器" : "联动 · " + signal.title
                    + (signal.supported(ui) ? "" : "（本机不可用）");
            ui.add(fields, ui.button(label, ui.CLAY, ui.WASH, v -> chooseSignal()), 6);
            if (signal != null) {
                ui.add(fields, FilterLayerDialog.slider(ui, "响应", -100, 100, react,
                        n -> { react = n; watch(scene.hasWindowFocus()); }), 3);
                ui.add(fields, ui.text("正值随读数增大而增强，负值反向，0 暂停联动。", 13, ui.MUTED, false), 0);
            }
        }
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(adjustColor || adjustWarmth);
        watch(scene.hasWindowFocus());
    }

    private void toggle(String text, boolean checked, Consumer<Boolean> change) {
        CheckBox box = new CheckBox(ui);
        box.setText(text);
        box.setTextColor(ui.INK);
        box.setMinHeight(ui.dp(44));
        box.setChecked(checked);
        box.setOnCheckedChangeListener((button, on) -> { change.accept(on); controls(); });
        ui.add(fields, box, 0);
    }

    private void chooseSignal() {
        List<Signal> choices = new ArrayList<>();
        List<String> names = new ArrayList<>();
        names.add("关闭感应");
        for (Signal s : Signal.values()) {
            if (s.sensitive()) continue;
            choices.add(s);
            names.add(s.title + (s.supported(ui) ? "" : "（本机不可用）"));
        }
        new AlertDialog.Builder(ui).setTitle("选择感应").setItems(names.toArray(new String[0]), (d, w) -> {
            signal = w == 0 ? null : choices.get(w - 1);
            reading = null;
            controls();
        }).show();
    }

    private void watch(boolean focused) {
        if (focused && (adjustColor || adjustWarmth) && signal != null && react != 0) {
            feed.start(EnumSet.of(signal));
        } else {
            feed.stop();
            reading = null;
        }
        draw();
    }

    private void draw() {
        SystemTone target = tone();
        if (target != null) target = target.resolved(reading);
        if (Objects.equals(target, shown)) return;
        shown = target;
        // Apply the matrix after compositing the transparent layers, including their color.
        if (target == null) {
            scene.setLayerType(View.LAYER_TYPE_NONE, null);
            caption.setText("仅预览原有图层");
        } else {
            paint.setColorFilter(filter(target));
            scene.setLayerType(View.LAYER_TYPE_HARDWARE, paint);
            String title = "模拟 · " + target.summary();
            caption.setText(title);
        }
    }
}
