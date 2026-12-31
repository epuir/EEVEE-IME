package ime.eevee;

import android.Manifest;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Bundle;
import android.text.InputFilter;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

import ime.eevee.TaskBook.Entry;

public final class TerminalActivity extends Page {
    static final String OPEN_WORKS = "terminalWorks";
    private static final int TASKS = 0, WORKS = 1, DESKTOP = 2;
    private final Button[] tabs = new Button[3];
    private final int[] positions = new int[3];
    private int section = TASKS;
    private TerminalShelf shelf;
    private LinearLayout desktopPanel;
    private static final int MICROPHONE = 31, SENSOR_BRIEF = 32;
    private final ExecutorService detectionWorker = Executors.newSingleThreadExecutor();
    private final Runnable refresh = this::render;
    private final Runnable toneRefresh = this::refreshTone;
    private final Runnable detect = this::detectAction;
    private Future<?> detection;
    private int draftRevision;
    private TerminalRoute detected;
    private String sensorDraft;
    private boolean configured;
    private LinearLayout active, toneRecovery;
    private GenerationPanel generations;
    private View empty;
    private int liveCount;
    private TextView taskHeading;
    private int gallerySection;
    private TerminalCompose edit;
    ActionSheet panelSheet;
    private ScreenColors screenColors;
    private Button microphone, generate;
    private EditText request;
    private TextView destination, problem;
    private TerminalDictation dictation;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        try { edit = TerminalCompose.from(this, getIntent()); }
        catch (IOException | RuntimeException invalid) {
            notifyUser("无法打开修改记录，原作品已保留。");
            finish();
            return;
        }
        setup();
        LinearLayout bar = header("伊布终端");
        Button settings = button("工具", CLAY, CARD, v -> tools());
        settings.setContentDescription("终端工具和设置");
        settings.setCompoundDrawablesRelative(icon(R.drawable.home_tune, CLAY, 17), null, null, null);
        settings.setCompoundDrawablePadding(dp(7));
        settings.setTextSize(13);
        if (edit == null) bar.addView(settings);
        else bar.addView(button("AI 设置", CLAY, WASH, v -> startActivity(new Intent(this, AiSettingsActivity.class))));
        configured = AiClient.isConfigured(this);
        composer();
        screenColors = new ScreenColors(this);
        new OverlayResumeRow(this);
        if (edit == null) taskManager();
        else add(page, text("修改记录", 18, INK, true), 18);
        String owner = edit == null ? null : state == null ? java.util.UUID.randomUUID().toString()
                : state.getString("editSession", java.util.UUID.randomUUID().toString());
        generations = new GenerationPanel(this, owner);
        add(page, generations.current, 0);
        if (edit == null) {
            active = column();
            add(page, active, 0);
            toneRecovery = column();
            add(page, toneRecovery, 0);
        }
        add(page, generations.finished, 0);
        if (edit == null) navigation(bar, state);
        if (state != null) {
            gallerySection = state.getInt("gallery");
            sensorDraft = state.getString("sensorDraft");
            request.setText(state.getString("request", ""));
            request.setSelection(request.length());
            int position = state.getInt("scroll");
            if (section==WORKS && shelf!=null) shelf.restoreScroll(position);
            else scroll.post(() -> scroll.scrollTo(0, position));
        } else {
            resumeTask(getIntent());
            if (getIntent().getBooleanExtra("manageWorkTiles",false)) WorkTiles.show(this);
        }
    }

    // Pin the terminal switcher above the scroll range. Keep the composer and search in separate
    // panes so a change of section never overwrites the draft or leaves two editors on screen.
    private void navigation(LinearLayout bar, Bundle state) {
        page.removeView(bar);
        int margin = page.getPaddingLeft();
        LinearLayout root = column();
        root.setFitsSystemWindows(true);
        root.setBackgroundColor(PAPER);
        LinearLayout chrome = column();
        chrome.setPadding(margin, dp(10), margin, dp(3));
        add(chrome, bar, 0);
        LinearLayout track = row();
        track.setPadding(dp(4), dp(4), dp(4), dp(4));
        track.setBackground(round(WASH, 17));
        String[] labels = compactLabels() ? new String[]{"任务", "作品", "桌面"}
                : new String[]{"任务", "我的作品", "我的桌面"};
        for (int i = 0; i < tabs.length; i++) {
            final int target = i;
            Button tab = tabs[i] = button(labels[i], CLAY, WASH, v -> select(target));
            tab.setPadding(dp(3), dp(5), dp(3), dp(5));
            tab.setTextSize(15);
            flex(track, tab, 0);
        }
        add(chrome, track, 9);
        add(root, chrome, 0);
        ((android.view.ViewGroup) scroll.getParent()).removeView(scroll);
        scroll.setFitsSystemWindows(false);
        scroll.removeView(page);
        LinearLayout panes = column();
        shelf = new TerminalShelf(this, state, detectionWorker);
        desktopPanel = column();
        for (LinearLayout pane : new LinearLayout[]{page, shelf.root, desktopPanel}) {
            pane.setPadding(margin, 0, margin, dp(28));
            pane.setFocusableInTouchMode(true);
            add(panes, pane, 0);
        }
        scroll.addView(panes, -1, -2);
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        setContentView(root);
        int first = getIntent().getBooleanExtra(OPEN_WORKS, false) ? WORKS : TASKS;
        if (state != null) {
            first = state.getInt("terminalSection", first);
            int[] saved = state.getIntArray("terminalPositions");
            if (saved != null && saved.length == positions.length)
                System.arraycopy(saved, 0, positions, 0, saved.length);
        }
        showPane(first);
    }

    private void showPane(int target) {
        section = target;
        page.setVisibility(target == TASKS ? View.VISIBLE : View.GONE);
        shelf.root.setVisibility(target == WORKS ? View.VISIBLE : View.GONE);
        desktopPanel.setVisibility(target == DESKTOP ? View.VISIBLE : View.GONE);
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(target == i);
            tabs[i].setTextColor(target == i ? CLAY : MUTED);
            surface(tabs[i], target == i ? CARD : WASH, 13);
        }
    }

    private void select(int target) {
        if (edit != null) return;
        if (target == section) { scroll.smoothScrollTo(0, 0); return; }
        if (dictation != null) dictation.close();
        hideKeyboard();
        screenColors.hide();
        positions[section] = scroll.getScrollY();
        scroll.requestFocus();
        showPane(target);
        if (target == WORKS) shelf.render();
        else shelf.stop();
        if (target == DESKTOP) TerminalDesktop.render(this, desktopPanel, DesktopTask.all(this));
        scroll.post(() -> {
            if (section == target) scroll.scrollTo(0, positions[target]);
        });
    }

    private void composer() {
        LinearLayout box = column();
        panel(box);
        box.setPadding(dp(16), dp(7), dp(16), dp(14));
        LinearLayout top = row();
        TextView heading = text(edit == null ? "想做点什么？" : "修改 · " + edit.title, 18, INK, true);
        heading.setMaxLines(2);
        heading.setEllipsize(TextUtils.TruncateAt.END);
        heading.setCompoundDrawablesRelative(icon(R.drawable.home_ai, CLAY, 20), null, null, null);
        heading.setCompoundDrawablePadding(dp(8));
        flex(top, heading, 0);
        if (edit == null) {
            Button examples = button("灵感广场", CLAY, CARD, v -> examples());
            examples.setCompoundDrawablesRelative(null, null, icon(R.drawable.home_next, CLAY, 15), null);
            examples.setCompoundDrawablePadding(dp(3));
            examples.setTextSize(13);
            examples.setPadding(dp(5), 0, 0, 0);
            top.addView(examples);
        }
        add(box, top, 5);
        request = editor(edit == null ? "比如，让桌面图标跟着音乐跳舞" : "说说想调整的地方", 3, 6, false);
        request.setId(R.id.terminal_request);
        privacy.watch(request);
        request.setContentDescription("输入创作需求或本机指令");
        request.setBackground(null);
        request.setPadding(0, dp(5), 0, dp(9));
        request.setHintTextColor(skin.blend(INK, 65));
        request.setFilters(new InputFilter[]{new InputFilter.LengthFilter(CodeBook.LIMIT + 100)});
        add(box, request, 0);
        box.setOnClickListener(v -> {
            request.requestFocus();
            getSystemService(InputMethodManager.class).showSoftInput(request, InputMethodManager.SHOW_IMPLICIT);
        });
        LinearLayout send = row();
        microphone = button("语音", CLAY, WASH, v -> dictate());
        microphone.setContentDescription("离线语音输入");
        microphone.setCompoundDrawablesRelative(icon(R.drawable.keyboard_mic, CLAY, 17), null, null, null);
        microphone.setCompoundDrawablePadding(dp(4));
        microphone.setFilterTouchesWhenObscured(true);
        send.addView(microphone);
        destination = text("", 13, MUTED, false);
        destination.setMaxLines(2);
        destination.setEllipsize(TextUtils.TruncateAt.END);
        flex(send, destination, 10);
        generate = button("生成", ON_ACCENT, CLAY, v -> submit());
        generate.setMinimumWidth(dp(92));
        surface(generate, CLAY, 16);
        surface(microphone, WASH, 16);
        send.addView(generate);
        add(box, send, 5);
        problem = text("", 13, CLAY, false);
        problem.setVisibility(View.GONE);
        problem.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_NONE);
        add(box, problem, 9);
        add(page, box, 12);
        request.addTextChangedListener(new android.text.TextWatcher() {
            private CharSequence before;
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) { before = s; }
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(android.text.Editable s) {
                boolean editing = before == s;
                before = null;
                detected = null;
                cancelDetection();
                problem.setVisibility(View.GONE);
                // In-place IME edits arrive in bursts. Keep explicit setText (e.g. a
                // sensor brief) immediate, and don't copy a large paste on every edit.
                if (editing && s.length() > 0) request.postDelayed(detect, 80);
                else updateAction();
            }
        });
    }

    private void hideKeyboard() {
        getSystemService(InputMethodManager.class).hideSoftInputFromWindow(scroll.getWindowToken(), 0);
    }

    private void taskManager() {
        taskHeading = text("任务管理", 18, INK, true);
        add(page, taskHeading, 18);
    }

    private void examples() {
        hideKeyboard();
        ActionSheet sheet = panelSheet = new ActionSheet(this);
        sheet.title("灵感广场", "离线示例，点开预览", false);
        TerminalGallery gallery = new TerminalGallery(this, gallerySection);
        sheet.add(sheet.body, gallery.content, 0);
        sheet.setOnDismissListener(d -> {
            gallerySection = gallery.section;
            if (panelSheet == sheet) panelSheet = null;
        });
        sheet.show();
    }

    private void dictate() {
        if (dictation != null) return;
        hideKeyboard();
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.RECORD_AUDIO}, MICROPHONE);
            return;
        }
        problem.setVisibility(View.GONE);
        dictation = new TerminalDictation(this, request, this::explain, () -> dictation = null);
        dictation.start();
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(code, permissions, grants);
        if (AutomationPanel.permission(this,code)) return;
        if (code != MICROPHONE || isFinishing() || isDestroyed()) return;
        if (grants.length > 0 && grants[0] == PackageManager.PERMISSION_GRANTED) dictate();
        else explain("请在系统设置中允许伊布使用麦克风。也可以直接打字。");
    }

    private void tools() {
        hideKeyboard();
        ActionSheet sheet = panelSheet = new ActionSheet(this);
        sheet.setOnDismissListener(d -> { if (panelSheet == sheet) panelSheet = null; });
        sheet.title("终端工具", "", false);
        LinearLayout service = sheet.group();
        pair(sheet, service, R.drawable.home_sensor, "设备联动", () -> DeviceGuide.show(this),
                R.drawable.home_tune, "系统控制", () -> SystemCenter.show(this));
        pair(sheet, service, R.drawable.home_ai, "AI 服务", () -> startActivity(new Intent(this, AiSettingsActivity.class)),
                R.drawable.home_terminal, "本机 ADB", () -> DeviceBridgeActivity.open(this, null));

        sheet.link(sheet.item(service), sheet.icon(R.drawable.home_tune, sheet.accent, 21),
                "生成设置", "续写、自动修复、模型与并发", () -> {
                    sheet.dismiss();
                    EngineSettings.show(this);
                });

        sheet.section("创作工具", "");
        LinearLayout create = sheet.group();
        pair(sheet, create, R.drawable.home_filter, "全局滤镜", () -> FilterCenterActivity.open(this, ""),
                R.drawable.home_sensor, "传感器", this::sensors);
        pair(sheet, create, R.drawable.home_signal, "音乐工作站", () -> CodeStudioActivity.compose(this, "", SynthBus.STUDIO),
                R.drawable.home_signal, "合成器", () -> SynthControls.show(this, null));
        pair(sheet, create, R.drawable.home_code, "编辑 HTML 源码", this::editSource,
                R.drawable.home_desktop, "小应用编辑器", () -> MiniStudioActivity.open(this, ""));

        sheet.section("本机工具", "");
        LinearLayout local = sheet.group();
        pair(sheet, local, R.drawable.home_desktop, "打开应用", () -> LocalOpen.handle(this, "打开应用"),
                R.drawable.home_folder, "打开文件夹", () -> LocalOpen.handle(this, "打开文件夹"));
        pair(sheet, local, R.drawable.home_terminal, "写脚本", () -> open(TaskBook.draft("新建脚本", TaskBook.SHELL, "")),
                R.drawable.home_filter, "屏幕变灰", () -> {
                    select(TASKS);
                    screenColors.show();
                });
        sheet.show();
    }

    private void editSource() {
        startActivity(new Intent(this, CodeStudioActivity.class).putExtra("editor", true));
    }

    private void pair(ActionSheet sheet, LinearLayout group, int leftIcon, String left, Runnable leftTap,
                      int rightIcon, String right, Runnable rightTap) {
        LinearLayout line = sheet.item(group);
        boolean stack = getResources().getConfiguration().screenWidthDp < 330 * getResources().getConfiguration().fontScale;
        if (stack) line.setOrientation(LinearLayout.VERTICAL);
        tool(sheet, line, leftIcon, left, leftTap);
        if (!stack) {
            View rule = new View(this);
            rule.setBackgroundColor(skin.line);
            line.addView(rule, 1, dp(21));
        }
        tool(sheet, line, rightIcon, right, rightTap);
    }

    private void tool(ActionSheet sheet, LinearLayout line, int image, String label, Runnable action) {
        TextView link = text(label, 14, INK, true);
        link.setMinimumHeight(dp(48));
        link.setPadding(dp(9), dp(6), dp(4), dp(6));
        link.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        link.setCompoundDrawablesRelative(icon(image, CLAY, 18), null, null, null);
        link.setCompoundDrawablePadding(dp(8));
        sheet.clickable(link, android.graphics.Color.TRANSPARENT, () -> {
            sheet.dismiss();
            action.run();
        });
        if (line.getOrientation() == LinearLayout.VERTICAL) add(line, link, 0);
        else flex(line, link, 0);
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        if (request == null) return;
        out.putString("sensorDraft", sensorDraft);
        out.putInt("gallery", gallerySection);
        out.putInt("scroll", scroll.getScrollY());
        out.putString("editSession", generations.owner);
        out.putString("request", request.getText().toString());
        if (shelf != null) {
            shelf.save(out);
            out.putInt("terminalSection", section);
            positions[section] = scroll.getScrollY();
            out.putIntArray("terminalPositions", positions);
        }
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        if (dictation != null) dictation.close();
        select(intent.getBooleanExtra(OPEN_WORKS, false) ? WORKS : TASKS);
        positions[section] = 0;
        scroll.smoothScrollTo(0, 0);
        resumeTask(intent);
    }

    private void resumeTask(Intent intent) {
        String sensor = intent.getStringExtra("sensor_prompt");
        String draft = sensor == null ? intent.getStringExtra(TerminalCompose.DRAFT) : sensor;
        if (draft != null) {
            select(TASKS);
            Runnable fill = () -> {
                screenColors.hide();
                sensorDraft = sensor;
                request.setText(draft);
                request.setSelection(request.length());
                request.requestFocus();
                scroll.smoothScrollTo(0, 0);
            };
            if (request.length() == 0 || draft.contentEquals(request.getText())) fill.run();
            else new Prompt.Builder(this).setTitle("替换当前草稿？")
                    .setMessage(draft).setNegativeButton("保留原稿", null)
                    .setPositiveButton("替换", (d,w) -> fill.run()).show();
            return;
        }
        String id = intent.getStringExtra("taskId");
        if (id == null) return;
        Entry task = TaskBook.lookup(this, false, id);
        if (TaskSession.effect != null && id.equals(TaskSession.effect.id)) task = TaskSession.effect;
        if (TaskSession.running != null && id.equals(TaskSession.running.id)) task = TaskSession.running;
        if (task != null) open(task);
        else notifyUser("任务记录已移除");
    }

    @Override protected void onStart() {
        super.onStart();
        if (request == null) return;
        MiniService.terminalVisible(true);
        AiProfile profile = AiClient.current(this);
        if (configured != (profile != null)) detected = null;
        configured = profile != null;
        updateAction();
        generations.start();
        if (edit != null) return;
        if (section == WORKS) shelf.render();
        TaskSession.watch(refresh);
        ToneSession.watch(toneRefresh);
        RuntimeTasks.watch(refresh);
        DesktopTask.watch(refresh);
        MiniService.watch(refresh);
        render();
    }

    @Override protected void onPause() {
        if (dictation != null) dictation.close();
        super.onPause();
    }

    @Override protected void onStop() {
        cancelDetection();
        if (shelf != null) shelf.stop();
        if (generations != null) generations.stop();
        TaskSession.unwatch(refresh);
        ToneSession.unwatch(toneRefresh);
        RuntimeTasks.unwatch(refresh);
        DesktopTask.unwatch(refresh);
        MiniService.unwatch(refresh);
        MiniService.terminalVisible(false);
        super.onStop();
    }

    @Override protected void onDestroy() {
        if (panelSheet != null) panelSheet.dismiss();
        if (screenColors != null) screenColors.hide();
        detectionWorker.shutdownNow();
        if (isFinishing()) TerminalCompose.forget(this, getIntent());
        super.onDestroy();
    }

    void systemChanged() { render(); }

    private void render() {
        if (edit != null) return;
        active.removeAllViews();
        empty = null;
        List<DesktopTask> desktop = DesktopTask.all(this);
        if (section == DESKTOP) TerminalDesktop.render(this, desktopPanel, desktop);
        List<ProgramWindows> programs = MiniService.programs();
        for (RuntimeTasks work : RuntimeTasks.list(this, desktop, programs)) {
            boolean paused = work.paused();
            live(CodeBook.title(CodeBook.load(this, work.id)), work.label(), () -> manageWork(work), paused,
                    () -> work.pause(this, !paused), () -> RuntimeTasks.stop(this, work.id));
        }
        boolean home = !desktop.isEmpty() && DesktopTask.isHome(this);
        for (DesktopTask task : desktop) {
            if (EeveeRuntime.uses(task.source)) continue;
            String type = task.layer ? "桌面功能" : "基础场景";
            String status = !task.issue.isEmpty() ? " · 运行出错" : !home ? " · 待设为主屏"
                    : !DesktopAccess.usesMusic(task.source) ? "" : DesktopTask.LIVE.equals(task.mode) ? " · 音乐"
                    : DesktopTask.DEMO.equals(task.mode) ? " · 演示" : "";
            live(CodeBook.title(task.source), type + status, () -> DesktopManager.details(this, task), task.paused,
                    () -> task.pause(this, !task.paused, ""), () -> DesktopTask.stop(this, task.id));
        }
        for (ProgramWindows job : programs) {
            if (job.runtime) continue;
            String summary = job.paused ? "自由窗口" : job.count() + " 个窗口" + (job.music ? " · 音乐" : "");
            live(job.title, summary, () -> manage(job), job.paused,
                    () -> MiniService.control(job, !job.paused, false), () -> MiniService.stopProgram(job.id));
        }
        Entry effect = TaskSession.effect;
        if (effect != null) live(effect.title, TaskSession.desktop ? "桌面特效" : "特效",
                () -> open(effect), TaskSession.paused, () -> TaskSession.pause(this, !TaskSession.paused),
                () -> TaskSession.closeEffect(this));
        FilterPlan plan = TaskSession.filters;
        if (plan != null) live(plan.now().title, plan.hasTone() ? "滤镜与系统调色" : "悬浮滤镜", () -> FilterCenterActivity.open(this, ""),
                TaskSession.filtersPaused, () -> TaskSession.filters(plan, !TaskSession.filtersPaused),
                () -> TaskSession.filters(null, false));
        for (String id:MiniService.ruleIds()) {
            MiniSpec spec=MiniStore.load(this,id);
            if (spec==null) continue;
            live(spec.title,"自动化",()->startActivity(MiniRunActivity.intent(this,id)),MiniService.rulePaused(id),
                    ()->MiniService.pauseRule(id,!MiniService.rulePaused(id)),()->MiniService.stopRule(this,id));
        }
        {
            String id = MiniService.active(false);
            if (id!=null && !id.isEmpty()) {
                MiniSpec spec = MiniStore.load(this,id);
                String code = CodeBook.floatingSource(this,id);
                if (spec!=null || code!=null) live(code==null?spec.title:CodeBook.title(code),"悬浮窗",
                        ()->startActivity(code==null?MiniRunActivity.intent(this,id)
                                :CodeRunActivity.intent(this,id.substring(5))),MiniService.paused(false),
                        ()->MiniService.pause(false,!MiniService.paused(false)),()->MiniService.stop(this,false));
            }
        }
        Entry script = TaskSession.running;
        if (script != null) live(script.title, script.kind, () -> open(script), false, null, TaskSession::stopScript);
        if (SystemAdjust.hasChanges(this)) {
            live("系统控制","有设置可以恢复",()->SystemCenter.show(this),false,null,()->SystemCenter.restore(this));
        }
        liveCount = active.getChildCount();
        if (liveCount == 0) {
            LinearLayout empty = column();
            panel(empty);
            empty.setPadding(dp(18), dp(24), dp(18), dp(20));
            empty.setGravity(Gravity.CENTER_HORIZONTAL);
            android.widget.ImageView buddy = new android.widget.ImageView(this);
            buddy.setImageResource(skin.image);
            buddy.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            empty.addView(buddy, dp(100), dp(100));
            TextView title = text("暂时没有运行中的任务", 16, INK, true);
            title.setGravity(Gravity.CENTER);
            add(empty, title, 13);
            TextView note = text("在这里管理桌面功能、程序、滤镜和特效。", 13, MUTED, false);
            note.setGravity(Gravity.CENTER);
            add(empty, note, 6);
            Button browse = button("试试窗沿接雨", CLAY, WASH, v -> open(TaskBook.sample(0)));
            LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(-2, -2);
            params.topMargin = dp(15);
            empty.addView(browse, params);
            this.empty = empty;
            add(active, empty, 12);
        } else if (!programs.isEmpty()) {
            add(active, text("终端打开时，悬浮窗口会暂时隐藏。", 12, MUTED, false), 10);
        }
        updateCount();
        refreshTone();
    }

    void updateCount() {
        if (taskHeading == null) return;
        int count = liveCount + generations.currentCount;
        taskHeading.setText(count == 0 ? "任务管理" : "任务管理 · " + count);
        taskHeading.setVisibility(count == 0 && generations.hasHistory ? View.GONE : View.VISIBLE);
        tabs[TASKS].setContentDescription(count == 0 ? "任务" : "任务，共 " + count + " 项");
        if (empty != null) empty.setVisibility(count > 0 || generations.hasHistory ? View.GONE : View.VISIBLE);
    }

    // A lost bridge can leave system colors pending even after the overlay ends.
    // Never rebuild the task list on every sensor-driven tone update.
    private void refreshTone() {
        if (toneRecovery == null) return;
        boolean activeTone = TaskSession.filters != null && TaskSession.filters.hasTone();
        boolean restoring = ToneSession.restoring();
        if (!activeTone && !restoring && !ToneSettings.pending(this)) {
            toneRecovery.removeAllViews();
            return;
        }
        String label = restoring ? "正在恢复系统原色…" : activeTone ? "恢复系统原色" : "系统调色尚未恢复 · 一键恢复原色";
        if (toneRecovery.getChildAt(0) instanceof Button old && label.contentEquals(old.getText())) return;
        toneRecovery.removeAllViews();
        Button restore = button(label, CLAY, WASH, v -> ToneSession.restoreNow(this));
        restore.setEnabled(!restoring);
        add(toneRecovery, restore, 8);
    }

    private void manageWork(RuntimeTasks work) {
        String code = CodeBook.load(this, work.id);
        if (code == null) return;
        java.util.LinkedHashMap<String,Runnable> options = new java.util.LinkedHashMap<>();
        options.put("打开独立应用", () -> startActivity(CodeRunActivity.intent(this, work.id)));
        if (AutomationSpec.marked(code))
            options.put("管理自动化与磁贴",()->AutomationPanel.show(this,work.id));
        if (work.windows != null) {
            options.put("窗口管理与日志", () -> manage(work.windows));
            options.put("只关闭悬浮窗", () -> MiniService.stopProgram(work.id));
        }
        if (work.home != null) {
            options.put("管理桌面功能", () -> DesktopManager.details(this, work.home));
            options.put("只从桌面移除", () -> DesktopTask.stop(this, work.id));
        } else if (DesktopTask.uses(code)) {
            options.put("预览伊布桌面", () -> startActivity(DesktopPreviewActivity.saved(this, work.id)));
        }
        options.put("源码与 AI 修改", () -> startActivity(CodeStudioActivity.edit(this, work.id, "")));
        String[] names = options.keySet().toArray(new String[0]);
        new Prompt.Builder(this).setTitle("EEVEE Runtime · " + CodeBook.title(code))
                .setItems(names, (dialog, i) -> options.get(names[i]).run())
                .setNegativeButton("返回", null).show();
    }

    private void manage(ProgramWindows job) {
        String[] options = {"重新启动", "选择快捷应用", "运行日志", "查看或修改源码"};
        new Prompt.Builder(this).setTitle(job.title).setItems(options, (d, i) -> {
            if (MiniService.program(job.id) != job) return;
            switch (i) {
                case 0 -> MiniService.control(job, false, true);
                case 1 -> new ProgramApps(this, job.id).choose(this, job::refreshApps);
                case 2 -> new Prompt.Builder(this).setTitle("运行日志")
                        .setMessage(job.logs()).setPositiveButton("关闭", null).show();
                case 3 -> startActivity(CodeStudioActivity.edit(this, job.id, "").putExtra("editor", true));
            }
        }).setNegativeButton("取消", null).show();
    }

    private void live(String name, String type, Runnable details, boolean paused, Runnable pause, Runnable stop) {
        LinearLayout line = row();
        panel(line);
        line.setPadding(dp(12), dp(8), dp(7), dp(8));
        LinearLayout copy = column();
        TextView title = text(name, 15, INK, true);
        title.setSingleLine();
        title.setEllipsize(TextUtils.TruncateAt.END);
        add(copy, title, 0);
        add(copy, text(type + (paused ? " · 已暂停" : "") + "   ›", 12, MUTED, false), 2);
        copy.setOnClickListener(v -> details.run());
        flex(line, copy, 0);
        copy.setMinimumHeight(dp(48));
        copy.setGravity(Gravity.CENTER_VERTICAL);
        copy.setContentDescription("管理" + name + "，" + type + (paused ? "，已暂停" : ""));
        if (pause != null) {
            Button toggle = button(paused ? "继续" : "暂停", CLAY, WASH, v -> pause.run());
            toggle.setContentDescription(toggle.getText() + name);
            line.addView(toggle);
        }
        Button end = button("停止", skin.warning, CARD, v -> stop.run());
        end.setContentDescription("停止" + name);
        line.addView(end);
        add(active, line, 8);
    }

    private void cancelDetection() {
        draftRevision++;
        if (request != null) request.removeCallbacks(detect);
        if (detection != null) detection.cancel(true);
        detection = null;
    }

    private void detectAction() {
        if (isDestroyed()) return;
        if (edit != null) { showAction(null, ""); return; }
        String command = request.getText().toString().trim();
        if (command.isEmpty()) { showAction(null, ""); return; }
        int revision = draftRevision;
        boolean hasModel = configured;
        detection = detectionWorker.submit(() -> {
            TerminalRoute picked = TerminalRoute.pick(command, hasModel);
            runOnUiThread(() -> {
                if (revision != draftRevision || isDestroyed()) return;
                detection = null;
                detected = picked;
                showAction(route(command), command);
            });
        });
    }

    private TerminalRoute route(String command) {
        // The cache lasts for a single unmodified draft and AI configuration.
        // A tap during the debounce interval must resolve the live text now.
        if (detected == null) detected = TerminalRoute.pick(command, configured);
        // The original sensor-center brief is a drawing request. Edits use normal detection again.
        if (command.equals(sensorDraft) && detected.kind != TerminalRoute.Kind.PAIRING)
            return TerminalRoute.visual();
        return detected;
    }

    private void updateAction() {
        String command = request.getText().toString().trim();
        showAction(edit != null || command.isEmpty() ? null : route(command), command);
    }

    private void showAction(TerminalRoute route, String command) {
        boolean create = route != null && TerminalPlanner.creates(route, command);
        String label = edit != null ? !configured && edit.offline() ? "离线修改" : "修改原作"
                : route == null ? "" : create ? "AI 自动选择" : route.label;
        if (!label.contentEquals(destination.getText())) destination.setText(label);
        String action = route == null || create ? "生成" : switch (route.kind) {
            case SENSORS, OPEN, ADB, FILTER, DESKTOP, CODE_EDITOR, MINI_EDITOR -> "打开";
            case CREATIVE_EXAMPLE, TASK_EXAMPLE, DESIGN_EXAMPLE, IMPORT_EFFECT, IMPORT_FILTER,
                    MINI, CAMERA_CODE -> "预览";
            default -> "生成";
        };
        if (!action.contentEquals(generate.getText())) generate.setText(action);
    }

    private void explain(String message) {
        problem.setText(message);
        problem.setVisibility(View.VISIBLE);
    }

    void openExample(CreativeExample example) {
        try { open(example.open(this)); }
        catch (IOException invalid) { explain(invalid.getMessage()); }
    }

    @SuppressWarnings("deprecation")
    private void sensors() {
        startActivityForResult(new Intent(this, SensorCenterActivity.class), SENSOR_BRIEF);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        if (code == SENSOR_BRIEF) {
            if (result == RESULT_OK && data != null && data.hasExtra("sensor_prompt")) resumeTask(data);
            return;
        }
        if (!LocalOpen.onResult(this, code, result, data)) super.onActivityResult(code, result, data);
    }

    void open(Entry task) {
        startActivity(TaskDetailActivity.preview(this, task.encode()));
    }

    private void submit() {
        String command = request.getText().toString().trim();
        if (command.isEmpty() || command.matches("(?:重新设计整个伊布桌面|伊布桌面|合成声音|做一个桌面小组件)[，,]")
                || command.startsWith("伊布桌面，保留现有布局，为") && command.endsWith("添加功能，")) {
            request.setError("请写下具体想做的事");
            return;
        }
        hideKeyboard();
        problem.setVisibility(View.GONE);
        screenColors.hide();
        cancelDetection();
        if (edit != null) {
            if (DeviceAction.pairingInput(command) || TerminalRoute.pick(command, configured).kind == TerminalRoute.Kind.PAIRING) {
                explain("请勿在此输入调试配对信息。");
                return;
            }
            if (command.length() > EngineSettings.COMMAND) { explain("请把修改要求精简到 24000 字以内"); return; }
            if (edit.kind == TerminalCompose.EDIT_FILTER && ScreenColors.matches(command)
                    && (!EffectPrefs.enhanced(this)
                    || (ToneSession.supportedChannels() & (ToneSettings.COLOR | ToneSettings.GRAY_SWITCH)) == 0)) {
                new Prompt.Builder(this).setTitle("让全屏变黑白")
                        .setMessage("请在系统色彩校正中选择灰度，或在滤镜设置中检测系统调色。此次未发送给 AI。")
                        .setPositiveButton("灰度设置", (d, w) -> DisplayControls.openGrayscale(this))
                        .setNegativeButton("返回", null).show();
                return;
            }
            review(command, null);
            return;
        }
        TerminalRoute route = route(command);
        showAction(route, command);
        if (route.kind == TerminalRoute.Kind.PAIRING) {
            request.setText("");
            explain("调试信息请只在「本机 ADB」配对页填写，未发送给 AI。");
            return;
        }
        TerminalRoute.Kind kind = route.kind;
        if (command.length() > EngineSettings.COMMAND && kind != TerminalRoute.Kind.IMPORT_EFFECT
                && kind != TerminalRoute.Kind.IMPORT_FILTER
                && !(kind == TerminalRoute.Kind.CAMERA_CODE && CodeBook.html(command))
                && !(kind == TerminalRoute.Kind.MINI && (command.startsWith("{") || command.startsWith("```")))) {
            explain("请把需求精简到 24000 字以内");
            return;
        }
        if (TerminalPlanner.creates(route, command)) {
            review(command, TerminalPlanner.direct(route, command));
            return;
        }
        int index = route.index;
        switch (kind) {
            case DESKTOP -> select(DESKTOP);
            case CODE_EDITOR -> editSource();
            case MINI_EDITOR -> MiniStudioActivity.open(this, "");
            case CAMERA_CODE -> CodeStudioActivity.compose(this, index < 0 ? command : "", index);
            case MINI -> MiniStudioActivity.compose(this, command, index);
            case GRAY -> screenColors.show();
            case FILTER -> FilterCenterActivity.open(this, command);
            case IMPORT_FILTER -> {
                try {
                    FilterDesign recipe = FilterDesign.parse(command);
                    startActivity(new Intent(this, FilterCenterActivity.class).putExtra("importFilter", recipe.encode()));
                } catch (IOException invalid) { explain(invalid.getMessage()); }
            }
            case SENSORS -> sensors();
            case ADB -> DeviceBridgeActivity.open(this, DeviceAction.match(command));
            case OPEN -> LocalOpen.handle(this, command);
            case CREATIVE_EXAMPLE -> openExample(CreativeExample.values()[index]);
            case DESIGN_EXAMPLE -> open(EffectDesigns.example(index));
            case TASK_EXAMPLE -> open(TaskBook.sample(index));
            case IMPORT_EFFECT -> {
                try {
                    String input = TerminalRoute.document(command);
                    if (CreativeProgram.looksLikeCode(input)) {
                        Entry imported = TaskBook.creative(CreativeProgram.parse(input));
                        TaskBook.save(this, false, imported.stamp("已导入"));
                        open(imported);
                    } else open(TaskBook.design(EffectProgram.parse(input)));
                } catch (IOException invalid) { explain(invalid.getMessage()); }
            }
            default -> explain("请检查输入内容");
        }
    }

    private void review(String command, TerminalPlanner.Target direct) {
        AiProfile profile = AiClient.current(this);
        if (profile == null) {
            if (edit != null && edit.offline()) {
                generate(command, null, direct,EngineSettings.get(this));
                return;
            }
            new Prompt.Builder(this).setTitle("设置 AI 服务")
                    .setMessage("设置后，伊布会按需求选择可用的能力。草稿会保留，离线示例可以直接预览。")
                    .setNegativeButton("取消", null).setPositiveButton("去设置", (d,w) ->
                            startActivity(new Intent(this, AiSettingsActivity.class))).show();
            return;
        }
        boolean plan = edit == null && direct == null;
        EngineSettings settings = EngineSettings.get(this);
        String material = edit == null ? "" : "、" + edit.disclosure();
        Prompt confirm = new Prompt.Builder(this).setTitle(edit == null ? "确认发送需求？" : "确认发送修改要求？")
                .setMessage("将需求" + material + "和所需的设备能力摘要发送给 " + profile.model + "（" + profile.base + "）。"
                        + settings.budget(plan)
                        + "续写和修复会发送相关源码及检查结果，可能产生费用。离开后继续生成。需求、进度和草稿保存在本机。"
                        + settings.localHistory(edit!=null)+"可在任务管理中删除记录。正式运行另行确认。")
                .setNegativeButton("取消", null)
                .setPositiveButton("发送", (d, w) -> {
                    if (!isFinishing() && !isDestroyed()) generate(command, profile, direct,settings);
                }).show();
        confirm.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void generate(String command, AiProfile profile, TerminalPlanner.Target direct,EngineSettings settings) {
        try {
            GenerationQueue.get(this).submit(command, generations.owner, edit, profile, direct,settings);
            if (request.getText().toString().trim().equals(command)) {
                sensorDraft = null;
                request.setText("");
            }
            scroll.smoothScrollTo(0, 0);
        } catch (IOException denied) { explain(denied.getMessage()); }
    }

    void reuse(GenerationStore.Row row) {
        if (dictation != null) dictation.close();
        resumeTask(new Intent().putExtra(TerminalCompose.DRAFT, row.command));
    }

    private void notifyUser(String message) { Toast.makeText(this, message, Toast.LENGTH_LONG).show(); }
}
