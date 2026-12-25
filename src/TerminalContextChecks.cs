#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<string> ProbeDiagnostic(WindowShot origin,string prompt,string key,
        Discussion chat,bool attach=false,bool? mode=null,bool enabled=true,string app="powershell.exe"){
      bool setting=terminalContext,screen=writingShot;
      try{
        terminalContext=enabled;writingShot=attach;
        return await WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,attach?origin:null,
          appName:app,owner:"diagnostic-test",fieldKey:key,chat:chat,nativeText:true,
          terminalClient:true,terminalOrigin:origin,terminalMode:mode);
      }finally{terminalContext=setting;writingShot=screen;}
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
          ++calls;rules=role;input=text;image=frame;return Task.FromResult(answer);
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
        output=null;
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
      }finally{client.TestCodex=mock;panel.taskBook=previous;}
    }
  }
}
#endif
