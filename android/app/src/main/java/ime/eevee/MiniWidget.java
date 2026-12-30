package ime.eevee;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.appwidget.AppWidgetProviderInfo;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.view.View;
import android.widget.RemoteViews;
import android.widget.Toast;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.UUID;

/** A launcher card references one local app. It never executes code or an Intent from the recipe. */
public final class MiniWidget extends AppWidgetProvider {
    private static final String PIN = "ime.eevee.mini.PIN";
    private static final String TAP = "ime.eevee.mini.TAP";
    private static final int[] KEYS = { R.id.mini_first, R.id.mini_second, R.id.mini_third };
    private static final int IMMUTABLE = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;

    private static SharedPreferences bindings(Context c) {
        return c.getSharedPreferences("mini_widgets", Context.MODE_PRIVATE);
    }

    private static ComponentName provider(Context c) { return new ComponentName(c, MiniWidget.class); }

    static boolean owned(Context c, int widget) {
        if (widget <= 0) return false;
        try {
            AppWidgetProviderInfo info = AppWidgetManager.getInstance(c).getAppWidgetInfo(widget);
            return info != null && provider(c).equals(info.provider);
        } catch (RuntimeException unavailable) { return false; }
    }

    static boolean bind(Context c, int widget, String id) {
        if (!owned(c, widget) || id == null || MiniStore.load(c, id) == null) return false;
        bindings(c).edit().putString(Integer.toString(widget), id).apply();
        return update(c, widget);
    }

    static void pin(Page ui, String id) {
        MiniSpec spec = MiniStore.load(ui, id);
        if (spec == null) {
            Toast.makeText(ui, "请先保存小应用", Toast.LENGTH_SHORT).show();
            return;
        }
        try {
            AppWidgetManager manager = AppWidgetManager.getInstance(ui);
            if (manager.isRequestPinAppWidgetSupported()) {
                // The launcher provides EXTRA_APPWIDGET_ID on success. Keep this request's choice
                // in the explicit, single-use callback, even across cancellation or process death.
                Uri data = Uri.parse("eevee-mini://pin").buildUpon()
                        .appendPath(UUID.randomUUID().toString()).appendQueryParameter("id", id).build();
                Intent complete = new Intent(ui, MiniWidget.class).setAction(PIN).setData(data);
                int mutable = Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0;
                PendingIntent result = PendingIntent.getBroadcast(ui, 0, complete, PendingIntent.FLAG_ONE_SHOT | mutable);
                Bundle extras = new Bundle();
                extras.putParcelable(AppWidgetManager.EXTRA_APPWIDGET_PREVIEW, views(ui, 0, id, spec, MiniStore.state(ui, id)));
                if (manager.requestPinAppWidget(provider(ui), extras, result)) return;
                result.cancel();
            }
        } catch (RuntimeException unsupported) { /* Some launchers only expose the widget picker. */ }
        Toast.makeText(ui, "长按桌面空白处，添加小组件「伊布小应用」，再选择「" + spec.title + "」", Toast.LENGTH_LONG).show();
    }

