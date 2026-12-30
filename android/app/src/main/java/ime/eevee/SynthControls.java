package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.SharedPreferences;
import android.graphics.Typeface;
import android.widget.CompoundButton;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

import java.util.LinkedHashMap;
import java.util.Map;

final class SynthControls {
    private final Activity ui;
    private final SharedPreferences settings;
    private final LinearLayout body;
    private final int gap;

    static void show(Activity ui, String source) {
        new SynthControls(ui).open(source);
    }

    private SynthControls(Activity ui) {
        this.ui = ui;
        settings = SynthBus.prefs(ui);
        body = new LinearLayout(ui);
        body.setOrientation(LinearLayout.VERTICAL);
        gap = (int)(8 * ui.getResources().getDisplayMetrics().density + .5f);
        body.setPadding(gap*3, gap, gap*3, gap);
    }

    private TextView text(String line, boolean bold) {
        TextView label = new TextView(ui);
        label.setTextSize(bold ? 16 : 14);
        if (bold) label.setTypeface(Typeface.DEFAULT_BOLD);
        else label.setAlpha(.78f);
        label.setText(line);
        label.setPadding(0, gap, 0, gap);
        body.addView(label, -1, -2);
        return label;
    }

    private void toggle(String name, boolean value, CompoundButton.OnCheckedChangeListener action) {
        Switch button = new Switch(ui);
        button.setText(name);
        button.setTextSize(16);
        button.setSwitchPadding(gap);
        button.setMinHeight(gap*6);
        button.setFilterTouchesWhenObscured(true);
        button.setChecked(value);
        button.setOnCheckedChangeListener(action);
        body.addView(button, -1, -2);
    }

    private void open(String source) {
        ScrollView scroll = new ScrollView(ui);
        scroll.addView(body);
        AlertDialog.Builder dialog = new AlertDialog.Builder(ui)
                .setTitle(source == null ? "终端声音" : "合成声音")
                .setView(scroll).setPositiveButton("完成", null);
        if (source != null) {
            String key = SynthBus.key(source);
            String title = SynthBus.title(source);
            toggle("允许「" + title + "」发声", settings.contains(key),
                    (v,checked) -> SynthBus.allow(ui, key, title, checked));
            text("在手机上实时合成，无需录音。记住这份源码的选择，修改后需重新开启。", false);
        }
        toggle("全部合成声音静音", settings.getBoolean("muted", false), (v,checked) -> {
            settings.edit().putBoolean("muted",checked).apply();
            SynthBus.update(ui);
        });
        int level = settings.getInt("level", SynthBus.DEFAULT_LEVEL);
        TextView volumeLabel = text(ui.getString(R.string.synth_level, level), true);
        SeekBar volume = new SeekBar(ui);
        volume.setMax(100);
        volume.setProgress(level);
        volume.setContentDescription("合成总音量");
        volume.setFilterTouchesWhenObscured(true);
        volume.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar bar, int progress, boolean user) {
                if (!user) return;
                volumeLabel.setText(ui.getString(R.string.synth_level, progress));
                settings.edit().putInt("level",progress).apply();
                SynthBus.update(ui);
            }
            @Override public void onStartTrackingTouch(SeekBar bar) { }
            @Override public void onStopTrackingTouch(SeekBar bar) { }
        });
        body.addView(volume, -1, gap*6);
        if (source == null) {
            Map<String,String> works = new LinkedHashMap<>();
            for (DesktopTask home : DesktopTask.all(ui)) include(works, home.source, CodeBook.title(home.source));
            TaskBook.Entry effect = TaskSession.effect;
            if (effect != null && effect.creative != null) include(works, effect.creative.source, effect.title);
            for (ProgramWindows job : MiniService.programs()) include(works, CodeBook.load(ui,job.id), job.title);
            String floating = CodeBook.floatingSource(ui, MiniService.active(false));
            if (floating != null) include(works, floating, CodeBook.title(floating));
            for (Map.Entry<String,?> entry : settings.getAll().entrySet()) {
                if (entry.getKey().startsWith(SynthBus.PREFIX) && entry.getValue() instanceof String)
                    works.putIfAbsent(entry.getKey(), (String)entry.getValue());
            }
            text("作品发声权限", true);
            text(works.isEmpty() ? "在作品里点「声音」开启，之后可在这里单独关闭。"
                    : "显示当前任务及已授权的源码。暂停或停止任务也会停止声音。", false);
            java.util.HashSet<String> seen = new java.util.HashSet<>();
            for (Map.Entry<String,String> item : works.entrySet()) {
                String label = item.getValue();
                if (!seen.add(label)) {
                    int start = SynthBus.PREFIX.length();
                    label += " · " + item.getKey().substring(start, start + 5);
                }
                toggle(label, settings.contains(item.getKey()), (v,checked) ->
                        SynthBus.allow(ui, item.getKey(), item.getValue(), checked));
            }
            if (ui instanceof Page) {
                dialog.setNeutralButton("试用合成器", (d,w) -> CodeStudioActivity.compose((Page)ui, "", SynthBus.EXAMPLE));
                dialog.setNegativeButton("去终端", (d,w) -> ui.startActivity(TerminalCompose.open(ui, "合成声音，")));
            }
        }
        if (SynthOutput.unavailable()) text("当前音频输出不可用，请稍后重试。", false);
        dialog.show();
    }

    private static void include(Map<String,String> works, String source, String title) {
        if (SynthBus.uses(source)) works.put(SynthBus.key(source), title);
    }
}
