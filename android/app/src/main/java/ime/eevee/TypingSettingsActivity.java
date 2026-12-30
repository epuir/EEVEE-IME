package ime.eevee;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

import java.util.function.Consumer;
import java.util.function.IntConsumer;

public final class TypingSettingsActivity extends Page {
    private TypingPrefs options;
    private TypingMemory memory;
    private TextView saved;
    private final Runnable update = this::updateCount;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("打字与手感");
        options = TypingPrefs.get(this);
        memory = TypingMemory.get(this);

        EditText trial = editor("试试打 wuyu，或上滑字母键", 1, 3, false);
        trial.setInputType(trial.getInputType() & ~InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        trial.setId(R.id.keyboard_trial);
        add(page, trial, 16);

        LinearLayout smart = section("拼音与联想");
        toggle(smart, "邻键纠错", "打偏时提示相邻按键可能对应的词。", options.correction(),
                on -> options.set("correction", on));
        toggle(smart, "上屏联想", "选词后接着提示下一词，可连续点选。", options.prediction(),
                on -> options.set("prediction", on));
        toggle(smart, "个人词库", "记住常选词和连续选出的短语。关闭后保留记录，暂停学习和使用。", memory.enabled(),
                enabled -> { memory.setEnabled(enabled); options.refresh(); });
        LinearLayout manage = item(smart);
        saved = text("", 13, MUTED, false);
        flex(manage, saved, 0);
        Button clear = button("清空词库", CLAY, WASH, v -> new AlertDialog.Builder(this)
                .setTitle("清空个人词库？")
                .setMessage("这将删除本机学到的词、词频和联想记录。内置词库与 AI 主人记忆会保留。")
                .setNegativeButton("取消", null)
                .setPositiveButton("清空", (dialog, which) -> { memory.clear(); options.refresh(); }).show());
        manage.addView(clear);
        add(page, text("长按候选词可移除个人记忆。仅在本机学习，密码框和隐私输入框除外。", 12, MUTED, false), 8);

        LinearLayout keys = section("按键反馈");
        choice(keys, "按键振动", new String[]{"关闭", "跟随系统", "轻", "中", "强"},
                options.haptics(), i -> options.set("haptics", i));
        volume(keys);
        toggle(keys, "按键气泡", "按下字母时放大预览。", options.bubbles(),
                on -> options.set("bubbles", on));
        toggle(keys, "滑动手势", "字母上滑输入数字或符号，空格左右滑动移动光标。", options.gestures(),
                on -> options.set("gestures", on));

        LinearLayout timing = section("长按与连删");
        int[] hold = {300, 420, 550, 700};
        int[] repeat = {40, 65, 90, 120};
        choice(timing, "长按等待", labels(hold), index(hold, options.holdMillis()),
                i -> options.set("hold", hold[i]));
        choice(timing, "连续退格间隔", labels(repeat), index(repeat, options.repeatMillis()),
                i -> options.set("repeat", repeat[i]));
        add(page, text("间隔越短，连续删除越快。可在页首输入框试打。", 12, MUTED, false), 8);
    }

    private LinearLayout section(String title) {
        add(page, text(title, 17, INK, true), 19);
        LinearLayout group = column();
        panel(group);
        add(page, group, 9);
        return group;
    }

    private LinearLayout item(LinearLayout group) {
        if (group.getChildCount() > 0) divider(group, 16);
        LinearLayout line = row();
        line.setPadding(dp(16), dp(11), dp(13), dp(11));
        line.setMinimumHeight(dp(52));
        add(group, line, 0);
        return line;
    }

    private void toggle(LinearLayout group, String name, String detail, boolean enabled, Consumer<Boolean> write) {
        LinearLayout line = item(group);
        LinearLayout labels = column();
        add(labels, text(name, 15, INK, true), 0);
        add(labels, text(detail, 12, MUTED, false), 3);
        flex(line, labels, 0);
        Switch control = new Switch(this);
        control.setPadding(dp(10), 0, 0, 0);
        control.setContentDescription(name);
        control.setChecked(enabled);
        int[][] states = {{android.R.attr.state_checked}, {}};
        control.setThumbTintList(new ColorStateList(states, new int[]{CLAY, MUTED}));
        control.setTrackTintList(new ColorStateList(states, new int[]{skin.blend(CLAY, 35), skin.line}));
        control.setOnCheckedChangeListener((button, checked) -> write.accept(checked));
        line.addView(control);
        line.setOnClickListener(v -> control.toggle());
    }

    private void choice(LinearLayout group, String name, String[] labels, int selected, IntConsumer write) {
        LinearLayout line = item(group);
        flex(line, text(name, 15, INK, true), 0);
        TextView label = text(getString(R.string.typing_choice, labels[selected]), 14, CLAY, true);
        label.setGravity(Gravity.END);
        line.addView(label);
        int[] current = {selected};
        line.setOnClickListener(v -> new AlertDialog.Builder(this).setTitle(name)
                .setSingleChoiceItems(labels, current[0], (dialog, index) -> {
                    write.accept(index);
                    current[0] = index;
                    label.setText(getString(R.string.typing_choice, labels[index]));
                    dialog.dismiss();
                }).setNegativeButton("取消", null).show());
    }

    private void volume(LinearLayout group) {
        LinearLayout line = item(group);
        line.addView(text("按键音", 15, INK, true));
        SeekBar bar = new SeekBar(this);
        bar.setContentDescription("按键音量");
        bar.setMax(100);
        bar.setProgress(options.sound());
        bar.setProgressTintList(ColorStateList.valueOf(CLAY));
        bar.setThumbTintList(ColorStateList.valueOf(CLAY));
        flex(line, bar, 6);
        TextView label = text(volumeName(bar.getProgress()), 13, CLAY, true);
        label.setGravity(Gravity.END);
        line.addView(label, dp(48), -2);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seek, int value, boolean user) {
                label.setText(volumeName(value));
                if (user) options.set("sound", value);
            }
            @Override public void onStartTrackingTouch(SeekBar seek) {}
            @Override public void onStopTrackingTouch(SeekBar seek) {}
        });
    }

    private static String volumeName(int volume) { return volume == 0 ? "关闭" : volume + "%"; }

    private static int index(int[] values, int value) {
        for (int i = 0; i < values.length; i++) if (values[i] == value) return i;
        return 1;
    }

    private static String[] labels(int[] values) {
        String[] labels = new String[values.length];
        for (int i = 0; i < values.length; i++) labels[i] = values[i] + " 毫秒";
        return labels;
    }

    private void updateCount() {
        saved.setText(getString(R.string.typing_learned, memory.count()));
    }

    @Override protected void onResume() {
        super.onResume();
        memory.watch(update);
        updateCount();
    }

    @Override protected void onPause() {
        memory.unwatch(update);
        super.onPause();
    }
}
