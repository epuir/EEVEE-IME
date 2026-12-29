#if CHECK
using System;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task WithTestCommandLimit(int limit,Func<Task> check){
      int original=commandLimit;
      try{commandLimit=limit;await check();}
      finally{commandLimit=original;}
    }

    internal Task<string> EditProbe(string app,string snapshot,string request){
      return WriteFromPrompt("i\t"+request+"\t\ts",CancellationToken.None,appName:app,field:FieldKind.Text,
        owner:"514",chat:new Discussion{CanChoose=true},edit:FieldEdit.For(snapshot,FieldKind.Text,true));
    }
    internal Task<string> TerminalTurn(string host,string prompt,string parent,TerminalSubmission delivery,Discussion chat,CancellationToken ct=default){
      return WriteFromPrompt("i\t"+prompt+"\t\ts",ct,appName:host,owner:"639",fieldKey:"ask-test",
        field:FieldKind.Text,parent:parent,chat:chat,nativeText:true,terminalClient:true,submission:delivery);
    }
  }
  internal static partial class Checks {
    // Fixtures supply the same terminal envelope as the selected service.
    // Keep questions, diagnostics, patch responses and non-terminal calls raw.
    internal static string TerminalReply(string role,string answer)=>
      role.Contains("[[TERMINAL]]")&&!answer.StartsWith(Discussion.Tag,StringComparison.Ordinal)&&
        !answer.Contains(CommandField.AskTag)?"[[TERMINAL]]\n"+answer:answer;

    static async Task CheckTerminalRecovery(){
      var client=new ModelService();
      panel.TestService(client);
      var oldViewer=panel.TestLongResult;
      string body=null,reason=null;
      int previews=0,workers=0;
      panel.TestLongResult=(text,why)=>{previews++;body=text;reason=why;};
      panel.TestTeamAsk=(i,r,t,c,p)=>{workers++;return Task.FromResult("");};
      const string original="Write-Output (1 + )";
      try{
        var delivery=new TerminalSubmission{TeamProgress=s=>{}};
        var rejected=await panel.ScriptProbe("powershell.exe","生成统计脚本",TeamSample,delivery);
        Assert(rejected.StartsWith("!\t")&&delivery.Launchers==null&&workers==0&&previews==0,
          "Terminal: a stray plan cannot start a worker or become recovery code");
        const string prefix="Write-Output 'incomp";
        foreach(bool empty in new[]{true,false}){
          int calls=0,chars=0;
          var submission=new TerminalSubmission{Interactive=true,TeamProgress=s=>{if(s.Contains("123 字"))chars++;}};
          client.TestCodex=(role,input,image,token,stream)=>{
            calls++;
            client.TestScriptProgress?.Invoke(123);
            throw CodexText.GenerationTimeout(empty,empty?null:prefix);
          };
          string reply=await panel.TerminalTurn("powershell.exe","显示示例","",submission,new Discussion{CanChoose=true});
          Assert(calls==1&&chars==1&&workers==0&&submission.Launchers==null&&!panel.TestHub.HasTasks&&
            (empty?previews==0&&reply.Contains("30 分钟"):previews==1&&body==prefix&&reason.Contains("120 秒")&&
             panel.TestResume!=null&&reply.Contains("继续生成")&&!reply.Contains(prefix)),
            "Terminal: single-writer timeout, count only, never register partial or replay automatically; empty="+empty);
        }
        var oldOptions=panel.TestTerminalOptions;
        try{
          TerminalOption[] next=null;
          panel.TestTerminalOptions=items=>next=items;
          client.TestCodex=(role,input,image,token,stream)=>{
            if(!input.Contains(prefix)||!input.Contains("显示示例")||image!=null||client.TestAgent!=null||
              client.TestLinked!=null||client.TestSearch!=null||client.TestPictures?.Length>0||client.TestScriptProgress==null)
              throw new Exception("Unexpected resume context");
            return Task.FromResult("[[EEVEE_REPLACEMENT]]\nWrite-Output 'incomplete'");
          };
          await panel.TestResume(CancellationToken.None,n=>{});
          Assert(next?.Length==1&&next[0].Ready&&next[0].Text=="Write-Output 'incomplete'"&&
            panel.TestHub.Recent().Length==0&&!panel.TestHub.HasTasks,"Terminal: explicit continuation validates a complete replacement in preview only");
        }finally{panel.TestTerminalOptions=oldOptions;panel.TestResume=null;}
        // Leave a short deadline only for the second repair. The first patch
        // changes the command, so recovery must still retain the original.
        foreach(string mode in new[]{"timeout","bad-patch","rewrite","cancel","expired"}){
          body=reason=null;previews=0;
          int attempts=0;
          bool askedTeam=false;
          string source=mode=="rewrite"?"Write-Output 1\r\nWrite-Output 2":original;
          using(var stop=new CancellationTokenSource()){
            var item=new TerminalSubmission{TeamProgress=s=>{},RemainingMs=()=>
              mode=="expired"?0:mode=="timeout"&&attempts==1?150:5000};
            client.TestCodex=async (role,input,image,token,progress)=>{
              if(role==TerminalCommand.InlineRules)return "NONE";
              if(role!=TerminalValidation.RepairRules){
                askedTeam=role.Contains(TerminalTeamPlan.Tag);
                return TerminalReply(role,TerminalCommand.ScriptTag+source);
              }
              attempts++;
              if(mode=="cancel"){stop.Cancel();token.ThrowIfCancellationRequested();}
              if(mode=="bad-patch")return "NONE";
              if(attempts==1)return TerminalValidation.Patch+"\n1 + )\n2 + )";
              await Task.Delay(2000,token);
              return "NONE";
            };
            string response="";
            try{
              response=await panel.TerminalTurn("powershell.exe","生成一个倒计时","",item,new Discussion{CanChoose=true},stop.Token);
            }catch(OperationCanceledException)when(stop.IsCancellationRequested){response="cancelled";}
            Assert(!askedTeam&&workers==0&&item.Launchers==null&&panel.TestHub.Recent().Length==0&&!panel.TestHub.HasTasks,
              "Terminal: no team, history or runnable ticket on "+mode);
            if(mode=="cancel")Assert(response=="cancelled"&&previews==0,"Terminal: cancellation silently drops recovery");
            else Assert(previews==1&&body==source&&response.StartsWith("!\t")&&!response.Contains(source)&&
              response.Contains("长结果预览")&&(mode!="timeout"||attempts==2&&reason.Contains("修复超时"))&&
              (mode!="expired"||attempts==0&&reason.Contains("校验超时")),
              "Terminal: read-only original survives "+mode);
          }
        }
        int repairs=0;
        var result=await TerminalValidation.Preview("CMD","echo a |",()=>true,async (role,input,token)=>{
          await Task.Delay(200,token);
          return TerminalValidation.Patch+(++repairs==1?"\na |\nb |":"\nb |\nb");
        },s=>{},100,CancellationToken.None,repairBudget:1500);
        Assert(repairs==2&&result=="echo b","Terminal: repairs can outlast the first check and still pass revalidation");
      }finally{panel.TestTeamAsk=null;panel.TestLongResult=oldViewer;client.TestCodex=null;}
    }

    static int EditPreviewProbe(System.Windows.Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          panel.taskBook.Enable(false);
          var deleted=await panel.EditProbe("notepad.exe","L会议改到明天下午下午","帮我删掉光标前重复的那个词，其他文字不要改");
          Console.WriteLine("Deletion: "+deleted);
          var replaced=await panel.EditProbe("notepad.exe","S明天上午九点","把选中文字改成明天下午三点");
          Console.WriteLine("Replacement: "+replaced);
          exit=deleted=="!E\tD\t下午"&&replaced=="!E\tR\t明天上午九点\t明天下午三点"?0:2;
        }catch(Exception ex){Console.WriteLine(ex.Message);}
        finally{panel.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }

    static async Task CheckPreflight(ModelService client){
      var saved=client.TestCodex;
      try{
        var ct=CancellationToken.None;
        string Error(string host,string cmd)=>TerminalValidation.Check(host,cmd,ct,out _);
        const string code="$src='public class Overlay { int GetAsyncKeyState(int n){return 0;} void Close(){} "+
          "void Tick(){ if(GetAsyncKeyState(27)<0){Close();return;} } }';"+
          "try{if(-not ('Overlay' -as [type])){Add-Type -TypeDefinition $src}}catch{}";
        Assert(Error("Windows PowerShell",code)?.Contains("全局按键退出")==true&&
          Error("Windows PowerShell",code.Replace("(27)","(1)"))==null&&
          Error("Windows PowerShell",code.Replace("Close();",""))==null&&
          Error("Windows PowerShell",code.Replace("try{","$src=$other;try{"))==null,
          "Preflight: guarded literal shortcut exit, mouse polling, non-exit use and reassignment");
        const string fmt=@"hh\\:mm\\:ss",fixedFmt=@"hh\:mm\:ss";
        string sample="powershell -NoProfile -STA -Command \"Add-Type -TypeDefinition 'using System; public class Clock { "+
          "public string Draw(){ var left=TimeSpan.FromSeconds(30);return left.ToString(@\\\""+fmt+"\\\");} }'\"";
        string good=sample.Replace(fmt,fixedFmt);
        Assert(Error("终端",sample)?.Contains("FormatException")==true&&Error("CMD",good)==null,
          "Preflight: detect nested C# TimeSpan formatting after Windows argument decoding");
        Assert(Error("Windows PowerShell","Write-Host (1 + )")!=null&&Error("CMD","dir |")!=null&&
          Error("Windows PowerShell","Add-Type -TypeDefinition 'class Broken { int x = ; }'")?.Contains("CS")==true&&
          Error("Windows PowerShell","Add-Type -TypeDefinition 'class Broken { int x = false; }'")?.Contains("CS0029")==true,
          "Preflight: shell, embedded syntax and type errors");
        Assert(Error("Windows PowerShell","Add-Type -TypeDefinition 'class C { string M(System.DateTime t){return t.ToString(\"HH:mm:ss\");}}'")==null&&
          Error("Windows PowerShell","Add-Type -TypeDefinition $dynamicSource")==null&&
          Error("CMD","echo a ^|") ==null,"Preflight: valid date, dynamic code and escaped shell pipe stay intact");
        Assert(await TerminalValidation.Preview("Windows PowerShell","Write-Host (1 + )",()=>true,
          (r,t,c)=>Task.FromResult(TerminalValidation.Patch+"\n1 + )\n1 + 2)"),s=>{},4000,ct)=="Write-Host (1 + 2)",
          "Preflight: corrected PowerShell syntax is accepted after reparsing");
        int calls=0;
        string patch=TerminalValidation.Patch+"\n"+fmt+"\n"+fixedFmt;
        client.TestCodex=(rules,text,image,token,progress)=>{
          calls++;
          if(rules==TerminalValidation.RepairRules){
            Assert(image==null&&client.TestAgent==null&&client.TestSearch==null&&
              text.Contains("FormatException")&&text.Contains(sample)&&!text.Contains("模拟倒计时"),
              "Preflight: isolated text-only repair with diagnostic, no capture or tools");
            return Task.FromResult(patch);
          }
          return Task.FromResult(TerminalReply(rules,sample));
        };
        var reply=await panel.CombinedProbe(new Discussion{CanChoose=true},"WindowsTerminal.exe","模拟倒计时",FieldKind.Text,new byte[]{1,2,3},ct);
        Assert(calls==2&&reply.StartsWith("+@\t")&&reply.Contains("已修复")&&reply.EndsWith("\t"+good,StringComparison.Ordinal),
          "Preflight: only the repaired and rechecked command reaches preview");
        patch=TerminalValidation.Patch+"\n"+fmt+"\n"+fixedFmt+"\nextra";
        var fail=await panel.CombinedProbe(new Discussion{CanChoose=true},"cmd.exe","模拟倒计时",FieldKind.Text,null,ct);
        Assert(fail.StartsWith("!\t")&&!fail.Contains(sample),"Preflight: malformed fix never reaches preview");
        int tries=0;
        try{
          await TerminalValidation.Preview("CMD","echo a |",()=>true,(r,t,c)=>{
            tries++;return Task.FromResult(TerminalValidation.Patch+(tries==1?"\na\nb":"\nb\nc"));
          },s=>{},3000,ct);
          Assert(false,"invalid output leaked");
        }catch(InvalidOperationException){Assert(tries==2,"Preflight: recheck each attempt and bound model calls");}
        bool current=true;
        try{
          await TerminalValidation.Preview("CMD","dir |",()=>current,(r,t,c)=>{
            current=false;return Task.FromResult(TerminalValidation.Patch+"\n |\n");
          },s=>{},3000,ct);
          Assert(false,"expired preview leaked");
        }catch(InvalidOperationException e){Assert(e.Message==CodexText.Changed,"Preflight: stale repair discarded");}
        int sends=0;
        const string fixture="echo password=sample |";
        string repaired=await TerminalValidation.Preview("CMD",fixture,()=>true,(r,t,c)=>{
          Assert(t.EndsWith(fixture,StringComparison.Ordinal),"Preflight: repair gets the generated fixture intact");
          sends++;return Task.FromResult(TerminalValidation.Patch+"\nsample |\nsample");
        },s=>{},3000,ct);
        Assert(sends==1&&repaired=="echo password=sample",
          "Preflight: a generated password-like string permits a rechecked syntax repair");
        string request="i~m\ti3\t去重\t\ts\t\td\t1\t2\tL今天今天";
        Assert(FieldEdit.Unwrap(ref request,out var prefix)&&prefix=="L今天今天"&&request=="i~k\ti3\t去重\t\ts\t\td\t1\t2",
          "Edit: strip optional TSF snapshot before normal command decoding");
        Assert(FieldEdit.For("S测试",FieldKind.Text,false)==null&&FieldEdit.For("L密码是123",FieldKind.Chat,true)==null&&
          FieldEdit.For("S地址",FieldKind.Address,true)==null&&FieldEdit.For("S一\n二",FieldKind.Text,true)==null&&
          FieldEdit.For("S"+new string('a',513),FieldKind.Text,true)==null,"Edit: context opt-out, protected data, URL, multiline and overflow ignored");
        var response=FieldEdit.Delete+"\n今天";
        client.TestCodex=(r,t,i,c,p)=>Task.FromResult(TerminalReply(r,response));
        Assert(await panel.EditProbe("notepad.exe",prefix,"帮我删掉重复的词")=="!E\tD\t今天",
          "Edit: only propose deletion of the live suffix, never an insert packet");
        Assert((await panel.EditProbe("notepad.exe","S今天今天","帮我删掉重复的词")).StartsWith("!\t"),
          "Edit: partial overwrite of a selection is forbidden");
        response=FieldEdit.Replace+"\n旧内容\n新内容";
        Assert(await panel.EditProbe("notepad.exe","S旧内容","替换选区")=="!E\tR\t旧内容\t新内容",
          "Edit: replacement requires a separate confirmation packet");
        Assert((await panel.EditProbe("notepad.exe","L新内容","改一下")).StartsWith("!\t"),
          "Edit: reject invented or stale originals");
        response=FieldEdit.Replace+"\n旧命令\nWrite-Host (";
        Assert((await panel.EditProbe("powershell.exe","S旧命令","修复命令")).StartsWith("!\t"),
          "Edit: terminal replacements also pass through preflight");
        const string wave="Write-Output 3.141592653589793";
        response=FieldEdit.Replace+"\n旧命令\n"+wave;
        Assert(await panel.EditProbe("powershell.exe","S旧命令","修复命令")=="!E\tR\t旧命令\t"+wave&&
          (await panel.EditProbe("notepad.exe","S旧命令","替换选区")).StartsWith("!\t"),
          "Edit: generated terminal decimal constants retain confirmation without changing ordinary edit protection");
      }finally{client.TestCodex=saved;}
    }
    // Opt-in, read a single fixture from stdin. Never interpret it, log its
    // contents or type it into a host. Only the repair uses live Codex.
    static async Task<int> TerminalRepairProbe(){
      Console.InputEncoding=new System.Text.UTF8Encoding(false);
      var candidate=TerminalCommand.Parse(Console.ReadLine(),null);
      var timer=System.Diagnostics.Stopwatch.StartNew();
      using(var worker=new CodexText())
      using(var timeout=new CancellationTokenSource(45000)){
        int calls=0;
        string error=TerminalValidation.Check("终端",candidate,timeout.Token,out var scope);
        Console.WriteLine("static: "+scope+" "+error+" "+timer.ElapsedMilliseconds+"ms");
        if(error==null||!error.Contains("FormatException"))return 2;
        string result=await TerminalValidation.Preview("终端",candidate,()=>true,
          (role,text,cancel)=>{calls++;return worker.Generate(role,text,null,cancel);},
          status=>Console.WriteLine("preview: "+status),32000,timeout.Token);
        var recheck=TerminalValidation.Check("终端",result,timeout.Token,out var newScope);
        Console.WriteLine("rechecked="+(recheck==null)+" calls="+calls+" units="+result.Length+" ms="+timer.ElapsedMilliseconds);
        // Report only whether the fixture changed *exclusively* in the two
        // escape sequences. Never save revised shell text to the test folder.
        bool exact=candidate.Replace(@"hh\\:mm\\:ss",@"hh\:mm\:ss")==result;
        Console.WriteLine("only-format-changed="+exact);
        return recheck==null&&newScope==scope&&calls>0&&candidate!=result?0:3;
      }
    }

    static async Task CheckLongPowerShell(ModelService client){
      // Fixtures are only parsed, never pasted into an actual terminal.
      const string prefix="Write-Output '",suffix="末🌟'";
      string Line(int size)=>prefix+new string('*',size-prefix.Length-suffix.Length)+suffix;
      var max=Line(32000);
      var over=Line(32001);
      string Fit(string result)=>PanelApp.FitReply(result,true,terminal:true);
      var plain="+\t"+max;
      var linked="+@\t"+new string('a',32)+"\t"+new string('T',64)+"\t"+max;
      var old=new string('旧',512);
      var edit="!E\tR\t"+old+"\t"+max;
      foreach(var packet in new[]{plain,linked,edit}){
        Assert(Fit(packet)==packet&&PanelApp.FitReply(packet,true).StartsWith("!\t")&&
          PanelApp.FitReply(packet,false,terminal:true).StartsWith("!\t"),
          "Terminal: only the new terminal reader accepts each full 32000-unit packet");
        Assert(Fit(packet.Replace(max,over)).StartsWith("!\t"),
          "Terminal: reject a 32001-unit payload even when its entire packet fits the buffer");
      }
      Assert(Fit(new string('X',32769)).StartsWith("!\t")&&Fit("+\t"+Line(9000)+"\r\n").StartsWith("!\t"),
        "Terminal: reject oversized frames and trailing key strokes");
      var saved=client.TestCodex;
      try{
        string answer=max,rules="";
        client.TestCodex=(role,text,image,ct,progress)=>{rules=role;return Task.FromResult(TerminalReply(role,answer));};
        Task<string> Preview(string app)=>panel.EditProbe(app,null,"生成单行输出命令");
        foreach(var app in new[]{"powershell.exe","pwsh.exe"}){
          var target=new Native.Target{App=app,Field=FieldKind.Text};
          Assert(Native.CanInsert(target,max)&&!Native.CanInsert(target,over)&&!Native.CanInsert(target,max+"\n"),
            "Terminal: panel checks UTF-16 length and single-line boundaries for "+app);
          answer=max;
          var response=await Preview(app);
          Assert(response.StartsWith("+@\t")&&response.EndsWith("\t"+max,StringComparison.Ordinal)&&
            rules.Contains("32000")&&Fit(response)==response,"Terminal: full model preview including the last argument for "+app);
          answer=over;
          Assert((await Preview(app)).StartsWith("!\t"),"Terminal: never truncate a long preview for "+app);
          answer=FieldEdit.Replace+"\n"+old+"\n"+max;
          Assert(await panel.EditProbe(app,"S"+old,"替换选中的旧命令")==edit,
            "Terminal: 32000-unit replacement requires confirmation for "+app);
          answer+="x";
          Assert((await panel.EditProbe(app,"S"+old,"替换选中的旧命令")).StartsWith("!\t"),
            "Terminal: oversized replacement does not enter confirmation for "+app);
        }
        answer=FieldEdit.Replace+"\n旧\n"+Line(8001);
        Assert((await panel.EditProbe("notepad.exe","S旧","替换选区")).StartsWith("!\t"),
          "Terminal: terminal capability never expands the ordinary replacement limit");
        const string tail="; Write-Output (1 + 2)";
        var corrected=Line(32000-tail.Length)+tail;
        var broken=corrected.Replace("1 + 2)","1 + )");
        int repairs=0;
        client.TestCodex=(role,input,image,ct,progress)=>{
          if(role!=TerminalValidation.RepairRules)return Task.FromResult(TerminalReply(role,broken));
          repairs++;
          Assert(input.EndsWith(broken,StringComparison.Ordinal)&&image==null,"Terminal: repair sees the complete long command");
          return Task.FromResult(TerminalValidation.Patch+"\n1 + )\n1 + 2)");
        };
        var repaired=await Preview("powershell.exe");
        Assert(repairs==1&&repaired.Contains("已修复")&&repaired.EndsWith("\t"+corrected,StringComparison.Ordinal)&&Fit(repaired)==repaired,
          "Terminal: detect, repair and recheck a syntax error at the end of a 32000-unit PowerShell command");
      }finally{client.TestCodex=saved;}
    }

    static async Task CheckTerminalQuestions(ModelService client){
      const string ask=CommandField.AskTag, question="你想让屏幕显示哪种颜色？", hint="可填颜色名或十六进制色值。";
      const string prompt="我想要电脑显示特定颜色", color="#3366FF", command="Write-Output '#3366FF'";
      var original=client.TestCodex;
      int count=panel.TestHub.Recent().Length;
      string answer=ask+"\r\n"+question+"\r\n\t"+hint;
      string input="",rules="";
      int calls=0;
      try{
        client.TestCodex=(role,text,image,ct,update)=>{
          calls++;input=text;rules=role;return Task.FromResult(TerminalReply(role,answer));
        };
        var first=new TerminalSubmission();
        var chat=new Discussion{CanChoose=true,CanDescribe=true};
        var reply=await panel.TerminalTurn("powershell.exe",prompt,"",first,chat);
        var parts=reply.Split('\t');
        Assert(calls==1&&rules.Contains(TerminalCommand.QuestionRules)&&parts.Length==4&&parts[0]=="?@"&&
          parts[3]==question+" "+hint&&!chat.Open&&chat.Options==null&&first.Frame(reply)==reply&&
          first.Launchers==null&&panel.TestHub.Recent().Length==count,
          "Terminal ask: multiline parameter question stays in the card, no chat or task");
        answer=command;
        var second=new TerminalSubmission();
        var next=await panel.TerminalTurn("powershell.exe",color,parts[1],second,new Discussion{CanChoose=true});
        Assert(calls==2&&input.Contains("等待补充")&&input.Contains(prompt)&&input.Contains(question)&&input.Contains(color)&&
          next.StartsWith("+@\t")&&next.EndsWith("\t"+command)&&second.Launchers?.Length==1&&
          panel.TestHub.Recent().Length==count+1&&!panel.TestHub.Recent()[0].Executed&&!panel.TestHub.HasTasks,
          "Terminal ask: parameter reply carries original request and yields one preview without execution");
        foreach(string raw in new[]{ask+question+"\n"+CommandChoice.Tag+"\nRed\nBlue",
            "[[SHELL:ps]]\n"+ask+question+"\u2028"+hint,Discussion.Tag+ask+question,
            ask+question+new string('x',301),ask,ask+ask+question,ask+"a\u202eb",ask+new string('a',301),
            ask+question+"\n"+TerminalTeamPlan.Tag+"{}",ask+question+"\n"+EffectPlan.Tag+"{}",
            ask+TerminalCommand.ScriptTag+command}){
          answer=raw;
          var delivery=new TerminalSubmission();
          var card=new Discussion{CanChoose=true};
          var result=await panel.TerminalTurn("WindowsTerminal.exe",prompt,"",delivery,card);
          var row=result.Split('\t');
          Assert(row.Length==4&&row[0]=="?@"&&TerminalCommand.SingleLine(row[3],300)&&!result.Contains("[[")&&
            !result.Contains("Write-Output")&&delivery.Launchers==null&&delivery.Frame(result)==result&&!card.Open&&
            panel.TestHub.Recent().Length==count+1&&!panel.TestHub.HasTasks,
            "Terminal ask: option rows and malformed questions cannot become executable output");
        }
      }finally{client.TestCodex=original;}
    }
    static async Task CheckTerminalCommands(ModelService client,Action<bool> toggle){
      var saved=client.TestCodex;
      byte[] frame={1,2,3};
      string prompt="给我一个炫酷的倒计时";
      var power="Write-Host \"a\u0060nb\u0060t$env:OS\"; 1..60 | ForEach-Object { Write-Host '"+new string('=',400)+"' }";
      var cmd="echo "+new string('*',TerminalCommand.LegacyLimit-8)+"末🌟";
      var target=new Native.Target{App="powershell.exe",Field=FieldKind.Text};
      Assert(Native.CanInsert(target,cmd)&&!Native.CanInsert(target,new string('x',32001))&&!Native.CanInsert(target,"echo OK\r\n")&&
        !Native.CanInsert(new Native.Target{App="notepad.exe"},power),"Terminal: panel insert boundary and existing editor limit");
      foreach(var kind in new[]{FieldKind.Number,FieldKind.Protected,FieldKind.Search,FieldKind.Address,FieldKind.Subject,FieldKind.Chat})
        Assert(TerminalCommand.Host("cmd.exe",kind)==null,"Terminal: keep field restrictions for "+kind);
      Assert(TerminalCommand.Host("mycmd.exe",FieldKind.Text)==null&&TerminalCommand.Host("pwsh.exe.bak",FieldKind.Text)==null,
        "Terminal: require an exact host process");
      int calls=0;
      string answer="",rules="";byte[] received=null;
      Task<string> Probe(string app,Discussion request=null)=>panel.CombinedProbe(request??new Discussion{CanChoose=true,StreamChoices=true},
        app,prompt,FieldKind.Text,frame,CancellationToken.None);
      try{
        toggle(true);
        client.TestCodex=(role,input,image,ct,progress)=>{
          calls++;rules=role;received=image;return Task.FromResult(TerminalReply(role,answer));
        };
        foreach(string app in new[]{"cmd.exe","powershell.exe","pwsh.exe","WindowsTerminal.exe","conhost.exe","openconsole.exe","windowsterminalpreview.exe"}){
          var text=app=="cmd.exe"||app=="WindowsTerminal.exe"?cmd:power;
          answer="[[EEVEE_FIELD:命令行]]\n"+text;
          var request=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          int before=calls;
          var result=await Probe(app,request);
          Assert(result.StartsWith("+@\t")&&result.EndsWith("\t"+text,StringComparison.Ordinal)&&result.Length<=PanelApp.ReplyUnits&&
            !result.Contains("[[EEVEE_")&&calls==before+1&&received==frame&&request.Refill==null&&request.Options==null&&
            rules.Contains(app=="cmd.exe"?"8191":"32000")&&rules.Contains("终端命令预览")&&rules.Contains(FieldEdit.Unavailable)&&rules.Contains(Writing.VisualInstruction)&&!rules.Contains(CommandChoice.Fill)&&
            !rules.Contains(CommandField.FocusRules),"Terminal: full screenshot and exact long preview for "+app);
        }
        var packet="+@\t"+new string('a',32)+"\t"+new string('T',64)+"\t"+cmd;
        Assert(cmd.Length==8000&&packet.Length==8101&&PanelApp.FitReply(packet,true)==packet&&
          PanelApp.FitReply(packet,false).StartsWith("!\t")&&PanelApp.FitReply(new string('X',8193),true).StartsWith("!\t"),
          "Terminal: complete wide reply, oversized and legacy readers get no command prefix");
        var prior=new DialogueBook(folder);
        var turn=prior.Complete(null,"cmd.exe","512","",prompt,cmd,null,CancellationToken.None);
        Assert(prior.Read(null,"512",turn,"上一次",terminal:true).Contains(cmd)&&
          !prior.Read(null,"512",turn,"上一次").Contains(cmd),
          "Terminal: preserve final argument on a direct follow-up without expanding general history");
        answer="\u0060\u0060\u0060powershell\r\n"+power+"\r\n\u0060\u0060\u0060";
        Assert((await Probe("pwsh.exe")).EndsWith("\t"+power),"Terminal: remove fence but preserve PowerShell escapes and pipes");
        answer=CommandChoice.Enough+"[[EEVEE_FIELD:命令]]\n"+CommandChoice.Tag+"\n"+cmd+CommandChoice.InfoTag+"测试";
        Assert((await Probe("cmd.exe")).EndsWith("\t"+cmd),"Terminal: single legacy candidate bypasses short-value limit");
        answer=power;
        Assert((await Probe("powershell.exe")).EndsWith("\t"+power),"Terminal: plain payload in a terminal envelope remains byte-for-byte intact");
        foreach(var bad in new[]{cmd+new string('x',TerminalCommand.CmdLine+1-cmd.Length),"echo 1\necho 2","echo 1\recho 2","echo a\tb","echo a\u2028b","echo a\u202eb",
            "[[EEVEE_FIELD:命令]]","[[EEVEE_FIELD:命令]]echo a[[EEVEE_URL]]","[[EEVEE_FIELD:broken!]]echo a",
            "\u0060\u0060\u0060cmd\necho a\necho b\n\u0060\u0060\u0060"}){
          answer=bad;
          Assert((await Probe("cmd.exe")).StartsWith("!\t"),"Terminal: reject overflow, control characters, mixed markers or multiple commands");
        }
        answer=CommandChoice.Tag+"\necho 1\necho 2";
        var recovered=new Discussion{CanChoose=true,StreamChoices=true};
        Assert(CommandChoice.IsPacket(await Probe("cmd.exe",recovered))&&recovered.Options?.Length==2&&
          recovered.Options[0].Label=="方案 1"&&recovered.Options[1].Value=="echo 2",
          "Terminal: recover two unnamed alternatives only inside an explicit choice packet");
        answer=CommandField.AskTag+"这是 CMD 还是 PowerShell？";
        Assert((await Probe("windowsterminal.exe")).StartsWith("?@\t"),"Terminal: ambiguous shell remains a question");
        await CheckTerminalQuestions(client);
        answer=Discussion.Tag+"这条消息显示了剩余时间。";
        var chat=new Discussion{CanChoose=true};
        Assert(await Probe("cmd.exe",chat)==Discussion.Opened&&chat.Answer.Contains("剩余时间"),"Terminal: explanations remain in chat");
        answer="[[EEVEE_FIELD:名称]]"+new string('x',301);
        Assert((await Probe("notepad.exe")).StartsWith("!\t无法确认字段内容")&&rules.Contains(CommandField.FocusRules),
          "Terminal: unchanged 300-unit ordinary field validation");
        await CheckPreflight(client);
        await panel.WithTestCommandLimit(32000,()=>CheckLongPowerShell(client));
        await panel.WithTestCommandLimit(32000,()=>CheckTerminalScripts(client));
        await panel.WithTestCommandLimit(32000,()=>CheckPowerShellFormats(client));
        await panel.WithTestCommandLimit(32000,()=>CheckTerminalInline(client));
      }finally{client.TestCodex=saved;toggle(false);}
    }
  }
}
#endif
