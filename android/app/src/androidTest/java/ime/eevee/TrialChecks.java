package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import java.util.Arrays;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicReference;
import android.content.SharedPreferences;
import android.database.sqlite.SQLiteDatabase;
import static ime.eevee.TrialReport.Mode.APP;
import static ime.eevee.TrialReport.Mode.DESKTOP;
import static ime.eevee.TrialReport.Mode.DRAW;
import static ime.eevee.TrialReport.Status.*;

final class TrialChecks {
    private static void expect(Context c, StringBuilder notes,TrialReport.Mode mode,String js,
                                TrialReport.Status... expected) throws Exception {
        String src=mode==DRAW?js:"<html><body>"+js+"</body></html>";
        TrialReport r=TrialReport.run(c,mode,src);
        android.util.Log.i("TrialChecks",r.details());
        if (!Arrays.asList(expected).contains(r.status) || r.details().contains("private-token"))
            throw new AssertionError(Arrays.toString(expected)+" vs "+r.details());
        notes.append(" ").append(r.status).append(" (").append(r.startup).append(" ms/").append(r.frames).append(" frames)");
    }

    static String corpus(Instrumentation t) throws Exception {
        Context c=t.getTargetContext();
        StringBuilder results=new StringBuilder(), failures=new StringBuilder();
        for (String name:CodeBook.EXAMPLES) {
            String source=CodeBook.example(c,name);
            for (TrialReport.Mode mode:new TrialReport.Mode[]{APP,DESKTOP}) {
                if (mode==APP && EeveeRuntime.desktopOnly(source) || mode==DESKTOP && !DesktopTask.uses(source)) continue;
                TrialReport report=TrialReport.run(c,mode,source);
                String msg=name+"/"+mode+" "+report.status+" ("+report.line+")";
                android.util.Log.i("TrialCorpus",msg);
                results.append(msg).append('\n');
                if (report.status.repairable || report.status==TIMEOUT || report.status==UNAVAILABLE)
                    failures.append(msg).append('\n');
            }
        }
        if (failures.length()!=0) throw new AssertionError(failures.toString());
        return results.append("PASS internal examples").toString();
    }

    static String interruptions(Instrumentation t) throws Exception {
        Context c=t.getTargetContext();
        StringBuilder n=new StringBuilder("Delay, interruption and recovery");
        expect(c,n,APP,"<script>setTimeout(()=>document.body.innerHTML='<h2>Ready</h2>',1300)</script>",PASS,FLAT);
        String prefix="<html><body><h1>Long project</h1><!--",suffix="--></body></html>";
        String big=prefix+new String(new char[CodeBook.LIMIT-prefix.length()-suffix.length()]).replace('\0','中')+suffix;
        TrialReport maximum=TrialReport.run(c,APP,big);
        if(maximum.status!=PASS && maximum.status!=FLAT)throw new AssertionError("maximum length "+maximum.details());
        if(TrialReport.run(c,APP,big+" ").status!=UNAVAILABLE)throw new AssertionError("oversized source");
        // Bound the workload even on an implementation that cannot tear down its renderer.
        String blocked="<html><body><script>const end=performance.now()+11500;while(performance.now()<end){}"
                +"</script></body></html>";
        AtomicReference<Throwable> failure=new AtomicReference<>();
        Runnable trial=()->{
            try {
                TrialReport.run(c,APP,blocked);
                failure.set(new AssertionError("expected cancellation"));
            } catch(java.io.IOException expected) {
                if(!Thread.currentThread().isInterrupted()) failure.set(expected);
            } catch(Throwable error) { failure.set(error); }
        };
        Thread running=new Thread(trial,"active-trial"),waiting=new Thread(trial,"queued-trial");
        running.start();
        android.os.SystemClock.sleep(650);
        waiting.start();
        android.os.SystemClock.sleep(100);
        waiting.interrupt();
        waiting.join(1000);
        running.interrupt();
        running.join(1500);
        if(waiting.isAlive() || running.isAlive() || failure.get()!=null)
            throw new AssertionError("could not cancel trial",failure.get());
        expect(c,n,APP,"<h1>Continue after cancel</h1>",PASS,FLAT);
        TrialReport timed=TrialReport.run(c,APP,blocked);
        if (timed.status!=TIMEOUT || timed.status.repairable || NO_FRAME.repairable)
            throw new AssertionError(timed.details());
        expect(c,n,APP,"<h1>Continue after timeout</h1>",PASS,FLAT);
        return n.append(" + source limit, cancellation, timeout and recovery PASS").toString();
    }

