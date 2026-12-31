package ime.eevee;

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
    static final int MAX_QUESTION = 24_000;
    static final int HISTORY_LIMIT = 32;
    private static final int VISIBLE_CHARS = 480_000;

    private static final class Session {
        final List<Turn> history = new ArrayList<>();
        AiProfile profile;
        String draft = "";
        boolean include = true, search, readReplies;
    }

    private Session session;
    private final List<TextView> markers = new ArrayList<>();
    private EditText composer;
    private CheckBox include, online, narrate;
    private LinearLayout entries;
    private TextView service, heading, status;
    private Button settings, send;
    private Thread request;
    private SpeechEngine.Session reader;
    private int readingId;
    private Button speaking, newest;
    private boolean visible;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        session = (Session) getLastNonConfigurationInstance();
        if (session == null) session = new Session();
        reader = new SpeechEngine.Session(this, event -> {
            if (event.optInt("id") != readingId || !visible) return;
            switch (event.optString("state")) {
                case "finished", "stopped", "error" -> {
                    resetReader();
                    if ("error".equals(event.optString("state")))
                        Toast.makeText(this, event.optString("error"), Toast.LENGTH_SHORT).show();
                }
            }
        });
        LinearLayout bar = header("AI 对话");
        bar.addView(button("＋ 新建对话", ON_ACCENT, CLAY, v -> startFresh()));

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
        privacy.watch(composer);
        composer.setId(R.id.chat_composer);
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
        online = new CheckBox(this);
        online.setText("联网");
        online.setTextColor(INK);
        online.setTextSize(13);
        online.setButtonTintList(ColorStateList.valueOf(CLAY));
        online.setOnCheckedChangeListener((box, checked) -> {
            if (checked) include.setChecked(false);
            include.setEnabled(!checked);
            send.setText(checked ? "联网问答" : session.profile == null ? "设置模型" : "发送");
        });
        actions.addView(online);
        send = button("发送", ON_ACCENT, CLAY, v -> sendOrCancel());
        online.setChecked(session.search);
        send.setMinWidth(dp(94));
        actions.addView(send);
        add(page, actions, 8);
        narrate = new CheckBox(this);
        narrate.setText("本次对话自动朗读新回复 · 本机合成");
        narrate.setTextSize(13);
        narrate.setTextColor(MUTED);
        narrate.setButtonTintList(ColorStateList.valueOf(CLAY));
        narrate.setChecked(session.readReplies);
        narrate.setFilterTouchesWhenObscured(true);
        narrate.setOnCheckedChangeListener((box, checked) -> {
            session.readReplies = checked;
            if (!checked) stopReading();
        });
        add(page, narrate, 4);
        status = text("", 14, CLAY, true);
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setVisibility(View.GONE);
        add(page, status, 8);
        add(page, text("联网只搜索当前问题。想用最近网页，可说「推荐刚才看的网页」。本页最多保留 32 轮，长回答会减少保留轮数。退出后清空。",
                13, MUTED, false), 10);
        heading = text("", 17, INK, true);
        add(page, heading, 22);
        entries = column();
        add(page, entries, 2);
        page.requestFocus();
    }

    @Override protected void onResume() {
        super.onResume();
        visible = true;
        AiProfile active = AiClient.current(this);
        if (session.profile != null && !session.profile.sameModel(active)) {
            stopRequest();
            session.history.clear();
            narrate.setChecked(false);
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
        session.search = online.isChecked();
        session.draft = composer.getText().toString();
        return session;
    }

    @Override protected void onPause() {
        visible = false;
        stopReading();
        super.onPause();
    }

    private void resetReader() {
        if (speaking != null) speaking.setText("朗读");
        speaking = null;
        readingId = 0;
    }

    private void stopReading() {
        reader.stop();
        resetReader();
    }

    private void read(Button key, String answer) {
        boolean stop = key == speaking;
        stopReading();
        if (stop || key == null || !visible) return;
        try {
            SpeechSpec line = new SpeechSpec(answer, new org.json.JSONObject(), false);
            readingId = reader.speak(line).optInt("id");
            speaking = key;
            key.setText("停止");
        } catch (IOException problem) {
            Toast.makeText(this, problem.getMessage(), Toast.LENGTH_SHORT).show();
        }
    }

    @Override protected void onDestroy() {
        reader.close();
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
        new Prompt.Builder(this).setTitle("新建对话？")
                .setMessage("当前问答和草稿将清空。")
                .setNegativeButton("取消", null).setPositiveButton("新建", (d, which) -> {
                    stopRequest();
                    session.history.clear();
                    composer.setText("");
                    online.setChecked(false);
                    narrate.setChecked(false);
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
        stopReading();
        newest = null;
        int count = session.history.size();
        include.setVisibility(count == 0 ? View.INVISIBLE : View.VISIBLE);
        include.setText(getString(R.string.include_turns, Turn.recent(this, session.history).size()));
        heading.setText(count == 0 ? "试着问问" : "最近问答  ·  " + count);
        entries.removeAllViews();
        markers.clear();
        if (count == 0) {
            suggestion("帮我写一条礼貌的改期消息");
            suggestion("把这句话翻译成自然的英文");
            suggestion("给周末徒步小队起三个名字");
            suggestion("伊布，你记得我什么？");
        }
        for (int i = count - 1; i >= 0; i--) {
            Turn turn = session.history.get(i);
            LinearLayout card = column();
            card(card);
            card.setPadding(dp(14), dp(12), dp(14), dp(6));
            TextView question = text(turn.question, 15, INK, true);
            privacy.watch(question);
            question.setTextIsSelectable(true);
            add(card, question, 0);
            if (!turn.summary.isEmpty()) {
                TextView detail = text(turn.summary, 14, MUTED, false);
                privacy.watch(detail);
                detail.setVisibility(View.GONE);
                add(card, button("展开思考摘要", CLAY, WASH, v -> {
                    boolean show = detail.getVisibility() == View.GONE;
                    detail.setVisibility(show ? View.VISIBLE : View.GONE);
                    ((Button) v).setText(show ? "收起思考摘要" : "展开思考摘要");
                }), 8);
                add(card, detail, 6);
            }
            TextView answer = text(turn.answer, 15, MUTED, false);
            privacy.watch(answer);
            answer.setTextIsSelectable(true);
            add(card, answer, 6);
            LinearLayout row = row();
            TextView marker = text("", 12, MUTED, false);
            markers.add(marker);
            flex(row, marker, 0);
            Button listen = button("朗读", CLAY, WASH, v -> read((Button) v, turn.answer));
            listen.setFilterTouchesWhenObscured(true);
            if (newest == null) newest = listen;
            row.addView(listen);
            row.addView(button("复制回复", CLAY, CARD, v -> copyReply(this, turn.answer)));
            add(card, row, 4);
            add(entries, card, 8);
        }
        updateMarkers();
        lock(request != null);
    }

    private void updateMarkers() {
        int count = include.isChecked() ? Turn.recent(this, session.history).size() : 0;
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
            if (OwnerMemory.isQuery(question)) {
                showOwnerMemory();
                return;
            }
            composer.append((composer.length() == 0 ? "" : "\n") + question);
            focusInput();
        });
        add(entries, view, 9);
    }

    private void showOwnerMemory() {
        new Prompt.Builder(this).setTitle("主人记忆 · 仅本机查看")
                .setMessage(OwnerMemory.describe(this))
                .setPositiveButton("管理偏好", (d, w) -> startActivity(new Intent(this, OwnerMemoryActivity.class)))
                .setNegativeButton("关闭", null).show();
    }

    private void sendOrCancel() {
        if (request != null) {
            stopRequest();
            lock(false);
            message("已停止等待，已发送的请求仍可能计费。");
            return;
        }
        AiProfile target = session.profile;
        String question = composer.getText().toString().trim();
        if (target == null && question.isEmpty()) { configure(); return; }
        if (question.isEmpty() || question.length() > MAX_QUESTION) {
            message("请输入 1 至 " + MAX_QUESTION + " 字的问题。");
            return;
        }
        if (OwnerMemory.isQuery(question)) {
            composer.setText("");
            showOwnerMemory();
            return;
        }
        if (WebTools.mentionsPage(question)) {
            recent(question, target);
            return;
        }
        if (online.isChecked() || WebTools.wantsSearch(question)) {
            if (WebTools.needsCity(question)) {
                message("请补充城市，例如「杭州明天天气怎么样」。伊布不会读取定位。");
                focusInput();
                return;
            }
            if (question.length() > 240 || WebTools.noSearch(question) || question.contains("://")) {
                message("请用 240 字以内的公开搜索词，或取消联网。网址可在网页中心读取。");
                return;
            }
            if (WebSearch.browser(this)) {
                new Prompt.Builder(this).setTitle("打开必应搜索？")
                        .setMessage("当前服务需要手动选来源。只将本次问题发送给必应，进入目标页面后点「取网址」带回网页中心。")
                        .setPositiveButton("打开搜索", (d, w) -> startActivity(WebActivity.browserSearch(this, question)))
                        .setNeutralButton(target == null ? "设置模型" : "只问模型", (d, w) -> {
                            if (target == null) configure();
                            else submit(question, target, false);
                        })
                        .setNegativeButton("取消", null).show();
                return;
            }
            new Prompt.Builder(this).setTitle("联网核对这个问题？")
                    .setMessage("只将当前问题发给" + WebSearch.provider(this) + "搜索，必要时读取公开网页。搜索资料和问题会交给当前模型，可能计费。请勿输入隐私信息。")
                    .setPositiveButton("联网回答", (d, w) -> submit(question, target, true))
                    .setNeutralButton("只问模型", (d, w) -> submit(question, target, false))
                    .setNegativeButton("取消", null).show();
            return;
        }
        if (target == null) configure();
        else submit(question, target, false);
    }

    private void recent(String question, AiProfile target) {
        WebKeys source = new WebKeys();
        source.recent(this, question);
        WebPage page = source.choice();
        if (page == null) {
            new Prompt.Builder(this).setTitle("最近网页").setMessage(source.status)
                    .setPositiveButton("网页记忆", (d, w) -> startActivity(new Intent(this, WebMemoryActivity.class)))
                    .setNegativeButton("取消", null).show();
            return;
        }
        boolean onlyLink = WebTools.linkOnly(question);
        new Prompt.Builder(this).setTitle(WebTools.name(page))
                .setMessage(page.url + (onlyLink ? "\n\n仅在本机取链接。" : "\n\n" + page.excerpt
                        + "\n\n确认后仅将要求、标题、域名和摘录交给当前模型，不附聊天记录。"))
                .setPositiveButton(onlyLink ? "复制链接" : target == null ? "设置模型" : "确认生成", (d, w) -> {
                    if (!source.valid(this)) message("网页已过期，请重新选择。");
                    else if (onlyLink) copyReply(this, page.url);
                    else if (target == null) configure();
                    else submit(question, target, false, source);
                }).setNegativeButton("取消", null).show();
    }

    private void submit(String question, AiProfile target, boolean searchWeb) {
        submit(question, target, searchWeb, null);
    }

    private void submit(String question, AiProfile target, boolean searchWeb, WebKeys source) {
        stopReading();
        OwnerMemory.Turn preference = !searchWeb && source == null ? OwnerMemory.begin(this, question) : null;
        List<Turn> prior = !searchWeb && source == null && include.isChecked() ? Turn.recent(this, session.history) : Collections.emptyList();
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(composer.getWindowToken(), 0);
        lock(true);
        message(searchWeb ? "正在检索和核对公开来源…" : "正在等待回复…");
        request = new Thread(() -> {
            Thread ticket = Thread.currentThread();
            try {
                Turn turn = source != null ? new Turn(question, WebTools.answer(getApplicationContext(), target, question,
                        source.sources(), true, false))
                        : searchWeb ? new Turn(question, WebTools.answer(getApplicationContext(), target, question,
                        WebTools.evidence(WebSearch.find(getApplicationContext(), question, 0)), false, true))
                        : AiClient.chat(getApplicationContext(), question, target, prior, preference,
                                text -> runOnUiThread(() -> {
                                    if (request == ticket && !isFinishing() && !isDestroyed()) message(text);
                                }));
                String answer = turn.answer;
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    if (source != null) {
                        lock(false);
                        if (!source.valid(this)) { message("网页已过期。"); return; }
                        message("网页推荐仅预览，不加入问答记录。");
                        new Prompt.Builder(this).setTitle("网页文案").setMessage(answer)
                                .setPositiveButton("复制", (d, w) -> copyReply(this, answer))
                                .setNegativeButton("关闭", null).show();
                        return;
                    }
                    if (preference != null) preference.complete();
                    showReply(turn, searchWeb);
                });
            } catch (IOException | RuntimeException problem) {
                runOnUiThread(() -> {
                    if (request != ticket || isFinishing() || isDestroyed()) return;
                    request = null;
                    lock(false);
                    message(problem instanceof IOException && problem.getMessage() != null
                            ? problem.getMessage() : "暂时无法完成，请重试。");
                });
            }
        }, "eevee-chat");
        request.start();
    }

    void showReply(Turn turn, boolean searchWeb) {
        session.history.add(turn);
        // Bound the text views as well as the number of rounds. Drop whole old turns only.
        int budget = VISIBLE_CHARS;
        for (int i = session.history.size() - 1; i >= 0; i--) {
            Turn saved = session.history.get(i);
            budget -= saved.question.length() + saved.answer.length() + saved.summary.length();
            if (session.history.size() - i > HISTORY_LIMIT || (budget < 0 && i < session.history.size() - 1)) {
                session.history.subList(0, i + 1).clear();
                break;
            }
        }
        composer.setText("");
        message(searchWeb ? "已联网 · 来源附在回答末尾" : "");
        renderHistory();
        if (session.readReplies && visible && hasWindowFocus()) {
            if (ScreenPrivacy.containsCredential(turn.answer)) {
                message("回复可能含有敏感信息，已跳过自动朗读。");
            } else {
                read(newest, turn.answer);
            }
        }
        scroll.post(() -> scroll.smoothScrollTo(0, heading.getTop() - dp(10)));
    }

    private void stopRequest() {
        if (request != null) request.interrupt();
        request = null;
    }

    private void lock(boolean busy) {
        composer.setEnabled(!busy);
        settings.setEnabled(!busy);
        include.setEnabled(!busy && !online.isChecked());
        online.setEnabled(!busy);
        send.setText(busy ? "停止" : online.isChecked() ? "联网问答" : session.profile == null ? "设置模型" : "发送");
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
