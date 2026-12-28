package ime.eevee;

import android.content.Intent;
import android.graphics.Typeface;
import android.os.Bundle;
import android.text.InputFilter;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import java.io.IOException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import ime.eevee.TaskBook.Entry;
import ime.eevee.AiProfile.Turn;

/** Discussion never mutates an existing task. Saving a revision opens a separate, idle preview. */
public final class DiscussionActivity extends Page {
    private final ExecutorService network = Executors.newSingleThreadExecutor();
    private final List<Turn> turns = new ArrayList<>();
    private AiProfile service;
    private Entry original;
    private Future<?> pending;
    private int ticket;
    private LinearLayout replies;
    private EditText question;
    private TextView info, status;
    private Button send, revise, settings;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        original = Entry.decode(getIntent().getStringExtra("task"));
        if (original == null) { finish(); return; }
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        LinearLayout bar = header("任务讨论");
        TextView script = code(original.visual() ? EffectChanges.summary(original) : original.script);
        script.setVisibility(View.GONE);
        bar.addView(button("查看原版", CLAY, WASH, v -> {
            boolean show = script.getVisibility() == View.GONE;
            script.setVisibility(show ? View.VISIBLE : View.GONE);
            ((Button)v).setText(show ? "收起原版" : "查看原版");
        }));
        add(page, text(original.title, 18, INK, true), 18);
        add(page, script, 10);
        info = text("", 13, MUTED, false);
        add(page, info, 8);
        settings = button("设置 AI 能力", CLAY, SAND,
                v -> startActivity(new Intent(this, AiSettingsActivity.class)));
        add(page, settings, 10);
        replies = column();
        add(page, replies, 0);
        status = text("", 14, CLAY, true);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setVisibility(View.GONE);
        add(page, status, 12);
        question = editor("想了解什么，或想怎么修改？", 2, 5, false);
        question.setFilters(new InputFilter[]{new InputFilter.LengthFilter(2000)});
        if (state != null) question.setText(state.getString("draft", ""));
        LinearLayout prompts = row();
        if (original.visual()) {
            flex(prompts, button("解释原版", CLAY, WASH, v -> message(
                    TaskBook.HINTS[original.sample] + "。\n" + EffectChanges.summary(original))), 0);
            flex(prompts, button("慢一点", CLAY, WASH, v -> fill("慢一点")), 6);
            flex(prompts, button(EffectChanges.suggestion(original).substring(0, 3), CLAY, WASH,
                    v -> fill(EffectChanges.suggestion(original))), 6);
        } else {
            flex(prompts, button("解释原版", CLAY, WASH, v -> fill("请解释原版的输入、处理步骤和输出。")), 0);
            flex(prompts, button("怎么优化", CLAY, WASH, v -> fill("这段脚本有哪些可以改进的地方？")), 8);
        }
        add(page, prompts, 16);
        add(page, question, 10);
        LinearLayout actions = row();
        send = button("发送讨论", CLAY, SAND, v -> submit(false));
        revise = button("生成修改版", WHITE, CLAY, v -> submit(true));
        flex(actions, send, 0);
        flex(actions, revise, 8);
        add(page, actions, 12);
        add(page, text("另存不会改动原版，运行前仍需确认。", 13, MUTED, false), 12);
    }

    private TextView code(String body) {
        TextView view = text(body, 14, INK, false);
        view.setTypeface(Typeface.MONOSPACE);
        view.setTextIsSelectable(true);
        view.setBackground(round(WASH, 12));
        view.setPadding(dp(12), dp(10), dp(12), dp(10));
        return view;
    }

    private void fill(String value) {
        if (pending != null) return;
        question.setText(value);
        question.setSelection(question.length());
    }

    @Override protected void onResume() {
        super.onResume();
        if (original == null) return;
        AiProfile now = AiClient.current(this);
        if (service != null && !service.sameModel(now)) {
            reset();
            turns.clear();
            replies.removeAllViews();
            message("模型已切换，讨论记录已清空");
        }
        service = now;
        describe();
    }

    private void describe() {
        settings.setVisibility(service == null ? View.VISIBLE : View.GONE);
        send.setVisibility(service == null && original.visual() ? View.GONE : View.VISIBLE);
        info.setText(service == null ? (original.visual() ? "点选下方建议，离线生成修改版。"
                : "配置服务后可以讨论脚本、生成修改版。")
                : "将向 " + service.model + " 发送" + (original.visual() ? "特效参数" : "原版脚本")
                + "、本次问题和最近 " + Turn.recent(turns).size()
                + " 轮讨论。不附带输入文本或运行结果。");
    }

    private void message(String value) {
        status.setText(value);
        status.setVisibility(value.isEmpty() ? View.GONE : View.VISIBLE);
    }

    private void submit(boolean revision) {
        if (pending != null) { reset(); message("已停止等待"); return; }
        String draft = question.getText().toString().trim();
        if (service == null) {
            if (original.visual() && revision) {
                try {
                    Entry copy = EffectChanges.offline(original, draft);
                    message("");
                    question.setText("");
                    getSystemService(InputMethodManager.class).hideSoftInputFromWindow(question.getWindowToken(), 0);
                    display(draft, copy, null);
                } catch (IOException error) { message(error.getMessage()); }
            } else startActivity(new Intent(this, AiSettingsActivity.class));
            return;
        }
        List<Turn> prior = Turn.recent(turns);
        if (draft.isEmpty() && (!revision || prior.isEmpty())) {
            question.setError(revision ? "写下修改要求" : "写下你的问题");
            return;
        }
        String request = draft.isEmpty() ? "请按刚才讨论的建议修改脚本。" : draft;
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(question.getWindowToken(), 0);
        int current = ++ticket;
        AiProfile model = service;
        send.setText("停止");
        revise.setEnabled(false);
        question.setEnabled(false);
        message(revision ? "正在生成修改版…" : "正在思考…");
        pending = network.submit(() -> {
            try {
                Entry version;
                String reply;
                if (original.visual()) {
                    String answer = AiClient.discuss(getApplicationContext(), EffectChanges.prompt(original, request, revision), model, prior);
                    version = revision ? EffectChanges.parse(original, answer) : null;
                    reply = revision ? null : answer;
                } else {
                    version = revision ? TaskRequests.generate(getApplicationContext(), request, model, original, prior) : null;
                    reply = revision ? null : AiClient.discuss(getApplicationContext(),
                            TaskRequests.prompt(request, original, false), model, prior);
                }
                runOnUiThread(() -> {
                    if (ticket != current) return;
                    reset();
                    message("");
                    question.setText("");
                    display(request, version, reply);
                });
            } catch (IOException failure) {
                runOnUiThread(() -> {
                    if (ticket != current) return;
                    reset();
                    message(failure.getMessage());
                });
            }
        });
    }

    private void display(String request, Entry version, String reply) {
        TextView prompt = text(request, 15, CLAY, true);
        LinearLayout round = column();
        add(round, prompt, 0);
        if (version == null) {
            turns.add(new Turn(request, reply));
            if (turns.size() > 8) turns.remove(0);
            TextView answer = text(reply, 15, INK, false);
            answer.setTextIsSelectable(true);
            add(round, answer, 8);
        } else {
            if (version.visual()) {
                EffectView preview = new EffectView(this, version.sample);
                preview.setPaused(true);
                preview.setSpeed(version.speed);
                preview.setIntensity(version.intensity);
                preview.setWind(version.wind);
                LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, dp(144));
                lp.topMargin = dp(8);
                round.addView(preview, lp);
            }
            add(round, code(version.visual() ? EffectChanges.summary(version) : version.script), 8);
            add(round, button("另存新版 · " + version.kind, WHITE, CLAY, v -> save(version)), 10);
        }
        add(replies, round, 18);
        if (replies.getChildCount() > 8) replies.removeViewAt(0);
        describe();
        scroll.post(() -> scroll.smoothScrollTo(0, replies.getTop() + round.getTop()));
    }

    private void save(Entry version) {
        if (!TaskBook.save(this, true, version.stamp("已收藏"))) {
            Toast.makeText(this, "已收藏 24 个任务，请先移除一个", Toast.LENGTH_LONG).show();
            return;
        }
        startActivity(new Intent(this, TaskDetailActivity.class).putExtra("task", version.encode()));
        finish();
    }

    private void reset() {
        ticket++;
        if (pending != null) pending.cancel(true);
        pending = null;
        send.setText("发送讨论");
        revise.setEnabled(true);
        question.setEnabled(true);
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        if (question != null) out.putString("draft", question.getText().toString());
    }

    @Override protected void onDestroy() {
        ticket++;
        network.shutdownNow();
        super.onDestroy();
    }
}
