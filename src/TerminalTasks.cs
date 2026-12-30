using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace EeveeIme {
  // An in-memory destination for an editor without a terminal to fill. It
  // cannot issue launch tickets, execute a script or open a secondary window.
  internal sealed class TerminalDraft {
    internal TerminalOption[] Items=Array.Empty<TerminalOption>();
    internal string Question;
    internal string Show(params TerminalOption[] options){
      if(options.Length==0||options.Any(o=>o.Host!=DesktopCommands.Host))
        throw new InvalidOperationException("没有符合当前 PowerShell 环境的方案。");
      Items=options.OrderByDescending(o=>o.Ready).ToArray();
      return TerminalOption.Previewed;
    }
  }

  // A separate channel for the confirmation text. Preview, copy and model
  // context use only the validated originals, never a redeemable ticket.
  internal sealed class TerminalSubmission {
    internal const int MaxPacket=TerminalCommand.Limit+4096;
    // The launcher cache must hold every item in a single inline batch.
    // Larger batches stay in the paged preview without creating tickets.
    internal const int TicketCapacity=64;
    internal bool LargePreview=true;
    // A desktop client that can hand off to the local script chooser.
    // Background and older callers keep their original single-result contract.
    internal bool Interactive;
    internal TerminalDraft Draft;
    // Capability belongs to this request. Only a checked visual batch may
    // opt in to single-click insertion; ordinary programs still need confirmation.
    internal bool EffectChoices,EffectPacket;
    internal const string EffectWire="~V\t";
    internal const int EffectLimit=TerminalCommand.Limit+768;
    internal static string EncodeEffects(string id,string context,CommandChoice[] rows)=>
      EffectWire+id+"\t"+context+"\t"+string.Join("\t",rows.SelectMany(r=>new[]{r.Label,r.Value}));
    bool ValidEffects(string reply){
      if(!EffectChoices||!EffectPacket||!Interactive||!LargePreview||reply.Length>EffectLimit||
         Launchers==null||Launchers.Length<2||Launchers.Length>5||
         Launchers.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Launchers.Length)return false;
      var parts=reply.Split('\t');
      if(parts.Length!=3+2*Launchers.Length||parts[0]!="~V"||
         parts[1].Length>0&&!Guid.TryParseExact(parts[1],"N",out _)||parts[2].Length>64)return false;
      for(int i=0;i<Launchers.Length;i++)
        if(!TerminalCommand.SingleLine(parts[3+i*2],30)||!TerminalCommand.SingleLine(parts[4+i*2])||
           !TerminalCommand.SingleLine(Launchers[i],512))return false;
      return true;
    }
    // The panel has no pipe deadline. A native caller needs time to receive
    // the failure notice even if a repair runs up against the pipe timeout.
    internal Func<int> RemainingMs;
    internal Action<string> TeamProgress;
    internal string[] Launchers;
    internal const string ShellRules="\n终端任务中心会在独立进程中运行用户选中的命令，关闭由任务中心负责。请保留自定义逻辑，不添加快捷键或失焦退出。"+
      "仅对普通可执行命令（含候选和替换），在命令或候选、替换标记之前单独写一行 [[SHELL:cmd]]、[[SHELL:ps]]（Windows PowerShell）或 [[SHELL:pwsh]]（PowerShell 7），标明实际解释器。同一批候选使用同一解释器。内置任务和聊天不加此行。";
    internal static string ReadShell(ref string answer){
      int lf=answer.IndexOf('\n');
      if(lf<0||lf>32)return "终端";
      string shell;
      switch(answer.Substring(0,lf).Trim().ToLowerInvariant()){
        case "[[shell:cmd]]":shell="CMD";break;
        case "[[shell:ps]]":shell="Windows PowerShell";break;
        case "[[shell:pwsh]]":shell="PowerShell 7";break;
        default:return "终端";
      }
      answer=answer.Substring(lf+1);
      return shell;
    }
    internal string Frame(string reply){
      if(reply.StartsWith("!\t",StringComparison.Ordinal))return reply;
      if((EffectPacket||reply.StartsWith(EffectWire,StringComparison.Ordinal))&&!ValidEffects(reply))
        return "!\t特效脚本与启动命令不匹配，请重新生成";
      if(Launchers==null)return reply;
      var result="~T\t"+string.Join("\t",Launchers)+"\t\n"+reply;
      return result.Length<=(LargePreview?MaxPacket:36864)?result:"!\t任务预览超出容量，未截断";
    }
  }
  internal partial class PanelApp {
#if CHECK
    readonly EffectHub effects;
#else
    readonly TaskHostClient effects;
#endif
    sealed class TaskTicket {
      internal string Text;
      internal EffectPlan Plan;
      internal EffectRecord Program;
      internal Stopwatch Lifetime=Stopwatch.StartNew();
    }
    // A launcher can redeem one exact plan or validated script. The pipe
    // never accepts executable text, file paths to run or a target PID.
    readonly List<TaskTicket> taskTickets=new List<TaskTicket>();
    Action refreshTerminalHints;
    void WireTerminalCenter(){
      InitTerminalPage();
      On("ShowTerminalCenter",OpenTerminalPage);
      On("QuickTerminal",RevealTerminal);
      On("HomeTerminal",OpenTerminalPage);
      var nav=B("NavTerminal");
      nav.SetResourceReference(Control.ForegroundProperty,"Muted");
      var dot=new Border{Width=6,Height=6,CornerRadius=new CornerRadius(3),Margin=new Thickness(4,0,0,0)};
      dot.SetResourceReference(Border.BackgroundProperty,"Accent");
      ((StackPanel)nav.Content).Children.Add(dot);
      var entries=new[]{nav,B("HomeTerminal"),B("QuickTerminal"),B("ShowTerminalCenter")};
      effects.Error+=ShowEffectError;
      void RefreshTerminal(){
        int count=effects.RunningCount;
        string status=count>0?count+" 项运行中":"";
        dot.Visibility=count>0?Visibility.Visible:Visibility.Collapsed;
        Show("HomeRunningBadge",count>0);
        Label("HomeRunningCount").Text=count.ToString();
        string binding=GlobalHint("Terminal");
        effects.CenterShortcut=binding;
        deskView?.SetShortcut(binding);
        foreach(var entry in entries){
          entry.ToolTip=(count>0?status+" · ":"")+"查看当前任务、最近记录和收藏    "+binding;
          AutomationProperties.SetAcceleratorKey(entry,HotRegistered("Terminal")?binding:"");
          AutomationProperties.SetItemStatus(entry,status);
        }
        string label=effects.HasTasks?"退出输入法，终端任务继续运行":"退出 EEVEE 输入法";
        B("Quit").ToolTip=label;
        AutomationProperties.SetName(B("Quit"),label);
      }
      refreshTerminalHints=RefreshTerminal;
      effects.Changed+=RefreshTerminal;
      RefreshTerminal();
    }
    void ShowEffectError(string message){
      desktopNotice=null;
      if(tray!=null)tray.ShowBalloonTip(3500,"EEVEE · 终端任务中心",message,System.Windows.Forms.ToolTipIcon.Warning);
    }
    internal static string TaskLauncher(string terminal,string text){
      string path=typeof(PanelApp).Assembly.Location;
      // Use one portable invocation for a Windows Terminal tab of unknown shell.
      if(path.IndexOfAny(new[]{'\'','"','%','!','$','\x60','\r','\n','^','\u2018','\u2019','\u201c','\u201d'})>=0)
        throw new InvalidOperationException("请从不含 Shell 特殊字符的安装目录启动 EEVEE");
      string tail=" --task "+text;
      if(terminal=="CMD")return "\""+path+"\""+tail;
      string ps="& '"+path+"'"+tail;
      return terminal=="终端"?"powershell.exe -NoProfile -Command \""+ps+"\"":ps;
    }
    void RememberTicket(TaskTicket ticket){
      taskTickets.RemoveAll(t=>t.Lifetime.Elapsed.TotalMinutes>=30);
      if(taskTickets.Count>=TerminalSubmission.TicketCapacity)taskTickets.RemoveAt(0);
      taskTickets.Add(ticket);
    }
    string[] RegisterPrograms(string terminal,EffectRecord[] rows,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(closing||rows.Length<1||rows.Length>TerminalSubmission.TicketCapacity||rows.Any(r=>!r.ValidProgram()))throw EffectPlan.Changed();
      var tickets=rows.Select(r=>new TaskTicket{Program=r,Text=Guid.NewGuid().ToString("N")+" run"}).ToArray();
      var launches=tickets.Select(t=>TaskLauncher(terminal,t.Text)).ToArray();
      if(launches.Any(s=>!TerminalCommand.SingleLine(s,512)))throw new InvalidOperationException("任务启动路径过长，请检查安装目录");
      var error=effects.RecordPrograms(rows);
      if(error!=null)throw new InvalidOperationException(error);
      foreach(var t in tickets)RememberTicket(t);
      return launches;
    }
    string RegisterTask(EffectPlan plan,string terminal,int limit,CancellationToken cancellation){
      cancellation.ThrowIfCancellationRequested();
      if(!plan.Current(effects.Snapshot()))throw EffectPlan.Changed();
      string text=Guid.NewGuid().ToString("N").Substring(0,16)+" "+plan.Command;
      string launch=TaskLauncher(terminal,text);
      if(!TerminalCommand.SingleLine(launch,limit)||TerminalValidation.Check(terminal,launch,cancellation,out _)!=null)
        throw new InvalidOperationException("任务启动命令超长或格式无效，请检查安装路径");
      RememberTicket(new TaskTicket{Text=text,Plan=plan});
      if(plan.Action!="center")effects.RecordGenerated(plan);
      return launch;
    }
    string RedeemTask(string text,CancellationToken ct,string directory=null){
      const string expired="任务候选已过期或已执行，请重新生成";
      var ticket=taskTickets.FirstOrDefault(t=>t.Text==text);
      if(ticket==null||!taskTickets.Remove(ticket)||ticket.Lifetime.Elapsed.TotalMinutes>=30)return expired;
      if(ct.IsCancellationRequested||closing)return "后台已切换，请重新生成";
      if(ticket.Program!=null)return effects.LaunchReceipt(ticket.Program,directory);
      var plan=ticket.Plan;
      // Navigation belongs to this panel, even while an older host is
      // still running effects. Never send an "open" request to that host.
      if(plan.Action=="center"){RevealTerminal();return null;}
      // The host verifies the selected task's revision on its own dispatcher.
#if CHECK
      if(!plan.Current(effects.Snapshot()))return EffectPlan.Changed().Message;
      if(plan.Action=="start"&&plan.After.Music){
        // File picking is local and may outlive the launcher handshake.
        Window.Dispatcher.BeginInvoke(new Action(()=>{
          var error=effects.Apply(plan);
          if(error!=null)ShowEffectError(error);
        }));
        return null;
      }
#endif
      return effects.Apply(plan);
    }
    static string TaskPipe(){
#if CHECK
      return "EeveeIme.Check.Tasks."+Environment.GetEnvironmentVariable("EEVEE_TEST_INSTANCE");
#else
      return "EeveeIme.2.2.1."+Process.GetCurrentProcess().SessionId;
#endif
    }
    internal static int RequestTask(string[] args){
      string error="无法连接 EEVEE 后台，请重新打开输入法";
      try{
        var text=string.Join(" ",args.Skip(1));
        if(text.Length>240||args.Length<3)return 2;
        using(var pipe=new NamedPipeClientStream(".",TaskPipe(),PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
          pipe.Connect(3000);
          if(!AppScope.GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid)||!AppScope.SameProgram(pid))return 3;
          if(args.Length==3&&args[2]=="run"&&Guid.TryParseExact(args[1],"N",out _)){
            var directory=Environment.CurrentDirectory;
            if(!EffectRecord.LocalDirectory(directory))throw new InvalidOperationException("请从本地工作目录启动任务");
            text+="\t"+directory;
          }
          var data=Encoding.Unicode.GetBytes("it\t"+text);
          pipe.Write(data,0,data.Length);
          var buffer=new byte[768];
          var read=pipe.ReadAsync(buffer,0,buffer.Length);
          if(read.Wait(10000)&&read.Result>0){
            var message=Encoding.Unicode.GetString(buffer,0,read.Result);
            if(message=="ok")return 0;
            error=message;
          }
        }
      }catch(InvalidOperationException ex){error=ex.Message;}
      catch{}
#if CHECK
      Console.Error.WriteLine(error);
#else
      MessageBox.Show(error,"EEVEE · 终端任务中心",MessageBoxButton.OK,MessageBoxImage.Information);
#endif
      return 1;
    }
    async Task AnswerTask(NamedPipeServerStream pipe,string text,CancellationToken ct){
      if(text.Length>4337||!AppScope.SameProgram(AppScope.CallerId(pipe)))return;
      var fields=text.Split('\t');
      if(fields.Length>2||fields[0].Length>240||fields.Length==2&&!EffectRecord.LocalDirectory(fields[1]))return;
      var message=await Window.Dispatcher.InvokeAsync(()=>RedeemTask(fields[0],ct,fields.ElementAtOrDefault(1)));
      var result=Encoding.Unicode.GetBytes(message??"ok");
      await pipe.WriteAsync(result,0,result.Length,ct).ConfigureAwait(false);
    }
  }
}
