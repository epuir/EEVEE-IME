package ime.eevee;

import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.os.Build;
import android.os.Bundle;
import android.os.PersistableBundle;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

import ime.eevee.AiProfile.Turn;

/** Private, short-lived conversation. No text is saved in preferences or an activity state bundle. */
public final class ChatActivity extends Page {
    private static final int HISTORY_LIMIT = 8;

    private static final class Session {
        final List<Turn> history = new ArrayList<>();
        AiProfile profile;
        String draft = "";
        boolean include = true;
    }

    private Session session;
    private final List<TextView> markers = new ArrayList<>();
    private EditText composer;
    private CheckBox include;
    private LinearLayout entries;
    private TextView service, heading, status;
    private Button settings, send;
    private Thread request;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        session = (Session) getLastNonConfigurationInstance();
        if (session == null) session = new Session();
        LinearLayout bar = header("AI 对话");
        bar.addView(button("＋ 新建对话", WHITE, CLAY, v -> startFresh()));

        LinearLayout connection = row();
        ImageView mascot = new ImageView(this);
        mascot.setImageResource(skin.image);
        connection.addView(mascot, dp(42), dp(42));
        LinearLayout info = column();
        add(info, text("和" + skin.name + "聊聊", 16, INK, true), 0);
        service = text("", 13, MUTED, false);
        add(info, service, 2);
        flex(connection, info, 9);
        settings = button("AI 能力", CLAY, WASH, v -> configure());
        connection.addView(settings);
        add(page, connection, 18);

