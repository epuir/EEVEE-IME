package ime.eevee;

import android.app.TimePickerDialog;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.RenderEffect;
import android.graphics.Shader;
import android.graphics.drawable.GradientDrawable;
import android.hardware.input.InputManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.EnumSet;
import java.util.List;
import ime.eevee.FilterDesign.Layer;

public final class FilterCenterActivity extends Page {
    private static final int NOTIFY = 89;
    private static final String OPEN = "(?:打开|进入|查看)?(?:全局|屏幕|桌面)?滤镜(?:中心)?";
    private final Runnable refresh = this::status;
    private final Runnable toneRefresh = this::toneStatus;
    private List<FilterDesign> saved;
    private final Button[] tabs = new Button[2];
    private final List<FilterDesign> presets = FilterDesign.presets();
    private SharedPreferences prefs;
    private ScreenFilterView preview;
    private ImageView art;
    private FrameLayout sample;
    private SystemTone simulated;
    private FilterDesign draft, alternate, before;
    private FilterPlan pending;
    private LinearLayout body, strength, live, tonePanel;
    private Button apply, options, compare, trial;
    private TextView name, detail;
    private int tab, start, end, blur;
    private boolean original, waiting, pendingTrial;

    private static final String TONE = "(?i)(?:打开|进入|查看)?(?:ADB\\s*增强|系统)调色(?:模式)?";

    static boolean matches(String text) {
        return opensPanel(text)
                || text.matches("(?is).*(?:系统调色|系统暖色|系统灰度|系统饱和度|ADB\\s*增强调色).*")
                || text.matches(".*(?:暖色|冷色|夜间|护眼|复古|电影|暗角|胶片|颗粒)滤镜")
                || (text.contains("滤镜") && text.matches("(?s).*(全屏|桌面|全局|屏幕|加个|做个|生成|叠加|设计|调个|给我|帮我).*"));
    }

    static boolean opensPanel(String command) {
        return command.matches(OPEN) || command.matches(TONE);
    }

    static void open(Context context, String command) {
        context.startActivity(new Intent(context, FilterCenterActivity.class)
                .putExtra("editTone", command.matches(TONE) && command.toUpperCase(java.util.Locale.ROOT).contains("ADB"))
                .putExtra("display", command.matches(TONE) && command.contains("系统")));
    }

