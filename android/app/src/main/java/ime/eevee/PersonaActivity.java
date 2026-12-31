package ime.eevee;

import android.os.Bundle;
import android.text.InputFilter;
import android.text.TextWatcher;
import android.text.Editable;
import android.view.Gravity;
import android.view.View;
import android.view.inputmethod.EditorInfo;
import android.widget.EditText;
import android.widget.HorizontalScrollView;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

/** A separate, non-exported editor keeps new persona text out of the host app. */
public final class PersonaActivity extends Page {
    private PersonaBook book;
    private PersonaBook.Role original;
    private EditText name, style;
    private int icon;
    private LinearLayout faces;
    private TextView counter;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        book = PersonaBook.get(this);
        original = book.find(getIntent().getStringExtra("role"));
        boolean preset = original != null && original.preset;
        Bundle saved = (Bundle) getLastNonConfigurationInstance();
        icon = saved != null ? saved.getInt("icon") : original == null ? skin.id : original.icon;
        LinearLayout top = header(original == null ? "新增人设" : "编辑人设");
        top.addView(button("保存并使用", ON_ACCENT, CLAY, v -> save()));

        LinearLayout info = column();
        card(info);
        info.setPadding(dp(14), dp(14), dp(14), dp(14));
        add(page, info, 16);
        if (preset) {
            LinearLayout item = row();
            ImageView portrait = new ImageView(this);
            portrait.setImageResource(Skin.ALL[icon].image);
            item.addView(portrait, dp(54), dp(54));
            flex(item, text(original.name, 18, INK, true), 12);
            add(info, item, 0);
        } else {
            add(info, text("人设名称", 15, INK, true), 0);
            name = privateEditor("例如  职场搭子", 1, PersonaBook.MAX_NAME);
            name.setSingleLine(true);
            name.setImeOptions(EditorInfo.IME_ACTION_NEXT | EditorInfo.IME_FLAG_NO_EXTRACT_UI
                    | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
            name.setContentDescription("人设名称，最多 " + PersonaBook.MAX_NAME + " 字");
            name.setText(saved != null ? saved.getString("name") : original != null ? original.name : "");
            add(info, name, 8);
            add(info, text("选择头像", 15, INK, true), 16);
            HorizontalScrollView strip = new HorizontalScrollView(this);
            faces = row();
            strip.addView(faces);
            for (Skin option : Skin.ALL) {
                ImageView face = new ImageView(this);
                face.setImageResource(option.image);
                face.setContentDescription(option.name);
                face.setFocusable(true);
                face.setPadding(dp(4), dp(4), dp(4), dp(4));
                face.setOnClickListener(v -> selectIcon(option.id));
                faces.addView(face, dp(48), dp(48));
            }
            selectIcon(icon);
            add(info, strip, 8);
            strip.post(() -> strip.scrollTo(faces.getChildAt(icon).getLeft() - strip.getWidth() / 2 + dp(24), 0));
        }

        LinearLayout title = row();
        flex(title, text("说话风格", 15, INK, true), 0);
        counter = text("", 13, MUTED, false);
        title.addView(counter);
        add(info, title, 16);
        style = privateEditor("例如  像靠谱的同事，先说结论，再用一两句解释。不用表情符号。", 5, PersonaBook.MAX_STYLE);
        style.setContentDescription("说话风格");
        style.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) {
                counter.setText(getString(R.string.persona_length, s.length(), PersonaBook.MAX_STYLE));
            }
        });
        style.setText(saved != null ? saved.getString("style") : original != null ? original.style : "");
        add(info, style, 8);
        add(info, text("键盘帮回、评论和润色时，风格说明会随请求发给所选 AI。请勿填写私人信息。头像和名称仅保存在本机。",
                13, MUTED, false), 12);
        if (original != null) {
            String action = preset ? "恢复默认风格" : "删除人设";
            add(page, button(action, preset ? CLAY : skin.warning, WASH, v -> confirm(action)), 14);
        }
    }

    private EditText privateEditor(String hint, int lines, int limit) {
        EditText input = editor(hint, lines, lines + 2, false);
        privacy.watch(input);
        input.setGravity(Gravity.START | Gravity.TOP);
        input.setImeOptions(EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        input.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(limit)});
        return input;
    }

    private void selectIcon(int index) {
        icon = index;
        for (int i = 0; i < faces.getChildCount(); i++) {
            View item = faces.getChildAt(i);
            item.setSelected(i == icon);
            item.setBackground(round(i == icon ? SELECTED : CARD, 12));
        }
    }

    @Override public Object onRetainNonConfigurationInstance() {
        Bundle draft = new Bundle();
        if (name != null) draft.putString("name", name.getText().toString());
        draft.putString("style", style.getText().toString());
        draft.putInt("icon", icon);
        return draft;
    }

    private void save() {
        try {
            PersonaBook.Role role = book.save(original, name == null ? original.name : name.getText().toString(),
                    style.getText().toString(), icon, skin.id);
            Toast.makeText(this, "正在使用「" + role.name + "」", Toast.LENGTH_SHORT).show();
            finish();
        } catch (IllegalArgumentException invalid) {
            Toast.makeText(this, invalid.getMessage(), Toast.LENGTH_SHORT).show();
        }
    }

    private void confirm(String action) {
        String detail = original.preset ? "「" + original.name + "」将使用内置的说话风格。"
                : "删除「" + original.name + "」后无法恢复。" + (book.mode().equals(original.id) ? "键盘会恢复原语气。" : "");
        new Prompt.Builder(this).setTitle(action + "？").setMessage(detail)
                .setNegativeButton("取消", null).setPositiveButton(action, (dialog, which) -> {
                    book.resetOrDelete(original);
                    finish();
                }).show();
    }
}
