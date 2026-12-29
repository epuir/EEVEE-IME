#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<string> ProbeDiagnostic(WindowShot origin,string prompt,string key,
        Discussion chat,bool attach=false,bool? mode=null,bool enabled=true,string app="powershell.exe",string snapshot=null,bool requirePreview=false){
      bool setting=terminalContext,screen=writingShot,priorPreview=terminalPreview;
      try{
        terminalContext=enabled;writingShot=attach;terminalPreview=requirePreview;
        return await WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,attach?origin:null,
          appName:app,owner:"diagnostic-test",fieldKey:key,chat:chat,nativeText:true,
          terminalClient:true,terminalOrigin:origin,terminalMode:mode,terminalSnapshot:snapshot);
      }finally{terminalContext=setting;writingShot=screen;terminalPreview=priorPreview;}
    }
    internal async Task<string> ProbeTerminalPreview(WindowShot origin){
      bool setting=terminalContext;
      try{
        terminalContext=true;
        return await PreviewTerminal(origin,origin.EditorTarget.App,CancellationToken.None,profile);
      }finally{terminalContext=setting;}
    }
  }
  internal static partial class Checks {
    static async Task CheckTerminalContext(ModelService client){
      bool Detect(string text,bool? mode=null,bool pictures=false)=>TerminalContext.Requested(text,mode,pictures,out _);
      Assert(new[]{"报错了，帮我修一下","为什么刚才会失败","帮我处理这个报错","修复上一条命令","fix this error",
        "看看刚才的输出","上一条命令是什么","跑不起来","根据刚才的结果继续"}.All(p=>Detect(p)),
        "Terminal context: diagnosis, explanation, explicit output references");
      Assert(new[]{"写一个捕获错误的脚本","创建一个会报错的例子","帮我写条终端命令","请帮我生成日志文件",
        "倒计时","不要读取终端，帮我修一下","只看截图解释报错","echo hello\nerror"}.All(p=>!Detect(p)),
        "Terminal context: ordinary, negative and multiline requests do not inspect");
      Assert(!Detect("修复报错",false)&&!Detect("报错了",null,true)&&Detect("继续",true,true)&&
        !Detect("不要读终端，解释报错",true),"Terminal context: per-turn modes and manual pictures");
      bool Parse(string suffix,bool? expected,bool image=false){
        return TerminalContext.Parse(("p"+suffix).Split('\t'),1,out var mode,out var manual)&&mode==expected&&image==manual;
      }
      Assert(Parse("",null)&&Parse("\t@term:0",false)&&Parse("\t@pics:1\t@term:1",true,true)&&
        !Parse("\t@term:1\t@term:0",false)&&!Parse("\t@term:2",null)&&!Parse("\t@term:1\t@pics:1",true,true),
        "Terminal context: scoped wire flags are optional, ordered and unique");
      var id=Guid.NewGuid().ToString("N");
      Assert(TerminalContext.Parse(new[]{"p","@pics:1","@term:1:"+id},1,out var read,out var pictures,out var token)&&
        read==true&&pictures&&token==id&&!Parse("\t@term:1:"+id+"x",true)&&
        !Parse("\t@term:0:"+id,false)&&!Parse("\t@term:1:"+id+"\t@term:1",true)&&
        !Parse("\t@term:1:"+id+"\t@pics:1",true,true),"Terminal preview: strict scoped snapshot and attachment framing");
      var mock=client.TestCodex;
      var previous=panel.taskBook;
      bool valid=true;
      int reads=0,captures=0,calls=0;
      byte[] jpeg={1,2,3},image=null;
      string input="",rules="",answer="Write-Output 'fixed'";
      const string request="报错了，帮我修一下";
      var source=WindowShot.ForTest("powershell.exe",()=>valid,()=>{++captures;return jpeg;});
      string output="PS C:\\test> Get-ChlidItem\r\nAPI_KEY=redaction_test_value\r\n"+
        "Get-ChlidItem : CommandNotFoundException\r\nPS C:\\test>";
      source.TestTerminal=ct=>{++reads;return Task.FromResult(output);};
      try{
        panel.taskBook=new TaskBook(System.IO.Path.Combine(folder,"diagnose"),null);
        client.TestCodex=(role,text,frame,token,progress)=>{
          ++calls;rules=role;input=text;image=frame;return Task.FromResult(TerminalReply(role,answer));
        };
        var log=panel.taskBook.Dialogues;
        foreach(var pane in new[]{"A","B"})
          log.Complete(null,"powershell.exe","diagnostic-test","","列出目录","Write-Output 'previous-pane-"+pane+"'",
            null,CancellationToken.None,visit:log.BeginField(null,"diagnostic-test",pane));
        var wire=await panel.ProbeDiagnostic(source,request,"A",new Discussion(),attach:true);
        Assert(reads==1&&captures==0&&calls==1&&image==null&&wire.Contains("终端文本")&&wire.Contains("fixed")&&
          input.Contains("Get-ChlidItem")&&input.Contains("CommandNotFoundException")&&!input.Contains("redaction_test_value")&&
          input.Contains("previous-pane-A")&&!input.Contains("previous-pane-B")&&rules.Contains("不得执行任何命令")&&
          client.TestSearch==null&&client.TestAgent==null,"Terminal context: repaired preview, filtered text without screenshot, unrelated panes or tools: "+wire);
        await panel.ProbeDiagnostic(source,"生成一个倒计时","A",new Discussion());
        Assert(reads==1&&!input.Contains("Get-ChlidItem"),"Terminal context: no automatic capture or raw transcript replay for new work");
        await panel.ProbeDiagnostic(source,request,"B",new Discussion(),mode:false);
        await panel.ProbeDiagnostic(source,request,"B",new Discussion(),enabled:false);
        Assert(reads==1&&!input.Contains("CommandNotFoundException"),"Terminal context: global and per-turn disable");
        answer=Discussion.Tag+"\n命令名拼错了。";
        var chat=new Discussion();
        var opened=await panel.ProbeDiagnostic(source,"为什么刚才会失败","A",chat);
        Assert(opened==Discussion.Opened&&chat.Open&&!chat.Image&&chat.Answer.Contains("拼错")&&input.Contains("Get-ChlidItem"),
          "Terminal context: explaining an error opens chat instead of inserting text: "+opened);
        answer="命令名拼错了。";
        chat=new Discussion{Force=true};
        opened=await panel.ProbeDiagnostic(source,"看一下","C",chat,mode:true);
        Assert(opened==Discussion.Opened&&chat.Open&&rules.Contains(Discussion.ChatRules)&&input.Contains("Get-ChlidItem"),
          "Terminal context: explicit chat can request one fresh reading");
        var cmd=WindowShot.ForTest("cmd.exe",()=>true,()=>{++captures;return jpeg;});
        cmd.TestTerminal=ct=>Task.FromResult("C:\\work>diir\n'diir' 不是内部或外部命令，也不是可运行的程序\nC:\\work>");
        answer="dir /b";
        wire=await panel.ProbeDiagnostic(cmd,request,"CMD",new Discussion(),app:"cmd.exe");
        Assert(wire.Contains("终端文本")&&wire.Contains("dir /b")&&input.Contains("diir")&&
          input.Contains("不是内部或外部命令")&&rules.Contains("目标 Shell 是 CMD")&&!input.Contains("Get-ChlidItem"),
          "Terminal context: CMD target, diagnostics and repair stay separate from PowerShell: "+wire);
        int prior=calls;
        wire=await panel.ProbeDiagnostic(cmd,request,"wrong",new Discussion(),attach:true);
        Assert(wire.StartsWith("!\t")&&captures==0&&calls==prior,"Terminal context: a mismatched source application blocks both paths");
        answer="Write-Output 'fixed'";
        var beforeReads=reads;
        foreach(var oldMode in new bool?[]{null,true,false}){
          var blocked=await panel.ProbeDiagnostic(source,request,"preview",new Discussion(),attach:true,mode:oldMode,requirePreview:true);
          Assert(blocked.StartsWith("!\t")&&blocked.Contains("预览")&&reads==beforeReads&&calls==prior&&captures==0,
            "Terminal preview: no unreviewed read, screenshot or send via a stale command");
        }
        var preview=(await panel.ProbeTerminalPreview(source)).Split(new[]{'\t'},4);
        Assert(preview.Length==4&&preview[0]=="+"&&preview[2]=="1"&&preview[3].Contains("Get-ChlidItem")&&
          !preview[3].Contains("redaction_test_value")&&reads==beforeReads+1&&calls==prior&&captures==0,
          "Terminal preview: click reads locally and redacts before display, no model or screenshot");
        output="PS C:\\test> echo newer-output\nnewer-output";
        wire=await panel.ProbeDiagnostic(source,"继续","preview",new Discussion(),attach:true,mode:true,snapshot:preview[1],requirePreview:true);
        Assert(reads==beforeReads+1&&calls==prior+1&&captures==0&&image==null&&input.Contains("Get-ChlidItem")&&
          !input.Contains("newer-output")&&!input.Contains("redaction_test_value")&&wire.Contains("终端文本"),
          "Terminal preview: submission uses the inspected snapshot even after terminal refresh: "+wire);
        wire=await panel.ProbeDiagnostic(source,"继续","preview",new Discussion(),attach:true,mode:true,snapshot:preview[1]);
        Assert(wire.StartsWith("!\t")&&calls==prior+1&&captures==0&&reads==beforeReads+1,
          "Terminal preview: spent reference cannot reread, send or fall back to the screen");
        var paneSource=WindowShot.ForTest("powershell.exe",()=>valid,()=>{++captures;return jpeg;});
        paneSource.TestTerminal=source.TestTerminal;
        paneSource.EditorTarget.DialogueField="first-pane";
        var newer=(await panel.ProbeTerminalPreview(paneSource)).Split(new[]{'\t'},4);
        Assert(newer.Length==4&&newer[1]!=preview[1]&&newer[3].Contains("newer-output"),
          "Terminal preview: reread takes a fresh snapshot");
        paneSource.EditorTarget.DialogueField="other-pane";
        wire=await panel.ProbeDiagnostic(paneSource,"继续","preview",new Discussion(),attach:true,mode:true,snapshot:newer[1]);
        Assert(wire.StartsWith("!\t")&&calls==prior+1&&captures==0&&reads==beforeReads+2,
          "Terminal preview: a different pane in the same window cannot use a preview");
        output=null;
        var failed=await panel.ProbeTerminalPreview(source);
        Assert(failed.StartsWith("!\t重试")&&reads==beforeReads+4&&calls==prior+1&&captures==0,
          "Terminal preview: automatic retry and local failure without fallback");
        var timeoutSource=WindowShot.ForTest("cmd.exe",()=>true,()=>null);
        timeoutSource.TestTerminal=ct=>{throw new TimeoutException();};
        var timedOut=await panel.ProbeTerminalPreview(timeoutSource);
        Assert(timedOut.Contains("重试")&&timedOut.Contains("超时")&&calls==prior+1&&captures==0,
          "Terminal preview: timeout after retry is distinct from an empty result");
        wire=await panel.ProbeDiagnostic(source,request,"D",new Discussion(),attach:true);
        Assert(image==jpeg&&captures==1&&wire.Contains("终端截图"),"Terminal context: unavailable text falls back to opted-in screenshot: "+wire);
        int sent=calls;
        wire=await panel.ProbeDiagnostic(source,request,"E",new Discussion());
        Assert(wire.StartsWith("!\t")&&wire.Contains("粘贴")&&captures==1&&calls==sent,
          "Terminal context: no evidence prompts for a pasted error without requesting the model");
        output="API_KEY=redaction_test_value";
        wire=await panel.ProbeDiagnostic(source,request,"F",new Discussion(),attach:true);
        Assert(wire.StartsWith("!\t")&&captures==1&&calls==sent,"Terminal context: fully masked output cannot trigger screenshot fallback");
        source.TestTerminal=ct=>{valid=false;return Task.FromResult("stale");};
        wire=await panel.ProbeDiagnostic(source,request,"G",new Discussion(),attach:true);
        Assert(wire.StartsWith("!\t")&&captures==1&&calls==sent,"Terminal context: focus change during capture cancels the send");
        valid=true;
        int initialReads=reads;
        source.TestTerminal=ct=>{reads++;return Task.FromResult("PS C:\\test> Get-ChlidItem\nCommandNotFoundException");};
        client.TestCodex=(role,text,frame,token,progress)=>{
          valid=false;calls++;input=text;image=frame;
          return Task.FromResult(TerminalReply(role,"Write-Output 'background'"));
        };
        wire=await panel.ProbeDiagnostic(source,request,"H",new Discussion(),attach:true);
        Assert(!valid&&reads==initialReads+1&&calls==sent+1&&captures==1&&image==null&&
          wire.Contains("background")&&input.Contains("Get-ChlidItem"),
          "Terminal context: switching after collection keeps the submitted text, with no reread or screenshot");
      }finally{client.TestCodex=mock;panel.taskBook=previous;}
    }
  }
}
#endif
