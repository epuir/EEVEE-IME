package ime.eevee;

import android.app.AlertDialog;
import android.text.Editable;
import android.text.InputFilter;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;

import ime.eevee.LocalOpen.App;

/** Select launchable components, never infer a launch target from user-entered text. */
final class HomeEditorPicker extends BaseAdapter {
    private final Page ui;
    private final LauncherAppsStore store;
    private final String themeId;
    private final List<App> apps;
    private final ArrayList<String> keys = new ArrayList<>();
    private List<App> choices;
    private final EditText name;
    private final Button accept;
    private final AlertDialog dialog;

    HomeEditorPicker(Page ui, LauncherAppsStore store, String themeId, List<App> apps, HomeLayout.Cell old,
                     Consumer<HomeLayout.Cell> onResult) {
        this.ui = ui;
        this.store = store;
        this.themeId = themeId;
        this.apps = this.choices = apps;
        if (old != null) keys.addAll(old.items);
        LinearLayout body = ui.column();
        body.setPadding(ui.dp(18), ui.dp(8), ui.dp(18), 0);
        EditText filter = field("搜索应用或包名");
        ui.add(body, filter, 0);
        name = field("文件夹名称");
        if (old != null && old.folder()) name.setText(old.title);
        name.setFilters(new InputFilter[]{new InputFilter.LengthFilter(40)});
        ui.add(body, name, 8);

        LinearLayout header = ui.row();
        ui.flex(header, ui.text("多选可组成文件夹", 13, ui.MUTED, false), 0);
        header.addView(ui.button("重选", ui.CLAY, ui.WASH, v -> { keys.clear(); update(); }));
        ui.add(body, header, 6);
        ListView list = new ListView(ui);
        list.setAdapter(this);
        list.setDivider(null);
        list.setOnItemClickListener((parent, v, position, id) -> {
            String key = getItem(position).component.flattenToString();
            if (!keys.remove(key)) {
                if (keys.size() >= 16) {
                    Toast.makeText(ui, "每个文件夹最多放 16 个应用", Toast.LENGTH_SHORT).show();
                    return;
                }
                keys.add(key);
            }
            update();
        });
        body.addView(list, new LinearLayout.LayoutParams(-1, 0, 1));
        TextView empty = ui.text("没有匹配的应用", 14, ui.MUTED, false);
        empty.setGravity(Gravity.CENTER);
        body.addView(empty, new LinearLayout.LayoutParams(-1, 0, 1));
        list.setEmptyView(empty);
        filter.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                choices = LauncherAppsStore.filter(HomeEditorPicker.this.apps, s.toString());
                notifyDataSetChanged();
                list.setSelection(0);
            }
        });
        int height = ui.getResources().getConfiguration().screenHeightDp;
        body.setLayoutParams(new LinearLayout.LayoutParams(-1, ui.dp(Math.min(520, Math.max(234, height - 210)))));
        dialog = new AlertDialog.Builder(ui).setTitle("选择应用").setView(body)
                .setNegativeButton("取消", null).setPositiveButton("完成", null).show();
        accept = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
        accept.setOnClickListener(v -> {
            if (keys.isEmpty()) return;
            String title = name.getText().toString().trim();
            if (keys.size() > 1 && title.codePointCount(0, title.length()) > 20) {
                name.setError("文件夹名称最多 20 个字");
                return;
            }
            HomeLayout.Cell result = keys.size() == 1 ? new HomeLayout.Cell(keys.get(0))
                    : new HomeLayout.Cell(title.isEmpty() ? "文件夹" : title, keys);
            dialog.dismiss();
            onResult.accept(result);
        });
        update();
    }

    private EditText field(String hint) {
        EditText field = ui.editor(hint, 1, 1, false);
        field.setSingleLine();
        field.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        return field;
    }

    private void update() {
        name.setVisibility(keys.size() > 1 ? View.VISIBLE : View.GONE);
        accept.setEnabled(!keys.isEmpty());
        String label = keys.size() > 1 ? "完成 · " + keys.size() + " 个" : "完成";
        accept.setText(label);
        notifyDataSetChanged();
    }

    @Override public int getCount() { return choices.size(); }
    @Override public App getItem(int position) { return choices.get(position); }
    @Override public long getItemId(int position) { return position; }

    @Override public View getView(int position, View recycled, ViewGroup parent) {
        LinearLayout row = (LinearLayout) recycled;
        if (row == null) {
            row = ui.row();
            row.setPadding(0, ui.dp(7), 0, ui.dp(7));
            row.addView(new ImageView(ui), ui.dp(36), ui.dp(36));
            LinearLayout copy = ui.column();
            for (int i = 0; i < 2; i++) {
                TextView label = ui.text("", i == 0 ? 15 : 11, i == 0 ? ui.INK : ui.MUTED, i == 0);
                label.setSingleLine();
                label.setEllipsize(TextUtils.TruncateAt.END);
                ui.add(copy, label, 0);
            }
            ui.flex(row, copy, 9);
            TextView rank = ui.text("", 12, ui.ON_ACCENT, true);
            rank.setGravity(Gravity.CENTER);
            row.addView(rank, ui.dp(26), ui.dp(26));
        }
        App item = getItem(position);
        ImageView mark = (ImageView) row.getChildAt(0);
        if (themeId.isEmpty() || !HomeIconTheme.bind(mark, themeId, item, store)) store.bind(mark, item);
        LinearLayout copy = (LinearLayout) row.getChildAt(1);
        ((TextView) copy.getChildAt(0)).setText(item.label);
        ((TextView) copy.getChildAt(1)).setText(item.component.getPackageName());
        int index = keys.indexOf(item.component.flattenToString());
        TextView rank = (TextView) row.getChildAt(2);
        rank.setBackground(ui.round(index >= 0 ? ui.CLAY : ui.WASH, 13));
        rank.setText(index >= 0 ? Integer.toString(index + 1) : "");
        rank.setContentDescription(index >= 0 ? "已选择" : "未选择");
        return row;
    }
}