    @Override public void onReceive(Context c, Intent intent) {
        String action = intent.getAction();
        if (!PIN.equals(action) && !TAP.equals(action)) {
            super.onReceive(c, intent);
            return;
        }
        Uri data = intent.getData();
        if (data == null || !"eevee-mini".equals(data.getScheme())) return;
        int widget = intent.getIntExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, 0);
        if (!owned(c, widget)) return;
        String bound = bindings(c).getString(Integer.toString(widget), null);
        String id = data.getQueryParameter("id");
        if (PIN.equals(action)) {
            if ("pin".equals(data.getHost()) && bound == null) bind(c, widget, id);
            return;
        }
        int index = intent.getIntExtra("index", -1);
        if (id == null || !id.equals(bound) || index < 0) {
            update(c, widget);
            return;
        }
        MiniSpec spec = MiniStore.load(c, id);
        if (spec == null || index >= spec.blocks.size()
                || spec.source.hashCode() != intent.getIntExtra("revision", 0)) {
            update(c, widget);
            return;
        }
        MiniSpec.Block block = spec.blocks.get(index);
        if (block.action.isEmpty()) return;
        MiniState state = MiniStore.state(c, id);
        state.act(block);
        MiniStore.saveState(c, id, state);
        // A cold receiver can be suspended before normal deferred refresh work runs.
        MiniStore.flush(c, id);
    }

    @Override public void onUpdate(Context c, AppWidgetManager manager, int[] ids) {
        for (int widget : ids) update(c, widget);
    }

    @Override public void onDeleted(Context c, int[] ids) {
        SharedPreferences.Editor editor = bindings(c).edit();
        for (int widget : ids) editor.remove(Integer.toString(widget));
        editor.apply();
    }

    @Override public void onDisabled(Context c) { bindings(c).edit().clear().apply(); }

    static void refresh(Context c, String id) {
        if (id == null) return;
        try {
            SharedPreferences prefs = bindings(c);
            if (prefs.getAll().isEmpty()) return;
            for (int widget : AppWidgetManager.getInstance(c).getAppWidgetIds(provider(c))) {
                if (id.equals(prefs.getString(Integer.toString(widget), null))) update(c, widget);
            }
        } catch (RuntimeException unavailable) { /* A launcher failure must not interrupt saving. */ }
    }

    private static boolean update(Context c, int widget) {
        String key = Integer.toString(widget);
        String id = bindings(c).getString(key, null);
        MiniSpec spec = id == null ? null : MiniStore.load(c, id);
        if (spec == null && id != null) bindings(c).edit().remove(key).apply();
        try {
            RemoteViews card = views(c, widget, id, spec, spec == null ? null : MiniStore.state(c, id));
            AppWidgetManager.getInstance(c).updateAppWidget(widget, card);
            return true;
        } catch (RuntimeException gone) { return false; }
    }

    private static PendingIntent tap(Context c, int widget, String id, int index, int revision) {
        Uri data = Uri.parse("eevee-mini://tap/" + widget + "/" + index + "/" + revision)
                .buildUpon().appendQueryParameter("id", id).build();
        Intent intent = new Intent(c, MiniWidget.class).setAction(TAP).setData(data)
                .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widget)
                .putExtra("index", index).putExtra("revision", revision);
        return PendingIntent.getBroadcast(c, widget, intent, IMMUTABLE);
    }

    // Launchers accept ImageView, not our animated custom View. Render just one frame
    // when the app data changes, capped at 122 KiB independent of display density.
    private static Bitmap picture(Context c, MiniSpec.Block block, MiniState state, int color) {
        MiniArt scene = new MiniArt(c, block.text, color);
        scene.level(state.number(block.key));
        Bitmap image = Bitmap.createBitmap(486, 324, Bitmap.Config.ARGB_8888);
        scene.layout(0, 0, image.getWidth(), image.getHeight());
        scene.draw(new Canvas(image));
        return image;
    }

    static RemoteViews views(Context c, int widget, String id, MiniSpec spec, MiniState state) {
        RemoteViews card = new RemoteViews(c.getPackageName(), R.layout.mini_widget);
        if (widget > 0) {
            Intent choose = new Intent(c, MiniWidgetSetup.class).setAction(AppWidgetManager.ACTION_APPWIDGET_CONFIGURE)
                    .putExtra(AppWidgetManager.EXTRA_APPWIDGET_ID, widget);
            PendingIntent setup = PendingIntent.getActivity(c, widget, choose, IMMUTABLE);
            card.setOnClickPendingIntent(R.id.mini_change, setup);
            card.setOnClickPendingIntent(R.id.mini_surface, spec == null ? setup :
                    PendingIntent.getActivity(c, widget, MiniRunActivity.intent(c, id), IMMUTABLE));
            if (spec != null) card.setOnClickPendingIntent(R.id.mini_reload, tap(c, widget, id, -1, 0));
        }
        int count = 0;
        boolean clock = false, progress = false;
        MiniSpec.Block art = null;
        String summary = "";
        if (spec != null) {
            card.setTextViewText(R.id.mini_title, spec.title);
            int color = spec.color;
            card.setTextColor(R.id.mini_title, Color.rgb(150 + Color.red(color) * 105 / 255,
                    150 + Color.green(color) * 105 / 255, 150 + Color.blue(color) * 105 / 255));
            String fallback = "";
            int readings = 0;
            for (int i = 0; i < spec.blocks.size(); i++) {
                MiniSpec.Block b = spec.blocks.get(i);
                boolean running = b.type.equals("timer") && state.running(b.key) && state.remaining(b) > 0;
                if (b.type.equals("clock")) clock = true;
                if (art == null && b.type.equals("art")) art = b;
                if (b.type.equals("progress") && !progress) {
                    progress = true;
                    card.setProgressBar(R.id.mini_progress, b.max, Math.max(0, state.number(b.key)), false);
                }
                if (readings < 2 && b.type.matches("metric|timer|battery")) {
                    String value = state.display(b);
                    if (running) {
                        // A static finish time remains meaningful when Launcher throttles refreshes.
                        value = new SimpleDateFormat("HH:mm:ss", Locale.ROOT)
                                .format(new Date(System.currentTimeMillis() + state.remaining(b))) + " 结束";
                    }
                    String reading = (b.label.isEmpty() ? "" : state.format(b.label) + "  ") + value;
                    if (readings++ == 0) summary = reading;
                    else if (!clock && summary.length() + reading.length() <= 22) summary += "   ·   " + reading;
                }
                if (fallback.isEmpty() && b.type.equals("text")) fallback = state.display(b);
                if (fallback.isEmpty() && b.type.equals("progress"))
                    fallback = state.format(b.label) + "  " + state.number(b.key) + " / " + b.max;
                if (count >= KEYS.length || b.action.isEmpty()) continue;
                if (b.type.equals("art") && spec.blocks.stream().anyMatch(other ->
                        other.type.equals("button") && other.key.equals(b.key) && other.action.equals(b.action))) continue;
                String label = switch (b.type) {
                    case "timer" -> running ? "暂停" : "开始";
                    case "toggle" -> (state.number(b.key) != 0 ? "✓ " : "○ ") + (b.label.isEmpty() ? "开关" : state.format(b.label));
                    case "art" -> b.label.isEmpty() ? "互动" : state.format(b.label);
                    default -> state.format(b.label);
                };
                int view = KEYS[count++];
                card.setTextViewText(view, label);
                if (widget > 0) card.setOnClickPendingIntent(view, tap(c, widget, id, i, spec.source.hashCode()));
            }
            if (summary.isEmpty()) summary = fallback.isEmpty() ? state.format(spec.subtitle) : fallback;
            if (summary.isEmpty() && !clock) summary = "点此打开小应用";
        } else {
            card.setTextViewText(R.id.mini_title, "伊布小应用");
            summary = "点此选择小应用";
        }
        boolean artwork = art != null && !clock;
        card.setTextViewText(artwork ? R.id.mini_art_summary : R.id.mini_summary, summary);
        card.setViewVisibility(R.id.mini_readings, artwork ? View.GONE : View.VISIBLE);
        card.setViewVisibility(R.id.mini_art_summary, artwork ? View.VISIBLE : View.GONE);
        card.setViewVisibility(R.id.mini_art, artwork ? View.VISIBLE : View.GONE);
        if (artwork) card.setImageViewBitmap(R.id.mini_art, picture(c, art, state, spec.color));
        card.setViewVisibility(R.id.mini_reload, spec == null ? View.GONE : View.VISIBLE);
        card.setViewVisibility(R.id.mini_clock, clock ? View.VISIBLE : View.GONE);
        card.setViewVisibility(R.id.mini_progress, progress ? View.VISIBLE : View.GONE);
        card.setViewVisibility(R.id.mini_keys, count == 0 ? View.GONE : View.VISIBLE);
        for (int i = 0; i < KEYS.length; i++) card.setViewVisibility(KEYS[i], i < count ? View.VISIBLE : View.GONE);
        return card;
    }
}
