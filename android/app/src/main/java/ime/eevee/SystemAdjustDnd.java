package ime.eevee;

import android.app.AutomaticZenRule;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.net.Uri;
import android.os.Build;
import android.service.notification.Condition;
import android.service.notification.ConditionProviderService;

import org.json.JSONObject;

import java.io.IOException;
import java.util.Map;

/** Android 8–9 deliver a subscription here. On 10+ we can send the condition directly. */
@SuppressWarnings("deprecation")
public final class SystemAdjustDnd extends ConditionProviderService {
    private static final String TITLE = "伊布 · 作品勿扰";

    private static Uri id(Context c) {
        return Condition.newId(c).appendPath("work").build();
    }

    private static ComponentName owner(Context c) {
        return new ComponentName(c, SystemAdjustDnd.class);
    }

    private static Condition on(Context c) {
        return new Condition(id(c), TITLE, Condition.STATE_TRUE);
    }

    @Override public void onConnected() { }
    @Override public void onUnsubscribe(Uri conditionId) { }

    @Override public void onSubscribe(Uri conditionId) {
        if (Build.VERSION.SDK_INT < 29 && id(this).equals(conditionId)) {
            notifyCondition(on(this));
        }
    }

    // Keep the OS as the source of truth, including after a restart or deletion in Settings.
    static boolean matches(Context c, AutomaticZenRule rule) {
        return rule != null && owner(c).equals(rule.getOwner()) && id(c).equals(rule.getConditionId());
    }

    private static Map.Entry<String, AutomaticZenRule> find(Context c, NotificationManager nm) {
        for (var item : nm.getAutomaticZenRules().entrySet()) {
            if (matches(c, item.getValue())) return item;
        }
        return null;
    }

    static boolean hasRule(Context c) {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        return nm != null && nm.isNotificationPolicyAccessGranted() && find(c, nm) != null;
    }

    static JSONObject status(Context c) throws Exception {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        boolean granted = nm != null && nm.isNotificationPolicyAccessGranted();
        int filter = nm == null ? NotificationManager.INTERRUPTION_FILTER_UNKNOWN : nm.getCurrentInterruptionFilter();
        var item = granted ? find(c, nm) : null;
        boolean enabled = item != null && item.getValue().isEnabled();
        // Before API 35 Android only exposes global DND and whether a rule is enabled.
        // An enabled rule may have been snoozed by the user.
        int state = !granted ? Condition.STATE_UNKNOWN : !enabled ? Condition.STATE_FALSE
                : Build.VERSION.SDK_INT >= 35 ? nm.getAutomaticZenRuleState(item.getKey()) : Condition.STATE_UNKNOWN;
        boolean known = state == Condition.STATE_TRUE || state == Condition.STATE_FALSE;
        return new JSONObject().put("supported", nm != null).put("granted", granted)
                .put("enabled", filter != NotificationManager.INTERRUPTION_FILTER_UNKNOWN
                        && filter != NotificationManager.INTERRUPTION_FILTER_ALL)
                .put("owned", item != null).put("canRestore", item != null).put("ruleEnabled", enabled)
                .put("active", known ? state == Condition.STATE_TRUE : JSONObject.NULL);
    }

    static boolean set(Context c, boolean enabled) throws IOException {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        if (nm == null || !nm.isNotificationPolicyAccessGranted()) {
            throw new IOException("请先允许伊布使用勿扰模式");
        }
        var item = find(c, nm);
        if (!enabled) {
            if (item == null) return false;
            if (!nm.removeAutomaticZenRule(item.getKey())) throw new IOException("未能移除伊布勿扰规则");
            return true;
        }
        if (item != null) {
            if (!item.getValue().isEnabled()) throw new IOException("伊布勿扰规则已被停用，请在系统设置中检查");
            return false; // Do not override a user pause or recreate an existing rule.
        }
        String key = nm.addAutomaticZenRule(new AutomaticZenRule(TITLE, owner(c), id(c),
                NotificationManager.INTERRUPTION_FILTER_PRIORITY, true));
        if (key == null) throw new IOException("未能创建伊布勿扰规则");
        if (Build.VERSION.SDK_INT >= 29) {
            try {
                nm.setAutomaticZenRuleState(key, on(c));
            } catch (RuntimeException failed) {
                nm.removeAutomaticZenRule(key);
                throw new IOException("未能启用伊布勿扰规则", failed);
            }
        }
        return true;
    }
}