    static String run(Instrumentation t) throws Exception {
        Context c=t.getTargetContext();
        StringBuilder n=new StringBuilder("Offline trial");
        expect(c,n,APP,"<h1>Hello</h1><script>ee.set('ok',1)</script>",PASS,FLAT);
        expect(c,n,APP,"<script>throw Error('private-token')</script>",SCRIPT);
        expect(c,n,APP,"<h2>hi</h2><script>setTimeout(()=>missingFunction(),40)</script>",UNDEFINED);
        expect(c,n,APP,"",EMPTY);
        expect(c,n,APP,"<h3>OK</h3><script>ee.runtime.call('sample').catch(()=>{})</script>",DEVICE);
        expect(c,n,APP,"<script>ee.runtime.call('sample').catch(()=>{throw Error('no device')})</script>",DEVICE);
        expect(c,n,DESKTOP,"<script>ee.onDesktop(f=>({scene:f.icons.map(a=>[a.x,a.y,0,1])}))</script>",PASS);
        expect(c,n,DESKTOP,"<script>ee.onDesktop(f=>({scene:[]}))</script>",SCENE);
        expect(c,n,DRAW,"function draw(f) { f.ctx.fillStyle='blue'; f.ctx.fillRect(0,0,150,150); }",PASS,FLAT);
        expect(c,n,DRAW,"function draw(f){ missingFunction() }",UNDEFINED,TrialReport.Status.DRAW);
        repairs(c);
        migration(c);
        return n.append(" + offline repair, caps, opt-out, v1 history migration PASS").toString();
    }

    private static void repairs(Context c) throws Exception {
        String id=java.util.UUID.randomUUID().toString();
        SharedPreferences prefs=c.getSharedPreferences(EngineSettings.PREF,0);
        java.util.Map<String,?> saved=prefs.getAll();
        AiProfile model=new AiProfile(AiProfile.Service.OPENAI,"test","https://example.org");
        String broken="<html><title>时钟</title><body>Clock<script>setTimeout(()=>oops(),10)</script></body></html>";
        String valid="<html><title>时钟</title><body><h1>Clock</h1></body></html>";
        AtomicReference<String> report=new AtomicReference<>("");
        AtomicInteger calls=new AtomicInteger();
        GenerationDraft.attach(c,id,s->{},n->{},report::set);
        try {
            prefs.edit().putInt("rounds",3).putInt("repairs",1).putBoolean("trial",true).commit();
            GenerationDraft d=new GenerationDraft(AiProfile.Purpose.CODE,"时钟","",model);
            String source=ProjectEngine.test(c,d,model,(prompt,delta)->{
                if (calls.incrementAndGet()==1) return broken;
                if (!prompt.contains("未定义")|| !prompt.contains("上次交付未通过"))
                    throw new AssertionError("missing runtime instructions");
                return valid;
            }).codeSource();
            if (!valid.equals(source) || calls.get()!=2 || !report.get().contains("修复 1 次") ||
                    !report.get().contains("启动正常")) throw new AssertionError(report.get());
            prefs.edit().putInt("rounds",1).commit();
            d=new GenerationDraft(AiProfile.Purpose.CODE,"时钟","",model);
            source=ProjectEngine.test(c,d,model,(prompt,delta)->broken).codeSource();
            if (!source.equals(broken) || !report.get().contains("试运行待确认")) throw new AssertionError(report.get());
            prefs.edit().putBoolean("trial",false).commit();
            d=new GenerationDraft(AiProfile.Purpose.CODE,"时钟","",model);
            ProjectEngine.test(c,d,model,(prompt,delta)->broken);
            if (!report.get().contains("已关闭")) throw new AssertionError(report.get());
        } finally {
            GenerationDraft.detach();
            GenerationDraft.clear(c,id);
            SharedPreferences.Editor editor=prefs.edit();
            for (String k : new String[]{"trial","rounds","repairs"}) {
                if (saved.get(k) instanceof Boolean b) editor.putBoolean(k,b);
                else if (saved.get(k) instanceof Integer i) editor.putInt(k,i);
                else editor.remove(k);
            }
            editor.commit();
        }
    }

    private static void migration(Context c) {
        String dbName="test-"+java.util.UUID.randomUUID()+".db";
        try {
            try (SQLiteDatabase db=c.openOrCreateDatabase(dbName,0,null)) {
                db.execSQL("CREATE TABLE jobs (id TEXT PRIMARY KEY, command TEXT, owner TEXT, phase TEXT, title TEXT, problem TEXT, created INTEGER, started INTEGER, ended INTEGER, chars INTEGER, revision INTEGER, state TEXT, result TEXT)");
                db.execSQL("INSERT INTO jobs VALUES ('a','question',null,'ok','title','',0,1,2,7,0,'DONE','content')");
                db.setVersion(1);
            }
            try (GenerationStore store=new GenerationStore(c,dbName)) {
                GenerationStore.Row row=store.list(3).get(0);
                if (!row.report.isEmpty() || row.baseId!=null || !"content".equals(store.result(row.id)))
                    throw new AssertionError("v1 result lost");
                row.report="offline trial";
                row.baseId="test";
                store.put(row,"content");
            }
            try (GenerationStore store=new GenerationStore(c,dbName)) {
                GenerationStore.Row row=store.list(3).get(0);
                if (!row.report.equals("offline trial") || !row.baseId.equals("test"))
                    throw new AssertionError("lost trial report");
            }
        } finally { c.deleteDatabase(dbName); }
    }
}
