package ime.eevee;

import android.app.Instrumentation;
import android.app.job.JobInfo;
import android.app.job.JobScheduler;
import android.content.ComponentName;
import android.content.Context;
import android.content.SharedPreferences;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

final class HomeSyncChecks {
    static void run(Instrumentation device) throws Exception {
        String a="test.one/test.one.App", b="test.two/test.two.Main", c="test.new/test.new.Main";
        HomeLayout local=HomeLayout.create(HomeStyle.XIAOMI);
        local.dock[0]=new HomeLayout.Cell("工作",Arrays.asList(a,b));
        local.widgets.add(new HomeLayout.Widget("one",91,"test.host/.Clock",0,0,0,2,1));
        Set<String> pair=new HashSet<>(Arrays.asList(a,b));
        HomeInventory.Delta first=HomeInventory.apply(local,pair,new HashSet<>(Arrays.asList(b,c)),
                Collections.emptySet(),pkg -> false);
        require(first.removed==0 && first.known.contains(a) && local.dock[0].folder(),"disabled is not removed");
        require(first.added==1 && first.auto.contains(c) && local.pages.get(0)[2]!=null,"avoid widget");
        HomeLayout original=HomeLayout.decode(local.encode());
        HomeLayout.move(local.pages.get(0),2,local.pages.get(0),3,false);
        require(HomeInventory.unchanged(first.auto,original,local).isEmpty(),"manual placeholder move");
        HomeLayout aligned=HomeSync.comparison(original,original.resized(5,6,4));
        require(aligned.cols==5 && aligned.dockCount==4 && aligned.pages.get(0)[2]!=null
                && original.cols==4,"re-align baseline after grid correction");
        HomeInventory.Delta removed=HomeInventory.apply(local,first.known,new HashSet<>(Arrays.asList(b,c)),
                first.auto,pkg -> true);
        require(removed.removed==1 && !local.dock[0].folder() && local.dock[0].items.contains(b),"collapse folder");
        require(removed.added==0 && HomeInventory.positions(local).size()==2,"repeat without duplicates");
        local.pages.get(0)[3]=null;
        require(HomeInventory.apply(local,removed.known,removed.known,removed.auto,p -> true).added==0
                && local.pages.get(0)[3]==null,"do not restore intentionally hidden app");
        Context app=device.getTargetContext();
        JobScheduler scheduler=app.getSystemService(JobScheduler.class);
        require("android.permission.BIND_JOB_SERVICE".equals(app.getPackageManager()
                .getServiceInfo(new ComponentName(app,HomeSyncJob.class),0).permission),"job protected");
        SharedPreferences prefs=HomeSync.prefs(app);
        if (HomeSync.enabled(app)) return;
        Map<String,?> previous=prefs.getAll();
        List<LocalOpen.App> current=LauncherAppsStore.inventory(app);
        List<LocalOpen.App> snapshot=new ArrayList<>(current);
        snapshot.removeIf(item -> item.component.getPackageName().equals(app.getPackageName()));
        if (snapshot.isEmpty()) return;
        HomeLayout installed=HomeLayout.create(HomeStyle.XIAOMI);
        installed.searchBar=true;
        installed.searchHold=HomeLayout.Action.TERMINAL;
        installed.gestures[1]=HomeLayout.Action.CHAT;
        String mine=new ComponentName(app,MainActivity.class).flattenToString();
        ComponentName absent=new ComponentName("test.absent","test.absent.Launcher");
        CountDownLatch finished=new CountDownLatch(1);
        Runnable observer=finished::countDown;
        try {
            device.runOnMainSync(() -> {
                installed.save(app);
                HomeSync.watch(observer);
                HomeSync.enable(app,absent,false,snapshot);
            });
            require(finished.await(15,TimeUnit.SECONDS),"check completion");
            HomeLayout saved=HomeLayout.load(app);
            require(saved.searchHold==HomeLayout.Action.TERMINAL && saved.gestures[1]==HomeLayout.Action.CHAT,
                    "local gestures");
            require(HomeInventory.positions(saved).containsKey(mine),"automatic placement without source or ADB");
            JobInfo job=scheduler.getPendingJob(HomeSyncJob.ID);
            require(job!=null && job.isPeriodic() && job.isPersisted(),"scheduled");
            HomeLayout scan=installed.blank(1);
            scan.pages.get(0)[4]=new HomeLayout.Cell(mine);
            HomeSync.Draft result=HomeSync.mergeScan(app,saved,scan,absent,true);
            require(result.layout.pages.get(0)[4]!=null && HomeLayout.saved(app).equals(saved.encode()),"scan is a draft");
            device.runOnMainSync(() -> {
                HomeSync.applyDraft(app,result.layout,result.origin,false);
                HomeSync.request(app,true,true,null);
                HomeLayout.undo(app);
            });
            device.waitForIdleSync();
            require(!HomeSync.enabled(app) && scheduler.getPendingJob(HomeSyncJob.ID)==null,"undo cancels job");
            require(HomeLayout.saved(app).equals(saved.encode()),"undo while busy");
        } finally {
            device.runOnMainSync(() -> {
                HomeSync.unwatch(observer);
                HomeSync.disable(app);
                SharedPreferences.Editor edit=prefs.edit().clear();
                for (Map.Entry<String,?> e:previous.entrySet()) {
                    Object value=e.getValue();
                    if (value instanceof String str) edit.putString(e.getKey(),str);
                    else if (value instanceof Boolean b1) edit.putBoolean(e.getKey(),b1);
                    else if (value instanceof Long l) edit.putLong(e.getKey(),l);
                    else if (value instanceof Integer n) edit.putInt(e.getKey(),n);
                    else if (value instanceof Set<?> set) {
                        Set<String> values=new HashSet<>();
                        for (Object v:set) values.add((String)v);
                        edit.putStringSet(e.getKey(),values);
                    }
                }
                edit.apply();
            });
        }
    }
    private static void require(boolean ok, String what) {
        if (!ok) throw new AssertionError("desktop sync: "+what);
    }
}
