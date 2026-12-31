package ime.eevee;

import android.content.Intent;
import android.graphics.Typeface;
import android.os.Bundle;
import android.text.InputFilter;
import android.view.View;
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
    static Intent open(android.content.Context c, Entry task) {
        return ProgramTransfer.put(c, new Intent(c, DiscussionActivity.class), "task", task.encode());
    }

    private static final int REVISE = 31;
    private final ExecutorService network = Executors.newSingleThreadExecutor();
    private final List<Turn> turns = new ArrayList<>();
    private AiProfile service;
    private Entry original;
    private Entry latestDesign;
    private String lastEdit;
    private Future<?> pending;
    private int ticket;
    private LinearLayout replies;
    private EditText question;
    private TextView info, status;
    private Button send, revise, settings;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        original = Entry.decode(ProgramTransfer.get(this, getIntent(), "task"));
        if (original == null) { finish(); return; }
        setup();
        LinearLayout bar = header("任务讨论");
        TextView script = code(original.visual() ? EffectChanges.summary(original)
                + (original.creative != null ? "\n\n" + original.creative.format()
                : original.program != null ? "\n\n" + original.program.source : "") : original.script);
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
        question = editor("想了解什么？也可以把草稿带到终端修改。", 2, 5, false);
        privacy.watch(question);
        question.setFilters(new InputFilter[]{new InputFilter.LengthFilter(ChatActivity.MAX_QUESTION)});
        if (state != null) question.setText(state.getString("draft", ""));
        else if (getIntent().hasExtra(WorkPerformance.OPTIMIZE))
            question.setText(getIntent().getStringExtra(WorkPerformance.OPTIMIZE));
        else if (original.creative != null && getIntent().hasExtra("drawError")) {
            question.setText(getString(R.string.creative_repair, getIntent().getStringExtra("drawError")));
        }
        LinearLayout prompts = row();
        if (original.visual()) {
            flex(prompts, button("解释原版", CLAY, WASH, v -> message(
                    original.hint() + "。\n" + EffectChanges.summary(original))), 0);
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
        send = button("发送讨论", CLAY, SAND, v -> discuss());
        revise = button("到终端修改", ON_ACCENT, CLAY, v -> revise());
        flex(actions, send, 0);
        flex(actions, revise, 8);
        add(page, actions, 12);
        add(page, text(original.creative != null ? "修改后可先预览，另存不会改动原版。"
                : "另存不会改动原版，运行前仍需确认。", 13, MUTED, false), 12);
        service = AiClient.current(this);
        Bundle history = state == null ? null : state.getBundle("history");
        if (history != null && TaskRevision.scope(service).equals(history.getString("scope"))) {
            for (Turn turn : TaskRevision.recent(this, history)) display(turn.question, null, turn.answer);
            Entry version = Entry.decode(ProgramTransfer.get(this, history, "version"));
            if (version != null) display(history.getString("request", ""), version, null);
        }
    }

    private TextView code(String body) {
        TextView view = text(body, 14, INK, false);
        privacy.watch(view);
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
            latestDesign = null;
            replies.removeAllViews();
            message("模型已切换，讨论记录已清空");
        }
        service = now;
        describe();
    }

    private void describe() {
        settings.setVisibility(service == null ? View.VISIBLE : View.GONE);
        send.setVisibility(service == null && original.visual() ? View.GONE : View.VISIBLE);
        Entry base = latestDesign == null ? original : latestDesign;
        String material = (latestDesign != null ? "最近一版" : "原版")
                + (base.creative != null ? "特效源码" : base.program != null ? "特效设计"
                : base.visual() ? "特效参数" : "脚本");
        info.setText(service == null ? (original.visual() ? "点选下方建议，到终端离线调整参数。"
                : "配置服务后可以讨论脚本，或到终端修改。")
                : "将向 " + service.model + " 发送" + material
                + (original.visual() ? "、绘图能力摘要（不含感应读数）" : "")
                + "、本次问题和最近 " + Turn.recent(this, turns).size()
                + " 轮讨论。不附带输入文本或运行结果。");
    }

    private void message(String value) {
        status.setText(value);
        status.setVisibility(value.isEmpty() ? View.GONE : View.VISIBLE);
    }

    @SuppressWarnings("deprecation")
    private void revise() {
        if (pending != null) return;
        String draft = question.getText().toString().trim();
        if (draft.isEmpty() && !turns.isEmpty()) draft = "请按刚才讨论的建议生成修改版。";
        String base = (latestDesign == null ? original : latestDesign).encode();
        Bundle context = TaskRevision.history(this, service, turns);
        ProgramTransfer.put(this, context, "base", base);
        startActivityForResult(TerminalCompose.open(this, draft).putExtra("revision", context), REVISE);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code != REVISE || result != RESULT_OK || data == null) return;
        AiProfile now = AiClient.current(this);
        if (!TaskRevision.scope(now).equals(data.getStringExtra("scope"))) {
            message("AI 服务已切换，请重新发起修改。");
            return;
        }
        Entry version = Entry.decode(ProgramTransfer.take(this, data, "version"));
        String request = data.getStringExtra("request");
        if (version == null || version.visual() != original.visual() || request == null) {
            message("修改版无法读取，原版已保留。");
            return;
        }
        service = now;
        message("");
        question.setText("");
        display(request, version, null);
    }

    private void discuss() {
        if (pending != null) { reset(); message("已停止等待"); return; }
        if (service == null) {
            startActivity(new Intent(this, AiSettingsActivity.class));
            return;
        }
        String request = question.getText().toString().trim();
        if (request.isEmpty()) { question.setError("写下你的问题"); return; }
        Entry base = latestDesign == null ? original : latestDesign;
        List<Turn> prior = Turn.recent(this, turns);
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(question.getWindowToken(), 0);
        int current = ++ticket;
        AiProfile model = service;
        send.setText("停止");
        revise.setEnabled(false);
        question.setEnabled(false);
        message("正在思考…");
        pending = network.submit(() -> {
            try {
                String prompt = base.visual() ? EffectChanges.prompt(base, request, false,
                        VisualCapabilities.capture(getApplicationContext(), request, base.creative))
                        : TaskRequests.prompt(request, base, false);
                String reply = AiClient.discuss(getApplicationContext(), prompt, model, prior);
                runOnUiThread(() -> {
                    if (ticket != current) return;
                    reset();
                    message("");
                    question.setText("");
                    display(request, null, reply);
                });
            } catch (IOException | RuntimeException failure) {
                runOnUiThread(() -> {
                    if (ticket != current) return;
                    reset();
                    message(failure instanceof IOException ? failure.getMessage() : "暂时无法讨论，请稍后再试。");
                });
            }
        });
    }

    private void display(String request, Entry version, String reply) {
        TextView prompt = text(request, 15, CLAY, true);
        privacy.watch(prompt);
        LinearLayout round = column();
        add(round, prompt, 0);
        if (version == null) {
            turns.add(new Turn(request, reply));
            if (turns.size() > ChatActivity.HISTORY_LIMIT) turns.remove(0);
            TextView answer = text(reply, 15, INK, false);
            privacy.watch(answer);
            answer.setTextIsSelectable(true);
            add(round, answer, 8);
        } else {
            latestDesign = version;
            lastEdit = request;
            if (version.creative != null) {
                add(round, button("预览新版", CLAY, WASH, v -> startActivity(TaskDetailActivity.preview(this, version.encode()))), 8);
            } else if (version.nativeVisual()) {
                EffectView preview = new EffectView(this, version, false, false);
                preview.setPaused(true);
                preview.setSpeed(version.speed);
                preview.setIntensity(version.intensity);
                preview.setWind(version.wind);
                LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, dp(144));
                lp.topMargin = dp(8);
                round.addView(preview, lp);
            }
            add(round, code(version.visual() ? EffectChanges.summary(version) : version.script), 8);
            add(round, button("另存新版 · " + version.kind, ON_ACCENT, CLAY, v -> save(version)), 10);
        }
        add(replies, round, 18);
        if (replies.getChildCount() > ChatActivity.HISTORY_LIMIT) replies.removeViewAt(0);
        describe();
        scroll.post(() -> scroll.smoothScrollTo(0, replies.getTop() + round.getTop()));
    }

    private void save(Entry version) {
        if (!TaskBook.save(this, true, version.stamp("已收藏"))) {
            Toast.makeText(this, "已收藏 24 个任务，请先移除一个", Toast.LENGTH_LONG).show();
            return;
        }
        startActivity(TaskDetailActivity.preview(this, version.encode()));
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
        if (question == null) return;
        out.putString("draft", question.getText().toString());
        String version = latestDesign == null ? "" : latestDesign.encode();
        Bundle history = TaskRevision.history(this, service, turns);
        if (latestDesign != null) {
            ProgramTransfer.put(this, history, "version", version);
            history.putString("request", lastEdit);
        }
        out.putBundle("history", history);
    }

    @Override protected void onDestroy() {
        ticket++;
        network.shutdownNow();
        if (isFinishing()) ProgramTransfer.forget(this, getIntent(), "task");
        super.onDestroy();
    }
}
