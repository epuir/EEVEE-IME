package ime.eevee;

import android.app.KeyguardManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.os.UserManager;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;

/** One-way, opt-in sync. Only the main process publishes layouts; remote reads are off-thread. */
final class HomeSync {
    private HomeSync() {}
    private static final String ON="syncEnabled", SOURCE="syncSource", BASE="syncBase", PARTIAL="syncPartial",
            ADB="syncAdb", KNOWN="syncKnown", AUTO="syncPlaced", ICONS="syncIcons", TIME="syncTime",
            ICON_TIME="syncIconTime", STATUS="syncStatus", ADB_NEXT="syncAdbNext", ADB_INFO="syncAdbInfo";
    private static final Handler UI = new Handler(Looper.getMainLooper());
    private static final ExecutorService worker = Executors.newSingleThreadExecutor();
    private static final Set<Runnable> listeners = new HashSet<>();
    private static Check active;
    private static int editors;
    private static long lastCheck;
    private static Runnable deferred;
    private static boolean again;
    private static int iconRevision;

    static SharedPreferences prefs(Context app) {
        return app.getSharedPreferences("home_workspace", Context.MODE_PRIVATE);
    }
    static boolean enabled(Context c) { return prefs(c).getBoolean(ON,false); }
    static boolean adb(Context c) { return prefs(c).getBoolean(ADB,false); }
    static ComponentName source(Context c) {
        return ComponentName.unflattenFromString(prefs(c).getString(SOURCE,""));
    }
    static String status(Context c) { return prefs(c).getString(STATUS,"等待检查"); }
    static long time(Context c) { return prefs(c).getLong(TIME,0); }
    static int revision() { return iconRevision; }
    static boolean running() { return active != null; }
    static void onHome(Context app, List<LocalOpen.App> inventory) {
        if (!enabled(app)) return;
        Set<String> old = prefs(app).getStringSet(KNOWN,Collections.emptySet());
        boolean changed = !old.equals(HomeInventory.keys(inventory));
        long delay = lastCheck + 12_000 - SystemClock.elapsedRealtime();
        if (!changed && lastCheck != 0 && delay > 0) {
            if (deferred != null) return;
            Context owner = app.getApplicationContext();
            deferred = () -> {
                deferred = null;
                if (!listeners.isEmpty()) request(owner,false,false,null);
            };
            UI.postDelayed(deferred,delay);
        } else request(app,false,changed,null);
    }

    static void watch(Runnable listener) { listeners.add(listener); }
    static void unwatch(Runnable listener) { listeners.remove(listener); }
    static void editing(boolean on) { editors += on ? 1 : -1; }
    private static void notifyViews() {
        for (Runnable listener : new ArrayList<>(listeners)) listener.run();
    }

    static final class Origin {
        final ComponentName home;
        final String raw;
        final boolean partial;
        Origin(ComponentName home, String raw, boolean partial) {
            this.home = home;
            this.raw = raw;
            this.partial = partial;
        }
        void write(SharedPreferences.Editor edit) {
            edit.putString(SOURCE,home.flattenToString()).putString(BASE,raw).putBoolean(PARTIAL,partial);
        }
        void save(Bundle state) {
            if (raw.length() > 70_000) return;
            state.putString(SOURCE,home.flattenToString());
            state.putString(BASE,raw);
            state.putBoolean(PARTIAL,partial);
        }
        static Origin restore(Bundle state) {
            ComponentName home = ComponentName.unflattenFromString(state.getString(SOURCE,""));
            return home == null ? null : new Origin(home,state.getString(BASE,""),state.getBoolean(PARTIAL));
        }
    }

    private static void clear(SharedPreferences.Editor edit) {
        edit.remove(ON).remove(ADB).remove(ADB_NEXT).remove(ADB_INFO).remove(KNOWN).remove(AUTO).remove(ICONS).remove(ICON_TIME)
                .remove(STATUS).remove(TIME).remove(BASE).remove(PARTIAL).remove(SOURCE);
    }

