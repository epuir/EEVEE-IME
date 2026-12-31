package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.DialogInterface;
import android.content.Intent;
import android.view.View;
import android.widget.ListView;

import java.util.ArrayList;

/** Exercise the same button overrides, live status and list events used by permission reviews. */
final class PromptChecks {
    private static final String[] ITEMS = {"重力", "方向"};

    static void run(Instrumentation test) {
        Activity ui = test.startActivitySync(new Intent(test.getTargetContext(), MainActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        int[] calls = new int[3];
        try {
            test.runOnMainSync(() -> {
                Prompt dialog = new Prompt.Builder(ui).setTitle("离线语音输入").setMessage("准备中")
                        .setNegativeButton("取消", null)
                        .setNeutralButton("重选", (d, w) -> calls[0] += 100)
                        .setPositiveButton("保存", (d, w) -> calls[0] = w)
                        .setOnCancelListener(d -> calls[1]++)
                        .setOnDismissListener(d -> calls[2]++).create();
                dialog.show();
                try {
                    dialog.setTitle("正在识别");
                    dialog.setMessage("等待输入");
                    check(contains(dialog, "正在识别") && contains(dialog, "等待输入"), "live text");
                    dialog.getButton(DialogInterface.BUTTON_NEUTRAL).setOnClickListener(v -> calls[0]++);
                    dialog.getButton(DialogInterface.BUTTON_NEUTRAL).performClick();
                    check(calls[0] == 1 && dialog.isShowing(), "override keeps dialog open");
                    dialog.getButton(DialogInterface.BUTTON_POSITIVE).performClick();
                    check(!dialog.isShowing(), "positive closes dialog");
                } finally { dialog.dismiss(); }
            });
            test.waitForIdleSync();
            check(calls[0] == DialogInterface.BUTTON_POSITIVE && calls[1] == 0 && calls[2] == 1,
                    "accept dismisses once without cancellation");
            test.runOnMainSync(() -> {
                Prompt dialog = new Prompt.Builder(ui).setTitle("取消测试")
                        .setOnCancelListener(d -> calls[1]++)
                        .setOnDismissListener(d -> calls[2]++).show();
                dialog.cancel();
            });
            test.waitForIdleSync();
            check(calls[1] == 1 && calls[2] == 2, "cancel and dismiss callbacks");
            test.runOnMainSync(() -> choices(ui));
        } finally {
            test.runOnMainSync(ui::finish);
            test.waitForIdleSync();
        }
    }

    private static void choices(Activity ui) {
        int[] selected = {-1};
        Prompt menu = new Prompt.Builder(ui).setItems(ITEMS, (d, index) -> selected[0] = index).show();
        try {
            click(menu, 1);
            check(selected[0] == 1 && !menu.isShowing(), "menu selects and closes");
        } finally { menu.dismiss(); }

        Prompt radio = new Prompt.Builder(ui).setSingleChoiceItems(ITEMS, 1,
                (d, index) -> selected[0] = index).show();
        try {
            check(radio.getListView().isItemChecked(1), "single choice initial selection");
            click(radio, 0);
            check(selected[0] == 0 && radio.isShowing() && radio.getListView().isItemChecked(0)
                    && !radio.getListView().isItemChecked(1), "single choice waits for confirmation");
        } finally { radio.dismiss(); }

        boolean[] checked = {true, false};
        Prompt multi = new Prompt.Builder(ui).setMultiChoiceItems(ITEMS, checked,
                (d, index, on) -> selected[0] = on ? index + 1 : -index - 1).show();
        try {
            ListView list = multi.getListView();
            check(list.isItemChecked(0) && !list.isItemChecked(1), "multiple initial selection");
            click(multi, 1);
            check(selected[0] == 2 && list.isItemChecked(0) && list.isItemChecked(1), "add a choice");
            click(multi, 0);
            check(selected[0] == -1 && !list.isItemChecked(0) && list.isItemChecked(1)
                    && multi.isShowing(), "clear one choice without dismissing");
        } finally { multi.dismiss(); }
    }

    private static void click(Prompt dialog, int index) {
        ListView list = dialog.getListView();
        View row = list.getAdapter().getView(index, null, list);
        list.performItemClick(row, index, list.getItemIdAtPosition(index));
    }

    private static boolean contains(Prompt dialog, String text) {
        ArrayList<View> found = new ArrayList<>();
        dialog.getWindow().getDecorView().findViewsWithText(found, text, View.FIND_VIEWS_WITH_TEXT);
        return !found.isEmpty();
    }

    private static void check(boolean condition, String name) {
        if (!condition) throw new AssertionError("Prompt: " + name);
    }
}
