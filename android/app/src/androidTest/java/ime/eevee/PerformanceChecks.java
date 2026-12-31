package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.app.UiAutomation;
import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;
import android.view.accessibility.AccessibilityNodeInfo;

import java.io.IOException;
import java.util.ArrayList;

final class PerformanceChecks {
    private static void check(boolean ok,String msg) { if (!ok) throw new AssertionError(msg); }

    static String run(Instrumentation t) throws Exception {
        Context c=t.getTargetContext();
        WorkPerformance.Stats empty=new WorkPerformance.Stats(120);
        check(empty.instruction().isEmpty() && empty.summary(60).contains("样本较少"),"sparse window");
        WorkPerformance.Stats stats=new WorkPerformance.Stats(120);
        for(int n=1;n<=20;n++) stats.add(1000000L*n,n==1 ? -1 : 12000000,n==12?1:0,
                8333333L*n+(n>=12?100000000L:0));
        check(stats.summary(15).contains("P95 19.0 ms") && stats.instruction().contains("超时 8 帧")
                && stats.instruction().contains("帧间隔中位数 8.3 ms · P95 8.3 ms") && stats.summary(15).contains("另有 1 条")
                && !stats.instruction().contains("PSS"),"incorrect frame summary");
        versions(t,c);
        history(t,c);
        packet();
        sample(t,c);
        return "PASS versions + legacy data isolation, packed rows, P95, foreground sampling and AI draft";
    }

    private static void versions(Instrumentation t,Context c) throws Exception {
        String one="<html><title>旧版</title><body>1</body></html>";
        String two=one.replace("旧版","新版");
        String data="{\"score\":3}";
        ArrayList<String> temp=new ArrayList<>();
        try {
            String a=CodeBook.create(c,one);
            temp.add(a);
            c.getSharedPreferences("code_works_v1",0).edit().putString("data_"+a,data).apply();
            check(data.equals(CodeBook.data(c,a)),"0.70 data");
            CodeBook.save(c,a,"{}");
            check("{}".equals(CodeBook.data(c,a)),"legacy score came back");
            CodeBook.save(c,a,data);
            String b=CodeBook.create(c,two,a); temp.add(b);
            CodeBook.save(c,b,"{\"score\":5}");
            String unrelated=CodeBook.create(c,two); temp.add(unrelated);
            try { CodeBook.restore(c,b,unrelated); throw new AssertionError("unrelated revision"); }
            catch (IOException expected) {}
            String restored=CodeBook.restore(c,b,a); temp.add(restored);
            check(CodeBook.versions(c,restored).equals(java.util.Arrays.asList(restored,b,a))
                    && CodeBook.version(c,restored)==3 && one.equals(CodeBook.load(c,restored))
                    && two.equals(CodeBook.load(c,b)) && "{}".equals(CodeBook.data(c,restored))
                    && data.equals(CodeBook.data(c,a)) && CodeBook.data(c,b).contains("5"),"version isolation");
            t.runOnMainSync(()->CodeBook.delete(c,a));
            temp.remove(a);
            check(CodeBook.versions(c,b).size()==2 && !c.getSharedPreferences("code_state_"+a,0).contains("data"),
                    "delete root");
            check(!CodeBook.validState(String.join("",java.util.Collections.nCopies(90000,"语"))),"UTF-8 limit");
        } finally {
            t.runOnMainSync(()-> {for (String id:temp)CodeBook.delete(c,id);});
        }
    }

    private static void packet() throws Exception {
        DesktopPacket packet=new DesktopPacket();
        StringBuilder row=new StringBuilder("#").append((char)257).append((char)72);
        float[] values={-2.25f,3.5f,-70f,1f,23f,11f,0f,.85f};
        for(float f:values) {
            int bits=Float.floatToRawIntBits(f);
            row.append((char)(256+(bits&2047))).append((char)(256+((bits>>>11)&2047)))
                    .append((char)(256+(bits>>>22)));
        }
        String good=row+"{\"visual\":false}";
        for(int i=0;i<2;i++) {
            check(packet.start(good,1)==1 && packet.next()==8,"fields");
            for(int j=0;j<values.length;j++)check(packet.get(j,1,-100,100)==values[j],"packed precision");
            check(!packet.finish().getBoolean("visual"),"options");
        }
        for (String broken:new String[]{"#","\u0001a",row.substring(0,8),
                good.substring(0,3)+'\u0000'+good.substring(4),good.replace((char)257,(char)259)}) {
            try {
                int len=packet.start(broken,1);
                for(int i=0;i<len;i++)packet.next();
                packet.finish();
                throw new AssertionError("bad packet accepted");
            } catch(org.json.JSONException rejected) {}
        }
    }

