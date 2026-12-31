package ime.eevee;

import android.app.Activity;
import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.InsetDrawable;
import android.text.SpannableString;
import android.text.Spanned;
import android.text.style.ForegroundColorSpan;
import android.text.style.RelativeSizeSpan;
import android.text.style.StyleSpan;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.Switch;

import java.util.EnumSet;
import java.util.regex.Pattern;

/** Source inspection only suggests controls. It never changes a grant or requests a system permission. */
final class DesktopAccess extends ActionSheet {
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

    private LinearLayout suggested, more;
    private Button expand;

    private DesktopAccess(Activity ui) { super(ui); }

    private void open(String source, boolean legacyTilt, String mode, java.util.function.Consumer<String> onSaved) {
        title("作品权限 · " + CodeBook.title(source), "", false);
        add(body, text("仅在桌面或预览可见时生效。修改代码后需重新授权。", 13, muted, false), 2);
        suggested = group();
        LinearLayout actions = row();
        add(body, actions, 10);
        more = group();
        more.setVisibility(View.GONE);
        EnumSet<Signal> requested = requestedSensors(source);
        EnumSet<Signal> enabled = DesktopSensors.inputs(null, DesktopSensors.selected(ui, source, legacyTilt));
        EnumSet<Signal> available = DesktopSensors.inputs(ui, -1);
        for (Signal s : available) {
            Switch item = option(s.title, s.description, requested.contains(s), enabled.contains(s));
            item.setOnCheckedChangeListener((v, on) -> {
                if (on) enabled.add(s);
                else enabled.remove(s);
            });
        }
        Switch sound = option("合成声音", SynthBus.level(ui) > 0 ? "在本机生成声音，无需录音"
                : "当前合成总音量已关闭，可在高级设置中调整",
                SynthBus.uses(source), SynthBus.prefs(ui).contains(SynthBus.key(source)));
        Switch art = option("图标自绘", "单独运行时可读取浏览过的各页应用名和图标，打开应用前需确认。组合时由伊布绘制。",
                ART.matcher(source).find(), DesktopTask.art(ui, source));
        Switch music = mode == null ? null : option("跟随手机播放的音乐",
                "需要录音权限来分析播放频谱。不启用麦克风，不保存音频。部分播放器不支持。",
                usesMusic(source), DesktopTask.LIVE.equals(mode));
        requested.removeAll(available);
        if (!requested.isEmpty()) note("本机暂不支持" + Signal.names(requested) + "。");
        if (suggested.getChildCount() == 0) suggested.setVisibility(View.GONE);
        if (more.getChildCount() > 0) {
            expand = button("更多可选权限", false, () -> {
                boolean open = more.getVisibility() == View.GONE;
                more.setVisibility(open ? View.VISIBLE : View.GONE);
                expand.setText(open ? "收起其他权限" : "更多可选权限");
            });
            expand.setSingleLine(false);
            actions.addView(expand, flex(0));
        }
        Button off = button("全部关闭", false, () -> {
            dismiss();
            save(ui, source, EnumSet.noneOf(Signal.class), false, false);
            onSaved.accept(mode == null ? null : DesktopTask.OFF);
        });
        off.setTextColor(ink);
        off.setSingleLine(false);
        actions.addView(off, flex(actions.getChildCount() == 0 ? 0 : 8));
        primary("保存选择", () -> {
            dismiss();
            save(ui, source, enabled, sound.isChecked(), art.isChecked());
            onSaved.accept(music == null ? null : music.isChecked() ? DesktopTask.LIVE
                    : DesktopTask.LIVE.equals(mode) ? DesktopTask.DEMO : mode);
        });
        show();
    }

    private Switch option(String title, String detail, boolean requested, boolean enabled) {
        // A single focusable switch lets the entire row toggle and exposes its state to TalkBack.
        Switch item = new Switch(ui);
        SpannableString label = new SpannableString(title + "\n" + detail);
        int start = title.length() + 1;
        label.setSpan(new StyleSpan(Typeface.BOLD), 0, title.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        label.setSpan(new RelativeSizeSpan(.84f), start, label.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        label.setSpan(new ForegroundColorSpan(muted), start, label.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        item.setText(label);
        item.setTextColor(ink);
        item.setTextSize(15);
        item.setSingleLine(false);
        item.setLineSpacing(dp(2), 1);
        item.setMinHeight(dp(58));
        item.setPadding(dp(10), dp(9), dp(4), dp(9));
        item.setShowText(false);
        item.setSwitchPadding(dp(12));
        item.setSwitchMinWidth(dp(44));
        item.setSplitTrack(false);
        GradientDrawable thumb = round(contrast, 9);
        thumb.setSize(dp(18), dp(18));
        item.setThumbDrawable(new InsetDrawable(thumb, dp(3)));
        GradientDrawable track = round(wash, 12);
        track.setSize(dp(44), dp(24));
        item.setTrackDrawable(track);
        int[][] states = {{android.R.attr.state_checked}, {}};
        item.setThumbTintList(new ColorStateList(states, new int[]{contrast, muted}));
        item.setTrackTintList(new ColorStateList(states, new int[]{accent, wash}));
        item.setFilterTouchesWhenObscured(true);
        item.setChecked(enabled);
        item(requested || enabled ? suggested : more).addView(item, -1, -2);
        return item;
    }
}
