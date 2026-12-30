package ime.eevee;

import android.app.KeyguardManager;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.PowerManager;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.Iterator;
import java.util.Map;
import java.util.function.Consumer;

/** One user-started foreground rule. Shares the validated triggers and actions with the editor. */
public final class Automation {
    private final Context app;
    private final SharedPreferences storage;
    private final MiniSpec.Rule rule;
    private final Map<String, String> initial = new HashMap<>();
    private final Consumer<String> notify;
    private final Runnable failed;
    private MiniAutomation automation;

    public Automation(Context c, JSONObject definition, Consumer<String> notify) {
        this(c, definition, notify, () -> {});
    }

    public Automation(Context c, JSONObject definition, Consumer<String> notify, Runnable failed) {
        app = c.getApplicationContext();
        storage = app.getSharedPreferences("ime.eevee.player.Player", Context.MODE_PRIVATE);
        this.notify = notify;
        this.failed = failed;
        try {
            JSONObject data = new JSONObject(definition.toString());
            JSONObject defaults = data.getJSONObject("initial");
            for (Iterator<String> keys = defaults.keys(); keys.hasNext();) {
                String key = keys.next();
                initial.put(key, defaults.getString(key));
            }
            data.remove("initial");
            rule = new MiniSpec.Rule(data);
        } catch (IOException | JSONException badRule) {
            throw new IllegalArgumentException("自动化规则无效，请重新导出作品。", badRule);
        }
    }

    public void start() {
        if (automation != null) return;
        IntentFilter filter = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        filter.addAction(Intent.ACTION_SCREEN_ON);
        filter.addAction(Intent.ACTION_USER_PRESENT);
        filter.addAction(Intent.ACTION_TIME_CHANGED);
        filter.addAction(Intent.ACTION_TIMEZONE_CHANGED);
        if (Build.VERSION.SDK_INT >= 33) app.registerReceiver(screen, filter, Context.RECEIVER_NOT_EXPORTED);
        else app.registerReceiver(screen, filter);
        automation = new MiniAutomation(app, rule, this::fire);
        try {
            automation.start(unlocked());
        } catch (RuntimeException unavailable) {
            stop();
            throw unavailable;
        }
    }

    public void stop() {
        MiniAutomation old = automation;
        if (old == null) return;
        automation = null;
        app.unregisterReceiver(screen);
        old.stop();
    }

    private boolean unlocked() {
        return app.getSystemService(PowerManager.class).isInteractive()
                && !app.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (automation == null) return;
            String action = intent.getAction();
            try {
                if (Intent.ACTION_TIME_CHANGED.equals(action) || Intent.ACTION_TIMEZONE_CHANGED.equals(action))
                    automation.resetClock();
                else automation.screen(!Intent.ACTION_SCREEN_OFF.equals(action) && unlocked());
            } catch (RuntimeException unavailable) {
                stop();
                failed.run();
            }
        }
    };

    private void fire() {
        if (automation == null || ("shake".equals(rule.trigger) && !unlocked())) return;
        try {
            // Both the WebView bridge and rule callbacks run on the main thread. Read the latest
            // document for each trigger so edits made in the app or overlay are not rolled back.
            JSONObject data = new JSONObject(storage.getString("data", "{}"));
            JSONObject fields = data.optJSONObject("fields");
            MiniState state = new MiniState(app, initial, fields == null ? "{}" : fields.toString(),
                    app.getSharedPreferences("player", Context.MODE_PRIVATE).getBoolean("sensors", false));
            if (rule.action != null) {
                state.act(rule.action);
                data.put("fields", new JSONObject(state.encode()));
                String raw = data.toString();
                if (raw.getBytes(StandardCharsets.UTF_8).length > 16384) throw new JSONException("存档超过 16 KiB");
                storage.edit().putString("data", raw).apply();
            }
            if (!rule.message.isEmpty()) notify.accept(state.format(rule.message));
        } catch (RuntimeException | JSONException unavailable) {
            stop();
            failed.run();
        }
    }
}
