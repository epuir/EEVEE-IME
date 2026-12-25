#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    // Reproduce a scoped, text-only request from the extended terminal reader.
    // Stop before DeliverChat or any native input, clipboard or window handling.
    internal Task<string> LiveTerminalRequest(Discussion chat,bool history,CancellationToken ct){
      const string host="WindowsTerminal.exe",owner="514",key="live-test-field";
      const string prompt="我想要3d的效果的2d的效果不好";
      if(!profile.Codex()||CommandLimit!=32000||taskBook.Snapshot().Enabled||TestScriptChoice==null)
        throw new InvalidOperationException();
      if(history){
        var log=taskBook.Dialogues;
        // An unbound turn stays in this test panel's in-memory history.
        var previous=log.Complete(null,host,owner,"","用 Windows PowerShell 5.1 在终端画一个旋转的二维图形",
          "$g='◰◳◲◱'; 1..80 | ForEach-Object { Clear-Host; Write-Host $g[$_ % 4]; Start-Sleep -Milliseconds 100 }",
          null,ct,visit:log.BeginField(null,owner,key));
        if(previous.Length==0)throw new InvalidOperationException();
      }
      return WriteFromPrompt("i\t"+prompt+"\t\ts",ct,appName:host,owner:owner,field:FieldKind.Text,
        fieldKey:key,chat:chat,nativeText:true,terminalClient:true);
    }
  }

  internal static partial class Checks {
    static int TerminalLiveProbe(System.Windows.Application app){
      var mode=Environment.GetEnvironmentVariable("EEVEE_TERMINAL_HISTORY")??"0";
      if(Environment.GetEnvironmentVariable("EEVEE_UI")!="terminal-live"||
         Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"||mode!="0"&&mode!="1"){
        Console.WriteLine("terminal-live disabled (requires EEVEE_REAL=1 and EEVEE_TERMINAL_HISTORY=0 or 1), turns=0");
        return 4;
      }
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1,turns=0,replies=0,units=0;
        string route="error",check="none";
        var timer=new Stopwatch();
        var options=PanelApp.TestOptions;
        var timing=CodexText.TestTiming;
        PanelApp probe=null;
        try{
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:name=="CommandLimit"?32000:fallback;
          probe=new PanelApp(folder,false);
          TerminalScript preview=null;
          probe.TestScriptChoice=item=>{preview=item;return TerminalChoice.Cancel;};
          // Use the normal Codex connection and account check. Count events
          // without logging the messages, response, diagnostics or file paths.
          CodexText.TestTiming=phase=>{
            if(phase=="turn/start")Interlocked.Increment(ref turns);
            if(phase=="item/completed agentMessage")Interlocked.Increment(ref replies);
          };
          var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          using(var timeout=new CancellationTokenSource(300000)){
            timer.Start();
            var reply=await probe.LiveTerminalRequest(chat,mode=="1",timeout.Token);
            timer.Stop();
            var parts=reply.Split(new[]{'\t'},4);
            code=2;
            if(preview!=null||parts[0]=="+"||parts[0]=="+@"){
              route=preview==null?"command":"script-preview";
              var body=preview?.Body??parts[parts.Length-1];
              units=body.Length;
              var host=preview==null?"终端":"Windows PowerShell";
              var error=TerminalValidation.Check(host,body,timeout.Token,out var scope);
              check=error!=null?"failed":scope??"format-only";
              bool intact=preview==null?PanelApp.FitReply(reply,true,terminal:true)==reply:
                reply.StartsWith("!\t",StringComparison.Ordinal)&&!File.Exists(preview.Destination);
              bool valid=preview==null?TerminalCommand.SingleLine(body):TerminalPayload.ValidScript(body);
              if(turns>0&&intact&&valid&&error==null&&scope!=null)code=0;
            }else if(parts[0]=="?@"||reply==Discussion.Opened){
              route=reply==Discussion.Opened?"chat":"clarification";
              units=reply==Discussion.Opened?chat.Answer?.Length??0:parts[parts.Length-1].Length;
              if(turns>0&&units>0&&mode=="0"&&route=="clarification")code=0;
            }else if(reply.Contains("超时"))route="timeout";
            else if(reply.Contains("截断"))route="length";
            else if(reply.Contains("校验")||reply.Contains("静态检查"))check="rejected";
            else if(turns==0&&reply.Contains("登录"))route="login-required";
          }
        }catch(OperationCanceledException){route="timeout";}
         catch(Exception){route="probe-error";}
         finally{
           CodexText.TestTiming=timing;
           PanelApp.TestOptions=options;
           probe?.Window.Close();
           Console.WriteLine("terminal-live history="+mode+" limit=32000 turns="+turns+" replies="+replies+
             " route="+route+" units="+units+" check="+check+" ms="+timer.ElapsedMilliseconds+" exit="+code);
           app.Shutdown(code);
         }
      }));
      return app.Run();
    }
  }
}
#endif
