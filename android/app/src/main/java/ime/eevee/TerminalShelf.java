package ime.eevee;

import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Future;

/** The existing task, mini, filter and program stores share this one searchable shelf. */
final class TerminalShelf {
    private final TerminalActivity ui;
    final LinearLayout root;
    private int section;
    private final Button[] tabs = new Button[3];
    private final LinearLayout content;
    private final EditText search;
    private List<TerminalWorks.Item> items = java.util.Collections.emptyList();
    private final ExecutorService worker;
    private Future<?> loading;
    private int revision, listed=-1, targetRows=12, built, pendingScroll;
    private List<TerminalWorks.Item> matches;
    private LinearLayout group;
    private final Runnable extend=this::extendVisible;

    TerminalShelf(TerminalActivity activity, Bundle state, ExecutorService worker) {
        ui = activity;
        this.worker=worker;
        root = ui.column();
        section = state == null ? TerminalWorks.ALL : state.getInt("section");
        LinearLayout field = ui.row();
        ui.panel(field);
        search = ui.editor("按名称或类型搜索作品", 1, 1, false);
        search.setSingleLine();
        search.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        search.setTextSize(15);
        search.setCompoundDrawablesRelative(ui.icon(R.drawable.home_search, ui.CLAY, 19), null, null, null);
        search.setCompoundDrawablePadding(ui.dp(8));
        search.setBackground(null);
        search.setPadding(ui.dp(15), ui.dp(11), ui.dp(6), ui.dp(11));
        search.setMinHeight(ui.dp(50));
        search.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_SEARCH
                | android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        search.setOnEditorActionListener((v, action, key) -> {
            if (action != android.view.inputmethod.EditorInfo.IME_ACTION_SEARCH) return false;
            ui.getSystemService(android.view.inputmethod.InputMethodManager.class).hideSoftInputFromWindow(search.getWindowToken(), 0);
            return true;
        });
        ui.flex(field, search, 0);
        Button clear = ui.button("清除", ui.CLAY, ui.CARD, v -> search.setText(""));
        clear.setContentDescription("清除搜索");
        clear.setVisibility(Button.GONE);
        field.addView(clear);
        ui.add(root, field, 12);
        LinearLayout choices = ui.row();
        String[] names = {"全部", "最近任务", "收藏"};
        for (int i = 0; i < tabs.length; i++) {
            int index = i;
            tabs[i] = ui.button(names[i], ui.CLAY, ui.PAPER, v -> {
                pendingScroll=0;
                if (section!=index) targetRows=12;
                section = index;
                render();
                ui.scroll.scrollTo(0, 0);
            });
            tabs[i].setTextSize(14);
            tabs[i].setPadding(ui.dp(5), ui.dp(5), ui.dp(5), ui.dp(5));
            ui.flex(choices, tabs[i], 0);
        }
        ui.add(root, choices, 8);
        content = ui.column();
        ui.add(root, content, 4);
        search.addTextChangedListener(new android.text.TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(android.text.Editable value) {
                pendingScroll=0;
                clear.setVisibility(value.length() == 0 ? Button.GONE : Button.VISIBLE);
                targetRows=12;
                if (listed==section) filter(false);
            }
        });
        if (state != null) {
            search.setText(state.getString("query", ""));
            targetRows=state.getInt("visibleWorks",12);
        }
        ui.scroll.setOnScrollChangeListener((v,x,y,oldX,oldY)->{
            if (y>oldY && root.getVisibility()==LinearLayout.VISIBLE) extendVisible();
        });
    }

    void save(Bundle state) {
        state.putInt("section", section);
        state.putString("query", search.getText().toString());
        state.putInt("visibleWorks",Math.max(targetRows,built));
    }

    void stop() {
        revision++;
        root.removeCallbacks(extend);
        if (loading!=null) loading.cancel(true);
        loading=null;
    }

    void restoreScroll(int y) { pendingScroll=y; }

    void render() {
        stop();
        if (ui.isFinishing() || ui.isDestroyed() || worker.isShutdown()) return;
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(i == section);
            tabs[i].setTextColor(i == section ? ui.CLAY : ui.MUTED);
            ui.surface(tabs[i], i == section ? ui.WASH : ui.PAPER, 11);
        }
        if (listed!=section) {
            built=0;
            group=null;
            matches=null;
            listed=-1;
            content.removeAllViews();
            ui.add(content,ui.text("正在整理作品…",14,ui.MUTED,false),20);
        }
        int token=revision, category=section;
        if (category==TerminalWorks.RECENT) { publish(token); return; }
        android.content.Context app=ui.getApplicationContext();
        loading=worker.submit(()->{
            TerminalWorks.prepare(app,category);
            if (!Thread.currentThread().isInterrupted()) ui.runOnUiThread(()->publish(token));
        });
    }

    private void publish(int token) {
        if (revision!=token || ui.isFinishing() || ui.isDestroyed()) return;
        loading=null;
        listed=section;
        items=TerminalWorks.list(ui,section);
        filter(true);
        // A cold index can arrive after the activity's initial scroll restoration.
        if (pendingScroll>0) root.postOnAnimation(()->root.post(()->{
            if (token==revision && root.isShown() && pendingScroll>0) {
                ui.scroll.scrollTo(0,pendingScroll);
                pendingScroll=0;
            }
        }));
    }

    private void filter(boolean reload) {
        String query = search.getText().toString().trim().toLowerCase(Locale.ROOT);
        List<TerminalWorks.Item> filtered=items;
        if (!query.isEmpty()) {
            filtered=new ArrayList<>();
            for (TerminalWorks.Item work:items) if (work.matches(query)) filtered.add(work);
        }
        if (!reload && section!=TerminalWorks.RECENT && filtered.equals(matches)) return;
        root.removeCallbacks(extend);
        matches=filtered;
        built=0;
        group=null;
        content.removeAllViews();
        if (items.isEmpty()) {
            String label = switch (section) {
                case TerminalWorks.RECENT -> "运行特效或脚本后，记录会出现在这里。";
                case TerminalWorks.FAVORITES -> "点作品右侧的「···」就能收藏。";
                default -> "还没有保存作品。到「任务」试试离线示例。";
            };
            ui.add(content, ui.text(label, 15, ui.MUTED, false), 22);
            return;
        }
        if (section == TerminalWorks.RECENT && query.isEmpty()) {
            LinearLayout line = ui.row();
            ui.flex(line, ui.text("特效和脚本的最近记录", 13, ui.MUTED, false), 0);
            line.addView(ui.button("清空最近", ui.CLAY, ui.PAPER, v -> new Prompt.Builder(ui)
                    .setTitle("清空最近任务？").setMessage("收藏、已保存的应用和正在运行的任务不受影响。")
                    .setNegativeButton("取消", null).setPositiveButton("清空", (d, w) -> {
                        TaskBook.clearRecent(ui);
                        render();
                    }).show()));
            ui.add(content, line, 0);
        }
        if (matches.isEmpty()) {
            ui.add(content, ui.text("这个分类里没有匹配的作品。", 14, ui.MUTED, false), 20);
            return;
        }
        group = ui.column();
        ui.panel(group);
        appendUntil(Math.max(12,targetRows));
        ui.add(content, group, 6);
        root.postOnAnimation(extend);
    }

    // Search the whole index, but keep the initial layout independent of library size.
    // Append a few rows while the user is still a screen away from the end.
    private void extendVisible() {
        if (group==null || built>=matches.size() || !root.isShown()) return;
        if (ui.scroll.getHeight()<=0 || root.isLayoutRequested()) {
            root.removeCallbacks(extend);
            root.postOnAnimation(extend);
            return;
        }
        if (ui.scroll.getScrollY()+2*ui.scroll.getHeight() < root.getHeight()) return;
        appendUntil(built+6);
        targetRows=Math.max(targetRows,built);
        root.removeCallbacks(extend);
        root.postOnAnimation(extend);
    }

    private void appendUntil(int end) {
        int limit=Math.min(end,matches.size());
        while (built<limit) {
            if (built>0) ui.divider(group,59);
            item(group,matches.get(built++));
        }
    }

    private void item(LinearLayout parent, TerminalWorks.Item work) {
        LinearLayout line = ui.row();
        ui.surface(line, android.graphics.Color.TRANSPARENT, 16);
        line.setPadding(ui.dp(12), ui.dp(10), ui.dp(5), ui.dp(10));
        int image = work.favorite ? R.drawable.home_heart : work.task == null ? R.drawable.home_folder
                : work.task.visual() ? R.drawable.task_spark : R.drawable.home_terminal;
        line.addView(ui.badge(image, ui.CLAY, work.favorite ? ui.SELECTED : ui.WASH, 38, 9));
        LinearLayout copy = ui.column();
        TextView name = ui.text(work.title, 15, ui.INK, true);
        if (work.favorite) name.setContentDescription(work.title + "，已收藏");
        name.setSingleLine();
        name.setEllipsize(TextUtils.TruncateAt.END);
        ui.add(copy, name, 0);
        TextView description = ui.text(work.type + " · " + work.detail, 12, ui.MUTED, false);
        description.setMaxLines(2);
        description.setEllipsize(TextUtils.TruncateAt.END);
        ui.add(copy, description, 2);
        ui.flex(line, copy, 10);
        Button menu = ui.button("···", ui.CLAY, ui.CARD, v -> work.menu(ui, this::render));
        menu.setTextSize(19);
        menu.setContentDescription("管理" + work.title);
        line.addView(menu, ui.dp(44), ui.dp(44));
        line.setOnClickListener(v -> work.open(ui));
        line.setOnLongClickListener(v -> { work.menu(ui, this::render); return true; });
        ui.add(parent, line, 0);
    }
}
