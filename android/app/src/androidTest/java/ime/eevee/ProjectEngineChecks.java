package ime.eevee;

import android.content.Context;
import java.io.IOException;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicInteger;

import static ime.eevee.AiProfile.Purpose.*;

final class ProjectEngineChecks {
    static void check(boolean ok,String name) { if (!ok) throw new AssertionError("engine: " + name); }
    private static final String HTML = "<!doctype html><html><head><title>时钟</title><link rel=\"stylesheet\" href=\"theme.css\"></head>"
            + "<body><span>计时</span><script src=\"app.js\"></script></body></html>";
    private static final String FIRST = "@@FILE index.html\n" + HTML + "\n@@END\n";
    private static final String REST = "@@FILE theme.css\nspan{color:red}\n@@END\n@@FILE app.js\nconst second=1000;\n@@END\n@@DONE";
    private static final String SINGLE = "<html><title>标题</title><script>const live = 1;</script></html>";
    private static AiProfile profile(AiProfile.Service service) {
        return new AiProfile(service,"test","https://example.org");
    }
    private static void rejects(Risky action,String name) {
        try { action.run(); throw new AssertionError("accepted " + name); }
        catch (IOException expected) { /* rejected */ }
    }
    interface Risky { void run() throws IOException; }

    static String runnableProject() throws IOException {
        return ProjectProtocol.assemble("",FIRST + REST.replace("color:red","color:rgb(1,2,3)")
                .replace("const second=1000;", "ee.set('project',getComputedStyle(document.querySelector('span')).color);"
                        + "ee.set('storage','x'.repeat(80000));"));
    }

    // Called in separate instrumentations to exercise the disk checkpoint without any in-memory state.
    static void acrossRestart(Context c,boolean resume) throws Exception {
        String id = "ba74cce9-343d-4654-8bd2-f7df1e851001";
        AiProfile profile = profile(AiProfile.Service.OPENAI);
        GenerationDraft.attach(c,id,s -> {},n -> {});
        try {
            if (resume) {
                GenerationDraft draft = GenerationDraft.read(c,id,profile);
                check(!draft.complete && FIRST.equals(draft.prefix),"persisted partial project");
                String result = ProjectEngine.test(c,draft,profile,(p,d) -> "@@CONTINUE\n"+REST).codeSource();
                check(result.equals(ProjectProtocol.assemble("",FIRST+REST)),"resume across processes");
                GenerationDraft.clear(c,id);
            } else {
                GenerationDraft.clear(c,id);
                GenerationDraft draft = new GenerationDraft(CODE,"时钟","",profile);
                rejects(() -> ProjectEngine.test(c,draft,profile,(p,d) -> {
                    d.accept(FIRST);
                    throw new IOException("simulated connection loss");
                }),"connection loss");
                check(GenerationDraft.exists(c,id),"created restart checkpoint");
            }
        } finally { GenerationDraft.detach(); }
    }

