package ime.eevee;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.text.SpannableString;
import android.text.Spanned;
import android.text.style.RelativeSizeSpan;
import android.view.View;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.util.EnumSet;
import java.util.regex.Pattern;

/** Source inspection only suggests controls. It never changes a grant or requests a system permission. */
final class DesktopAccess {
    private static final Pattern ART = Pattern.compile(
            "\\.\\s*art\\b|\\[\\s*['\"]art['\"]\\s*\\]|[{,]\\s*art\\s*[,}:=]");
    private static final String REVIEW = "reviewed_";
    private static final Pattern MUSIC = Pattern.compile("\\.\\s*music\\b|\\[\\s*['\"]music['\"]\\s*\\]|[{,]\\s*music\\s*[,}:=]");

    static boolean usesMusic(String source) {
        return source != null && MUSIC.matcher(source).find();
    }

    static boolean needsReview(Context c, String source) {
        if (!DesktopTask.uses(source)) return false;
        String key = SynthBus.key(source);
        if (DesktopSensors.prefs(c).getBoolean(REVIEW + key, false)) return false;
        // Honour choices from older versions even before the first combined review.
        if (SynthBus.uses(source) && !SynthBus.prefs(c).contains(key)) return true;
        if (ART.matcher(source).find() && !c.getSharedPreferences("desktop_art", Context.MODE_PRIVATE)
                .contains(key)) return true;
        if (DesktopSensors.prefs(c).contains(key)) return false;
        EnumSet<Signal> requested = requestedSensors(source);
        requested.retainAll(DesktopSensors.inputs(c, -1));
        if (requested.size() == 1 && requested.contains(Signal.TILT)) {
            for (DesktopTask current : DesktopTask.all(c))
                if (current.tilt && source.equals(current.source)) return false;
        }
        return !requested.isEmpty();
    }

    static EnumSet<Signal> requestedSensors(String source) {
        EnumSet<Signal> requested = Signal.requested(source);
        requested.retainAll(DesktopSensors.inputs(null, -1));
        return requested;
    }

    static String summary(String source) {
        java.util.List<String> items = new java.util.ArrayList<>();
        for (Signal input : requestedSensors(source)) items.add(input.title);
        if (SynthBus.uses(source)) items.add("合成声音");
        if (usesMusic(source)) items.add("音乐联动");
        if (ART.matcher(source).find()) items.add("图标自绘");
        return items.isEmpty() ? "预览时可以试用桌面手势" : "可选 · " + String.join("、", items);
    }

    static void save(Context c, String source, EnumSet<Signal> sensors, boolean sound, boolean art) {
        if (!DesktopTask.uses(source)) return;
        String key = SynthBus.key(source);
        DesktopSensors.save(c, key, sensors);
        DesktopTask.art(c, source, art);
        SynthBus.allow(c, key, CodeBook.title(source), sound);
        // SynthBus removes its key on mute. Remember explicit declines independently.
        DesktopSensors.prefs(c).edit().putBoolean(REVIEW + key, true).apply();
    }

    static void show(Activity ui, String source, boolean legacyTilt, Runnable onSaved) {
        show(ui, source, legacyTilt, null, ignored -> onSaved.run());
    }

    static void show(Activity ui, String source, boolean legacyTilt, String mode,
                     java.util.function.Consumer<String> onSaved) {
        if (!DesktopTask.uses(source)) return;
        new DesktopAccess(ui).open(source, legacyTilt, mode, onSaved);
    }

    private final Activity ui;
    private final LinearLayout body, more;
    private final int gap;

    private DesktopAccess(Activity ui) {
        this.ui = ui;
        gap = Math.round(8 * ui.getResources().getDisplayMetrics().density);
        body = new LinearLayout(ui);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(gap * 3, gap, gap * 3, gap);
        more = new LinearLayout(ui);
        more.setOrientation(LinearLayout.VERTICAL);
    }

