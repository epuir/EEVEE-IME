package ime.eevee;

import android.view.View;
import android.widget.Button;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

import java.io.IOException;

/** Local previews. Choosing a category never sends a request or starts a service. */
final class TerminalGallery {
    private static final String[] SECTIONS = {"精选", "特效", "工具", "游戏", "自动化"};
    private static final String[] ART = {"fish", "water", "", "pick", "timer", "walk", "", ""};
    private static final String[] HINTS = {"点按投食，记录次数", "桌面记录每日饮水", "算算每人付多少", "摇摇手机决定吃什么",
            "悬浮专注计时器", "每半小时提醒活动", "列出今天的小目标", "完成目标，浇水养花"};
    private static final int[] ICONS = {R.drawable.task_rain, R.drawable.task_light, R.drawable.task_spark,
            R.drawable.task_snow, R.drawable.task_list, R.drawable.task_graph};
    private final TerminalActivity ui;
    private final Button[] tabs = new Button[SECTIONS.length];
    final LinearLayout content;
    private final LinearLayout grid;
    private LinearLayout line;
    int section;

    TerminalGallery(TerminalActivity ui, int initial) {
        this.ui = ui;
        content = ui.column();
        LinearLayout choices = ui.row();
        android.widget.HorizontalScrollView strip = new android.widget.HorizontalScrollView(ui);
        strip.setFillViewport(true);
        strip.setHorizontalScrollBarEnabled(false);
        strip.addView(choices, -2, -2);
        for (int i = 0; i < tabs.length; i++) {
            int index = i;
            Button tab = ui.button(SECTIONS[i], ui.CLAY, ui.PAPER, v -> select(index));
            tab.setTextSize(14);
            tab.setPadding(ui.dp(5), 0, ui.dp(5), 0);
            tab.setSingleLine();
            tab.setMinimumWidth(ui.dp(48));
            tabs[i] = tab;
            choices.addView(tab, new LinearLayout.LayoutParams(-2, -2, 1));
        }
        ui.add(content, strip, 4);
        grid = ui.column();
        ui.add(content, grid, 6);
        select(initial >= 0 && initial < tabs.length ? initial : 0);
    }

    private void select(int index) {
        section = index;
        for (int i = 0; i < tabs.length; i++) {
            tabs[i].setSelected(i == index);
            tabs[i].setTextColor(i == index ? ui.CLAY : ui.MUTED);
            ui.surface(tabs[i], i == index ? ui.WASH : ui.PAPER, 14);
        }
        grid.removeAllViews();
        line = null;
        switch (section) {
            case 0 -> {
                program(SpeechSpec.EXAMPLE);
                program(SynthBus.STUDIO);
                program(CodeBook.NATIVE_CAMERA);
                program(DesktopTask.TIDE);
                program(DesktopTask.GLASS);
                program(DesktopTask.CITY);
                program(DesktopTask.SHATTER);
                program(DesktopTask.AURORA);
                program(EeveeRuntime.EXAMPLE);
                program(DesktopTask.COMPASS);
                program(SynthBus.EXAMPLE);
                program(5);
                program(DesktopTask.ORBIT);
                scene(CreativeExample.SAIL);
                program(DesktopTask.FLOAT);
                program(DesktopTask.DANCE);
                program(1);
                program(0);
                scene(CreativeExample.LAGOON);
                mini(0);
            }
            case 1 -> {
                program(DesktopTask.TIDE);
                program(DesktopTask.GLASS);
                program(DesktopTask.CITY);
                program(DesktopTask.SHATTER);
                program(DesktopTask.AURORA);
                program(DesktopTask.CUBE);
                program(DesktopTask.COMET);
                program(DesktopTask.DANCE);
                scene(CreativeExample.VORTEX);
                scene(CreativeExample.TIDE);
                scene(CreativeExample.BLOOM);
                program(4);
                for (int i = 0; i < EffectDesigns.NAMES.length; i++) task(true, i);
                for (int i = 0; i < 4; i++) task(false, i);
            }
            case 2 -> {
                program(SpeechSpec.EXAMPLE);
                program(SynthBus.STUDIO);
                program(CodeBook.NATIVE_CAMERA);
                program(EeveeRuntime.FREQUENCY);
                program(SynthBus.EXAMPLE);
                program(5);
                program(0);
                program(3);
                mini(1);
                mini(4);
                mini(2);
                mini(6);
                mini(7);
                for (int i = 4; i < TaskBook.NAMES.length; i++) task(false, i);
            }
            case 3 -> {
                program(1);
                scene(CreativeExample.RAIL);
                scene(CreativeExample.LAGOON);
                mini(0);
                program(2);
                scene(CreativeExample.SAIL);
            }
            case 4 -> {
                program(SpeechSpec.CLOCK);
                program(AutomationSpec.FOCUS);
                program(AutomationSpec.POWER);
                mini(3);
                mini(5);
            }
        }
        if (line != null && line.getChildCount() == 1) ui.flex(line, new View(ui), 10);
    }