    @Override protected void onCreate(Bundle stateBundle) {
        super.onCreate(stateBundle);
        setup();
        prefs = FilterBook.prefs(this);
        FilterPlan plan = FilterPlan.decode(prefs.getString("draft", null));
        if (plan == null) plan = TaskSession.filters;
        if (plan == null) plan = new FilterPlan(presets.get(1), null, 22 * 60, 7 * 60, 0);
        draft = plan.main;
        alternate = plan.alternate;
        boolean gray = getIntent().getBooleanExtra("grayDraft", false);
        boolean edit = getIntent().getBooleanExtra("editTone", false);
        if (stateBundle == null && (gray || edit) && Build.VERSION.SDK_INT >= 30) EffectPrefs.enhanced(this, true);
        if (stateBundle == null && gray && enhanced()) {
            draft = new FilterDesign("全屏黑白", 100, Collections.emptyList(), new SystemTone(0, 0, null, 0));
            alternate = null;
        }
        start = plan.start;
        end = plan.end;
        blur = gray && enhanced() && stateBundle == null ? 0 : plan.blur;
        saved = FilterBook.items(this);
        String imported = getIntent().getStringExtra("importFilter");
        if (stateBundle == null && imported != null) {
            try {
                FilterDesign recipe = FilterDesign.parse(imported);
                before = draft;
                draft = recipe;
            } catch (IOException invalid) { notice(invalid.getMessage()); }
        }
        String selected = getIntent().getStringExtra("savedFilter");
        if (stateBundle == null && selected != null) {
            for (FilterDesign item : saved) if (selected.equals(item.title)) {
                before = draft;
                draft = item;
                break;
            }
            if (before == null) notice("这份滤镜收藏已移除");
        }
        LinearLayout heading = header("全局滤镜中心");
        heading.addView(button("图片试色", CLAY, WASH, v -> startActivity(new Intent(this, PhotoLabActivity.class))));
        new OverlayResumeRow(this);
        live = row();
        add(page, live, 8);
        preview = new ScreenFilterView(this, (tone, data) -> {
            if (!original && enhanced() && draft.tone == tone) simulate(tone.resolved(data));
        });
        FrameLayout hero = addScene(page, preview, 151);
        ((LinearLayout.LayoutParams) hero.getLayoutParams()).topMargin = dp(8);
        LinearLayout caption = row();
        caption.setBackground(new GradientDrawable(GradientDrawable.Orientation.BOTTOM_TOP,
                new int[]{0xcc101630, 0x00101630}));
        caption.setPadding(dp(14), dp(20), dp(9), dp(7));
        name = text("", 18, android.graphics.Color.WHITE, true);
        name.setMaxLines(2);
        flex(caption, name, 0);
        compare = button("看原图", android.graphics.Color.WHITE, 0x77122239, v -> showOriginal(!original));
        caption.addView(compare);
        hero.addView(caption, new FrameLayout.LayoutParams(-1, -2, Gravity.BOTTOM));
        strength = column();
        add(page, strength, 4);
        LinearLayout actions = row();
        options = button("", CLAY, WASH, v -> schedule());
        apply = button("", ON_ACCENT, CLAY, v -> confirm(false));
        flex(actions, options, 0);
        flex(actions, apply, 8);
        add(page, actions, 2);
        detail = text("", 13, MUTED, false);
        LinearLayout info = row();
        flex(info, detail, 0);
        trial = button("试用 10 秒", CLAY, WASH, v -> confirm(true));
        info.addView(trial);
        add(page, info, 7);
        tonePanel = column();
        add(page, tonePanel, 8);

        LinearLayout choices = row();
        surface(choices, SAND, 13);
        choices.setPadding(dp(3), dp(3), dp(3), dp(3));
        String[] names = {"预设", "调图层"};
        for (int i = 0; i < tabs.length; i++) {
            int index = i;
            tabs[i] = button(names[i], CLAY, SAND, v -> { tab = index; render(); });
            flex(choices, tabs[i], 0);
        }
        add(page, choices, 12);
        body = column();
        add(page, body, 5);
        if (stateBundle != null) {
            tab = stateBundle.getInt("tab") == 1 ? 1 : 0;
            pending = FilterPlan.decode(stateBundle.getString("pending"));
            pendingTrial = stateBundle.getBoolean("pendingTrial");
        }
        render();
        if (stateBundle == null) {
            if (edit && enhanced()) ToneDialog.show(this, draft, this::select);
            else if (getIntent().getBooleanExtra("display", false) || (gray || edit) && !enhanced())
                DisplayControls.show(this);
        }
        add(page, text("通用模式无需调试或连接 Wi-Fi。全屏灰度请到「显示与亮度」设置。照片 LUT 和像素化请用「图片试色」。", 13, MUTED, false), 14);
    }

    FrameLayout addScene(LinearLayout parent, ScreenFilterView filter, int height) {
        FrameLayout box = new FrameLayout(this);
        box.setBackground(round(0xff253350, 16));
        box.setClipToOutline(true);
        ImageView image = new ImageView(this);
        image.setScaleType(ImageView.ScaleType.CENTER_CROP);
        image.setImageResource(R.drawable.fx_sail);
        FrameLayout scene = box;
        if (filter == preview) {
            art = image;
            scene = sample = new FrameLayout(this);
            box.addView(scene, -1, -1);
        }
        scene.addView(image, -1, -1);
        filter.setAlpha(OverlayService.filterOpacity(Build.VERSION.SDK_INT >= 31
                ? getSystemService(InputManager.class).getMaximumObscuringOpacityForTouch() : 1f));
        scene.addView(filter, -1, -1);
        parent.addView(box, -1, dp(height));
        return box;
    }

    private void simulate(SystemTone tone) {
        if (java.util.Objects.equals(simulated, tone)) return;
        simulated = tone;
        ToneDialog.preview(sample, tone);
    }

    private void showOriginal(boolean value) {
        original = value;
        simulate(value || !enhanced() ? null : draft.tone);
        preview.setVisibility(original ? View.INVISIBLE : View.VISIBLE);
        compare.setText(original ? "看滤镜" : "看原图");
        if (Build.VERSION.SDK_INT >= 31) {
            art.setRenderEffect(!original && blur > 0 && canBlur()
                    ? RenderEffect.createBlurEffect(blur, blur, Shader.TileMode.CLAMP) : null);
        }
    }