    static void enable(Context c, ComponentName choice, boolean allowAdb, List<LocalOpen.App> apps) {
        if (apps == null || apps.isEmpty() || HomeLayout.saved(c).isEmpty() || choice == null)
            throw new IllegalArgumentException("请先应用布局，再开启持续同步。");
        cancel();
        SharedPreferences.Editor edit = prefs(c).edit();
        if (!choice.equals(source(c))) clear(edit);
        if (!enabled(c) || !choice.equals(source(c))) edit.putStringSet(KNOWN,HomeInventory.keys(apps));
        edit.remove(ADB_NEXT).remove(ADB_INFO).putBoolean(ON,true).putString(SOURCE,choice.flattenToString())
                .putBoolean(ADB,allowAdb).putString(STATUS,"等待检查").apply();
        HomeSyncJob.schedule(c);
        request(c,true,true,null);
    }

    static void disable(Context c) {
        cancel();
        SharedPreferences.Editor edit = prefs(c).edit();
        clear(edit);
        edit.apply();
        HomeSyncJob.schedule(c);
    }

    // Main-thread edits and sync use the same preference transaction as the undo slot.
    static void localEdit(Context c, SharedPreferences.Editor edit, String old, HomeLayout next) {
        Set<String> auto = prefs(c).getStringSet(AUTO,Collections.emptySet());
        if (!auto.isEmpty()) edit.putStringSet(AUTO,HomeInventory.unchanged(auto,HomeLayout.decode(old),next));
    }

    static void applyDraft(Context c, HomeLayout draft, Origin origin, boolean replacing) {
        String old = HomeLayout.saved(c), next = draft.encode();
        SharedPreferences.Editor edit = prefs(c).edit();
        if (!old.equals(next)) edit.putString("previous",old).putString("layout",next);
        if (replacing) {
            cancel();
            clear(edit);
        } else if (origin == null) {
            localEdit(c,edit,old,draft);
        }
        if (origin != null) {
            origin.write(edit);
            if (!replacing) {
                Set<String> auto = HomeInventory.unchanged(prefs(c).getStringSet(AUTO,Collections.emptySet()),
                        HomeLayout.decode(old),draft);
                auto.removeAll(HomeInventory.positions(HomeLayout.decode(origin.raw)).keySet());
                edit.putStringSet(AUTO,auto).putString(STATUS,"已合并补扫结果").putLong(TIME,System.currentTimeMillis());
            }
        }
        edit.apply();
        if (replacing) HomeSyncJob.schedule(c);
    }

    static final class Draft {
        final HomeLayout layout;
        final Origin origin;
        Draft(HomeLayout layout, Origin origin) { this.layout=layout; this.origin=origin; }
    }

    // A user can correct the grid after the first import. Reflow only the historic
    // comparison copy, never resize their current desktop or widgets in the background.
    static HomeLayout comparison(HomeLayout base, HomeLayout local) {
        if (base == null || base.cols == local.cols && base.rows == local.rows && base.dockCount == local.dockCount)
            return base;
        return base.resized(local.cols,local.rows,local.dockCount);
    }

    /** Manually approved foreground scans produce a draft. Unseen apps are never treated as deleted. */
    static Draft mergeScan(Context app, HomeLayout local, HomeLayout scan, ComponentName home, boolean partial)
            throws IOException {
        if (!enabled(app) || !home.equals(source(app))) throw new IOException("同步来源已变更，请重新补扫。");
        SharedPreferences p = prefs(app);
        HomeLayout base = comparison(HomeLayout.decode(p.getString(BASE,"")),local);
        Set<String> auto = p.getStringSet(AUTO,Collections.emptySet());
        HomeLayout out = HomeMerge.merge(local,base,scan,auto,partial || p.getBoolean(PARTIAL,false));
        String icons = p.getString(ICONS,"");
        HomeSyncIcons.update(app,out,scan,icons,icons);
        HomeLayout next = partial && base != null
                ? HomeMerge.merge(base,base,scan,Collections.emptySet(),true) : scan;
        return new Draft(out,new Origin(home,next.encode(),partial));
    }

