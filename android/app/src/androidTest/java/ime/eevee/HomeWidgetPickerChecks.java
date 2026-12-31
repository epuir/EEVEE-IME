package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.appwidget.AppWidgetManager;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.SystemClock;
import android.view.View;
import android.view.inspector.WindowInspector;
import android.widget.TextView;

import java.util.ArrayList;
import java.util.concurrent.atomic.AtomicBoolean;

/** Exercise both widget entry points without granting access or committing a new layout. */
final class HomeWidgetPickerChecks {
    static void run(Instrumentation test) {
        if (Build.VERSION.SDK_INT < 29 || !test.getTargetContext().getPackageManager()
                .hasSystemFeature(PackageManager.FEATURE_APP_WIDGETS)) return;
        Instrumentation.ActivityMonitor picker = test.addMonitor(
                new IntentFilter(AppWidgetManager.ACTION_APPWIDGET_PICK),
                new Instrumentation.ActivityResult(Activity.RESULT_CANCELED, null), true);
        try {
            HomeImportActivity ui = (HomeImportActivity) test.startActivitySync(
                    new Intent(test.getTargetContext(), HomeImportActivity.class)
                            .setAction(Intent.ACTION_MAIN)
                            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("pickWidget", true));
            try {
                cancelList(test);
                test.runOnMainSync(() -> {
                    View add = find(ui.page, "＋小组件");
                    if (add == null || !add.performClick()) throw new AssertionError("Missing add-widget action");
                });
                cancelList(test);
                test.runOnMainSync(() -> {
                    if (ui.isFinishing() || ui.hasDraftChanges() || picker.getHits() != 0)
                        throw new AssertionError("Widget picker left the editor or changed the draft");
                });
            } finally {
                test.runOnMainSync(ui::finish);
                // The editor cleans up abandoned widget IDs in onDestroy. Do not allow a
                // subsequent fixture to replace the saved layout while cleanup is pending.
                AtomicBoolean destroyed = new AtomicBoolean();
                for (int i=0; i<120 && !destroyed.get(); i++) {
                    test.runOnMainSync(() -> destroyed.set(ui.isDestroyed()));
                    if (!destroyed.get()) SystemClock.sleep(50);
                }
                if (!destroyed.get()) throw new AssertionError("Widget editor did not close");
            }
        } finally {
            test.removeMonitor(picker);
        }
    }

    private static void cancelList(Instrumentation test) {
        AtomicBoolean clicked = new AtomicBoolean();
        for (int i = 0; i < 120; i++) {
            test.runOnMainSync(() -> {
                for (View window : WindowInspector.getGlobalWindowViews()) {
                    if (!window.isShown() || find(window, "选择桌面小组件") == null) continue;
                    TextView row = window.findViewById(android.R.id.text1);
                    View cancel = window.findViewById(android.R.id.button2);
                    if (row == null || !row.getText().toString().contains(" × ") || cancel == null) continue;
                    clicked.set(cancel.performClick());
                    return;
                }
            });
            if (clicked.get()) {
                test.waitForIdleSync();
                return;
            }
            SystemClock.sleep(50);
        }
        throw new AssertionError("No local widget list with a selectable provider and cancel button");
    }

    private static View find(View root, String label) {
        ArrayList<View> matches = new ArrayList<>();
        root.findViewsWithText(matches, label, View.FIND_VIEWS_WITH_TEXT);
        return matches.isEmpty() ? null : matches.get(0);
    }
}
