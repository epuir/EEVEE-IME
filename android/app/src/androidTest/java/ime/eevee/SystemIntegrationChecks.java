package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;

import org.json.JSONObject;
import java.util.concurrent.atomic.AtomicReference;

final class SystemIntegrationChecks {
    private static void check(boolean ok,String message) {
        if (!ok) throw new AssertionError(message);
    }
    static void run(Context context) throws Exception {
        for (String text:new String[]{"用环境光改变屏幕亮度","做媒体音量滑块","应用使用统计图","制作会议勿扰开关",
                "帮我绑定控制中心磁贴","做个系统计时器","制作红外遥控器","按软件使用时长做桌面小组件"}) {
            TerminalRoute route=TerminalRoute.pick(text,true);
            check(route.kind==TerminalRoute.Kind.CAMERA_CODE && TerminalPlanner.direct(route,text)==TerminalPlanner.Target.RUNTIME,
                    "system route "+text+" got "+route.kind);
        }
        String request="做个专注模式，联动音量、勿扰和系统计时器";
        String prompt=CodeBook.prompt(context,request,"");
        String name=CodeBook.EXAMPLES[DeviceGuide.CONTROLS];
        String example=CodeBook.example(context,name);
        check("system-controls".equals(name) && EeveeRuntime.uses(example),"system remote example");
        for (String api:new String[]{"ee.system","ee.audio.volume","ee.usage.query","ee.alarm.timer",
                "ee.infrared.nec","ee.tiles.bind","ee.events.on"}) {
            check(prompt.contains(api) && example.contains(api),"missing API "+api);
        }
    }

    // Exercise the actual bundled bootstrap. No permissions or real hardware calls should be required.
    static void bridge(Instrumentation test) throws Exception {
        Context context=test.getTargetContext();
        String html="""
                <!doctype html><html><head><meta name="eevee-runtime" content="1"><title>System check</title></head>
                <body><script>
                (async()=>{
                  for(const op of ['brightness','dnd','volume','usage']){
                    if(!ee.system.has(op))throw Error(op);
                    const status=await ee.system.status(op);
                    if(status.authorized!==false)throw Error('grant leak '+op)
                  }
                  const state=await ee.events.watch();
                  await ee.events.stop();
                  if(typeof state.charging!=='boolean')throw Error('bad snapshot');
                  for(const attempt of [()=>ee.system.brightness(40),()=>ee.system.dnd(true),
                       ()=>ee.audio.volume(45),()=>ee.usage.query(1),()=>ee.tiles.bind('测试'),
                       ()=>ee.alarm.timer(30),()=>ee.infrared.nec(0,1)]){
                    const pending=attempt();
                    let denied=false;
                    try{await pending}catch(e){denied=true}
                    if(!denied)throw Error('missing consent')
                  }
                  ee.set('result','ok')
                })().catch(e=>ee.set('result',String(e)));
                </script></body></html>
                """;
        String id=CodeBook.create(context,html);
        var ui=(TerminalActivity)test.startActivitySync(new Intent(context,TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        var error=new AtomicReference<String>();
        var host=new AtomicReference<CodeView>();
        try {
            test.runOnMainSync(()->{
                CodeView view=new CodeView(ui,error::set,ignored->{});
                host.set(view);
                ui.setContentView(view);
                view.work(id);
                view.load(CodeBook.load(context,id),"{}");
            });
            long end=SystemClock.uptimeMillis()+10000;
            while (SystemClock.uptimeMillis()<end && error.get()==null) {
                JSONObject data=new JSONObject(CodeBook.data(context,id));
                if (data.has("result")) {
                    check("ok".equals(data.optString("result")),"system bridge "+data);
                    return;
                }
                SystemClock.sleep(50);
            }
            throw new AssertionError("system bridge timeout / "+error.get());
        } finally {
            test.runOnMainSync(()->{
                if (host.get()!=null) host.get().close();
                ui.finish();
                CodeBook.delete(context,id);
            });
        }
    }
}