    // Home resumes only require a light check. Install broadcasts and periodic jobs force the
    // fingerprint pass. A burst of package broadcasts is coalesced into one more check.
    static boolean request(Context c, boolean manual, boolean full, Runnable done) {
        if (!enabled(c) || !manual && (editors != 0 || HomeCopyService.current() != null)) return false;
        if (active != null) {
            if (full && done == null) again = true;
            return false;
        }
        clearDeferred();
        android.app.Application app = (android.app.Application)c.getApplicationContext();
        String raw = HomeLayout.saved(app);
        ComponentName choice = source(app);
        if (raw.isEmpty() || choice == null || !app.getSystemService(UserManager.class).isUserUnlocked()) return false;
        Check check = new Check(app,raw,choice,manual,done);
        active = check;
        lastCheck = SystemClock.elapsedRealtime();
        check.work = worker.submit(() -> {
            try { check.run(full); }
            catch (RuntimeException | OutOfMemoryError failed) { check.error = "本次检查未完成，已保留原布局。"; }
            UI.post(() -> finish(check, false));
        });
        UI.postDelayed(check.timeout, 35_000);
        return true;
    }

    private static void clearDeferred() {
        if (deferred != null) UI.removeCallbacks(deferred);
        deferred = null;
    }

    private static void cancel() {
        clearDeferred();
        again = false;
        Check check = active;
        if (check == null) return;
        active = null;
        UI.removeCallbacks(check.timeout);
        check.work.cancel(true);
        if (check.done != null) check.done.run();
    }

    static void cancelBackground() {
        if (active != null && active.done != null) cancel();
    }

    private static void finish(Check check, boolean timeout) {
        if (active != check) return;
        UI.removeCallbacks(check.timeout);
        if (timeout) {
            check.work.cancel(true);
            check.error = "读取原桌面超时，已保留原布局。";
        }
        active = null;
        Context app = check.app;
        boolean changed = false;
        if (enabled(app) && check.home.equals(source(app)) && (check.manual || editors == 0)
                && check.raw.equals(HomeLayout.saved(app))) {
            SharedPreferences.Editor edit = prefs(app).edit();
            if (check.error != null) edit.putString(STATUS,check.error);
            else {
                check.publish(edit);
                changed = check.resetIcons || !check.raw.equals(check.next);
            }
            edit.putLong(TIME,System.currentTimeMillis()).apply();
        } else lastCheck = 0;
        if (check.done != null) check.done.run();
        if (changed || check.manual || editors > 0) notifyViews();
        if (again) {
            again = false;
            request(app,false,true,null);
        }
    }

    private static final class Check {
        final android.app.Application app;
        final String raw;
        final ComponentName home;
        final boolean manual;
        final Runnable done;
        final Runnable timeout = () -> finish(this,true);
        Future<?> work;
        HomeInventory.Delta delta;
        String error, next, base, hashes, message;
        int changedIcons;
        boolean resetIcons;
        long nextAdb;
        String bridgeStatus;

        Check(android.app.Application app, String raw, ComponentName home, boolean manual, Runnable done) {
            this.app = app;
            this.raw = raw;
            this.home = home;
            this.manual = manual;
            this.done = done;
        }

        private HomeLayout read(HomeLayout local, List<LocalOpen.App> apps) {
            if (HomeSource.target(app,home) == null) {
                message = "找不到原桌面，请重新选择来源。";
                return null;
            }
            String pkg = home.getPackageName();
            HomeLayout result = HomeExport.read(app,pkg,apps,local);
            if (result != null || !adb(app) || Build.VERSION.SDK_INT < 30
                    || HomeExport.authority(app,pkg) == null || Thread.currentThread().isInterrupted()) return result;
            long now = System.currentTimeMillis();
            long delay = prefs(app).getLong(ADB_NEXT,0) - now;
            if (!manual && delay > 0 && delay <= 24 * 60 * 60_000L) {
                message = prefs(app).getString(ADB_INFO,message);
                return null;
            }
            Bundle data = new Bundle();
            data.putString("home",home.flattenToString());
            Uri uri = Uri.parse("content://" + app.getPackageName() + ".homecopy");
            Bundle response = app.getContentResolver().call(uri, HomeSource.READ_LAYOUT, UUID.randomUUID().toString(), data);
            result = response == null ? null : HomeExport.parse(response.getString("xml"),apps,local);
            boolean failed = response == null || response.containsKey("error");
            if (failed)
                message = "本机 ADB 未连接，请检查配对和连接端口。";
            // Do not repeatedly reconnect on rapid returns to a launcher that denies export.
            nextAdb = now + (failed ? 30 : result == null ? 24 * 60 : 2) * 60_000L;
            bridgeStatus = result == null ? message : "已检查原桌面布局。";
            return result;
        }