        composer = editor("输入问题，或粘贴要处理的文字…", 4, 8, false);
        composer.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        composer.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        composer.setText(session.draft);
        composer.setSelection(composer.length());
        add(page, composer, 14);
        LinearLayout actions = row();
        include = new CheckBox(this);
        include.setButtonTintList(ColorStateList.valueOf(CLAY));
        include.setTextColor(INK);
        include.setTextSize(13);
        include.setChecked(session.include);
        include.setOnCheckedChangeListener((box, value) -> updateMarkers());
        include.setMinHeight(dp(44));
        flex(actions, include, 0);
        send = button("发送", WHITE, CLAY, v -> sendOrCancel());
        send.setMinWidth(dp(94));
        actions.addView(send);
        add(page, actions, 8);
        status = text("", 14, CLAY, true);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setVisibility(View.GONE);
        add(page, status, 8);
        add(page, text("仅发送当前问题和勾选的问答。此页最多保留 8 轮，退出后清空。回复可复制，不会自动上屏。",
                13, MUTED, false), 10);
        heading = text("", 17, INK, true);
        add(page, heading, 22);
        entries = column();
        add(page, entries, 2);
        page.requestFocus();
    }

    @Override protected void onResume() {
        super.onResume();
        AiProfile active = AiClient.current(this);
        if (session.profile != null && !session.profile.sameModel(active)) {
            stopRequest();
            session.history.clear();
            message("模型配置已更改，已清空之前的问答。");
        }
        session.profile = active;
        String name = active == null ? "" : active.service == AiProfile.Service.CUSTOM
                ? java.net.URI.create(active.endpoint).getHost() : active.service.label;
        service.setText(active == null ? "请先设置模型和 API 密钥" : name + " · " + active.model);
        settings.setVisibility(active == null ? View.GONE : View.VISIBLE);
        renderHistory();
    }

    @Override public Object onRetainNonConfigurationInstance() {
        session.include = include.isChecked();
        session.draft = composer.getText().toString();
        return session;
    }

    @Override protected void onDestroy() {
        stopRequest();
        super.onDestroy();
    }

    private void configure() {
        startActivity(new Intent(this, AiSettingsActivity.class));
    }

    private void startFresh() {
        if (session.history.isEmpty() && composer.length() == 0) {
            focusInput();
            return;
        }
        new AlertDialog.Builder(this).setTitle("新建对话？")
                .setMessage("当前问答和草稿将清空。")
                .setNegativeButton("取消", null).setPositiveButton("新建", (d, which) -> {
                    stopRequest();
                    session.history.clear();
                    composer.setText("");
                    include.setChecked(true);
                    message("");
                    renderHistory();
                    focusInput();
                }).show();
    }

    private void focusInput() {
        composer.requestFocus();
        composer.setSelection(composer.length());
        getSystemService(InputMethodManager.class).showSoftInput(composer, InputMethodManager.SHOW_IMPLICIT);
    }

    private void renderHistory() {
        int count = session.history.size();
        include.setVisibility(count == 0 ? View.INVISIBLE : View.VISIBLE);
        include.setText(getString(R.string.include_turns, Turn.recent(session.history).size()));
        heading.setText(count == 0 ? "试着问问" : "最近问答  ·  " + count);
        entries.removeAllViews();
        markers.clear();
        if (count == 0) {
            suggestion("帮我写一条礼貌的改期消息");
            suggestion("把这句话翻译成自然的英文");
            suggestion("给周末徒步小队起三个名字");
        }
        for (int i = count - 1; i >= 0; i--) {
            Turn turn = session.history.get(i);
            LinearLayout card = column();
            card(card);
            card.setPadding(dp(14), dp(12), dp(14), dp(6));
            TextView question = text(turn.question, 15, INK, true);
            question.setTextIsSelectable(true);
            add(card, question, 0);
            TextView answer = text(turn.answer, 15, MUTED, false);
            answer.setTextIsSelectable(true);
            add(card, answer, 6);
            LinearLayout row = row();
            TextView marker = text("", 12, MUTED, false);
            markers.add(marker);
            flex(row, marker, 0);
            row.addView(button("复制回复", CLAY, WHITE, v -> copyReply(this, turn.answer)));
            add(card, row, 4);
            add(entries, card, 8);
        }
        updateMarkers();
        lock(request != null);
    }

    private void updateMarkers() {
        int count = include.isChecked() ? Turn.recent(session.history).size() : 0;
        for (int i = 0; i < markers.size(); i++) {
            TextView marker = markers.get(i);
            marker.setText(i < count ? "随下次问题发送" : "不附带此轮");
            marker.setTextColor(i < count ? CLAY : MUTED);
        }
    }

    private void suggestion(String question) {
        TextView view = text(question, 15, INK, false);
        card(view);
        view.setPadding(dp(14), dp(14), dp(14), dp(14));
        view.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 16), null);
        view.setOnClickListener(v -> {
            if (request != null) return;
            composer.append((composer.length() == 0 ? "" : "\n") + question);
            focusInput();
        });
        add(entries, view, 9);
    }

    private void sendOrCancel() {
        if (request != null) {
            stopRequest();
            lock(false);
            message("已停止等待，已发送的请求仍可能计费。");
            return;
        }
        AiProfile target = session.profile;
        if (target == null) {
            configure();
            return;
        }
        String question = composer.getText().toString().trim();
        if (question.isEmpty() || question.length() > 8000) {
            message("请输入 1 至 8000 字的问题。");
            return;
        }
        List<Turn> prior = include.isChecked() ? Turn.recent(session.history) : Collections.emptyList();
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(composer.getWindowToken(), 0);
        lock(true);
        message("正在等待回复…");
        request = new Thread(() -> {
            Thread ticket = Thread.currentThread();
            try {
                String answer = AiClient.ask(getApplicationContext(), question, target, prior);
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    session.history.add(new Turn(question, answer));
                    if (session.history.size() > HISTORY_LIMIT) session.history.remove(0);
                    composer.setText("");
                    message("");
                    renderHistory();
                    scroll.post(() -> scroll.smoothScrollTo(0, heading.getTop() - dp(10)));
                });
            } catch (IOException problem) {
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    lock(false);
                    message(problem.getMessage());
                });
            }
        }, "eevee-chat");
        request.start();
    }

    private void stopRequest() {
        if (request != null) request.interrupt();
        request = null;
    }

    private void lock(boolean busy) {
        composer.setEnabled(!busy);
        settings.setEnabled(!busy);
        include.setEnabled(!busy);
        send.setText(busy ? "停止" : session.profile == null ? "设置模型" : "发送");
    }

    private void message(String text) {
        status.setText(text);
        status.setVisibility(text.isEmpty() ? View.GONE : View.VISIBLE);
    }

    static void copyReply(Context context, String reply) {
        ClipData clip = ClipData.newPlainText("伊布回复", reply);
        PersistableBundle extras = new PersistableBundle();
        extras.putBoolean("android.content.extra.IS_SENSITIVE", true);
        clip.getDescription().setExtras(extras);
        context.getSystemService(ClipboardManager.class).setPrimaryClip(clip);
        if (Build.VERSION.SDK_INT < 33) Toast.makeText(context, "已复制回复", Toast.LENGTH_SHORT).show();
    }
}
