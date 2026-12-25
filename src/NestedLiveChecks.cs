#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Management.Automation.Language;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static bool NestedLiveRoundTrip(string result,out int packets){
      var joined=new StringBuilder(result.Length);
      packets=0;
      foreach(var packet in LongReply.Frames(result)){
        ++packets;
        if(packet.Length>PanelApp.ReplyUnits)return false;
        if(result.Length<=PanelApp.ReplyUnits){
          if(packets!=1||packet!=result)return false;
          joined.Append(packet);
          continue;
        }
        var parts=packet.Split(new[]{'\t'},4);
        if(parts.Length!=4||parts[0]!="~L"||
           !int.TryParse(parts[1],out int offset)||offset!=joined.Length||
           !int.TryParse(parts[2],out int total)||total!=result.Length||
           parts[3].Length==0||parts[3].Length>8000)return false;
        joined.Append(parts[3]);
      }
      return joined.ToString()==result;
    }

    static int NestedLiveProbe(System.Windows.Application app){
      if(Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"){
        Console.WriteLine("nested-live disabled (requires EEVEE_REAL=1), turns=0");
        return 4;
      }
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        const string prompt="创建水下桌面特效，移动鼠标时产生波纹。";
        const string parent="完整的 Windows PowerShell 5.1 桌面特效脚本正文（仅纯脚本，不附解释或代码围栏，不保存、不执行）\n";
        var wire="i~n\tC"+parent+"\f\ti3\t"+prompt+"\t\ts\t\td\t1\t2";
        int exit=1,turns=0,units=0,packets=0;
        bool intact=false,mouse=false,visual=false;
        string route="error",syntax="not-checked";
        var timer=new Stopwatch();
        var options=PanelApp.TestOptions;
        var timing=CodexText.TestTiming;
        PanelApp probe=null;
        try{
          if(!NestedCommand.Unwrap(ref wire,out var nested)||nested==null)return;
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:name=="CommandLimit"?Writing.Limit:fallback;
          probe=new PanelApp(folder,false);
          using(var book=new TaskBook(Path.Combine(folder,"nested-live"),null))
          using(var model=new ModelService()){
            if(book.Snapshot().Enabled||model.TestCodex!=null)return;
            CodexText.TestTiming=phase=>{if(phase=="turn/start")Interlocked.Increment(ref turns);};
            timer.Start();
            var result=await probe.TestNested(model,book,nested,prompt,"WindowsTerminal.exe",FieldKind.Text,
              null,new Discussion{CanChoose=true,CanDescribe=true},false);
            timer.Stop();
            exit=2;
            if(!result.StartsWith("+\t",StringComparison.Ordinal)){
              route=result.Contains("超时")?"timeout":result.Contains("登录")?"login-required":"non-text";
              return;
            }
            route="text";
            intact=NestedLiveRoundTrip(result,out packets);
            var body=result.Substring(2);
            units=body.Length;
            mouse=Regex.IsMatch(body,"(?i)mouse|cursor|鼠标");
            visual=Regex.IsMatch(body,"(?i)water|wave|ripple|bubble|caustic|水下|涟漪|波纹|气泡");
            // Parse in memory only. Never compile, deliver, print or save the returned text.
            if(!body.Contains("```")&&!Regex.IsMatch(body,@"(?i)\busing\s+(module|assembly)\b")){
              Parser.ParseInput(body,out _,out var errors);
              syntax=errors.Length==0?"ok":"errors";
            }
            if(intact&&turns>0&&units>0&&units<=Writing.Limit)exit=0;
          }
        }catch(OperationCanceledException){route="timeout";}
         catch(Exception){route="probe-error";}
         finally{
           CodexText.TestTiming=timing;
           PanelApp.TestOptions=options;
           probe?.Window.Close();
           Console.WriteLine("nested-live route="+route+" turns="+turns+" units="+units+" packets="+packets+
             " intact="+intact+" mouse="+mouse+" visual="+visual+" syntax="+syntax+
             " ms="+timer.ElapsedMilliseconds+" exit="+exit);
           app.Shutdown(exit);
         }
      }));
      return app.Run();
    }
  }
}
#endif
