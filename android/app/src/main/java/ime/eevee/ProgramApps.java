package ime.eevee;

import android.app.AlertDialog;
import android.app.KeyguardManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ActivityInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.drawable.Drawable;
import android.os.SystemClock;
import android.util.Base64;
import android.view.View;
import android.view.WindowManager;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.lang.ref.WeakReference;
import java.text.Collator;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.UUID;

/** The guest only sees explicitly selected icons and opaque, per-work handles. */
final class ProgramApps {
    private static final int LIMIT = 4;
    private static final String PREFS = "program_apps_v1";
    private static WeakReference<AlertDialog> activePrompt = new WeakReference<>(null);
    private static long nextPrompt;
    private final Context context;
    private final String programId;
    private String preview = "";
    private AlertDialog picker, prompt;
    private boolean closed;
    private int generation;

    ProgramApps(Context context, String programId) {
        this.context = context;
        this.programId = programId;
    }

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    static void clear(Context c, String programId) {
        if (programId != null) prefs(c).edit().remove(programId).apply();
    }

    // Load on use so another window cannot reuse a revoked handle.
    private Map<String, ComponentName> grants() {
        Map<String, ComponentName> grants = new LinkedHashMap<>();
        if (closed || (programId != null && CodeBook.load(context, programId) == null)) return grants;
        String saved = programId == null ? preview : prefs(context).getString(programId, "");
        if (saved.isEmpty()) return grants;
        for (String row : saved.split("\n")) {
            int pos = row.indexOf(' ');
            if (pos != 32 || grants.size() == LIMIT) break;
            String key = row.substring(0, pos);
            ComponentName app = ComponentName.unflattenFromString(row.substring(pos + 1));
            if (key.matches("[a-f0-9]{32}") && app != null) grants.put(key, app);
        }
        return grants;
    }

    void choose(Page ui, Runnable changed) {
        if (closed || picker != null) return;
        int request = ++generation;
        Context app = ui.getApplicationContext();
        new Thread(() -> {
            List<LocalOpen.App> apps;
            try {
                apps = LocalOpen.launchers(app);
                Collator names = Collator.getInstance(Locale.CHINA);
                apps.sort((a,b) -> names.compare(a.label, b.label));
            } catch (RuntimeException denied) {
                ui.runOnUiThread(() -> {
                    if (!closed && request == generation) toast("无法读取可启动的应用");
                });
                return;
            }
            ui.runOnUiThread(() -> {
                if (closed || request != generation || ui.isDestroyed() || ui.isFinishing() || !ui.hasWindowFocus()) return;
                showPicker(ui, apps, changed);
            });
        }, "eevee-app-picker").start();
    }

    private void showPicker(Page ui, List<LocalOpen.App> apps, Runnable changed) {
        Map<String,ComponentName> selected = grants();
        // Keep the chosen entries at the top in the order they appear in the program.
        List<ComponentName> order = new ArrayList<>(selected.values());
        apps.sort((a,b) -> Integer.compare(rank(order, a.component), rank(order, b.component)));
        String[] labels = new String[apps.size()];
        boolean[] checked = new boolean[apps.size()];
        List<ComponentName> next = new ArrayList<>();
        for (int i = 0; i < apps.size(); i++) {
            LocalOpen.App app = apps.get(i);
            labels[i] = label(app.label, app.component) + "\n" + app.component.getPackageName();
            checked[i] = order.contains(app.component);
            if (checked[i]) next.add(app.component);
        }
        LinearLayout header = ui.column();
        header.setPadding(ui.dp(22), ui.dp(18), ui.dp(22), ui.dp(8));
        TextView count = ui.text(count(next), 18, ui.INK, true);
        ui.add(header, count, 0);
        ui.add(header, ui.text("作品只会收到选中应用的图标和名称。打开应用前会再次确认。"
                + (programId == null ? "确认保存作品后才会保留选择。" : ""), 13, ui.MUTED, false), 6);
        AlertDialog dialog = new AlertDialog.Builder(ui).setCustomTitle(header)
                .setMultiChoiceItems(labels, checked, (d, i, yes) -> {
                    ComponentName item = apps.get(i).component;
                    if (yes && next.size() >= LIMIT) {
                        checked[i] = false;
                        ((AlertDialog) d).getListView().setItemChecked(i, false);
                        toast("最多选择 4 个应用，请先取消一个");
                    } else if (yes) next.add(item);
                    else next.remove(item);
                    count.setText(count(next));
                })
                .setNegativeButton("取消", null).setNeutralButton("清空选择", null)
                .setPositiveButton("完成", (d,w) -> {
                    if (closed) return;
                    save(next);
                    changed.run();
                }).create();
        picker = dialog;
        dialog.setOnDismissListener(d -> picker = null);
        dialog.show();
        MiniService.protect(dialog);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
        dialog.getListView().setFilterTouchesWhenObscured(true);
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener(v -> {
            next.clear();
            for (int i=0; i<checked.length; i++) {
                checked[i] = false;
                dialog.getListView().setItemChecked(i, false);
            }
            count.setText(count(next));
        });
    }

