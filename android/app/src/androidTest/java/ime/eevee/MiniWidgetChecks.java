package ime.eevee;

import android.content.Context;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.ProgressBar;
import android.widget.RemoteViews;
import android.widget.TextView;

import java.io.IOException;

final class MiniWidgetChecks {
    static void run(Context app) {
        check(!MiniWidget.owned(app, 0) && !MiniWidget.bind(app, -1, "no-app"), "invalid host");
        MiniSpec spec;
        try {
            spec = MiniSpec.parse("""
                    {"title":"喝水","kind":"widget","initial":{"cups":3},"blocks":[
                    {"type":"clock"},{"type":"metric","key":"cups","text":"{cups} 杯"},
                    {"type":"progress","key":"cups","max":8},
                    {"type":"button","label":"喝一杯","action":"add","key":"cups"},
                    {"type":"toggle","label":"完成"},{"type":"timer","key":"break","value":60}]}
                    """);
        } catch (IOException unexpected) { throw new AssertionError(unexpected); }
        MiniState state = new MiniState(app, spec, null);
        RemoteViews first = MiniWidget.views(app, 0, "sample", spec, state);
        View root = first.apply(app, new FrameLayout(app));
        TextView summary = root.findViewById(R.id.mini_summary);
        ProgressBar bar = root.findViewById(R.id.mini_progress);
        TextView timer = root.findViewById(R.id.mini_third);
        check("3 杯".contentEquals(summary.getText()) && bar.getProgress() == 3 && bar.getMax() == 8
                && timer.getVisibility() == View.VISIBLE && "开始".contentEquals(timer.getText()), "initial view");
        state.act(spec.blocks.get(3));
        state.act(spec.blocks.get(5));
        MiniWidget.views(app, 0, "sample", spec, state).reapply(app, root);
        check("4 杯".contentEquals(summary.getText()) && bar.getProgress() == 4 && "暂停".contentEquals(timer.getText()),
                "state sync");
        try {
            MiniSpec plant = MiniSpec.parse("""
                    {"title":"盆栽","kind":"widget","blocks":[{"type":"art","text":"plant"}]}
                    """);
            MiniWidget.views(app, 0, "sample", plant, new MiniState(app, plant, null)).reapply(app, root);
            android.widget.ImageView image = root.findViewById(R.id.mini_art);
            TextView caption = root.findViewById(R.id.mini_art_summary);
            check(image.getVisibility() == View.VISIBLE && image.getDrawable() != null
                    && caption.getVisibility() == View.VISIBLE && caption.length() > 0
                    && root.findViewById(R.id.mini_readings).getVisibility() == View.GONE, "artwork");
        } catch (IOException unexpected) { throw new AssertionError(unexpected); }
        MiniWidget.views(app, 0, null, null, null).reapply(app, root);
        check(root.findViewById(R.id.mini_keys).getVisibility() == View.GONE && bar.getVisibility() == View.GONE
                && root.findViewById(R.id.mini_art_summary).getVisibility() == View.GONE
                && root.findViewById(R.id.mini_readings).getVisibility() == View.VISIBLE
                && "点此选择小应用".contentEquals(summary.getText()), "deleted");
    }

    private static void check(boolean ok, String name) {
        if (!ok) throw new AssertionError("MiniWidget: " + name);
    }
}