    private static AccessibilityNodeInfo node(UiAutomation automation,String text,long wait) {
        long end=SystemClock.uptimeMillis()+wait;
        do {
            AccessibilityNodeInfo root=automation.getRootInActiveWindow();
            if(root!=null) for(AccessibilityNodeInfo item:root.findAccessibilityNodeInfosByText(text))
                if (item.isVisibleToUser()) return item;
            SystemClock.sleep(80);
        } while(SystemClock.uptimeMillis()<end);
        throw new AssertionError("missing "+text);
    }
    private static void press(AccessibilityNodeInfo item) {
        while(item!=null && !item.isClickable()) item=item.getParent();
        check(item!=null && item.performAction(AccessibilityNodeInfo.ACTION_CLICK),"button not clickable");
    }

    static String large(Instrumentation t) throws Exception {
        String begin="<html><title>完整项目</title><body><!--";
        String end="--><h1>到达最后一行</h1></body></html>";
        String input=begin+new String(new char[CodeBook.LIMIT-begin.length()-end.length()]).replace('\0','中')+end;
        GenerationResult generated=GenerationResult.decode(GenerationResult.code(input).encode());
        check(input.equals(generated.codeSource()),"large result did not round trip");
        Context c=t.getTargetContext();
        TerminalActivity ui=(TerminalActivity)t.startActivitySync(new Intent(c,TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        Instrumentation.ActivityMonitor studio=t.addMonitor(CodeStudioActivity.class.getName(),null,false);
        Instrumentation.ActivityMonitor preview=t.addMonitor(CodeRunActivity.class.getName(),null,false);
        Activity opened=null,run=null,edit=null,restored=null;
        Instrumentation.ActivityMonitor terminal=null,recreate=null;
        try {
            t.runOnMainSync(()->{
                try { generated.show(ui); }
                catch (IOException failure) { throw new AssertionError(failure); }
            });
            opened=t.waitForMonitorWithTimeout(studio,8000);
            check(opened instanceof CodeStudioActivity,"cannot open large generation");
            UiAutomation automation=t.getUiAutomation();
            press(node(automation,"预览",6500));
            run=t.waitForMonitorWithTimeout(preview,8000);
            check(run instanceof CodeRunActivity,"cannot open large preview");
            node(automation,"预览 · 完整项目",6000);
            java.lang.reflect.Field code=CodeRunActivity.class.getDeclaredField("code");
            code.setAccessible(true);
            check(input.equals(code.get(run)),"preview changed the project");
            check(parcelBytes(run.getIntent()) < 8192 && parcelBytes(opened.getIntent()) < 8192,
                    "large preview/source was sent over Binder");
            t.runOnMainSync(run::finish);
            terminal=t.addMonitor(TerminalActivity.class.getName(),null,false);
            press(node(automation,"在终端修改",6500));
            edit=t.waitForMonitorWithTimeout(terminal,8000);
            check(edit instanceof TerminalActivity && parcelBytes(edit.getIntent())<8192,"cannot revise large source");
            node(automation,"修改 · 完整项目",5000);
            check(input.equals(ProgramTransfer.get(c, edit.getIntent(), "terminalBase")), "edited input changed");
            String revised=input.replace("完整项目","修改完成").replace("到达最后一行","保留最后一行");
            Intent result=TerminalCompose.forDelivery(c,GenerationResult.code(revised).forOwner("请修改标题"));
            check(parcelBytes(result)<8192,"oversized activity result");
            Activity editor=edit;
            t.runOnMainSync(()->{editor.setResult(Activity.RESULT_OK,result);editor.finish();});
            node(automation,"已收到修改",10000);
            recreate=t.addMonitor(CodeStudioActivity.class.getName(),null,false);
            t.runOnMainSync(opened::recreate);
            restored=t.waitForMonitorWithTimeout(recreate,10000);
            check(restored instanceof CodeStudioActivity && restored != opened,"cannot restore studio");
            node(automation,"修改完成",8000);
            java.lang.reflect.Field source=CodeStudioActivity.class.getDeclaredField("source");
            source.setAccessible(true);
            check(revised.equals(source.get(restored)),"result was lost while reopening the activity");
            check(ProgramTransfer.get(c,new Intent().putExtra("ime.eevee.privateSource", "input/../../prefs"),"input")==null,
                    "invalid transfer id");
            Intent wrongField=CodeStudioActivity.input(c,input);
            check(ProgramTransfer.get(c,wrongField,"preview")==null,"wrong field reused");
            ProgramTransfer.forget(c, wrongField, "input");
            largeTask(c);
            check(input.equals(ProgramTransfer.take(c,DesktopPreviewActivity.preview(c,input),"preview")),
                    "desktop preview handoff");
            return "PASS 320000 UTF-16 characters, generated result → studio → preview → modify → returned source → recreated studio, escaped effect + long discussion";
        } finally {
            t.removeMonitor(studio);
            t.removeMonitor(preview);
            if (terminal!=null) t.removeMonitor(terminal);
            if (recreate!=null) t.removeMonitor(recreate);
            for (Activity a : new Activity[]{edit, run, restored, opened, ui})
                if (a!=null && !a.isDestroyed()) t.runOnMainSync(a::finish);
        }
    }

    private static void largeTask(Context c) throws Exception {
        String js = "function draw(f){ f.ctx.fillRect(0,0,10,10); }\n/*" +
                new String(new char[218_000]).replace('\0','"') + "*/";
        TaskBook.Entry entry = TaskBook.creative(CreativeProgram.of("引号测试","2d",js));
        String task = entry.encode();
        check(task.length()>420_000, "escaped fixture too small");
        Intent preview = TaskDetailActivity.preview(c, task);
        check(parcelBytes(preview)<8192, "escaped effect in preview parcel");
        TaskBook.Entry decoded = TaskBook.Entry.decode(ProgramTransfer.take(c, preview,"task"));
        check(decoded!=null && js.equals(decoded.creative.source), "escaped effect lost data");
        String answer = new String(new char[51_000]).replace('\0','答');
        android.os.Bundle history = TaskRevision.history(c, null, java.util.Collections.singletonList(
                new AiProfile.Turn("保留上下文",answer)));
        ProgramTransfer.put(c, history, "base",task);
        Intent request = TerminalCompose.open(c,"换一种颜色").putExtra("revision",history);
        check(parcelBytes(request)<8192, "escaped effect or history in revision parcel");
        try {
            TerminalCompose edit = TerminalCompose.from(c,request);
            check(edit!=null && edit.title.contains("引号测试"),"revision lost its source");
            java.util.List<AiProfile.Turn> restored=TaskRevision.recent(c,history);
            check(restored.size()==1 && answer.equals(restored.get(0).answer), "discussion lost its history");
            GenerationResult result = GenerationResult.decode(GenerationResult.task(entry).encode());
            Intent delivery = TerminalCompose.forDelivery(c,result.forDiscussion(null).forOwner("换一种颜色"));
            check(parcelBytes(delivery)<8192 && task.equals(ProgramTransfer.take(c,delivery,"version")),
                    "escaped effect result changed");
        } finally { TerminalCompose.forget(c, request); }
    }

    private static int parcelBytes(Intent intent) {
        android.os.Parcel parcel = android.os.Parcel.obtain();
        try {
            intent.writeToParcel(parcel, 0);
            return parcel.dataSize();
        } finally { parcel.recycle(); }
    }

    private static void history(Instrumentation t,Context c) throws Exception {
        String old="<html><title>历史试版</title><body>Old</body></html>";
        String first=CodeBook.create(c,old);
        String next=CodeBook.create(c,old.replace("历史试版","历史新版"),first);
        TerminalActivity ui=null;
        try {
            ui=(TerminalActivity)t.startActivitySync(new Intent(c,TerminalActivity.class)
                    .putExtra(TerminalActivity.OPEN_WORKS,true).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            UiAutomation automation=t.getUiAutomation();
            press(node(automation,"管理历史新版",5500));
            press(node(automation,"版本记录",3500));
            press(node(automation,"历史试版",3500));
            press(node(automation,"恢复为新版",3500));
            node(automation,"已恢复为 V3",3500);
            press(node(automation,"完成",3000));
            node(automation,"历史试版 · V3",3500);
            check(CodeBook.versions(c,first).size()==3 && old.equals(CodeBook.load(c,CodeBook.versions(c,first).get(0))),
                    "history action failed to preserve the current work");
        } finally {
            TerminalActivity close=ui;
            t.runOnMainSync(()->{
                if (close!=null) close.finish();
                for(String id:CodeBook.versions(c,next)) CodeBook.delete(c,id);
            });
            c.getSharedPreferences("code_works_v1",0).edit().commit();
        }
    }

    private static void sample(Instrumentation t,Context c) {
        String source="<html><title>Motion</title><body><h1>Running</h1><script>let n=0;"
                +"function tick(){document.body.style.background='hsl('+(n++%360)+',90%,50%)';requestAnimationFrame(tick)}tick()"
                +"</script></body></html>";
        Activity ui=t.startActivitySync(new Intent(c,CodeRunActivity.class).putExtra("preview",source)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        UiAutomation automation=t.getUiAutomation();
        Instrumentation.ActivityMonitor monitor=t.addMonitor(TerminalActivity.class.getName(),null,false);
        Activity terminal=null;
        try {
            SystemClock.sleep(450);
            press(node(automation,"•••",4000));
            press(node(automation,"性能实测",3500));
            node(automation,"性能实测 · 当前窗口",7500);
            String text=String.valueOf(node(automation,"P95",3000).getText());
            android.util.Log.i("FrameChecks",text);
            press(node(automation,"让 AI 优化",2500));
            terminal=t.waitForMonitorWithTimeout(monitor,6000);
            check(terminal instanceof TerminalActivity,"no terminal");
            node(automation,"请优化当前作品",4000);
        } finally {
            t.removeMonitor(monitor);
            Activity last=terminal;
            t.runOnMainSync(()->{ if(last!=null) last.finish();ui.finish(); });
        }
    }
}
