package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewGroup;
import android.widget.CheckBox;
import android.widget.TextView;
import java.util.concurrent.atomic.AtomicReference;
import org.json.JSONObject;
import java.io.IOException;
import java.util.concurrent.Callable;
import java.util.concurrent.FutureTask;
import java.util.concurrent.LinkedBlockingQueue;
import java.util.concurrent.TimeUnit;

final class SpeechChecks {
    private static <T>T main(Instrumentation test,Callable<T> block)throws Exception{
        FutureTask<T> task=new FutureTask<>(block);
        test.runOnMainSync(task);
        return task.get();
    }
    private static void check(boolean ok,String what){
        if(!ok)throw new AssertionError(what);
    }
    private static JSONObject waitFor(LinkedBlockingQueue<JSONObject> events,String state)throws Exception{
        JSONObject last=null;
        for(int n=0;n<100;n++){
            JSONObject e=events.poll(18,TimeUnit.SECONDS);
            if(e==null)throw new AssertionError("waiting "+state+" last "+last);
            if("error".equals(e.optString("state")))throw new AssertionError(e.toString());
            if(state.equals(e.optString("state")))return e;
            last=e;
        }
        throw new AssertionError("no "+state);
    }

    static void run(Instrumentation test)throws Exception{
        Context c=test.getTargetContext();
        String command="做一个充电时自动语音播报电量的助手";
        check(TerminalRoute.pick(command,true).kind==TerminalRoute.Kind.CAMERA_CODE,"speech route");
        check(TerminalRoute.pick("伊布朗读室",false).index==SpeechSpec.EXAMPLE,"direct offline reader");
        check(TerminalRoute.pick("随身播报",false).index==SpeechSpec.CLOCK,"direct offline tile");
        check(!SpeechSpec.requested("长按空格语音输入"),"dictation");
        String prompt=CodeBook.prompt(c,command,"");
        check(prompt.contains("ee.speech.speak")&&prompt.contains(AutomationSpec.TYPE),"automation prompt");
        String source="<script type=\"application/eevee-automation\" data-events=\"manual\" data-actions=\"speak\">"
                +"ee.speak('剩余电量'+event.battery+'%',{voice:10})</script>";
        check(!SynthBus.uses(source)&&SynthBus.uses("ee.speech.speak('你好')"),"separate grants");
        AutomationSpec spec=AutomationSpec.parse(source);
        JSONObject response=AutomationSpec.decode(AutomationJs.evaluate(spec.program(new JSONObject().put("battery",62),new JSONObject())));
        check(spec.validate(response).getJSONArray(0).getString(1).equals("剩余电量62%"),"automation bridge");
        try{AutomationSpec.parse(source.replace("=\"speak\"","=\"notify\"")).validate(response);throw new AssertionError("undeclared");}
        catch(IOException good){check(good.getMessage().contains("未声明"),"wrong permission");}
        for(String invalid:new String[]{"{voice:174}","{voice:-1}","{pitch:0}","{queue:'spam'}","{speed:'1'}","{volume:2}","{voice:1.5}"}){
            try{new SpeechSpec("测试",new JSONObject(invalid),false);throw new AssertionError(invalid);}
            catch(IOException good){}
        }
        check(SpeechEngine.normalize("EEVEE 当前电量80%").contains("百分之80"),"percent");
        check(SpeechSpec.end("你好，今天我们去公园。然后一起回家。",0)==11,"sentence boundary");
        check(ScreenPrivacy.containsCredential("您的验证码是 654321"),"skip private responses");
        check(!ScreenPrivacy.containsCredential("下午三点开会"),"ordinary response");
        check(SpeechEngine.normalize("今晚电量80%").contains("百分之80"),"percent input");
        check(SpeechSpec.end("一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十一二三四五"+"🌸一",0)==35,"keep pairs together");
        var clock=AutomationSpec.parse(CodeBook.example(c,"auto-voice"));
        JSONObject event=new JSONObject("{time:10000,type:'power',plugged:true,hour:23,battery:32,minute:8}");
        JSONObject night=AutomationSpec.decode(AutomationJs.evaluate(clock.program(event,new JSONObject())));
        check(clock.validate(night).length()==0,"night quiet");
        event.put("type","tile");
        JSONObject manual=AutomationSpec.decode(AutomationJs.evaluate(clock.program(event,new JSONObject())));
        check(clock.validate(manual).getJSONArray(0).getString(1).equals("现在是23点8分。"),"manual clock");
        event.put("type","power").put("hour",9);
        JSONObject day=AutomationSpec.decode(AutomationJs.evaluate(clock.program(event,new JSONObject())));
        check(clock.validate(day).getJSONArray(0).getString(1).contains("百分之32"),"power speech");
        check(clock.validate(AutomationSpec.decode(AutomationJs.evaluate(clock.program(
                event.put("time",20000),day.getJSONObject("state"))))).length()==0,"power dedupe");
        for(String names:new String[]{"speech","auto-voice"}) {
            String html=CodeBook.example(c,names);
            check(EeveeRuntime.uses(html)&&SpeechSpec.uses(html)&&SynthBus.uses(html)==names.equals("speech"),"capabilities "+names);
        }
        LinkedBlockingQueue<JSONObject> events=new LinkedBlockingQueue<>(),other=new LinkedBlockingQueue<>();
        SpeechEngine.Session a=new SpeechEngine.Session(c,events::add),b=new SpeechEngine.Session(c,other::add);
        try{
            main(test,()->{
                a.speak(new SpeechSpec("你好，我是伊布。接下来读一段长文。",new JSONObject(),false));
                a.speak(new SpeechSpec("下一段",new JSONObject("{queue:'append'}"),false));
                return true;
            });
            JSONObject playing=waitFor(events,"playing");
            check(playing.getInt("queued")==2,"append");
            Thread.sleep(270);
            main(test,()->{a.pause();return true;});
            waitFor(events,"paused");
            main(test,()->b.speak(new SpeechSpec("电量百分之八十",new JSONObject("{voice:10,speed:1.4,pitch:1.15}"),true)));
            waitFor(other,"playing");
            check(waitFor(other,"finished").getInt("position")==7,"second session");
            main(test,()->{a.resume();return true;});
            waitFor(events,"playing");
            main(test,()->{a.stop();return true;});
            waitFor(events,"stopped");
            main(test,()->{
                a.speak(new SpeechSpec("测试停止",new JSONObject(),false));
                return a.speak(new SpeechSpec("你好，欢迎来到伊布。今天是周三。",new JSONObject("{voice:0,speed:1.6}"),false));
            });
            JSONObject done=waitFor(events,"finished");
            check(done.getInt("position")==done.getInt("length")&&!done.has("text"),"completion");
            boolean muted=SynthBus.prefs(c).getBoolean("muted",false);
            try{
                main(test,()->{
                    a.speak(new SpeechSpec("请测试静音",new JSONObject(),false));
                    b.speak(new SpeechSpec("排队中的语音",new JSONObject(),true));
                    SynthBus.prefs(c).edit().putBoolean("muted",true).apply();
                    SynthBus.update(c);
                    return true;
                });
                waitFor(events,"stopped");
                waitFor(other,"stopped");
            }finally{
                main(test,()->{
                    SynthBus.prefs(c).edit().putBoolean("muted",muted).apply();
                    SynthBus.update(c);
                    return true;
                });
            }
        }finally{
            main(test,()->{a.close();b.close();return true;});
        }
        bridge(test);
        chat(test);
    }

