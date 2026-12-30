package ime.eevee;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.os.Bundle;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;

/** The switches take effect immediately. Naming and style edits have an explicit save action. */
public final class OwnerMemoryActivity extends Page {
    private OwnerMemory memory;
    private TextView welcome, summary;
    private Switch enabled, learn;
    private EditText nickname;
    private Button save, forget;
    private final Button[] tones = new Button[4], lengths = new Button[3];
    private int tone, detail;
    private boolean updating;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        memory = OwnerMemory.store(this);
        header("主人记忆");

        LinearLayout intro = section();
        intro.setBackground(round(WASH, 14));
        welcome = text("", 18, CLAY, true);
        summary = text("", 14, INK, false);
        add(intro, welcome, 0);
        add(intro, summary, 6);

        LinearLayout switches = section();
        enabled = toggle(switches, "启用主人记忆");
        learn = toggle(switches, "从 AI 指令中学习");
        add(switches, text("只统计成功回复的指令。反复要求「简短一点」或「语气活泼」后，伊布会在合适时参考。关闭学习会保留已有偏好。",
                13, MUTED, false), 3);

        LinearLayout style = section();
        add(style, text("伊布怎么称呼你", 16, INK, true), 0);
        nickname = editor("留空时叫你「主人」", 1, 1, false);
        nickname.setContentDescription("称呼，1 到 6 个汉字、字母或数字");
        nickname.setSingleLine(true);
        nickname.setImeOptions(EditorInfo.IME_ACTION_DONE | EditorInfo.IME_FLAG_NO_EXTRACT_UI
                | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        nickname.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        add(style, nickname, 8);
        choiceRow(style, "语气", tones, new String[]{"自动", "温柔", "活泼", "沉稳"});
        choiceRow(style, "篇幅", lengths, new String[]{"随内容调整", "简短", "详细"});
        add(style, text("本次指令优先，其次是固定偏好。选择自动语气时，伊布会先用温柔的口吻。", 13, MUTED, false), 9);
        save = button("保存偏好", ON_ACCENT, CLAY, v -> saveStyle());
        add(style, save, 12);

        LinearLayout data = section();
        add(data, text("本机资料", 16, INK, true), 0);
        add(data, text("称呼、设置和计数在本机加密保存。主人记忆不保存指令原文、回复、网页或截图。生成时只给 AI 附加适用的语气和篇幅偏好。",
                14, MUTED, false), 6);
        add(data, text("在 AI 指令中问「伊布，你记得我什么？」即可在本机查看。", 14, MUTED, false), 6);
        forget = button("忘记学习记录", CLAY, WASH, v -> confirm(false));
        add(data, forget, 12);
        add(data, button("清空并关闭", skin.warning, skin.blend(skin.warning, 10), v -> confirm(true)), 8);

        loadStyle();
        Object previous = getLastNonConfigurationInstance();
        if (previous instanceof Bundle draft) {
            nickname.setText(draft.getString("name"));
            choose(tones, draft.getInt("tone"));
            choose(lengths, draft.getInt("detail"));
        }
    }

    // Retain unsaved edits only in memory across rotation, outside the persisted instance state.
    @Override public Object onRetainNonConfigurationInstance() {
        Bundle draft = new Bundle();
        draft.putString("name", nickname.getText().toString());
        draft.putInt("tone", tone);
        draft.putInt("detail", detail);
        return draft;
    }

    @Override protected void onResume() {
        super.onResume();
        refresh();
    }

    private LinearLayout section() {
        LinearLayout box = column();
        card(box);
        box.setPadding(dp(14), dp(12), dp(14), dp(14));
        add(page, box, 12);
        return box;
    }