    private void open(String source, boolean legacyTilt, String mode, java.util.function.Consumer<String> onSaved) {
        note("仅在桌面或预览可见时使用。全部可选，修改代码后需重新授权。");
        EnumSet<Signal> requested = requestedSensors(source);
        EnumSet<Signal> enabled = DesktopSensors.inputs(null, DesktopSensors.selected(ui, source, legacyTilt));
        EnumSet<Signal> available = DesktopSensors.inputs(ui, -1);
        for (Signal s : available) {
            CheckBox item = option(s.title, s.description, requested.contains(s), enabled.contains(s));
            item.setOnCheckedChangeListener((v, on) -> {
                if (on) enabled.add(s);
                else enabled.remove(s);
            });
        }
        CheckBox sound = option("合成声音", SynthBus.level(ui) > 0 ? "在本机生成声音，无需录音"
                : "当前合成总音量已关闭，可在高级设置中调整",
                SynthBus.uses(source), SynthBus.prefs(ui).contains(SynthBus.key(source)));
        CheckBox art = option("图标自绘", "单独运行时可读取浏览过的每页应用名称和图标，打开应用需确认。多项同时运行时由伊布统一绘制。",
                ART.matcher(source).find(), DesktopTask.art(ui, source));
        CheckBox music = mode == null ? null : option("跟随手机播放的音乐",
                "需要系统录音权限。只分析播放频谱，不打开麦克风，不保存音频。部分播放器可能没有信号。",
                usesMusic(source), DesktopTask.LIVE.equals(mode));
        requested.removeAll(available);
        if (!requested.isEmpty()) note("本机暂不支持" + Signal.names(requested) + "。");
        if (more.getChildCount() > 0) {
            Button expand = new Button(ui, null, android.R.attr.borderlessButtonStyle);
            expand.setMinHeight(gap * 6);
            expand.setText("更多可选权限");
            more.setVisibility(View.GONE);
            expand.setOnClickListener(v -> {
                boolean open = more.getVisibility() == View.GONE;
                more.setVisibility(open ? View.VISIBLE : View.GONE);
                expand.setText(open ? "收起其他权限" : "更多可选权限");
            });
            body.addView(expand, -1, -2);
            body.addView(more, -1, -2);
        }
        ScrollView scroll = new ScrollView(ui);
        scroll.addView(body);
        AlertDialog dialog = new AlertDialog.Builder(ui).setTitle(CodeBook.title(source) + " · 作品权限")
                .setView(scroll).setNegativeButton("取消", null)
                .setNeutralButton("全部关闭", (d, w) -> {
                    save(ui, source, EnumSet.noneOf(Signal.class), false, false);
                    onSaved.accept(mode == null ? null : DesktopTask.OFF);
                })
                .setPositiveButton("保存选择", (d, w) -> {
                    save(ui, source, enabled, sound.isChecked(), art.isChecked());
                    onSaved.accept(music == null ? null : music.isChecked() ? DesktopTask.LIVE
                            : DesktopTask.LIVE.equals(mode) ? DesktopTask.DEMO : mode);
                }).show();
        MiniService.protect(dialog);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void note(String message) {
        TextView note = new TextView(ui);
        note.setText(message);
        note.setTextSize(14);
        note.setAlpha(.8f);
        note.setPadding(0, gap, 0, gap);
        body.addView(note, -1, -2);
    }

    private CheckBox option(String title, String detail, boolean suggested, boolean enabled) {
        CheckBox item = new CheckBox(ui);
        SpannableString label = new SpannableString(title + "\n" + detail);
        label.setSpan(new RelativeSizeSpan(.82f), title.length() + 1, label.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        item.setText(label);
        item.setTextSize(16);
        item.setMinHeight(gap * 7);
        item.setPadding(gap, gap, 0, gap);
        item.setFilterTouchesWhenObscured(true);
        item.setChecked(enabled);
        (suggested || enabled ? body : more).addView(item, -1, -2);
        return item;
    }
}