    private static TextView find(View v,String label){
        if(v instanceof TextView text && text.getText().toString().equals(label))return text;
        if(v instanceof ViewGroup group)for(int i=0;i<group.getChildCount();i++){
            TextView found=find(group.getChildAt(i),label);
            if(found!=null)return found;
        }
        return null;
    }
    private static void chat(Instrumentation test)throws Exception{
        Context c=test.getTargetContext();
        var ui=(ChatActivity)test.startActivitySync(new Intent(c,ChatActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try{
            long end=SystemClock.uptimeMillis()+3000;
            while(!main(test,ui::hasWindowFocus) && SystemClock.uptimeMillis()<end)SystemClock.sleep(60);
            main(test,()->{
                View root=ui.getWindow().getDecorView();
                CheckBox on=(CheckBox)find(root,"本次对话自动朗读新回复 · 本机合成");
                check(on!=null&&!on.isChecked(),"speech must start off");
                ui.showReply(new AiProfile.Turn("你好","你好，我是伊布。"),false);
                check(find(root,"停止")==null,"no autoplay");
                find(root,"朗读").performClick();
                find(root,"停止").performClick();
                on.setChecked(true);
                ui.showReply(new AiProfile.Turn("你好","试试自动朗读。"),false);
                check(find(root,"停止")!=null,"autoplay");
                ui.showReply(new AiProfile.Turn("收到","验证码是 654321"),false);
                check(find(root,"停止")==null&&find(root,"回复可能含有敏感信息，已跳过自动朗读。")!=null,
                        "credential suppression");
                return true;
            });
        }finally{test.runOnMainSync(ui::finish);}
    }

    private static void bridge(Instrumentation test)throws Exception{
        Context c=test.getTargetContext();
        String html="""
                <!doctype html><html><head><title>朗读授权检查</title></head><body><script>
                (async()=>{
                  const r=ee.speech;
                  if(!ee.runtime.has('speech') || !(await r.status()).offline)throw Error('missing speech');
                  let denied=false;
                  try{await r.speak('未授权')}catch(e){denied=true}
                  if(!denied)throw Error('missing consent');
                  ee.set('phase','denied');
                  while(!ee.sound.enabled)await new Promise(resolve=>setTimeout(resolve,70));
                  const off=r.on(s=>{
                    if(s.state==='playing')ee.set('phase','playing');
                    if(s.state==='stopped'){off();ee.set('phase','stopped')}
                    if(s.state==='error')ee.set('phase',s.error)
                  });
                  await ee.speak('这是一段本机语音，请在播放时关闭声音。',{voice:10});
                })().catch(e=>ee.set('phase',String(e)));
                </script></body></html>
                """.trim().replace("<body>","<body><!--"+java.util.UUID.randomUUID()+"-->");
        var ui=(TerminalActivity)test.startActivitySync(new Intent(c,TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        String id=CodeBook.create(c,html),key=SynthBus.key(html);
        check(!SynthBus.prefs(c).contains(key),"fresh source has no remembered grant");
        AtomicReference<CodeView> host=new AtomicReference<>();
        AtomicReference<String> error=new AtomicReference<>();
        try{
            test.runOnMainSync(()->{
                CodeView view=new CodeView(ui,error::set,ignored->{});
                host.set(view);
                ui.setContentView(view);
                view.work(id);
                view.load(html,"{}");
            });
            for(String target:new String[]{"denied","playing","stopped"}){
                long limit=SystemClock.uptimeMillis()+12000;
                String phase="";
                while(SystemClock.uptimeMillis()<limit && error.get()==null){
                    phase=new JSONObject(CodeBook.data(c,id)).optString("phase");
                    if(target.equals(phase))break;
                    SystemClock.sleep(50);
                }
                check(target.equals(phase),"speech bridge "+target+" got "+phase+" / "+error.get());
                if(!target.equals("stopped"))
                    test.runOnMainSync(()->SynthBus.allow(c,key,"授权测试",target.equals("denied")));
            }
        }finally{
            test.runOnMainSync(()->{
                SynthBus.allow(c,key,"授权测试",false);
                if(host.get()!=null)host.get().close();
                CodeBook.delete(c,id);
                ui.finish();
            });
            check(SynthBus.prefs(c).edit().remove(key).commit(),"persist grant removal");
        }
    }
}
