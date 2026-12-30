package ime.eevee;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.function.Consumer;
import java.util.function.IntConsumer;
import ime.eevee.FilterDesign.Layer;

/** Edits a copy of one layer. No changes to the active overlay until explicit application. */
final class FilterLayerDialog {
    private final FilterCenterActivity ui;
    private final FilterDesign base;
    private final int index;
    private final String type;
    private final ScreenFilterView preview;
    private final Button link;
    private final LinearLayout response;
    private int color, color2, opacity, size, angle, speed, react;
    private Signal signal;

    FilterLayerDialog(FilterCenterActivity ui, FilterDesign base, int index, Layer layer,
                      Consumer<FilterDesign> commit) {
        this.ui = ui;
        this.base = base;
        this.index = index;
        type = layer.type;
        color = layer.color;
        color2 = layer.color2;
        opacity = layer.opacity;
        size = layer.size;
        angle = layer.angle;
        speed = layer.speed;
        signal = layer.signal;
        react = layer.react == 0 && layer.signal == null ? 60 : layer.react;
        LinearLayout panel = ui.column();
        panel.setPadding(ui.dp(18), ui.dp(12), ui.dp(18), 0);
        preview = new ScreenFilterView(ui);
        ToneDialog.preview(ui.addScene(panel, preview, 104), base.tone);
        ScrollView scroll = new ScrollView(ui);
        LinearLayout fields = ui.column();
        scroll.addView(fields);
        ui.add(panel, scroll, 6);
        LinearLayout colors = ui.row();
        ui.flex(colors, picker(false), 0);
        if (!type.equals("tint")) ui.flex(colors, picker(true), 8);
        ui.add(fields, colors, 6);
        ui.add(fields, slider(ui, "浓度", 0, 100, opacity, v -> { opacity = v; draw(); }), 4);
        if (!type.equals("tint")) {
            ui.add(fields, slider(ui, "大小", 1, 100, size, v -> { size = v; draw(); }), 0);
            if (!type.equals("vignette")) ui.add(fields,
                    slider(ui, "角度", 0, 359, angle, v -> { angle = v; draw(); }), 0);
        }
        ui.add(fields, slider(ui, "动速", 0, 100, speed, v -> { speed = v; draw(); }), 0);
        link = ui.button("", ui.CLAY, ui.WASH, v -> chooseSensor());
        ui.add(fields, link, 5);
        response = ui.column();
        ui.add(response, slider(ui, "响应", -100, 100, react, v -> { react = v; draw(); }), 0);
        ui.add(response, ui.text("正值随读数增强，负值反向。设为 0 则暂停联动。", 13, ui.MUTED, false), 0);
        ui.add(fields, response, 3);
        draw();
        preview.setActive(true);
        AlertDialog dialog = new AlertDialog.Builder(ui).setTitle(FilterDesign.label(type))
                .setView(panel).setNegativeButton("取消", null)
                .setPositiveButton("保留", (d, w) -> commit.accept(design())).create();
        dialog.setOnDismissListener(d -> preview.release());
        dialog.show();
    }

    private FilterDesign design() {
        List<Layer> layers = new ArrayList<>(base.layers);
        Layer layer = new Layer(type, color, color2, opacity, size, angle, speed, signal, signal == null ? 0 : react);
        if (index == layers.size()) layers.add(layer);
        else layers.set(index, layer);
        return new FilterDesign(base.title, base.strength, layers, base.tone);
    }

    private void draw() {
        preview.setFilter(design());
        link.setText(signal == null ? "选择联动传感器" : "联动 · " + signal.title);
        response.setVisibility(signal == null ? View.GONE : View.VISIBLE);
    }

    private void chooseSensor() {
        List<Signal> choices = new ArrayList<>();
        List<String> labels = new ArrayList<>();
        labels.add("关闭感应");
        for (Signal sensor : Signal.values()) {
            if (sensor.sensitive()) continue;
            choices.add(sensor);
            labels.add(sensor.title + (sensor.supported(ui) ? "" : "（本机不可用）"));
        }
        new AlertDialog.Builder(ui).setTitle("选择感应").setItems(labels.toArray(new String[0]), (d, w) -> {
            signal = w == 0 ? null : choices.get(w - 1);
            draw();
        }).show();
    }

    private Button picker(boolean second) {
        Button choice = ui.button("", ui.INK, ui.WASH, null);
        paintButton(choice, second ? color2 : color);
        choice.setOnClickListener(v -> {
            LinearLayout panel = ui.column();
            panel.setPadding(ui.dp(18), ui.dp(12), ui.dp(18), 0);
            EditText hex = ui.editor("#RRGGBB", 1, 1, false);
            hex.setSingleLine();
            hex.setText(choice.getText());
            ui.add(panel, hex, 0);
            for (String line : new String[]{"130E2E 1A396A 207DA4 45C9C5 A0FBE3 E2EBFF",
                    "521539 A82F57 FF7955 FFBA60 FBE8AC FFFFFF", "000000 44454D 80799C 8756E1 D7A1FF FFCBC4"}) {
                LinearLayout swatches = ui.row();
                for (String value : line.split(" ")) {
                    String code = "#" + value;
                    Button swatch = ui.button("", ui.INK, Color.parseColor(code), b -> hex.setText(code));
                    swatch.setContentDescription(code);
                    ui.flex(swatches, swatch, swatches.getChildCount() == 0 ? 0 : 4);
                }
                ui.add(panel, swatches, 5);
            }
            AlertDialog dialog = new AlertDialog.Builder(ui).setTitle(second ? "辅色" : "主色")
                    .setView(panel).setPositiveButton("选用", null).setNegativeButton("取消", null).show();
            dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(b -> {
                String value = hex.getText().toString().trim();
                if (!value.matches("#?[a-fA-F0-9]{6}")) { hex.setError("请输入六位色值"); return; }
                int result = Color.parseColor(value.startsWith("#") ? value : "#" + value);
                if (second) color2 = result;
                else color = result;
                paintButton(choice, result);
                draw();
                dialog.dismiss();
            });
        });
        return choice;
    }

    private void paintButton(Button button, int color) {
        ui.surface(button, color, 10);
        button.setTextColor(Color.luminance(color) > .18 ? Color.BLACK : Color.WHITE);
        button.setText(String.format(Locale.ROOT, "#%06X", color & 0xffffff));
    }

    static LinearLayout slider(Page ui, String name, int min, int max, int initial, IntConsumer fn) {
        LinearLayout row = ui.row();
        TextView label = ui.text(name, 14, ui.INK, true);
        row.addView(label);
        TextView value = ui.text(Integer.toString(initial), 14, ui.CLAY, true);
        value.setGravity(android.view.Gravity.END);
        SeekBar bar = new SeekBar(ui);
        bar.setMin(min);
        bar.setMax(max);
        bar.setProgress(initial);
        bar.setContentDescription(name);
        bar.setThumbTintList(ColorStateList.valueOf(ui.CLAY));
        bar.setProgressTintList(ColorStateList.valueOf(ui.CLAY));
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar s, int n, boolean user) {
                value.setText(String.format(Locale.getDefault(), "%d", n));
                fn.accept(n);
            }
            @Override public void onStartTrackingTouch(SeekBar s) {}
            @Override public void onStopTrackingTouch(SeekBar s) {}
        });
        row.addView(bar, new LinearLayout.LayoutParams(0, ui.dp(44), 1f));
        row.addView(value, ui.dp(38), -2);
        return row;
    }
}