    private static String count(List<ComponentName> list) { return "应用入口   " + list.size() + " / " + LIMIT; }

    private static int rank(List<ComponentName> order, ComponentName component) {
        int index = order.indexOf(component);
        return index < 0 ? LIMIT : index;
    }

    void copyPreviewTo(ProgramApps destination) {
        if (programId == null && destination.programId != null)
            destination.save(new ArrayList<>(grants().values()));
    }

    void save(List<ComponentName> selected) {
        if (closed || (programId != null && CodeBook.load(context, programId) == null)) return;
        Map<String,ComponentName> existing = grants();
        Map<ComponentName,String> keys = new LinkedHashMap<>();
        for (ComponentName component : selected) {
            if (keys.size() == LIMIT) break;
            if (keys.containsKey(component) || launcher(component) == null) continue;
            String key = null;
            for (Map.Entry<String,ComponentName> old : existing.entrySet()) {
                if (old.getValue().equals(component)) key = old.getKey();
            }
            keys.put(component, key == null ? UUID.randomUUID().toString().replace("-", "") : key);
        }
        StringBuilder rows = new StringBuilder();
        for (Map.Entry<ComponentName,String> grant : keys.entrySet()) {
            rows.append(grant.getValue()).append(' ').append(grant.getKey().flattenToString()).append('\n');
        }
        if (programId == null) preview = rows.toString();
        else if (keys.isEmpty()) clear(context, programId);
        else prefs(context).edit().putString(programId, rows.toString()).apply();
    }

    private static String label(String value, ComponentName app) {
        String name = value.replace(app.getPackageName(), "").replaceAll("[\\p{C}\\p{Zl}\\p{Zp}]", "").trim();
        if (name.isEmpty()) return "应用";
        return name.substring(0, name.offsetByCodePoints(0, Math.min(32, name.codePointCount(0, name.length()))));
    }

    // Explicit intents alone would also resolve non-launcher activities. Recheck the filter.
    private LocalOpen.App launcher(ComponentName component) {
        if (component == null) return null;
        PackageManager pm = context.getPackageManager();
        Intent query = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
                .setPackage(component.getPackageName());
        try {
            for (ResolveInfo result : pm.queryIntentActivities(query, 0)) {
                ActivityInfo info = result.activityInfo;
                if (info == null || !info.exported || !info.enabled || !info.applicationInfo.enabled) continue;
                if (component.getClassName().equals(info.name) && component.getPackageName().equals(info.packageName))
                    return new LocalOpen.App(label(result.loadLabel(pm).toString(), component), component);
            }
        } catch (RuntimeException removed) { /* The grant stays unusable. */ }
        return null;
    }