    private Switch toggle(LinearLayout parent, String title) {
        Switch item = new Switch(this);
        item.setText(title);
        item.setTextSize(16);
        item.setTextColor(INK);
        item.setShowText(false);
        item.setMinHeight(dp(46));
        int[][] states = {{android.R.attr.state_checked}, {}};
        item.setThumbTintList(new ColorStateList(states, new int[]{CLAY, CARD}));
        item.setTrackTintList(new ColorStateList(states, new int[]{SELECTED, BORDER}));
        item.setOnCheckedChangeListener((v, checked) -> {
            if (updating) return;
            OwnerMemory.Snapshot current = memory.view();
            try {
                memory.configure(enabled.isChecked(), learn.isChecked(), current.nickname, current.tone, current.detail);
            } catch (IOException failure) {
                notice(failure.getMessage());
            }
            refresh();
        });
        add(parent, item, 0);
        return item;
    }

    private void choiceRow(LinearLayout parent, String heading, Button[] choices, String[] labels) {
        add(parent, text(heading, 15, INK, true), 12);
        LinearLayout strip = row();
        for (int i = 0; i < labels.length; i++) {
            final int index = i;
            Button choice = button(labels[i], INK, WASH, v -> choose(choices, index));
            choice.setPadding(dp(2), dp(6), dp(2), dp(6));
            choice.setContentDescription(heading + "，" + labels[i]);
            choices[i] = choice;
            flex(strip, choice, i == 0 ? 0 : 5);
        }
        add(parent, strip, 6);
    }

    private void choose(Button[] choices, int index) {
        if (choices == tones) tone = index;
        else detail = index;
        for (int i = 0; i < choices.length; i++) {
            Button choice = choices[i];
            choice.setSelected(i == index);
            choice.setTextColor(i == index ? ON_ACCENT : CLAY);
            surface(choice, i == index ? CLAY : WASH, 10);
        }
    }

    private void loadStyle() {
        OwnerMemory.Snapshot current = memory.view();
        nickname.setText(current.nickname);
        nickname.setError(null);
        choose(tones, current.tone);
        choose(lengths, current.detail);
    }

    private void refresh() {
        OwnerMemory.Snapshot current = memory.view();
        boolean available = current.problem.isEmpty();
        updating = true;
        enabled.setChecked(current.enabled);
        learn.setChecked(current.learn);
        updating = false;
        enabled.setEnabled(available);
        learn.setEnabled(current.enabled);
        learn.setAlpha(current.enabled ? 1f : 0.55f);
        save.setEnabled(available);
        forget.setEnabled(current.count > 0);
        forget.setAlpha(current.count > 0 ? 1f : 0.55f);
        welcome.setText(current.enabled ? current.greeting : available ? "主人记忆已关闭" : "主人记忆已暂停");
        summary.setText(!available ? current.problem : current.enabled ? current.summary
                : "开启后，伊布会使用你设定的称呼和表达偏好。");
    }

    private void saveStyle() {
        try {
            memory.configure(enabled.isChecked(), learn.isChecked(), nickname.getText().toString(), tone, detail);
            loadStyle();
            refresh();
            notice(enabled.isChecked() ? "偏好已保存" : "偏好已保存，开启主人记忆后生效");
        } catch (IllegalArgumentException invalid) {
            nickname.requestFocus();
            nickname.setError(invalid.getMessage());
        } catch (IOException failure) {
            notice(failure.getMessage());
        }
    }

    private void confirm(boolean clear) {
        String title = clear ? "清空并关闭主人记忆？" : "忘记学习记录？";
        String message = clear ? "将删除称呼、手动偏好和学习记录，关闭主人记忆。此操作无法撤销。"
                : "将清除学习计数和自动学到的偏好，保留手动设置的称呼、语气和篇幅。";
        new AlertDialog.Builder(this).setTitle(title).setMessage(message).setNegativeButton("取消", null)
                .setPositiveButton(clear ? "清空并关闭" : "忘记", (d, i) -> {
                    try {
                        if (clear) {
                            memory.clear();
                            loadStyle();
                        } else memory.forgetLearned();
                        notice(clear ? "已清空并关闭主人记忆" : "已忘记学习记录");
                    } catch (IOException failure) {
                        notice(failure.getMessage());
                    }
                    refresh();
                }).show();
    }

    private void notice(String text) { Toast.makeText(this, text, Toast.LENGTH_SHORT).show(); }
}
