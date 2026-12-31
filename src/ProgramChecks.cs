#if CHECK
using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    [DllImport("kernel32.dll",EntryPoint="SetNamedPipeHandleState",SetLastError=true)]
    static extern bool TestPipeMode(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,ref uint mode,IntPtr count,IntPtr timeout);
    internal async Task<bool> TestLongRequest(string prompt){
      var original=service.TestCodex;
      bool exact=false;
      try{
        service.TestCodex=(role,input,image,ct,progress)=>{
          exact=service.TestDocuments?.Original==prompt;
          return Task.FromResult("已核对完整指令");
        };
        return await Task.Run(()=>{
          using(var channel=new NamedPipeClientStream(".",TaskPipe(),PipeDirection.InOut)){
            channel.Connect(3000);
            uint mode=3; // Match TSF's message and NOWAIT modes on long submits.
            if(!TestPipeMode(channel.SafePipeHandle,ref mode,IntPtr.Zero,IntPtr.Zero))return false;
            var payload=Encoding.Unicode.GetBytes("i\t"+prompt.Replace('\t','\v')+"\t\ts");
            channel.Write(payload,0,payload.Length);
            mode=2;
            if(!TestPipeMode(channel.SafePipeHandle,ref mode,IntPtr.Zero,IntPtr.Zero))return false;
            var reply=new byte[8192];
            int length=channel.Read(reply,0,reply.Length);
            return Encoding.Unicode.GetString(reply,0,length).Contains("已核对完整指令")&&exact;
          }
        });
      }finally{service.TestCodex=original;}
    }
    internal async Task<string> ScriptProbe(string host,string prompt,string response,TerminalSubmission delivery,string snapshot=null){
      var original=service.TestCodex;
      try{
        service.TestCodex=(role,input,image,ct,progress)=>Task.FromResult(Checks.TerminalReply(role,response));
        return await WriteFromPrompt("i\t"+prompt.Replace('\t','\v')+"\t\ts",CancellationToken.None,appName:host,owner:"1628",
          field:FieldKind.Text,fieldKey:"sample",chat:new Discussion{CanChoose=true,CanDescribe=true},
          nativeText:true,terminalClient:true,submission:delivery,edit:FieldEdit.For(snapshot,FieldKind.Text,true));
      }finally{service.TestCodex=original;}
    }
  }
  internal static partial class Checks {
    internal static (EffectRecord Record,double[] Values) CaptureTaskExport(Window owner,Action click){
      EffectRecord source=null;
      double[] snapshot=null;
      var prior=TaskExportDialog.TestShow;
      try{
        TaskExportDialog.TestShow=(parent,row,values)=>{
          if(parent!=owner||source!=null||row==null)throw new Exception("Unexpected export target");
          source=row;snapshot=values;
        };
        click();
      }finally{TaskExportDialog.TestShow=prior;}
      if(source==null)throw new Exception("Export did not present the selected script");
      return (source,snapshot);
    }
    static int ProgramProbe(Application app){
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:name=="CommandLimit"?32000:fallback;
          panel=new PanelApp(folder,false);
          panel.TestTaskListener();
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="script-panel"){
            CheckScriptPanel();
            await CheckPanelJob();
            CheckScriptPanelView();
            await CheckPanelRouting();
            code=0;
            return;
          }
          await CheckTerminalJobs();
          await CheckProgramCenter();
          await panel.WithTestCommandLimit(200000,CheckExtendedPrograms);
          code=0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());}
        finally{panel?.TestHub.CloseAllTasks();panel?.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
    static async Task CheckExtendedPrograms(){
      string mixed="i~V\ti3\t",edit="iW\ti3\t",legacy="i~P\ti3\t";
      Assert(PanelApp.UnwrapTerminal(ref mixed,out var program,out var large)&&program&&large&&mixed=="i~k\ti3\t"&&
        PanelApp.UnwrapTerminal(ref edit,out program,out large)&&program&&large&&edit=="im\ti3\t"&&
        PanelApp.UnwrapTerminal(ref legacy,out program,out large)&&program&&!large&&legacy=="i~k\ti3\t",
        "Programs: large-preview capability and edit are explicit");
      var hub=panel.TestHub;
      var delivery=new TerminalSubmission();
      const string prefix="$example='",end="末尾'; if($example.EndsWith('末尾')){exit 41};exit 42";
      var command=prefix+new string('中',200000-prefix.Length-end.Length)+end;
      var prompt="请检查末尾的内容\r\n\t";
      prompt+=new string('示',Writing.Limit-prompt.Length-3)+"最后一";
      Assert(await panel.TestLongRequest(prompt),"Programs: complete 200,000-unit NOWAIT message received by the broker");
      var result=await panel.ScriptProbe("cmd.exe",prompt,TerminalCommand.ScriptTag+command,delivery);
      Assert(delivery.Launchers?.Length==1&&result.EndsWith(command,StringComparison.Ordinal)&&
        hub.Recent().First().Origin=="Windows PowerShell"&&hub.Recent().First().Command==command&&!hub.HasTasks,
        "Programs: 200,000-unit input and complete 200,000-unit PS preview for a CMD target");
      var wire=delivery.Frame(PanelApp.FitReply(result,true,terminal:true,managed:true));
      Assert(wire.EndsWith(command,StringComparison.Ordinal)&&wire.Length<=TerminalSubmission.MaxPacket&&
        PanelApp.FitReply(result,true,terminal:true).StartsWith("!\t")&&
        PanelApp.FitReply(result+"x",true,terminal:true,managed:true).StartsWith("!\t"),
        "Programs: long preview available only with the managed frame, oversize rejected");
      var cmd=new Native.Target{App="cmd.exe",Field=FieldKind.Text};
      var candidate=new Candidate{Text=command,TaskLaunch=delivery.Launchers.Single()};
      Assert(!Native.CanInsert(cmd,command)&&PanelApp.PanelInsertion(cmd,candidate)==candidate.TaskLaunch&&
        candidate.TaskLaunch.Length<512,"Programs: the target only receives a short launcher");
      await RunReceipt("CMD",panel.ValidatedReceipt(candidate.TaskLaunch,"CMD"),false);
      for(int i=0;i<180&&hub.JobPid(hub.Snapshot().Single().Id)!=0;i++)await Task.Delay(100);
      Assert(hub.Status(hub.Snapshot().Single())=="退出码 41","Programs: confirmed task ran through last Unicode statement");
      hub.CloseAllTasks();
      var task=hub.Recent().First();
      Assert(hub.ToggleStar(task)==null,"Programs: star maximum-size command");
      using(var copy=new EffectHub(folder:folder)){
        Assert(copy.Recent().First().Command==command&&copy.Favorites().Any(r=>r.Command==command),
          "Programs: full encrypted favorite and recent round-trip");
      }
      var next=new TerminalSubmission();
      string response=await panel.ScriptProbe("powershell.exe","替换旧命令",FieldEdit.Replace+"\necho old\n"+command,next,"Secho old");
      Assert(response=="!E\tR\techo old\t"+command&&next.Launchers?.Length==1,
        "Programs: long edit preserves target and complete script");
      int count=hub.Recent().Length;
      foreach(bool overflow in new[]{true,false}){
        var reject=new TerminalSubmission{LargePreview=overflow};
        var answer=await panel.ScriptProbe("powershell.exe","生成输出",command+(overflow?"x":""),reject);
        Assert(answer.StartsWith("!\t")&&reject.Launchers==null&&hub.Recent().Length==count,
          "Programs: reject oversize or old reader before adding a task");
      }
    }
    static async Task CheckProgramCenter(){
      var hub=panel.TestHub;
      var delivery=new TerminalSubmission();
      const string command="Start-Sleep -Seconds 90";
      const string host="WindowsTerminal.exe";
      string result=await panel.ScriptProbe(host,"等待一会儿","[[SHELL:ps]]\n"+command,delivery);
      Assert(result.EndsWith("\t"+command)&&delivery.Launchers?.Length==1&&
        delivery.Frame(result).StartsWith("~T\t"+delivery.Launchers[0]+"\t\n")&&
        !result.Contains("--task")&&!hub.HasTasks,"Programs: raw preview and separate ticket, generation never launches");
      Assert(hub.Recent().Single().Command==command&&!hub.Recent()[0].Executed&&hub.Recent()[0].Origin=="Windows PowerShell",
        "Programs: validated script registered before confirmation");
      var receipt=panel.ValidatedReceipt(delivery.Launchers[0],"终端");
      await RunReceipt("终端",receipt,false);
      var first=hub.Snapshot().Single();
      Assert(first.Script&&first.Program.Command==command&&hub.JobPid(first.Id)>0&&
        hub.Recent().Single().Executed&&hub.Recent()[0].DirectoryPath==Environment.CurrentDirectory&&
        panel.TestRedeem(receipt)!=null&&hub.EffectSnapshot().Length==0,
        "Programs: real CMD launcher forwards working directory once, no source in effect snapshots");
      var window=OffscreenTasks(hub);
      try{
        window.Show();window.UpdateLayout();
        DrawTaskCenter(window,"script-current");
        TapTaskButton(window,"RecentTab");
        DrawTaskCenter(window,"script-recent");
        var recent=CaptureTaskExport(window,()=>TapTaskButton(window,"ExportRecord"));
        Assert(recent.Record.Same(hub.Recent().Single())&&recent.Values==null&&hub.Snapshot().Length==1,
          "Programs: recent export uses the reviewed source without replay");
        TapTaskButton(window,"RecordStar");
        TapTaskButton(window,"FavoritesTab");
        DrawTaskCenter(window,"script-starred");
        var favorite=CaptureTaskExport(window,()=>TapTaskButton(window,"ExportRecord"));
        Assert(favorite.Record.IsFavorite&&favorite.Record.Same(hub.Favorites().Single())&&favorite.Values==null&&hub.Snapshot().Length==1,
          "Programs: favorite export preserves the selected record and does not launch a copy");
        using(var copy=new EffectHub(folder:folder))
          Assert(copy.Favorites().Single().Command==command&&copy.Recent().Single().Starred&&!copy.HasTasks,
            "Programs: encrypted favorites and recent survive reopening without launching");
        ButtonIn((ListBox)window.FindName("Records"),"QuickReplay").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert(hub.Snapshot().Length==2&&hub.Snapshot().All(t=>hub.JobPid(t.Id)>0),
          "Programs: one click favorite creates an independent running copy");
        CheckTaskWindowLifetime(window,hub);
      }finally{if(window.IsVisible)window.Close();}
      window=OffscreenTasks(hub);
      try{
        window.Show();window.UpdateLayout();
        using(var pid=Process.GetProcessById(hub.JobPid(first.Id))){
          TapTaskButton(window,"Stop");
          Assert(pid.WaitForExit(3000)&&hub.Snapshot().Length==1&&hub.JobPid(hub.Snapshot()[0].Id)>0,
            "Programs: single close ends only the chosen copy");
        }
        TapTaskButton(window,"RecentTab");TapTaskButton(window,"Replay");
        Assert(hub.Snapshot().Length==1&&((TextBlock)window.FindName("ReviewLocation")).IsVisible,
          "Programs: a hidden source can be checked before running the recent script");
        TapTaskButton(window,"ConfirmReplay");
        Assert(hub.Snapshot().Length==2,"Programs: recent replay independent of favorite");
        var children=hub.Snapshot().Select(t=>Process.GetProcessById(hub.JobPid(t.Id))).ToArray();
        try{
          TapTaskButton(window,"StopAll");
          Assert(!hub.HasTasks&&children.All(p=>p.WaitForExit(3000)),"Programs: close all releases every owned job");
        }finally{foreach(var p in children)p.Dispose();}
      }finally{if(window.IsVisible)window.Close();}
      delivery=new TerminalSubmission();
      result=await panel.ScriptProbe("cmd.exe","给两个输出示例",CommandChoice.Tag+"\necho demo"+CommandChoice.InfoTag+
        "示例一\necho example"+CommandChoice.InfoTag+"示例二",delivery);
      Assert(delivery.Launchers?.Length==2&&hub.Recent().Take(2).Select(r=>r.Command).SequenceEqual(new[]{"echo demo","echo example"}),
        "Programs: all named alternatives recorded in order");
      await RunReceipt("CMD",panel.ValidatedReceipt(delivery.Launchers[1],"CMD"),false);
      for(int i=0;i<50&&hub.JobPid(hub.Snapshot().Single().Id)!=0;i++)await Task.Delay(100);
      Assert(hub.Status(hub.Snapshot().Single())=="已完成"&&hub.Recent()[1].Executed&&!hub.Recent()[0].Executed,
        "Programs: natural completion is visible, only chosen command marked executed");
      hub.CloseAllTasks();
      var unused=panel.ValidatedReceipt(delivery.Launchers[0],"CMD");
      hub.Forget(hub.Recent()[0]);
      Assert(panel.TestRedeem(unused)!=null&&!hub.HasTasks,"Programs: deleted candidate cannot be launched");
      delivery=new TerminalSubmission();
      result=await panel.ScriptProbe("cmd.exe","替换选中的命令",FieldEdit.Replace+"\necho old\necho new",delivery,"Secho old");
      Assert(delivery.Launchers?.Length==1&&result.EndsWith("echo new")&&hub.Recent()[0].Command=="echo new",
        "Programs: confirmed replacements retain preview and registration");
      panel.TestScriptFolder=folder;
      TerminalScript saved=null;
      panel.TestScriptChoice=entry=>{saved=entry;return TerminalChoice.Save;};
      const string body="Write-Output 'local test'";
      delivery=new TerminalSubmission();
      result=await panel.ScriptProbe("cmd.exe","输出一行文字，保存为 .ps1",TerminalCommand.ScriptTag+body,delivery);
      Assert(delivery.Launchers?.Length==1&&saved!=null&&File.Exists(saved.Destination)&&hub.Recent()[0].SavedBody==body,
        "Programs: explicit file save registered with reviewed content");
      File.AppendAllText(saved.Destination,"\r\n# edited");
      Assert(hub.Replay(hub.Recent()[0])!=null&&!hub.HasTasks,"Programs: modified saved file cannot replace approved content");
      window=OffscreenTasks(hub);
      try{
        window.Show();TapTaskButton(window,"RecentTab");
        var file=CaptureTaskExport(window,()=>TapTaskButton(window,"ExportRecord"));
        Assert(file.Record.SavedBody==body&&file.Record.Same(hub.Recent()[0])&&!hub.HasTasks,
          "Programs: export supplies the reviewed PS1 snapshot even when the file on disk changed");
      }finally{window.Close();}
      panel.TestScriptFolder=null;panel.TestScriptChoice=null;
      Assert(hub.ClearRecent()==null&&hub.Favorites().Length==1&&hub.Recent().Length==0,
        "Programs: clearing recent leaves favorite intact");
    }
  }
}
#endif
