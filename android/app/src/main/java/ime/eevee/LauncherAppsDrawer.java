package ime.eevee;

import android.app.Activity;
import android.app.Dialog;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.text.Editable;
import android.text.InputType;
import android.text.TextUtils;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.widget.BaseAdapter;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ListView;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.Collections;
import java.util.List;
import java.util.function.Consumer;

import ime.eevee.LocalOpen.App;

/** Native-only search field. Its text and search results stay outside the script view. */
final class LauncherAppsDrawer extends Dialog {
    private final LauncherAppsStore store;
    private final EditText search;
    private final TextView web;

    void focusSearch() {
        search.requestFocus();
        search.post(() -> {
            if (isShowing()) getContext().getSystemService(android.view.inputmethod.InputMethodManager.class)
                    .showSoftInput(search, android.view.inputmethod.InputMethodManager.SHOW_IMPLICIT);
        });
    }
    private final ListView list;
    private final Adapter results = new Adapter();
    private List<App> inventory = Collections.emptyList();
    private List<App> matches = Collections.emptyList();

    LauncherAppsDrawer(Activity owner, LauncherAppsStore store, Consumer<App> open, Consumer<App> hold) {
        super(owner, android.R.style.Theme_Material_Dialog_NoActionBar);
        this.store = store;
        Window window = getWindow();
        window.setGravity(Gravity.BOTTOM);
        window.setBackgroundDrawable(new ColorDrawable(Color.TRANSPARENT));
        window.setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE);
        setCanceledOnTouchOutside(true);
        LinearLayout panel = new LinearLayout(getContext());
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setPadding(dp(18), dp(10), dp(18), dp(10));
        panel.setBackground(round(0xfb10213a, 26));
        LinearLayout header = new LinearLayout(getContext());
        header.setGravity(Gravity.CENTER_VERTICAL);
        TextView title = text(19, Color.WHITE);
        title.setText("全部应用");
        title.setTypeface(null, android.graphics.Typeface.BOLD);
        header.addView(title, new LinearLayout.LayoutParams(0, -2, 1));
        TextView close = text(15, 0xff80f3d0);
        close.setText("完成");
        close.setGravity(Gravity.CENTER);
        close.setOnClickListener(v -> dismiss());
        header.addView(close, dp(60), dp(48));
        panel.addView(header, -1, -2);
        LinearLayout entry = new LinearLayout(getContext());
        entry.setGravity(Gravity.CENTER_VERTICAL);
        entry.setBackground(round(0xff253750, 15));
        search = new EditText(getContext());
        search.setId(R.id.launcher_search);
        search.setSingleLine(true);
        search.setSaveEnabled(false);
        search.setHint("应用名、搜索词或网址");
        search.setHintTextColor(0xffa3aec1);
        search.setTextColor(Color.WHITE);
        search.setTextSize(15);
        search.setBackground(null);
        search.setPadding(dp(14), 0, dp(6), 0);
        search.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        search.setImeOptions(EditorInfo.IME_ACTION_SEARCH | EditorInfo.IME_FLAG_NO_EXTRACT_UI
                | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        entry.addView(search, new LinearLayout.LayoutParams(0, -1, 1));
        web = text(14, 0xff10213a);
        web.setGravity(Gravity.CENTER);
        web.setFocusable(true);
        web.setBackground(new RippleDrawable(ColorStateList.valueOf(0x4010213a), round(0xff80f3d0, 11), null));
        web.setOnClickListener(v -> openWeb(owner));
        LinearLayout.LayoutParams actionBox = new LinearLayout.LayoutParams(dp(78), -1);
        actionBox.setMargins(0, dp(4), dp(4), dp(4));
        entry.addView(web, actionBox);
        panel.addView(entry, -1, dp(48));
        FrameLayout body = new FrameLayout(getContext());
        panel.addView(body, new LinearLayout.LayoutParams(-1, 0, 1));
        list = new ListView(getContext());
        list.setAdapter(results);
        list.setDivider(null);
        list.setPadding(0, dp(8), 0, dp(8));
        list.setClipToPadding(false);
        body.addView(list, -1, -1);
        TextView empty = text(15, 0xffa3aec1);
        empty.setText("没有匹配的应用");
        empty.setGravity(Gravity.CENTER);
        body.addView(empty, -1, -1);
        list.setEmptyView(empty);
        list.setOnItemClickListener((parent, row, index, id) -> open.accept(results.getItem(index)));
        list.setOnItemLongClickListener((parent, row, index, id) -> {
            hold.accept(results.getItem(index));
            return true;
        });
        search.setOnEditorActionListener((v, action, event) -> {
            if (action != EditorInfo.IME_ACTION_SEARCH && (event == null || event.getKeyCode() != KeyEvent.KEYCODE_ENTER))
                return false;
            if (event != null && event.getAction() != KeyEvent.ACTION_UP) return true;
            App result = LauncherSearch.localResult(search.getText().toString(), matches);
            if (result != null) open.accept(result);
            else getContext().getSystemService(android.view.inputmethod.InputMethodManager.class)
                    .hideSoftInputFromWindow(search.getWindowToken(), 0);
            return true;
        });
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {}
            @Override public void afterTextChanged(Editable s) { filter(); }
        });
        setContentView(panel);
        window.setLayout(Math.min(dp(620), owner.getWindow().getDecorView().getWidth()),
                (int) (owner.getWindow().getDecorView().getHeight() * .85f));
    }

    void update(List<App> apps) {
        inventory = apps;
        filter();
    }

    private void filter() {
        String key = search.getText().toString().trim();
        matches = LauncherAppsStore.filter(inventory, key);
        boolean address = LauncherSearch.address(key, matches);
        web.setText(address ? "打开网址" : "搜网页");
        web.setContentDescription(key.isEmpty() ? "打开网页搜索" : address ? "打开公开网址" : "使用必应搜网页");
        results.notifyDataSetChanged();
        list.setSelection(0);
    }

    private void openWeb(Activity owner) {
        String key = search.getText().toString().trim();
        try {
            if (key.isEmpty()) LauncherSearch.openCentre(owner);
            else WebViewerActivity.open(owner, Collections.singletonList(LauncherSearch.page(key, matches)));
            dismiss();
        } catch (IOException invalid) {
            Toast.makeText(owner, invalid.getMessage(), Toast.LENGTH_SHORT).show();
        }
    }

    private final class Adapter extends BaseAdapter {
        @Override public int getCount() { return matches.size(); }
        @Override public App getItem(int position) { return matches.get(position); }
        @Override public long getItemId(int position) { return position; }
        @Override public View getView(int position, View reusable, ViewGroup parent) {
            Row row = reusable instanceof Row ? (Row) reusable : new Row();
            App item = getItem(position);
            row.title.setText(item.label);
            row.detail.setText(item.component.getPackageName());
            store.bind(row.icon, item);
            return row;
        }
    }

    private final class Row extends LinearLayout {
        final ImageView icon;
        final TextView title = text(16, Color.WHITE);
        final TextView detail = text(12, 0xffa3aec1);
        Row() {
            super(LauncherAppsDrawer.this.getContext());
            setGravity(Gravity.CENTER_VERTICAL);
            setPadding(dp(6), dp(10), dp(6), dp(10));
            icon = new ImageView(getContext());
            addView(icon, dp(42), dp(42));
            LinearLayout labels = new LinearLayout(getContext());
            labels.setOrientation(VERTICAL);
            labels.setPadding(dp(14), 0, 0, 0);
            labels.addView(title, -1, -2);
            labels.addView(detail, -1, -2);
            addView(labels, new LinearLayout.LayoutParams(0, -2, 1));
        }
    }

    private TextView text(int size, int color) {
        TextView view = new TextView(getContext());
        view.setTextSize(size);
        view.setTextColor(color);
        view.setSingleLine(true);
        view.setEllipsize(TextUtils.TruncateAt.END);
        return view;
    }

    private GradientDrawable round(int color, int radius) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setCornerRadius(dp(radius));
        drawable.setColor(color);
        return drawable;
    }

    private int dp(int value) { return Math.round(value * getContext().getResources().getDisplayMetrics().density); }
}
