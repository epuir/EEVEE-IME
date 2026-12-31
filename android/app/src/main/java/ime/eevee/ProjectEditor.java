package ime.eevee;

import android.app.Dialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.graphics.drawable.ColorDrawable;
import android.text.InputFilter;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.Window;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.Map;

import static ime.eevee.ProjectFiles.INDEX;

/** The draft is separate from the last playable program, including while a file is incomplete. */
final class ProjectEditor extends Dialog {
    interface Apply { void program(String html, boolean preview); }

    private final Page ui;
    private final Apply apply;
    private final String original;
    private final LinkedHashMap<String,String> files;
    private final Map<String,Integer> positions = new HashMap<>();
    private final EditText field;
    private final Button picker;
    private final TextView info;
    private String path;

    ProjectEditor(Page ui, String original, ArrayList<String> draft, Apply apply) throws IOException {
        super(ui, ui.skin.dark ? android.R.style.Theme_Material_NoActionBar : android.R.style.Theme_Material_Light_NoActionBar);
        this.ui = ui;
        this.apply = apply;
        this.original = original;
        files = ProjectFiles.unpack(original);
        String first = INDEX;
        if (draft != null && draft.size() >= 4 && draft.size() % 2 == 0) {
            files.clear();
            for (int i = 2; i < draft.size(); i += 2) files.put(draft.get(i),draft.get(i+1));
            first = files.containsKey(draft.get(0)) ? draft.get(0) : INDEX;
            positions.put(first, Integer.parseInt(draft.get(1)));
        }
        setTitle("项目文件");
        setCanceledOnTouchOutside(false);
        Window w = getWindow();
        w.setBackgroundDrawable(new ColorDrawable(ui.PAPER));
        w.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        LinearLayout sheet = ui.column();
        sheet.setFitsSystemWindows(true);
        sheet.setBackgroundColor(ui.PAPER);
        LinearLayout body = ui.column();
        int pad = ui.dp(14);
        body.setPadding(pad, ui.dp(10), pad, ui.dp(10));
        sheet.addView(body, -1, -1);

        LinearLayout toolbar = ui.row();
        toolbar.addView(ui.button("返回", ui.CLAY, ui.WASH, v -> cancel()));
        ui.flex(toolbar, ui.text("项目文件", 17, ui.INK, true), 10);
        toolbar.addView(ui.button("预览", ui.CLAY, ui.WASH, v -> commit(true)));
        ui.add(body, toolbar, 0);
        LinearLayout actions = ui.row();
        picker = ui.button("", ui.CLAY, ui.SAND, v -> choose());
        picker.setSingleLine();
        picker.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        picker.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        ui.flex(actions, picker, 0);
        actions.addView(ui.button("＋ 新建", ui.CLAY, ui.PAPER, v -> addFile()));
        actions.addView(ui.button("更多", ui.CLAY, ui.PAPER, v -> more()));
        ui.add(body, actions, 12);

        field = ui.editor("", 1, Integer.MAX_VALUE, true);
        field.setTextSize(13);
        field.setVerticalScrollBarEnabled(true);
        field.setImportantForAutofill(android.view.View.IMPORTANT_FOR_AUTOFILL_NO);
        LinearLayout.LayoutParams grow = new LinearLayout.LayoutParams(-1, 0, 1);
        grow.topMargin = ui.dp(8);
        body.addView(field, grow);
        LinearLayout footer = ui.row();
        info = ui.text("", 13, ui.MUTED, false);
        ui.flex(footer, info, 0);
        footer.addView(ui.button("应用修改", ui.ON_ACCENT, ui.CLAY, v -> commit(false)));
        ui.add(body, footer, 10);
        setContentView(sheet);
        new ScreenPrivacy(w).watch(field);
        showFile(first);
    }

    private void collect() {
        files.put(path, field.getText().toString());
        positions.put(path, Math.max(0, field.getSelectionStart()));
    }

    ArrayList<String> snapshot() {
        collect();
        ArrayList<String> data = new ArrayList<>();
        data.add(path);
        data.add(String.valueOf(positions.get(path)));
        for (Map.Entry<String,String> file : files.entrySet()) {
            data.add(file.getKey());
            data.add(file.getValue());
        }
        return data;
    }

