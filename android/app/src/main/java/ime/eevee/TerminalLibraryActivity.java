package ime.eevee;

import android.app.AlertDialog;
import android.os.Bundle;
import android.text.TextUtils;
import android.view.Gravity;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.util.List;
import java.util.Locale;

public final class TerminalLibraryActivity extends Page {
    private int section;
    private final Button[] tabs = new Button[3];
    private LinearLayout content;
    private EditText search;
    private List<TerminalWorks.Item> items = java.util.Collections.emptyList();

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("我的作品");
        section = state == null ? TerminalWorks.ALL : state.getInt("section");
        LinearLayout field = row();
        panel(field);
        search = editor("按名称或类型搜索作品", 1, 1, false);
        search.setSingleLine();
        search.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        search.setTextSize(15);
        search.setCompoundDrawablesRelative(icon(R.drawable.home_search, CLAY, 19), null, null, null);
        search.setCompoundDrawablePadding(dp(8));
        search.setBackground(null);
        search.setPadding(dp(15), dp(11), dp(6), dp(11));
        search.setMinHeight(dp(50));
        search.setImeOptions(android.view.inputmethod.EditorInfo.IME_ACTION_SEARCH
                | android.view.inputmethod.EditorInfo.IME_FLAG_NO_EXTRACT_UI);
        search.setOnEditorActionListener((v, action, key) -> {
            if (action != android.view.inputmethod.EditorInfo.IME_ACTION_SEARCH) return false;
            getSystemService(android.view.inputmethod.InputMethodManager.class).hideSoftInputFromWindow(search.getWindowToken(), 0);
            return true;
        });
        flex(field, search, 0);
        Button clear = button("清除", CLAY, CARD, v -> search.setText(""));
        clear.setContentDescription("清除搜索");
        clear.setVisibility(Button.GONE);
        field.addView(clear);
        add(page, field, 14);
        LinearLayout choices = row();
        choices.setBackground(round(WASH, 14));
        choices.setPadding(dp(4), dp(4), dp(4), dp(4));
        String[] names = {"全部", "最近任务", "收藏"};
        for (int i = 0; i < tabs.length; i++) {
            int index = i;
            tabs[i] = button(names[i], CLAY, WASH, v -> {
                section = index;
                render();
                scroll.scrollTo(0, 0);
            });
            flex(choices, tabs[i], 0);
        }
        add(page, choices, 12);
        content = column();
        add(page, content, 8);
        search.addTextChangedListener(new android.text.TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(android.text.Editable value) {
                clear.setVisibility(value.length() == 0 ? Button.GONE : Button.VISIBLE);
                filter();
            }
        });
        if (state != null) search.setText(state.getString("query", ""));
        if (state != null) scroll.post(() -> scroll.scrollTo(0, state.getInt("y")));
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putInt("section", section);
        state.putInt("y", scroll.getScrollY());
        state.putString("query", search.getText().toString());
    }

    @Override protected void onResume() {
        super.onResume();
        render();
    }

    private void render() {
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(i == section);
            tabs[i].setTextColor(i == section ? CLAY : MUTED);
            surface(tabs[i], i == section ? CARD : WASH, 11);
        }
        items = TerminalWorks.list(this, section);
        filter();
    }

    private void filter() {
        content.removeAllViews();
        String query = search.getText().toString().trim().toLowerCase(Locale.ROOT);
        if (items.isEmpty()) {
            String label = switch (section) {
                case TerminalWorks.RECENT -> "运行特效或脚本后，记录会出现在这里。";
                case TerminalWorks.FAVORITES -> "点作品右侧的「···」就能收藏。";
                default -> "还没有作品。去伊布终端试试灵感广场里的示例吧。";
            };
            add(content, text(label, 15, MUTED, false), 22);
            return;
        }
        if (section == TerminalWorks.RECENT && query.isEmpty()) {
            LinearLayout line = row();
            flex(line, text("特效和脚本的最近记录", 13, MUTED, false), 0);
            line.addView(button("清空最近", CLAY, PAPER, v -> new AlertDialog.Builder(this)
                    .setTitle("清空最近任务？").setMessage("收藏、已保存的应用和正在运行的任务不受影响。")
                    .setNegativeButton("取消", null).setPositiveButton("清空", (d, w) -> {
                        TaskBook.clearRecent(this);
                        render();
                    }).show()));
            add(content, line, 0);
        }
        LinearLayout group = column();
        panel(group);
        for (TerminalWorks.Item work : items) {
            if (!(work.title + " " + work.type + " " + work.detail).toLowerCase(Locale.ROOT).contains(query)) continue;
            if (group.getChildCount() > 0) divider(group, 59);
            item(group, work);
        }
        if (group.getChildCount() > 0) add(content, group, 6);
        else add(content, text("这个分类里没有匹配的作品。", 14, MUTED, false), 20);
    }

    private void item(LinearLayout parent, TerminalWorks.Item work) {
        LinearLayout line = row();
        surface(line, android.graphics.Color.TRANSPARENT, 16);
        line.setPadding(dp(12), dp(10), dp(5), dp(10));
        int image = work.favorite ? R.drawable.home_heart : work.task == null ? R.drawable.home_folder
                : work.task.visual() ? R.drawable.task_spark : R.drawable.home_terminal;
        line.addView(badge(image, CLAY, work.favorite ? SELECTED : WASH, 38, 9));
        LinearLayout copy = column();
        TextView name = text(work.title, 15, INK, true);
        if (work.favorite) name.setContentDescription(work.title + "，已收藏");
        name.setSingleLine();
        name.setEllipsize(TextUtils.TruncateAt.END);
        add(copy, name, 0);
        TextView description = text(work.type + " · " + work.detail, 12, MUTED, false);
        description.setMaxLines(2);
        description.setEllipsize(TextUtils.TruncateAt.END);
        add(copy, description, 2);
        flex(line, copy, 10);
        Button menu = button("···", CLAY, CARD, v -> work.menu(this, this::render));
        menu.setTextSize(19);
        menu.setContentDescription("管理" + work.title);
        line.addView(menu, dp(44), dp(44));
        line.setOnClickListener(v -> work.open(this));
        line.setOnLongClickListener(v -> { work.menu(this, this::render); return true; });
        add(parent, line, 0);
    }
}