    static void run(Context c) throws Exception {
        AiProfile model = profile(AiProfile.Service.OPENAI);
        ProjectSyntax.javascript("throw Error('must not run');while(true){}","syntax only");
        rejects(() -> ProjectSyntax.html("<html><script>let x=;</script></html>"),"invalid JS");
        ProjectSyntax.html("<html><!--<script>???</script>--><script type='application/json'>{}</script></html>");
        String packed = ProjectProtocol.assemble("",FIRST+REST);
        check(ProjectFiles.unpack(packed).size()==3,"all files");
        String edit = "@@EDIT theme.css\ncolor:red\n@@WITH\ncolor:green\n@@END\n@@DONE";
        check(ProjectFiles.unpack(ProjectProtocol.assemble(packed,edit)).get("theme.css").contains("green"),"patch");
        rejects(() -> ProjectProtocol.assemble(packed, edit.replace("color:red","color:wrong")), "wrong context");
        rejects(() -> ProjectProtocol.assemble(packed, edit.replace("theme.css","../secret")), "bad path");
        rejects(() -> ProjectProtocol.assemble(packed, SINGLE), "lossy overwrite");
        check(ProjectProtocol.join("funct","@@CONTINUE\nion").equals("function"),"mid-word");
        check(ProjectProtocol.pending("funct","@@CON").equals("funct"),"interrupted segment header");
        check(ProjectProtocol.pending("funct","@@CONTINUE\r\nion\n@@MORE\n").equals("function\n"),"late stream EOF");
        String longText = "TOP_SECRET_UNRELATED"+new String(new char[34000]).replace('\0','x');
        GenerationDraft scope = new GenerationDraft(CODE,"将颜色改成绿色",packed.replace("const second=1000;","//"+longText),model);
        String preview = ProjectProtocol.prompt(scope,"",true);
        check(preview.length()<21000 && !preview.contains(longText) && preview.contains("color:red"),"bounded context");
        check(!CodeBook.projectGuide(c,scope.request,scope.source).contains("TOP_SECRET_UNRELATED"),"old code removed from guide");
        check(!CodeBook.projectGuide(c,"做一个时钟","").contains("ee.camera.photo")
                && CodeBook.projectGuide(c,"帮我写个相机","").contains("ee.camera.photo"),"selective guide");
        String id = UUID.randomUUID().toString();
        AtomicInteger count = new AtomicInteger();
        GenerationDraft.attach(c,id,s -> {},count::set);
        try {
            GenerationDraft cache=new GenerationDraft(CODE,"引号\n\\\"","<html>🌐</html>",model);
            String escaped="const text='\"<\\/script>\\t';\r\n\0\t";
            cache.prefix=escaped+"\ud83c";
            cache.checkpoint(null,true);
            check(escaped.equals(GenerationDraft.read(c,id,model).prefix),"split emoji in cached draft");
            cache.prefix+="\udf3f";
            cache.checkpoint(new StringBuilder("@@CONTINUE\n中文🐾\n@@MORE"),true);
            check((escaped+"🌿中文🐾\n").equals(GenerationDraft.read(c,id,model).prefix),"escaped stream delta");
            cache.problem="Error\n\\\"";
            cache.failed=cache.prefix;
            cache.focus="app.js";
            cache.prefix="let a=1;";
            cache.segments=3;
            cache.complete=true;
            cache.checkpoint(null,true);
            GenerationDraft rewritten=GenerationDraft.read(c,id,model);
            check(rewritten.complete && rewritten.segments==3 && cache.problem.equals(rewritten.problem)
                    && cache.focus.equals(rewritten.focus) && cache.failed.equals(rewritten.failed)
                    && cache.prefix.equals(rewritten.prefix) && cache.request.equals(rewritten.request)
                    && cache.source.equals(rewritten.source),"cache invalidation on replacement");
            GenerationDraft.clear(c,id);
            for (AiProfile.Service service : AiProfile.Service.values()) {
                AiProfile p = profile(service);
                AtomicInteger calls = new AtomicInteger();
                GenerationDraft data = new GenerationDraft(CODE,"时钟","",p);
                GenerationResult result = ProjectEngine.test(c,data,p,(prompt,delta) -> {
                    if (calls.incrementAndGet()==1) {
                        delta.accept(FIRST);
                        return FIRST + "@@MORE";
                    }
                    check(prompt.contains("续写缺少") && prompt.contains("theme.css"),"continuation context");
                    return "@@CONTINUE\n"+REST;
                });
                check(calls.get()==2 && result.codeSource().equals(packed),"project "+service);
                check(GenerationResult.decode(result.encode()).codeSource().equals(packed),"journal round trip");
            }
            GenerationDraft data = new GenerationDraft(CODE,"时钟","",model);
            AtomicInteger calls = new AtomicInteger();
            String cut = "<html><script>const y =";
            String result = ProjectEngine.test(c,data,model,(prompt,delta) -> {
                if (calls.incrementAndGet()==1) throw new GenerationCut(cut);
                return "@@CONTINUE\n 2;</script></html>";
            }).codeSource();
            check(calls.get()==2 && result.contains("y = 2;"),"token truncation");
            calls.set(0);
            GenerationDraft network = new GenerationDraft(CODE,"时钟","",model);
            rejects(() -> ProjectEngine.test(c,network,model,(prompt,delta) -> {
                calls.incrementAndGet();
                delta.accept(FIRST);
                throw new IOException("simulated disconnect");
            }),"early EOF");
            check(calls.get()==1 && GenerationDraft.exists(c,id),"no automatic transport retry");
            rejects(() -> GenerationDraft.read(c,id,profile(AiProfile.Service.DEEPSEEK)),"different provider");
            GenerationDraft recovered = GenerationDraft.read(c,id,model);
            check(FIRST.equals(recovered.prefix) && !recovered.complete,"checkpoint survived");
            check(ProjectEngine.test(c,recovered,model,(p,d) -> "@@CONTINUE\n"+REST).codeSource().equals(packed),"resumed");
            calls.set(0);
            GenerationDraft broken = new GenerationDraft(CODE,"时钟","",model);
            String repaired = ProjectEngine.test(c,broken,model,(prompt,delta) -> {
                if (calls.incrementAndGet()==1) return SINGLE.replace("= 1","= ");
                check(prompt.contains("语法") && prompt.contains("上次错误输出"),"repair diagnostics");
                return SINGLE;
            }).codeSource();
            check(calls.get()==2 && SINGLE.equals(repaired),"auto repair");
            calls.set(0);
            GenerationDraft revision = new GenerationDraft(CODE,"换颜色",packed,model);
            GenerationResult next = ProjectEngine.test(c,revision,model,(prompt,delta) -> {
                if (calls.incrementAndGet()==1) return "@@READ theme.css 0";
                check(prompt.contains("文件 theme.css") && !prompt.contains("const second"),"file selection");
                return edit;
            });
            Map<String,String> files = ProjectFiles.unpack(next.codeSource());
            check(files.get("theme.css").equals("span{color:green}") && files.get("app.js").equals("const second=1000;"),"surgical edit");
            calls.set(0);
            GenerationDraft badRead = new GenerationDraft(CODE,"换颜色",packed,model);
            GenerationResult retry = ProjectEngine.test(c,badRead,model,(prompt,delta) -> {
                if (calls.incrementAndGet()==1) return "@@READ theme.css 999999";
                check(prompt.contains("读取位置") && badRead.focus.isEmpty(),"repair invalid file selection");
                return edit;
            });
            check(calls.get()==2 && retry.codeSource().equals(next.codeSource()),"repair invalid project offset");
            calls.set(0);
            GenerationDraft forever = new GenerationDraft(CODE,"时钟","",model);
            rejects(() -> ProjectEngine.test(c,forever,model,(prompt,delta) -> {
                calls.incrementAndGet();
                return "pending\n@@MORE";
            }),"infinite segments");
            check(calls.get()==EngineSettings.get(c).rounds,"round cap");
            calls.set(0);
            GenerationDraft stopped = new GenerationDraft(CODE,"时钟","",model);
            try {
                rejects(() -> ProjectEngine.test(c,stopped,model,(prompt,delta) -> {
                    calls.incrementAndGet();
                    Thread.currentThread().interrupt();
                    return FIRST+"@@MORE";
                }),"cancelled");
            } finally { check(Thread.interrupted() && calls.get()==1,"no new request after cancel"); }
            calls.set(0);
            GenerationDraft python = new GenerationDraft(SCRIPT,"输出数字","",model);
            GenerationResult script = ProjectEngine.test(c,python,model,(prompt,delta) -> {
                if (calls.incrementAndGet()==1) throw new GenerationCut("Python\nprint(");
                return "@@CONTINUE\n42)";
            });
            check(script.taskEntry().script.equals("print(42)"),"script segmentation");
            GenerationDraft drawing = new GenerationDraft(CREATIVE,"水波","",model);
            check(ProjectEngine.test(c,drawing,model,(p,d) -> "// EEVEE 2d 水波\nfunction draw(f){}").taskEntry().creative!=null,"creative");
        } finally {
            GenerationDraft.detach();
            GenerationDraft.clear(c,id);
        }
        check(!GenerationDraft.exists(c,id),"cleanup");
    }
}
