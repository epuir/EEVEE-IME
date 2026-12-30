package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.os.SystemClock;

import java.util.List;
import java.util.function.BooleanSupplier;

/** Exercises the actual WebView ports, foreground app and overlay service, without real user data. */
final class RuntimeChecks {
    private static void check(boolean value, String detail) {
        if (!value) throw new AssertionError("Runtime: " + detail);
    }

    private static void await(BooleanSupplier ready, String detail) {
        long end = SystemClock.uptimeMillis() + 12000;
        while (SystemClock.uptimeMillis() < end) {
            if (ready.getAsBoolean()) return;
            SystemClock.sleep(50);
        }
        check(ready.getAsBoolean(), detail);
    }

    static void routing(Context app) throws Exception {
        String source = CodeBook.example(app, "runtime");
        check(EeveeRuntime.uses(source) && DesktopTask.uses(source)
                && ProgramWindows.uses(source) && !EeveeRuntime.desktopOnly(source), "combined document");
        check(EeveeRuntime.desktopOnly(CodeBook.example(app, "compass")), "legacy desktop");
        for (String command : new String[]{"让伊布桌面和侧边栏联动，点击图标产生声音", "用Runtime读取文件并运行Python",
                "创建一个相机滤镜小应用", "写个选择文件并用 Python 统计词频的小应用"}) {
            check(TerminalRoute.pick(command, true).kind == TerminalRoute.Kind.CAMERA_CODE, command);
            String prompt = CodeBook.prompt(app, command, "");
            check(prompt.contains("eevee-runtime") && prompt.contains("writeText")
                    && prompt.contains("ee.onCamera") && prompt.contains("script"), "API for " + command);
        }
        check(CodeBook.prompt(app,"改变颜色",source).contains("ee.onDesktop"), "retain multiple hosts on revision");
    }

    static void ui(Instrumentation test) throws Exception {
        Context c = test.getTargetContext();
        String html = """
                <!doctype html><html><meta name="eevee-runtime" content="1"><title>接口测试</title><script>
                const r=ee.runtime;
                if(!Object.isFrozen(r)||!r.has('events')||typeof ee.physics()!=='object')throw Error("runtime");
                if(r.host==='app'){
                    r.on('ping',(x,from)=>{
                        if(from==='window'&&x===8&&ee.get('runs')>0) {
                            ee.set('pong',true);
                            r.emit('answer',x*2);
                        }
                    });
                    r.call('readText').then(()=>ee.set('unsafe',true),()=>ee.set('blocked',true));
                    Promise.all([r.call('filter',{preset:'海盐微光',strength:25}),
                        r.call('effect',{preset:'stars'})]).then(()=>ee.set('layers',true));
                }else{
                    if(r.has('camera')||r.has('device')||r.has('script'))throw Error("wrong scope");
                    ee.window({width:100,height:100});
                    r.on('answer',n=>ee.set('answer',n));
                    ee.set('runs',ee.get('runs',0)+1);
                    r.emit('ping',8);
                }
                </script></html>
                """;
        String work = CodeBook.create(c, html), copy = CodeBook.create(c, html);
        CodeRunActivity ui = (CodeRunActivity)test.startActivitySync(CodeRunActivity.intent(c,work)
                .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            await(() -> CodeBook.data(c,work).contains("\"blocked\":true")
                    && CodeBook.data(c,work).contains("\"layers\":true"), "foreground tools and local layers");
            test.runOnMainSync(() -> check(MiniService.startProgram(ui,copy,0,false),"launch copy"));
            await(() -> CodeBook.data(c,copy).contains("runs"), "copy startup");
            test.runOnMainSync(() -> check(MiniService.startProgram(ui,work,0,false),"launch window"));
            await(() -> CodeBook.data(c,work).contains("\"answer\":16"), "two-way events and state");
            test.runOnMainSync(() -> {
                check(!CodeBook.data(c,copy).contains("answer") && !CodeBook.data(c,work).contains("unsafe"), "isolation");
                RuntimeTasks group = group(c,work);
                check(group.windows != null && !group.paused() && group.label().contains("应用"), "one task");
                group.pause(c, true);
                check(ui.suspended() && group.windows.count() == 0 && MiniService.program(copy).visible(), "pause only this work");
                group(c,work).pause(c,false);
            });
            await(() -> CodeBook.data(c,work).contains("\"runs\":2"), "restore after pause");
            test.runOnMainSync(() -> {
                RuntimeTasks.stop(c,work);
                check(ui.isFinishing() && MiniService.program(work)==null && MiniService.program(copy)!=null, "group stop");
            });
        } finally {
            test.runOnMainSync(() -> { CodeBook.delete(c,work); CodeBook.delete(c,copy); ui.finish(); });
        }
    }

    private static RuntimeTasks group(Context c, String work) {
        List<RuntimeTasks> all = RuntimeTasks.list(c, DesktopTask.all(c), MiniService.programs());
        for (RuntimeTasks item : all) if (work.equals(item.id)) return item;
        throw new AssertionError("Runtime work missing");
    }
}