    private void showFile(String name) {
        path = name;
        String content = files.get(name);
        picker.setText(ui.getString(R.string.project_file_picker,name));
        picker.setContentDescription("切换文件，当前 " + name);
        info.setText(ui.getString(R.string.project_offline_count,files.size()));
        info.setTextColor(ui.MUTED);
        field.setError(null);
        field.setHint(name.equals(INDEX) ? "<!doctype html> …" : name.endsWith(".css") ? "/* 页面样式 */" : "// 脚本");
        field.setContentDescription(name + " 源码");
        field.setText(content);
        field.setSelection(Math.min(content.length(), positions.getOrDefault(path, 0)));
        field.scrollTo(0,0);
    }

    private void choose() {
        collect();
        String[] names = files.keySet().toArray(new String[0]);
        String[] rows = new String[names.length];
        for (int i = 0; i < names.length; i++)
            rows[i] = names[i] + "  ·  " + files.get(names[i]).length() + " 字";
        new Prompt.Builder(ui).setTitle("切换文件").setItems(rows, (d,i) -> showFile(names[i]))
                .setNegativeButton("取消", null).show();
    }

    private void addFile() {
        collect();
        EditText name = ui.editor("例如 theme.css 或 js/main.js", 1, 1, true);
        name.setSingleLine(true);
        name.setFilters(new InputFilter[]{new InputFilter.LengthFilter(180)});
        Prompt add = new Prompt.Builder(ui).setTitle("新建项目文件")
                .setMessage("可新建 .css 或 .js 文件，入口页会自动引用。")
                .setView(name).setPositiveButton("新建", null).setNegativeButton("取消", null).show();
        add.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            String file = name.getText().toString().trim();
            try {
                ProjectFiles.add(files, file);
                showFile(file);
                add.dismiss();
            } catch (IOException invalid) { name.setError(invalid.getMessage()); }
        });
    }

    private void more() {
        collect();
        String[] items = path.equals(INDEX)
                ? new String[]{"复制当前文件", "复制打包后的 HTML", "清空当前文件"}
                : new String[]{"复制当前文件", "复制打包后的 HTML", "清空当前文件", "删除当前文件"};
        new Prompt.Builder(ui).setTitle(path).setItems(items, (d,i) -> {
            if (i < 2) {
                try {
                    String text = i == 0 ? files.get(path) : ProjectFiles.pack(files);
                    ui.getSystemService(ClipboardManager.class).setPrimaryClip(
                            ClipData.newPlainText(i == 0 ? path : "HTML", text));
                    Toast.makeText(ui, "已复制源码", Toast.LENGTH_SHORT).show();
                } catch (IOException e) { error(e.getMessage()); }
                catch (RuntimeException e) { error("复制失败，请缩小内容后重试"); }
                return;
            }
            boolean remove = i == 3;
            new Prompt.Builder(ui).setTitle((remove ? "删除 " : "清空 ") + path + "？")
                    .setMessage(remove ? "入口页中对应的引用也会移除。" : "当前文件的内容将被清空。")
                    .setNegativeButton("取消", null).setPositiveButton(remove ? "删除" : "清空", (p,w) -> {
                        if (!remove) { field.setText(""); return; }
                        try {
                            ProjectFiles.remove(files, path);
                            positions.remove(path);
                            showFile(INDEX);
                        } catch (IOException e) { error(e.getMessage()); }
                    }).show();
        }).setNegativeButton("取消", null).show();
    }

    private void error(String message) {
        info.setTextColor(ui.skin.warning);
        info.setText(message);
    }

    private void commit(boolean preview) {
        collect();
        try {
            // Pasting an already packed project into a blank editor should reopen it intact.
            String next = files.size() == 1 ? files.get(INDEX) : ProjectFiles.pack(files);
            next = CodeBook.parse(next, false);
            if (files.size() == 1) ProjectFiles.unpack(next);
            dismiss();
            apply.program(next, preview);
        } catch (IOException invalid) { error(invalid.getMessage()); }
    }

    @Override public void cancel() {
        collect();
        try {
            if (ProjectFiles.unpack(original).equals(files)) { super.cancel(); return; }
        } catch (IOException ignored) { /* Ask before discarding an unrecognized draft. */ }
        new Prompt.Builder(ui).setTitle("放弃未应用的修改？")
                .setMessage("所有项目文件都会恢复到打开编辑器时的版本。")
                .setNegativeButton("继续编辑", null).setPositiveButton("放弃修改", (d,w) -> dismiss()).show();
    }
}