    private void render() {
        showOriginal(false);
        name.setText(draft.title);
        preview.setFilter(visibleDraft());
        strength.removeAllViews();
        LinearLayout controls = row();
        flex(controls, FilterLayerDialog.slider(this, "图层", 0, 100, draft.strength, n -> {
            draft = new FilterDesign(draft.title, n, draft.layers, draft.tone);
            preview.setFilter(visibleDraft());
            if (original) showOriginal(false);
        }), 0);
        controls.addView(button("收藏", CLAY, PAPER, v -> saveRecipe()));
        add(strength, controls, 0);
        options.setText(alternate != null ? "定时已设" : blur > 0 ? "柔焦 " + blur : "定时与柔焦");
        String summary = draft.layers.size() + " 层 · " + signals(visibleDraft())
                + (alternate == null ? "" : "\n" + FilterPlan.clock(start) + " – " + FilterPlan.clock(end)
                + " 切换为「" + alternate.title + "」")
                + (blur == 0 ? "" : " · 柔焦 " + blur + (canBlur() ? "" : "（系统不可用）"));
        detail.setText(summary);
        status();
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(i == tab);
            surface(tabs[i], i == tab ? CARD : SAND, 10);
        }
        body.removeAllViews();
        if (tab == 0) renderPresets();
        else renderLayers();
        LinearLayout tools = row();
        Button undo = button("撤销", CLAY, WASH, v -> select(before));
        undo.setEnabled(before != null);
        undo.setAlpha(before == null ? .45f : 1f);
        flex(tools, undo, 0);
        flex(tools, button("配方 JSON", CLAY, WASH, v -> json()), 8);
        add(body, tools, 10);
        add(body, button("去终端修改", CLAY, WASH,
                v -> TerminalCompose.editFilter(this, visibleDraft(), "")), 8);
    }

    private String signals(FilterDesign design) {
        EnumSet<Signal> sensors = EnumSet.noneOf(Signal.class);
        if (design.tone != null && design.tone.signal != null && design.tone.react != 0)
            sensors.add(design.tone.signal);
        for (Layer layer : design.layers) if (layer.signal != null && layer.react != 0) sensors.add(layer.signal);
        ArrayList<String> names = new ArrayList<>();
        for (Signal s : sensors) names.add(s.title + (s.supported(this) ? "" : "（本机不可用）"));
        return names.isEmpty() ? "未联动传感器" : "联动 " + String.join("、", names);
    }

    private boolean enhanced() { return EffectPrefs.enhanced(this); }

    private FilterDesign visibleDraft() {
        return enhanced() || draft.tone == null ? draft : draft.withTone(null);
    }

    private void switchMode(boolean enable) {
        if (enable == enhanced()) return;
        if (enable && Build.VERSION.SDK_INT < 30) {
            notice("本机无线调试需要 Android 11 或以上，可用通用模式");
            return;
        }
        if (!enable && TaskSession.filters != null && TaskSession.filters.hasTone()) {
            if (ToneSession.restoring()) { notice("请等待系统原色恢复后再切换"); return; }
            new Prompt.Builder(this).setTitle("切换到免调试模式？")
                    .setMessage("将停止系统调色与其定时联动，尝试通过原 ADB 连接恢复原色。悬浮图层和原配方保留。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("恢复并切换", (d, w) -> {
                        ToneSession.restoreNow(this);
                        setMode(false);
                    }).show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        } else setMode(enable);
    }

    private void setMode(boolean enable) {
        ToneSession.forgetProbe();
        EffectPrefs.enhanced(this, enable);
        render();
    }

    private void enhancedControls() {
        LinearLayout controls = row();
        Button edit = button("ADB 增强调色", CLAY, draft.tone == null ? WASH : SELECTED,
                v -> ToneDialog.show(this, draft, this::select));
        flex(controls, edit, 0);
        Button probe = button(ToneSession.checking() ? "检测中" : "检测", CLAY, WASH,
                v -> ToneSession.probe(this));
        probe.setEnabled(!ToneSession.checking());
        probe.setFilterTouchesWhenObscured(true);
        Button bridge = button("本机 ADB", CLAY, WASH, v -> openBridge(this));
        for (Button action : new Button[]{probe, bridge}) {
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-2, -2);
            lp.setMarginStart(dp(6));
            controls.addView(action, lp);
        }
        add(tonePanel, controls, 6);
        if (draft.tone != null || (alternate != null && alternate.tone != null))
            add(tonePanel, text("模拟预览" + plan().toneSummary(), 13, CLAY, true), 5);
        String info = ToneSession.capabilities();
        add(tonePanel, text(info.isEmpty() ? "点「检测」后，AI 才能使用本机支持的系统调色项。" : info, 13, MUTED, false), 5);
    }

    private void toneStatus() {
        tonePanel.removeAllViews();
        boolean adb = enhanced();
        LinearLayout modes = row();
        surface(modes, SAND, 13);
        modes.setPadding(dp(3), dp(3), dp(3), dp(3));
        Button normal = button("通用 · 免调试", adb ? MUTED : CLAY, adb ? SAND : CARD, v -> switchMode(false));
        Button extra = button("ADB 增强", adb ? CLAY : MUTED, adb ? CARD : SAND, v -> switchMode(true));
        normal.setSelected(!adb);
        extra.setSelected(adb);
        flex(modes, normal, 0);
        flex(modes, extra, 0);
        add(tonePanel, modes, 0);
        LinearLayout tools = row();
        flex(tools, button("本机能力", CLAY, WASH, v -> VisualCapabilities.capture(this).show(this)), 0);
        flex(tools, button("显示与亮度", CLAY, WASH, v -> DisplayControls.show(this)), 5);
        flex(tools, button("快捷开关", CLAY, WASH, v -> FilterTileService.requestAdd(this)), 5);
        add(tonePanel, tools, 6);
        if (adb) enhancedControls();
        else if (plan().hasTone()) add(tonePanel, text("仅预览和应用悬浮图层。原配方的系统调色保留在 ADB 增强中。", 13, CLAY, true), 5);
        boolean active = TaskSession.filters != null && TaskSession.filters.hasTone();
        boolean savedTone = ToneSettings.pending(this);
        if ((adb || savedTone || ToneSession.restoring()) && !ToneSession.status().isEmpty())
            add(tonePanel, text(ToneSession.status(), 13, CLAY, false), 5);
        if (savedTone && !active && !ToneSession.restoring())
            add(tonePanel, text("系统调色尚未还原。请保持无线调试连接，点下方按钮恢复。", 13, CLAY, true), 5);
        if (savedTone || active || ToneSession.restoring()) {
            Button restore = button(ToneSession.restoring() ? "正在恢复…" : "一键恢复原色", ON_ACCENT, CLAY,
                    v -> ToneSession.restoreNow(this));
            restore.setEnabled(!ToneSession.restoring());
            add(tonePanel, restore, 6);
            add(tonePanel, text("停止系统调色和它的定时联动，保留悬浮图层。", 12, MUTED, false), 3);
        }
    }

    private void status() {
        toneStatus();
        live.removeAllViews();
        FilterPlan plan = TaskSession.filters;
        boolean both = TaskSession.desktop && TaskSession.effect != null;
        trial.setVisibility(plan == null && !both ? View.VISIBLE : View.GONE);
        live.setVisibility(plan != null || both ? View.VISIBLE : View.GONE);
        apply.setText(plan == null ? "应用到全屏" : "更新全屏滤镜");
        if (plan == null && !both) return;
        String label = plan == null ? "" : (TaskSession.filtersPaused ? "已暂停 " : "全局 · ") + plan.now().title;
        if (both) label += (plan == null ? "" : "\n") + "特效 · " + TaskSession.effect.title + (TaskSession.paused ? "（暂停）" : "");
        flex(live, text(label, 14, INK, true), 0);
        if (plan != null) {
            live.addView(button(TaskSession.filtersPaused ? "继续" : "暂停", CLAY, WASH,
                    v -> TaskSession.filters(plan, !TaskSession.filtersPaused)));
            live.addView(button("关滤镜", CLAY, SAND, v -> TaskSession.filters(null, false)));
        }
        if (waiting && plan != null && pending != null && plan.encode().equals(pending.encode())) {
            waiting = false;
            pending = null;
            moveTaskToBack(true);
        }
    }

    private void select(FilterDesign next) {
        if (next == null) return;
        before = draft;
        draft = next;
        render();
        scroll.post(() -> scroll.smoothScrollTo(0, 0));
    }

    private void renderPresets() {
        if (!saved.isEmpty()) {
            add(body, text("我的收藏 · 长按移除", 13, MUTED, false), 6);
            grid(saved, true);
            add(body, text("内置预设", 13, MUTED, false), 10);
        }
        grid(presets, false);
    }

    private void grid(List<FilterDesign> recipes, boolean favorite) {
        LinearLayout row = null;
        for (int i = 0; i < recipes.size(); i++) {
            if (i % 2 == 0) {
                row = row();
                add(body, row, 7);
            }
            FilterDesign recipe = recipes.get(i);
            LinearLayout card = row();
            boolean selected = recipe.encode().equals(draft.encode());
            surface(card, selected ? SELECTED : WASH, 12);
            card.setPadding(dp(9), dp(10), dp(8), dp(10));
            Layer first = recipe.layers.get(0);
            int second = recipe.layers.size() > 1 ? recipe.layers.get(1).color : first.color2;
            View chip = new View(this);
            GradientDrawable sample = new GradientDrawable(GradientDrawable.Orientation.TL_BR,
                    new int[]{first.color, first.color2, second});
            sample.setCornerRadius(dp(10));
            chip.setBackground(sample);
            card.addView(chip, dp(30), dp(36));
            LinearLayout description = column();
            add(description, text(recipe.title, 14, INK, true), 0);
            String tag = recipe.layers.size() + " 层";
            if (recipe.tone != null) tag += " · ADB";
            for (Layer l : recipe.layers) if (l.signal != null && l.react != 0) {
                tag += " · " + l.signal.title;
                break;
            }
            add(description, text(tag, 12, MUTED, false), 1);
            flex(card, description, 8);
            card.setOnClickListener(v -> select(recipe));
            if (favorite) card.setOnLongClickListener(v -> {
                new Prompt.Builder(this).setTitle("移除「" + recipe.title + "」？")
                        .setPositiveButton("移除", (d, w) -> {
                            FilterBook.remove(this, recipe.title);
                            saved = FilterBook.items(this);
                            render();
                        })
                        .setNegativeButton("取消", null).show();
                return true;
            });
            flex(row, card, i % 2 == 0 ? 0 : 8);
        }
        if (recipes.size() % 2 != 0) flex(row, new View(this), 8);
    }

    private void saveRecipe() {
        EditText title = editor("配方名称", 1, 1, false);
        title.setSingleLine();
        title.setText(draft.title);
        title.selectAll();
        Prompt dialog = new Prompt.Builder(this).setTitle("收藏配方").setView(title)
                .setMessage("最多保留 12 个。使用已有名称会更新该收藏。")
                .setNegativeButton("取消", null).setPositiveButton("收藏", null).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            String label = title.getText().toString().trim();
            if (!FilterDesign.validTitle(label)) { title.setError("请输入 1 至 24 个字，避免特殊符号"); return; }
            FilterDesign recipe = new FilterDesign(label, draft.strength, draft.layers, draft.tone);
            if (!FilterBook.save(this, recipe)) { title.setError("请先长按移除一个收藏"); return; }
            draft = recipe;
            saved = FilterBook.items(this);
            tab = 0;
            render();
            dialog.dismiss();
        });
    }

    private void renderLayers() {
        LinearLayout commands = row();
        flex(commands, button("添加图层", CLAY, WASH, v -> {
            if (draft.layers.size() >= FilterDesign.MAX_LAYERS) { notice("最多叠加 " + FilterDesign.MAX_LAYERS + " 层"); return; }
            String[] names = new String[FilterDesign.TYPES.length];
            for (int i = 0; i < names.length; i++) names[i] = FilterDesign.label(FilterDesign.TYPES[i]);
            new Prompt.Builder(this).setTitle("添加到最上方").setItems(names, (d, w) ->
                    new FilterLayerDialog(this, draft, draft.layers.size(),
                            FilterDesign.defaultLayer(FilterDesign.TYPES[w]), this::select)).show();
        }), 0);
        flex(commands, button("叠加配方", CLAY, WASH, v -> pickRecipe(other -> {
            if (other.layers.size() + draft.layers.size() > FilterDesign.MAX_LAYERS) {
                notice("合计超过 " + FilterDesign.MAX_LAYERS + " 层，请先移除部分图层");
                return;
            }
            List<Layer> layers = new ArrayList<>(draft.layers);
            layers.addAll(other.layers);
            SystemTone current = draft.tone;
            if (current != null && other.tone != null && !current.equals(other.tone)) {
                new Prompt.Builder(this).setTitle("保留哪组系统调色？")
                        .setItems(new String[]{"当前 · " + current.summary(), "叠加 · " + other.tone.summary()},
                                (dialog, which) -> select(new FilterDesign(draft.title, draft.strength, layers,
                                        which == 0 ? current : other.tone))).show();
            } else select(new FilterDesign(draft.title, draft.strength, layers, current != null ? current : other.tone));
        })), 8);
        add(body, commands, 5);
        add(body, text("从上到下列出。点图层可改颜色、动速和联动。", 13, MUTED, false), 8);
        for (int i = draft.layers.size() - 1; i >= 0; i--) {
            final int index = i;
            Layer layer = draft.layers.get(i);
            String label = FilterDesign.label(layer.type) + "  " + layer.opacity + "%"
                    + (layer.signal == null ? "" : "\n" + layer.signal.title);
            LinearLayout row = row();
            Button edit = button(label, INK, WASH, v -> new FilterLayerDialog(this, draft, index, layer, this::select));
            GradientDrawable swatch = new GradientDrawable(GradientDrawable.Orientation.LEFT_RIGHT,
                    new int[]{layer.color, layer.type.equals("tint") ? layer.color : layer.color2});
            swatch.setCornerRadius(dp(6));
            swatch.setBounds(0, 0, dp(24), dp(24));
            edit.setCompoundDrawablesRelative(swatch, null, null, null);
            flex(row, edit, 0);
            Button up = button("上移", CLAY, WASH, v -> {
                List<Layer> layers = new ArrayList<>(draft.layers);
                Collections.swap(layers, index, index + 1);
                select(new FilterDesign(draft.title, draft.strength, layers, draft.tone));
            });
            if (index == draft.layers.size() - 1) up.setVisibility(View.INVISIBLE);
            row.addView(up);
            Button remove = button("移除", CLAY, PAPER, v -> {
                List<Layer> layers = new ArrayList<>(draft.layers);
                layers.remove(index);
                select(new FilterDesign(draft.title, draft.strength, layers, draft.tone));
            });
            if (draft.layers.size() == 1) remove.setVisibility(View.GONE);
            row.addView(remove);
            add(body, row, 5);
        }
    }

    private void pickRecipe(java.util.function.Consumer<FilterDesign> picked) {
        List<FilterDesign> choices = new ArrayList<>(saved);
        choices.addAll(presets);
        String[] labels = new String[choices.size()];
        for (int i = 0; i < labels.length; i++) {
            FilterDesign design = choices.get(i);
            labels[i] = (i < saved.size() ? "★ " : "") + design.title + " · " + design.layers.size() + " 层"
                    + (design.tone == null ? "" : " · ADB");
        }
        new Prompt.Builder(this).setTitle("选择配方").setItems(labels, (d, w) -> picked.accept(choices.get(w))).show();
    }

    private void json() {
        EditText code = editor("粘贴 JSON 配方", 5, 10, true);
        code.setText(draft.encode());
        code.selectAll();
        Prompt dialog = new Prompt.Builder(this).setTitle("复制或导入配方").setView(code)
                .setPositiveButton("本机预览", null).setNegativeButton("取消", null).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            try {
                FilterDesign result = FilterDesign.parse(code.getText().toString());
                dialog.dismiss();
                select(result);
            } catch (IOException failure) { code.setError(failure.getMessage()); }
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        if (request != TerminalCompose.EDIT_FILTER) {
            super.onActivityResult(request, result, data);
            return;
        }
        if (result != RESULT_OK || data == null) return;
        try {
            // Changes are only previews. Keep the old draft for undo and require
            // the normal full-screen confirmation even when an overlay is active.
            select(FilterDesign.parse(TerminalCompose.takeOutput(this, data)));
            String note = TerminalCompose.note(data);
            if (!note.isEmpty()) notice(note);
        } catch (IOException invalid) { notice(invalid.getMessage()); }
    }

    private boolean canBlur() {
        return VisualCapabilities.blur(this);
    }

    private void schedule() {
        LinearLayout panel = column();
        panel.setPadding(dp(20), dp(8), dp(20), 0);
        CheckBox enable = new CheckBox(this);
        enable.setText("每天在指定时段切换滤镜");
        enable.setChecked(alternate != null);
        add(panel, enable, 0);
        FilterDesign[] other = {alternate == null ? presets.get(0) : alternate};
        int[] values = {start, end, blur};
        LinearLayout times = row();
        for (int i = 0; i < 2; i++) {
            int index = i;
            Button clock = button(FilterPlan.clock(values[i]), CLAY, WASH, null);
            clock.setOnClickListener(v -> new TimePickerDialog(this, (t, hour, minute) -> {
                values[index] = hour * 60 + minute;
                clock.setText(FilterPlan.clock(values[index]));
            }, values[index] / 60, values[index] % 60, true).show());
            if (i == 1) times.addView(text("  至  ", 14, INK, false));
            flex(times, clock, 0);
        }
        add(panel, times, 6);
        Button pick = button(other[0].title, CLAY, WASH, null);
        pick.setOnClickListener(v -> pickRecipe(chosen -> {
            other[0] = chosen;
            pick.setText(chosen.title);
        }));
        add(panel, pick, 6);
        enable.setOnCheckedChangeListener((v, on) -> {
            times.setVisibility(on ? View.VISIBLE : View.GONE);
            pick.setVisibility(on ? View.VISIBLE : View.GONE);
        });
        times.setVisibility(enable.isChecked() ? View.VISIBLE : View.GONE);
        pick.setVisibility(times.getVisibility());
        add(panel, text("其余时间使用主配方。仅在全局滤镜运行期间切换。", 13, MUTED, false), 8);
        boolean available = canBlur();
        if (available || blur > 0) add(panel, FilterLayerDialog.slider(this, "柔焦", 0, FilterPlan.MAX_BLUR, blur, n -> values[2] = n), 8);
        add(panel, text(available ? "柔焦由系统模糊下层画面，可能影响文字清晰度，设为 0 可关闭。"
                : "当前系统未启用跨窗口模糊，柔焦暂不可用。", 13, MUTED, false), 6);
        Prompt dialog = new Prompt.Builder(this).setTitle("定时与柔焦").setView(panel)
                .setNegativeButton("取消", null).setPositiveButton("保留", null).show();
        dialog.getButton(Prompt.BUTTON_POSITIVE).setOnClickListener(v -> {
            if (enable.isChecked() && values[0] == values[1]) { notice("开始和结束时间不能相同"); return; }
            alternate = enable.isChecked() ? other[0] : null;
            if (values[0] != values[1]) { start = values[0]; end = values[1]; }
            blur = values[2];
            dialog.dismiss();
            render();
        });
    }

    private FilterPlan plan() { return new FilterPlan(draft, alternate, start, end, blur); }

    private void confirm(boolean testing) {
        if (TouchTrialService.running()) { notice("请先在通知栏关闭全局跟手试用"); return; }
        FilterPlan available = new FilterPlan(draft, alternate, start, end, canBlur() ? blur : 0);
        FilterPlan proposed = testing ? available.trial() : enhanced() ? available : available.withoutTone();
        if (proposed == null && available.hasTone() && !enhanced()) {
            notice("这份配方只有系统调色，可到系统设置调整或切到 ADB 增强");
            DisplayControls.show(this);
            return;
        }
        if (proposed == null || !proposed.hasTone() && proposed.blur == 0
                && !FilterPlan.draws(proposed.main) && !FilterPlan.draws(proposed.alternate)) {
            notice("当前没有可见图层，请先选一个滤镜或调高图层强度");
            return;
        }
        if (!Settings.canDrawOverlays(this)) {
            new Prompt.Builder(this).setTitle("允许显示在其他应用上层")
                    .setMessage("在系统列表选择「伊布输入法」并开启权限。返回后再点应用。滤镜不读取屏幕，不拦截触摸。")
                    .setPositiveButton("去设置", (d, w) -> {
                        try {
                            Intent settings = new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
                            if (Build.VERSION.SDK_INT < 30) settings.setData(Uri.parse("package:" + getPackageName()));
                            startActivity(settings);
                        } catch (ActivityNotFoundException | SecurityException missing) {
                            notice("请在系统设置的特殊应用权限中允许悬浮窗");
                        }
                    }).setNegativeButton("取消", null).show();
            return;
        }
        if (testing) {
            new Prompt.Builder(this).setTitle("试用 10 秒，检查点击穿透")
                    .setMessage("返回桌面后，左右滑动并点开一个图标。即使桌面没有反应，10 秒后也会自动关闭滤镜。\n\n只试用「"
                            + proposed.main.title + "」的悬浮图层和柔焦，不连接 ADB，不修改系统颜色。")
                    .setNegativeButton("取消", null)
                    .setPositiveButton("开始试用", (d, w) -> applyPlan(proposed, true))
                    .show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            return;
        }
        FilterPlan layers = proposed.withoutTone();
        Prompt.Builder dialog = new Prompt.Builder(this)
                .setTitle(proposed.hasTone() ? "应用滤镜和系统调色？" : "应用全局滤镜？")
                .setMessage("主配方「" + proposed.main.title + "」" + signals(proposed.main)
                        + (alternate == null ? "" : "\n" + FilterPlan.clock(start) + " – " + FilterPlan.clock(end)
                        + " 使用「" + proposed.alternate.title + "」" + signals(proposed.alternate))
                        + (proposed.blur > 0 ? "\n系统柔焦 " + proposed.blur + "，仅在系统允许时生效。" : "")
                        + (available.hasTone() && !proposed.hasTone() ? "\n通用模式仅应用图层，不使用原配方的系统调色。" : "")
                        + (proposed.hasTone() ? toneNotice(proposed) : "")
                        + "\n\n将返回桌面，不更换壁纸。"
                        + (TaskSession.desktop ? "保留现有桌面特效。" : "")
                        + "可在通知栏或滤镜中心暂停或关闭。锁屏、伊布页面和部分受保护应用会隐藏悬浮图层。")
                .setNegativeButton("取消", null)
                .setPositiveButton("确认应用", (d, w) -> {
                    if (proposed.hasTone()) checkBridge(this, () -> applyPlan(proposed, false),
                            layers == null ? null : () -> applyPlan(layers, false));
                    else applyPlan(proposed, false);
                });
        if (proposed.hasTone() && layers != null)
            dialog.setNeutralButton("仅用图层", (d, w) -> applyPlan(layers, false));
        dialog.show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private static void openBridge(Page ui) {
        ToneSession.forgetProbe();
        ui.startActivity(new Intent(ui, DeviceBridgeActivity.class).putExtra("fromFilters", true));
    }

    static void checkBridge(Page ui, Runnable ready, Runnable layersOnly) {
        if (!EffectPrefs.enhanced(ui)) {
            Toast.makeText(ui, "请先在滤镜中心切换到 ADB 增强", Toast.LENGTH_LONG).show();
            return;
        }
        Prompt progress = new Prompt.Builder(ui).setTitle("正在检查本机 ADB")
                .setMessage("连接成功后再应用这次设置。").setNegativeButton("取消", null).show();
        ToneSession.preflight(ui, result -> {
            if (!progress.isShowing() || ui.isFinishing() || ui.isDestroyed()) return;
            progress.dismiss();
            if (ui.page.getWindowVisibility() != View.VISIBLE) return;
            if (result.getBoolean("ok")) {
                ready.run();
                return;
            }
            Prompt.Builder failure = new Prompt.Builder(ui).setTitle("系统调色未启动")
                    .setMessage(result.getString("text", "请检查本机 ADB 连接。")
                            + "\n\n本次设置尚未应用。" + (layersOnly == null ? "" : "普通悬浮图层可以单独使用。"))
                    .setNegativeButton("取消", null)
                    .setPositiveButton("本机 ADB", (d, w) -> openBridge(ui));
            if (layersOnly != null) failure.setNeutralButton("仅用图层", (d, w) -> layersOnly.run());
            failure.show();
        });
    }

    static String toneNotice(FilterPlan plan) {
        return "\n\n本机 ADB 增强调色" + plan.toneSummary()
                + "\n会按需连接已配对的本机，修改整机显示，包括系统图标。缺少连续调节时，灰度或护眼可能只切换开关，其他不支持的项将跳过。"
                + "\n请保持无线调试开启。结束时会尝试还原，断线或进程退出后需重连并点「一键恢复原色」。";
    }

    private void applyPlan(FilterPlan proposed, boolean testing) {
        pending = proposed;
        pendingTrial = testing;
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)
                != PackageManager.PERMISSION_GRANTED && !prefs.getBoolean("asked", false)) {
            prefs.edit().putBoolean("asked", true).apply();
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, NOTIFY);
        } else launch();
    }

    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(code, permissions, results);
        if (code == NOTIFY && results.length > 0 && pending != null) launch();
    }

    private void launch() {
        if (!getSystemService(android.app.NotificationManager.class).areNotificationsEnabled())
            notice("通知已关闭，可在伊布的全局滤镜中心暂停或关闭");
        try {
            waiting = true;
            OverlayService.launchFilter(this, pending, pendingTrial);
        } catch (SecurityException | IllegalStateException denied) {
            waiting = false;
            notice("系统未允许后台运行，请在伊布内重试");
        }
    }

    private void notice(String message) { Toast.makeText(this, message, Toast.LENGTH_LONG).show(); }

    @Override protected void onStart() {
        super.onStart();
        ToneSession.watch(toneRefresh);
        TaskSession.watch(refresh);
        status();
        preview.setActive(true);
    }

    @Override protected void onStop() {
        ToneSession.unwatch(toneRefresh);
        TaskSession.unwatch(refresh);
        preview.setActive(false);
        prefs.edit().putString("draft", plan().encode()).apply();
        super.onStop();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putInt("tab", tab);
        out.putBoolean("pendingTrial", pendingTrial);
        if (pending != null) out.putString("pending", pending.encode());
    }

    @Override protected void onDestroy() {
        preview.release();
        super.onDestroy();
    }
}