    private String icon(ComponentName component) {
        PackageManager pm = context.getPackageManager();
        Drawable image;
        try { image = pm.getActivityIcon(component); }
        catch (PackageManager.NameNotFoundException | RuntimeException missing) { image = pm.getDefaultActivityIcon(); }
        Bitmap bitmap = Bitmap.createBitmap(48, 48, Bitmap.Config.ARGB_8888);
        try {
            image.setBounds(0, 0, 48, 48);
            image.draw(new Canvas(bitmap));
            ByteArrayOutputStream data = new ByteArrayOutputStream();
            bitmap.compress(Bitmap.CompressFormat.PNG, 100, data);
            return "data:image/png;base64," + Base64.encodeToString(data.toByteArray(), Base64.NO_WRAP);
        } finally { bitmap.recycle(); }
    }

    String json() {
        JSONArray result = new JSONArray();
        for (Map.Entry<String,ComponentName> grant : grants().entrySet()) {
            LocalOpen.App app = launcher(grant.getValue());
            if (app == null) continue;
            try {
                result.put(new JSONObject().put("id", grant.getKey()).put("label", app.label)
                        .put("icon", icon(app.component)));
            } catch (JSONException | RuntimeException unavailable) { /* Skip only this icon. */ }
        }
        return result.toString();
    }

    private boolean visible(View owner) {
        return !closed && owner != null && owner.isAttachedToWindow() && owner.isShown()
                && owner.getWindowVisibility() == View.VISIBLE
                && !context.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    // CodeView checks for a recent physical touch. This separate native confirmation
    // is required even for a legitimate touch and even for a previously opened entry.
    void launch(View owner, String id) {
        if (id == null || id.length() != 32 || !visible(owner) || activePrompt.get() != null || picker != null
                || SystemClock.uptimeMillis() < nextPrompt) return;
        boolean overlay = owner.getRootView().getLayoutParams() instanceof WindowManager.LayoutParams p
                && p.type == WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY;
        if (!overlay && !owner.hasWindowFocus()) return;
        ComponentName component = grants().get(id);
        if (component == null) return;
        LocalOpen.App app = launcher(component);
        if (app == null) { toast("请重新选择可用的应用"); return; }
        nextPrompt = SystemClock.uptimeMillis() + 1200;
        try {
            AlertDialog dialog = new AlertDialog.Builder(owner.getContext())
                    .setTitle("打开「" + app.label + "」？")
                    .setMessage("伊布中的程序请求打开此应用。\n" + component.getPackageName())
                    .setNegativeButton("取消", null)
                    .setPositiveButton("打开", (d,w) -> {
                        if (!visible(owner) || !component.equals(grants().get(id))) return;
                        LocalOpen.App fresh = launcher(component);
                        if (fresh == null || !fresh.label.equals(app.label)) { toast("应用已变化，请重新选择"); return; }
                        try { owner.getContext().startActivity(fresh.intent()); }
                        catch (RuntimeException blocked) { toast("系统未允许打开应用，请检查应用状态"); }
                    }).create();
            if (overlay) dialog.getWindow().setType(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY);
            dialog.show();
            prompt = dialog;
            activePrompt = new WeakReference<>(dialog);
            View open = dialog.getButton(AlertDialog.BUTTON_POSITIVE);
            Runnable timeout = dialog::dismiss;
            dialog.setOnDismissListener(d -> {
                open.removeCallbacks(timeout);
                if (activePrompt.get() == dialog) activePrompt.clear();
                if (prompt == dialog) prompt = null;
            });
            open.setFilterTouchesWhenObscured(true);
            open.setEnabled(false);
            open.postDelayed(() -> open.setEnabled(true), 450);
            open.postDelayed(timeout, 15000);
        } catch (RuntimeException unavailable) {
            toast("无法显示确认框，请回到伊布中打开");
        }
    }

    private void toast(String value) {
        Toast.makeText(context, value, Toast.LENGTH_SHORT).show();
    }

    void close() {
        closed = true;
        preview = "";
        if (picker != null) picker.dismiss();
        if (prompt != null) prompt.dismiss();
    }
}
