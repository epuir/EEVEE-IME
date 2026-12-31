package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;
import java.io.IOException;
import java.util.concurrent.Callable;
import java.util.concurrent.FutureTask;
import org.json.JSONObject;

/** Run on a disposable device with notifications enabled. No AI service or private data needed. */
final class AutomationChecks {
    private static void check(boolean ok,String note){if(!ok)throw new AssertionError(note);}
    private static <T> T main(Instrumentation test,Callable<T> call) throws Exception {
        FutureTask<T> task=new FutureTask<>(call);
        test.runOnMainSync(task);
        return task.get();
    }
    private static JSONObject apply(AutomationSpec rule,JSONObject state,String type,long time,int n) throws Exception {
        JSONObject event=new JSONObject().put("time",time).put("battery",n).put("value",n)
                .put("charging",true).put("type",type);
        JSONObject output=AutomationSpec.decode(AutomationJs.evaluate(rule.program(event,state)));
        rule.validate(output);
        return output;
    }
    private static JSONObject waitFor(Instrumentation test,Context c,String id,int hits) throws Exception {
        long end=SystemClock.elapsedRealtime()+15000;
        do {
            JSONObject s=main(test,()->AutomationService.status(c,id));
            if(s.optInt("hits")>=hits)return s;
            SystemClock.sleep(100);
        } while(SystemClock.elapsedRealtime()<end);
        throw new AssertionError("task stalled "+main(test,()->AutomationService.log(id)));
    }
    private static final String HTML="""
        <html><head><meta name="eevee-runtime" content="1"><title>测试</title></head>
        <body><script type="application/eevee-automation" data-events="start,tile,manual,message,interval"
            data-actions="tile,emit" data-interval="10">
            state.n=(state.n||0)+1;
            state.from=event.type;
            ee.tile(!!(state.n%2),'第'+state.n+'次');ee.emit(state.n);
        </script></body></html>
        """;
    static void run(Instrumentation test)throws Exception {
        Context c=test.getTargetContext();
        Intent battery=new Intent(Intent.ACTION_BATTERY_CHANGED).putExtra(android.os.BatteryManager.EXTRA_LEVEL,160)
                .putExtra(android.os.BatteryManager.EXTRA_SCALE,200).putExtra(android.os.BatteryManager.EXTRA_PLUGGED,1);
        JSONObject status=ScenePorts.snapshot(c,"test",battery);
        check(status.getInt("battery")==80 && status.getBoolean("plugged"),"broadcast over hardware capacity");
        String request="晚上回家连接家里的 Wi-Fi 并且充电时降低亮度和音量";
        check(TerminalRoute.pick(request,true).kind==TerminalRoute.Kind.CAMERA_CODE,"automation route");
        check(CodeBook.prompt(c,request,"").contains(AutomationSpec.TYPE),"missing generation contract");
        try { AutomationSpec.parse(HTML.replace("=\"10\"","=\"1\""));throw new AssertionError("bad interval"); }
        catch(IOException expected){check(expected.getMessage().contains("86400"),"interval message");}
        try { apply(AutomationSpec.parse(HTML.replace("ee.emit(state.n)","ee.restore('dnd')")),new JSONObject(),"start",1,1);
            throw new AssertionError("undeclared action"); }
        catch(IOException expected){check(expected.getMessage().contains("未声明"),"wrong error");}
        try { apply(AutomationSpec.parse(HTML.replace("ee.emit(state.n)","state.d=Array.from({length:80}).reduce(a=>[a],0)")),new JSONObject(),"start",1,1);
            throw new AssertionError("deep data"); }
        catch(IOException expected){check(expected.getMessage().contains("嵌套"),"data guard");}
        var focus=AutomationSpec.parse(CodeBook.example(c,"auto-focus"));
        var power=AutomationSpec.parse(CodeBook.example(c,"auto-power"));
        var ready=apply(focus,new JSONObject(),"message",11,1).getJSONObject("state");
        var active=apply(focus,ready,"tile",100,1).getJSONObject("state");
        check(active.getLong("end")==60100,"minute choice");
        check(apply(focus,active,"interval",60200,1).getJSONObject("state").getInt("rounds")==1,"timer");
        var journal=apply(power,new JSONObject(),"start",1,79).getJSONObject("state");
        var threshold=apply(power,journal,"battery",2,80);
        check(threshold.getJSONArray("calls").length()==1 && apply(power,threshold.getJSONObject("state"),"battery",3,81)
                .getJSONArray("calls").length()==0,"one reminder per threshold crossing");

        var ui=(TerminalActivity)test.startActivitySync(new Intent(c,TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        String a=CodeBook.create(c,HTML.replace(",interval","")),b=CodeBook.create(c,HTML);
        String wifi=CodeBook.create(c,HTML.replace("start,tile,manual,message,interval","start,wifi")
                .replace("state.n=(state.n||0)+1;", "state.n=1;state.keys=('ssid' in event)&&('connected' in event);"));
        try {
            main(test,()->{AutomationService.start(ui,a);AutomationService.start(ui,b);AutomationService.start(ui,wifi);return true;});
            waitFor(test,c,a,1);waitFor(test,c,b,1);
            check(waitFor(test,c,wifi,1).getJSONObject("state").getBoolean("keys"),"network fields");
            main(test,()->{
                check(AutomationService.tileActive(a) && AutomationService.tileActive(b),"both live");
                check(RuntimeTasks.list(c,java.util.Collections.emptyList(),java.util.Collections.emptyList())
                        .stream().filter(task->task.id.equals(a)||task.id.equals(b)||task.id.equals(wifi)).count()==3,"terminal list");
                AutomationService.stop(wifi);
                ui.finish();
                check(AutomationService.triggerTile(c,a,1),"tile trigger");
                return true;
            });
            check(waitFor(test,c,a,2).getJSONObject("state").getString("from").equals("tile"),"background tile");
            main(test,()->{
                check(!AutomationService.tileActive(a) && AutomationService.tileActive(b),"separate tile states");
                AutomationService.pause(a,true);
                check(!AutomationService.signal(a,"manual",null),"paused job blocked");
                return true;
            });
            check(waitFor(test,c,b,2).getJSONObject("state").getString("from").equals("interval"),"interval while paused sibling");
            main(test,()->{
                AutomationService.pause(a,false);
                check(AutomationService.signal(a,"message",42),"resume");
                AutomationService.stop(b);
                check(AutomationService.running(a) && !AutomationService.running(b),"independent stop");
                check(AutomationService.status(c,b).getJSONObject("state").getInt("n")==2,"saved state");
                return true;
            });
            check(waitFor(test,c,a,3).getJSONObject("state").getInt("n")==3,"isolated state");
        } finally {
            main(test,()->{
                CodeBook.delete(c,a);CodeBook.delete(c,b);CodeBook.delete(c,wifi);
                check(AutomationService.status(c,b).getJSONObject("state").length()==0,"state removed");
                if(!ui.isFinishing())ui.finish();
                return true;
            });
        }
    }
}