        void run(boolean full) {
            SharedPreferences p = prefs(app);
            HomeLayout local = HomeLayout.decode(raw);
            if (local == null) { error = "请先检查并应用桌面布局。"; return; }
            List<LocalOpen.App> apps = LauncherAppsStore.inventory(app);
            Set<String> keys = HomeInventory.keys(apps);
            if (keys.isEmpty()) { error = "暂时无法读取已安装应用，保留原布局。"; return; }
            Set<String> old = p.getStringSet(KNOWN,Collections.emptySet());
            Set<String> auto = new HashSet<>(p.getStringSet(AUTO,Collections.emptySet()));
            java.util.Map<String,String> before = HomeInventory.positions(local);
            HomeLayout out = local, remote = null;
            message = Build.VERSION.SDK_INT >= 30 ? "未读取到布局，可用「补扫并合并」。" : "原桌面未开放布局，仍会同步应用和系统图标。";
            try {
                if (app.getSystemService(KeyguardManager.class).isKeyguardLocked())
                    message = "解锁后再检查原桌面布局。";
                else remote = read(local,apps);
            } catch (RuntimeException unavailable) {
                message = "暂时无法读取原桌面，可稍后重试或补扫。";
            }
            if (Thread.currentThread().isInterrupted()) return;
            if (remote != null) {
                try {
                    HomeLayout last = comparison(HomeLayout.decode(p.getString(BASE,"")),local);
                    out = HomeMerge.merge(local,last,remote,auto,p.getBoolean(PARTIAL,false));
                    auto.removeAll(HomeInventory.positions(remote).keySet());
                    base = remote.encode();
                    message = "已检查原桌面布局。";
                } catch (IllegalArgumentException conflict) { message = conflict.getMessage(); }
            }
            delta = HomeInventory.apply(out,old,keys,auto,pkg -> HomeInventory.gone(app,pkg));
            long elapsed = System.currentTimeMillis() - p.getLong(ICON_TIME,0);
            if (full || elapsed < 0 || elapsed >= 5 * 60_000L || !keys.equals(old)) {
                String previous = p.getString(ICONS,"");
                try {
                    String current = HomeSyncIcons.fingerprints(app,out,apps,previous);
                    changedIcons = HomeSyncIcons.update(app,out,null,previous,current);
                    resetIcons = changedIcons != 0 || previous.isEmpty();
                    hashes = current;
                } catch (IOException | RuntimeException unavailable) {
                    message += "图标更新未完成，下次重试。";
                }
            }
            next = out.encode();
            java.util.Map<String,String> after = HomeInventory.positions(out);
            int moved = 0;
            for (String key : before.keySet())
                if (after.containsKey(key) && !before.get(key).equals(after.get(key))) moved++;
            int kept = 0;
            for (String key : after.keySet()) if (before.containsKey(key)) kept++;
            String detail = raw.equals(next) && changedIcons == 0 ? "桌面无变化。" :
                    "新增 " + (after.size()-kept) + "，移除 " + (before.size()-kept) +
                    "，移动 " + moved + "，更新图标 " + changedIcons + "。";
            if (delta.full != 0) detail += "桌面已满，另有 " + delta.full + " 个应用在全部应用中。";
            message = detail + "\n" + message;
        }

        void publish(SharedPreferences.Editor edit) {
            if (resetIcons) iconRevision++;
            if (nextAdb != 0) edit.putLong(ADB_NEXT,nextAdb).putString(ADB_INFO,bridgeStatus);
            if (!raw.equals(next)) edit.putString("previous",raw).putString("layout",next);
            if (base != null) edit.putString(BASE,base).putBoolean(PARTIAL,false);
            if (hashes != null) edit.putString(ICONS,hashes).putLong(ICON_TIME,System.currentTimeMillis());
            edit.putStringSet(KNOWN,delta.known).putStringSet(AUTO,delta.auto).putString(STATUS,message);
        }
    }
}