    private void scene(CreativeExample sample) {
        ImageView image = new ImageView(ui);
        image.setImageResource(sample.image);
        image.setScaleType(ImageView.ScaleType.CENTER_CROP);
        tile(image, 0, sample.title, sample.hint, () -> ui.openExample(sample));
    }

    private void program(int index) {
        tile(new TerminalCover(ui, CodeBook.EXAMPLES[index]), 0, CodeStudioActivity.TITLES[index],
                CodeStudioActivity.TAGS[index], () -> CodeStudioActivity.compose(ui, "", index));
    }

    private void mini(int index) {
        try {
            String title = MiniSpec.parse(MiniDesign.EXAMPLES[index]).title;
            View art = ART[index].isEmpty() ? null : new TerminalCover(ui, ART[index]);
            tile(art, index == 7 ? R.drawable.task_petal : index == 2 ? R.drawable.task_graph : R.drawable.task_list,
                    title, HINTS[index], () -> MiniStudioActivity.compose(ui, "", index));
        } catch (IOException invalid) { throw new IllegalStateException(invalid); }
    }

    private void task(boolean design, int i) {
        int image = design ? (i == 0 ? R.drawable.task_crack : R.drawable.task_petal) : ICONS[i];
        tile(null, image, (design ? EffectDesigns.NAMES : TaskBook.NAMES)[i],
                (design ? EffectDesigns.HINTS : TaskBook.HINTS)[i],
                () -> ui.open(design ? EffectDesigns.example(i) : TaskBook.sample(i)));
    }

    private void tile(View art, int symbol, String title, String hint, Runnable action) {
        if (line == null || line.getChildCount() == 2) {
            line = ui.row();
            line.setBaselineAligned(false);
            ui.add(grid, line, grid.getChildCount() == 0 ? 2 : 11);
        }
        LinearLayout tile = ui.column();
        ui.panel(tile);
        tile.setClipToOutline(true);
        if (art != null) tile.addView(art, -1, ui.dp(94));
        TextView name = ui.text(title, 16, ui.INK, true);
        name.setPadding(ui.dp(11), ui.dp(art == null ? 13 : 9), ui.dp(6), 0);
        if (art == null) {
            name.setCompoundDrawablesRelative(ui.icon(symbol, ui.CLAY, 18), null, null, null);
            name.setCompoundDrawablePadding(ui.dp(6));
        }
        ui.add(tile, name, 0);
        TextView caption = ui.text(hint, 12, ui.MUTED, false);
        caption.setPadding(ui.dp(11), ui.dp(3), ui.dp(5), ui.dp(11));
        ui.add(tile, caption, 0);
        tile.setOnClickListener(v -> action.run());
        LinearLayout.LayoutParams params = new LinearLayout.LayoutParams(0, -1, 1);
        if (line.getChildCount() > 0) params.setMarginStart(ui.dp(10));
        line.addView(tile, params);
    }
}
