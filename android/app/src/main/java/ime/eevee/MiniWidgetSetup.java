package ime.eevee;

import android.appwidget.AppWidgetManager;
import android.content.Intent;
import android.os.Bundle;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.Toast;

/** Launcher configuration. Only a visible selection binds one of our actual widget IDs. */
public final class MiniWidgetSetup extends Page {
    private int widget;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        widget = getIntent().getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, AppWidgetManager.INVALID_APPWIDGET_ID);
        setResult(RESULT_CANCELED, result());
        if (!AppWidgetManager.ACTION_APPWIDGET_CONFIGURE.equals(getIntent().getAction()) || !MiniWidget.owned(this, widget)) {
            finish();
            return;
        }
        setup();
        header("选择桌面小应用");
        add(page, text("桌面会显示主要读数和最多三个操作。轻点卡片可打开完整小应用，数据随操作同步。请勿选择含私密内容的项目。", 14, MUTED, false), 14);
        boolean empty = true;
        for (String id : MiniStore.ids(this)) {
            MiniSpec spec = MiniStore.load(this, id);
            if (spec == null) continue;
            empty = false;
            LinearLayout item = row();
            card(item);
            item.setPadding(dp(14), dp(12), dp(10), dp(12));
            LinearLayout label = column();
            add(label, text(spec.title, 16, INK, true), 0);
            add(label, text(MiniSpec.kindName(spec.kind) + " · " + spec.blocks.size() + " 个组件", 13, MUTED, false), 4);
            flex(item, label, 0);
            Button choose = button("使用", ON_ACCENT, CLAY, v -> {
                if (!MiniWidget.bind(this, widget, id)) {
                    Toast.makeText(this, "无法关联，可能已移除，请重新添加", Toast.LENGTH_LONG).show();
                } else setResult(RESULT_OK, result());
                finish();
            });
            choose.setFilterTouchesWhenObscured(true);
            choose.setContentDescription("使用「" + spec.title + "」");
            item.addView(choose);
            add(page, item, 10);
        }
        if (empty) {
            add(page, text("先在伊布终端描述想要的桌面小组件。保存作品后即可添加到桌面。", 16, INK, true), 24);
            add(page, button("前往伊布终端", ON_ACCENT, CLAY, v -> {
                startActivity(TerminalCompose.open(this, "做一个桌面小组件，"));
                finish();
            }), 12);
        }
    }

    private Intent result() {
        return new Intent().putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widget);
    }
}
