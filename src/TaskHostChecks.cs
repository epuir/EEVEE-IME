#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal static partial class TaskHost {
    static void CheckHostRequest(EffectHub hub,HostRequest q,HostReply reply){
      if(q.Plan=="cleanup"){
        hub.CloseAllTasks();return;
      }
      if(q.Plan=="replay"){
        reply.Error=hub.Replay(hub.Favorites().Single());return;
      }
      var state=hub.Snapshot().Single(s=>s.Script);
      var panel=hub.PanelFor(state);
      if(q.Plan=="adjust")panel.Set(0,panel.Items[0].Min+panel.Items[0].Step);
      if(q.Plan=="adjust-after")panel.Set(0,9);
      reply.RecordId=Process.GetCurrentProcess().Id+" "+state.Id+" "+hub.JobPid(state.Id)+" "+
        state.Started.Ticks+" "+panel?.Value(0)+" "+(Application.Current.Windows.Cast<Window>().Any(w=>w.IsVisible)?"shown":"hidden");
    }
  }

  internal static partial class Checks {
    delegate bool TestWindow(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,TestWindow callback,IntPtr data);
    [DllImport("user32.dll")]static extern bool GetLayeredWindowAttributes(IntPtr hwnd,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    static async Task<IntPtr> CheckShade(Process shell,int strength){
      int alpha=strength*255/100;
      for(int i=0;i<35&&!shell.HasExited;i++){
        shell.Refresh();
        foreach(ProcessThread thread in shell.Threads){
          IntPtr found=IntPtr.Zero;
          EnumThreadWindows((uint)thread.Id,(window,unused)=>{
            if(IsWindowVisible(window)&&GetLayeredWindowAttributes(window,out _,out byte value,out uint flags)&&
               (flags&2)!=0&&Math.Abs(value-alpha)<=1)found=window;
            return found==IntPtr.Zero;
          },IntPtr.Zero);
          if(found!=IntPtr.Zero)return found;
        }
        await Task.Delay(150);
      }
      throw new InvalidOperationException("No visible test overlay at "+strength+"%");
    }
    static int TaskHostChecks(Application app){
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int result=1;
        try{
          var role=Environment.GetEnvironmentVariable("EEVEE_HOST_ACTOR");
          if(string.IsNullOrEmpty(role))await TestTaskRestart();
          else{
            var path=Path.Combine(Environment.GetEnvironmentVariable("EEVEE_HOST_CHECK_DIR"),role+".log");
            using(var output=new StreamWriter(path)){
              Console.SetOut(output);
              try{await TaskActor(role);}
              catch(Exception error){output.WriteLine(error);throw;}
            }
          }
          result=0;
        }catch(Exception e){Console.Error.WriteLine(e);}
        finally{app.Shutdown(result);}
      }));
      return app.Run();
    }
    static async Task<HostReply> ProbeHost(string action){
      var reply=await TaskHostClient.Send(new HostRequest{Op="probe",Plan=action},CancellationToken.None,false);
      if(reply.Error!=null)throw new InvalidOperationException(reply.Error);
      return reply;
    }
    // Drive the real authenticated transport. An inline page is a client of
    // this host without opening any management windows there.
    static Task<HostReply> DeskRequest(DeskAction action)=>TaskHostClient.Send(
      new HostRequest{Op="desk",Desk=action},CancellationToken.None,false);
    static async Task<DeskFrame> ReadTaskDesk(){
      var reply=await DeskRequest(new DeskAction{Op="read"});
      if(reply.Error!=null||string.IsNullOrEmpty(reply.Desk?.Epoch))throw new InvalidOperationException("Missing desk snapshot");
      return reply.Desk;
    }
    static async Task CheckEmbeddedClient(string scriptId){
      using(var client=new TaskHostClient())
      using(var page=new TerminalDesk(client)){
        var ready=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Availability=message=>ready.TrySetResult(message);
        page.Watch(true);
        Assert(await Task.WhenAny(ready.Task,Task.Delay(8000))==ready.Task&&ready.Task.Result==null&&page.Ready,
          "Desk: real page client connects without a popup");
        var live=page.Snapshot().Single();
        var panel=page.PanelFor(live);
        Assert(live.Id==scriptId&&live.Program.ValidProgram()&&panel!=null&&panel.Value(0)==1&&
          page.FavoriteFor(live).Same(page.Favorites().Single())&&page.Recent().Single().Command==live.Command,
          "Desk: hydrated scripts, active values and favorite identity agree");
        page.SetParameter(live,panel,0,7);
        Assert(panel.Value(0)==7&&(await ReadTaskDesk()).Values[0][0]==7,
          "Desk: page adjusts the running test script without replacing its process");
        await ProbeHost("adjust");
        for(int i=0;i<30&&panel.Value(0)!=1;i++)await Task.Delay(100);
        Assert(panel.Value(0)==1,"Desk: parameter changes from outside the page sync back");
        page.Watch(false);
        var sample=page.Favorites().Single();
        Assert(page.Replay(sample,new[]{88d})!=null&&page.Snapshot().Length==1,
          "Desk: invalid draft is rejected before starting a copy");
        foreach(bool legacy in new[]{false,true}){
          if(legacy)page.TestLegacyReplay();
          var error=page.Replay(sample,new[]{16d});
          var added=page.Snapshot().Single(t=>t.Id!=scriptId);
          Assert(error==null&&page.PanelFor(added).Value(0)==16&&panel.Value(0)==1&&
            (await ReadTaskDesk()).Values.Single(v=>v[0]!=1)[0]==16,
            "Desk: tuned replay targets only the new copy, legacy protocol = "+legacy);
          page.CloseTask(added.Id);
        }
      }
      Assert((await ProbeHost("inspect")).Running==1,"Desk: disposing the whole page keeps the task running");
    }
    static async Task CheckTaskDesk(EffectPlan edit){
      var frame=await ReadTaskDesk();
      string first=edit.After.Id;
      Assert(frame.Live.Single().State.Id==first&&frame.Live[0].State.Wind==1&&
        frame.Recent.Any(r=>r.Record.Id==edit.RecordId),"Desk: inline view sees the same edited task and corresponding recent record");
      async Task<bool> Request(string op,string id=null,EffectRecord proposal=null,string epoch=null){
        var response=await DeskRequest(new DeskAction{Op=op,Epoch=epoch??frame.Epoch,Id=id,Proposal=proposal});
        frame=await ReadTaskDesk();
        return response.Error==null;
      }
      Assert(!await Request("stop","invalid")&&!await Request("replay",Guid.NewGuid().ToString("N"))&&
        frame.Live.Single().State.Id==first,"Desk: unknown IDs cannot run or stop a task");
      int count=frame.Recent.Length;
      var revision=EffectRecord.Capture(EffectPlan.Parse("start rain density=2","任务讨论",Array.Empty<EffectState>()).After);
      var invalid=revision.Copy();
      invalid.Kind="unknown";
      Assert(!await Request("save",edit.RecordId,invalid)&&frame.Recent.Length==count&&frame.Live.Length==1,
        "Desk: malformed revisions cannot enter the library");
      Assert(await Request("save",edit.RecordId,revision)&&frame.Recent.Length==count+1&&
        frame.Recent[0].Record.Id==revision.Id&&!frame.Recent[0].Record.Executed&&
        frame.Recent.Any(r=>r.Record.Id==edit.RecordId)&&frame.Live.Single().State.Id==first,
        "Desk: saved proposal is independent and does not run or replace its source");
      Assert(!await Request("save",edit.RecordId,revision)&&frame.Recent.Length==count+1,
        "Desk: duplicate saves cannot duplicate the same proposal");
      string prior=frame.Epoch;
      Assert(await Request("replay",revision.Id)&&frame.Live.Length==2&&frame.Epoch!=prior&&
        frame.Recent.Single(r=>r.Record.Id==revision.Id).Record.Executed,"Desk: explicit replay starts the saved version once");
      string second=frame.Live.Single(t=>t.State.Kind=="rain").State.Id;
      Assert(!await Request("stop-all",epoch:prior)&&frame.Live.Length==2,
        "Desk: stale stop-all leaves newly launched tasks intact");
      Assert(await Request("stop",first)&&frame.Live.Single().State.Id==second,
        "Desk: single stop targets only the marked live task");
      Assert(await Request("star-live",second)&&frame.Favorites.Any(r=>r.Record.Kind=="rain")&&
        await Request("star-row",revision.Id)&&!frame.Favorites.Any(r=>r.Record.Kind=="rain"),
        "Desk: active and recent rows share favorite changes");
      Assert(await Request("replay",edit.RecordId)&&frame.Live.Length==2&&await Request("stop-all")&&frame.Live.Length==0,
        "Desk: a current stop-all closes the displayed tasks");
    }
    static async Task TaskActor(string role){
      Console.WriteLine("Client "+role+" version "+typeof(Checks).Assembly.GetName().Version);
      var ct=CancellationToken.None;
      using(var client=new TaskHostClient()){
        if(role=="start"){
          const string sample="<#EeveePanel:range|Strength|0|60|1|26#>Start-Sleep -Seconds 45";
          string script=sample;
          string id=Environment.GetEnvironmentVariable("EEVEE_HOST_SAMPLE_ID");
          if(id!=null){
            if(Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"||!Guid.TryParseExact(id,"N",out _))
              throw new InvalidOperationException();
            var saved=new EffectLibrary(Environment.GetEnvironmentVariable("EEVEE_HOST_SAMPLE_DIR")).Rows(true)
              .Single(r=>r.Id==id&&r.Script&&r.Origin=="Windows PowerShell"&&r.SavedBody==null);
            script=saved.Command;
            using(var hash=System.Security.Cryptography.SHA256.Create()){
              var digest=Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(script)));
              if(digest!=Environment.GetEnvironmentVariable("EEVEE_HOST_SAMPLE_HASH"))throw new InvalidOperationException("Sample changed");
            }
            if(!ScriptPanel.Marked(script)||TerminalValidation.Check(saved.Origin,script,ct,out var scope)!=null||scope==null)
              throw new InvalidOperationException("Unverified test script");
          }
          var row=EffectRecord.Program("Windows PowerShell",script,"Host test");
          row.DirectoryPath=EffectRecord.DefaultDirectory;
          Assert(client.RecordPrograms(new[]{row})==null&&!client.HasTasks,"Host records without execution");
          Assert(client.UsePreview(row,false)==null&&client.PreviewStarred(row),"Host is the only owner of the isolated favorite");
          Assert((await ProbeHost("replay")).Running==1,"Host replays the test favorite once");
          await Task.Delay(1000);
          var first=await ProbeHost("adjust");
          Assert(first.Active&&first.Running==1&&first.RecordId.EndsWith(" 1 hidden"),"Test job can be adjusted before exit");
          Console.WriteLine("client "+Process.GetCurrentProcess().Id+" started "+first.RecordId);
        }else if(role=="reconnect"){
          using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,TerminalLink.SignalName)){
            var open=await TaskHostClient.Send(new HostRequest{Op="open"},ct);
            Assert(open.Error==null&&open.Active&&open.Running==1&&signal.WaitOne(1000),
              "Legacy open redirects to control center while the task stays active");
            var frame=await ReadTaskDesk();
            var legacy=await DeskRequest(new DeskAction{Op="window",Epoch=frame.Epoch});
            Assert(legacy.Error==null&&signal.WaitOne(1000),"Legacy detach redirects instead of creating a window");
            var state=await ProbeHost("inspect");
            Assert(state.RecordId.EndsWith(" 1 hidden"),"Host has no management window after reconnect");
            Console.WriteLine("client "+Process.GetCurrentProcess().Id+" reconnected "+state.RecordId);
          }
        }else throw new InvalidOperationException();
      }
    }
    static async Task CheckLegacyDeskTransition(){
      bool updated=false;
      int actions=0;
      var pending=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      var connected=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      using(var server=new TaskHostPipe((text,ct)=>{
        var json=HostRequest.Json();
        var q=json.Deserialize<HostRequest>(text);
        if(!updated&&q.Op=="status")return Task.FromResult("{\"Version\":1,\"Active\":true,\"Running\":1}");
        // A desktop-capable host from before task navigation omits TaskId.
        if(updated&&q.Op=="desktop-read")
          return Task.FromResult(json.Serialize(new{Version=1,SupportsDesktop=true,Desktop=new{Id=q.DesktopId,Running=true}}));
        var answer=new HostReply{SupportsDesk=updated};
        if(updated&&q.Op=="desk"&&q.Desk.Op=="read"){
          answer.Desk=new DeskFrame{Epoch="fresh",Live=Array.Empty<DeskLive>(),Recent=Array.Empty<DeskRow>(),
            Favorites=Array.Empty<DeskRow>(),Status=Array.Empty<string>(),Values=Array.Empty<double[]>()};
        }else if(q.Op!="status")Interlocked.Increment(ref actions);
        return Task.FromResult(json.Serialize(answer));
      }))
      using(var client=new TaskHostClient())
      using(var page=new TerminalDesk(client)){
        var legacy=await client.StartDesktopAsync(
          EffectRecord.Program("Windows PowerShell","Write-Output 1","Legacy"),CancellationToken.None);
        Assert(legacy.Error!=null&&!legacy.Running&&actions==0,"Desktop: a legacy host receives no launch or script");
        page.Availability=message=>{
          if(!updated)pending.TrySetResult(message);else connected.TrySetResult(message==null&&page.Ready);
        };
        page.Watch(true);
        Assert(await Task.WhenAny(pending.Task,Task.Delay(5000))==pending.Task&&!page.Ready&&
          pending.Task.Result.Contains("后台空闲")&&!pending.Task.Result.Contains("独立窗口")&&actions==0,"Desk: old host gets status only, no forced popup or retirement");
        updated=true;
        Assert(await Task.WhenAny(connected.Task,Task.Delay(6500))==connected.Task&&connected.Task.Result&&actions==0,
          "Desk: the visible page connects automatically when the service updates");
        var id=Guid.NewGuid().ToString("N");
        var previous=await client.ReadDesktopAsync(id,false,CancellationToken.None);
        Assert(previous.Running&&previous.Id==id&&previous.TaskId==null,
          "Desktop: old host receipts still work without a task center row link");
      }
    }
    static async Task CheckDesktopRuns(TaskHostClient client){
      var ct=CancellationToken.None;
      EffectRecord Script(string command)=>EffectRecord.Program("Windows PowerShell",command,"Desktop");
      // Hold the test dispatcher's timer back until the shell has really
      // exited. This exercises Stop arriving before the first CheckJobs tick.
      using(var local=new EffectHub(preview:true)){
        var localRun=await local.StartDesktopAsync(Script("Write-Output 'done'; exit 0"),ct);
        var state=local.Snapshot().Single();
        Assert(localRun.TaskId==state.Id&&localRun.Id!=state.Id,"Desktop: local launch links the exact task without exposing its receipt");
        using(var shell=Process.GetProcessById(local.JobPid(state.Id)))
          Assert(shell.WaitForExit(8000),"Desktop: fixture exits before the timer can run");
        var ended=await local.ReadDesktopAsync(localRun.Id,true,ct);
        for(int i=0;i<80&&ended.Running;i++){
          await Task.Delay(25);
          ended=await local.ReadDesktopAsync(localRun.Id,false,ct);
        }
        Assert(!ended.Running&&!ended.Stopped&&ended.TaskId==state.Id&&ended.ExitCode==0&&ended.Output.Trim()=="done",
          "Desktop: Stop before the first timer tick preserves natural completion and buffered output");
      }
      var bad=await client.StartDesktopAsync(Script("Write-Output ("),ct);
      Assert(bad.Error!=null&&!bad.Running&&(await ReadTaskDesk()).Live.Length==0,
        "Desktop: syntax failures never launch");
      var failing=Script("Write-Output ('hello'+'123'); [Console]::Error.WriteLine('err'+'456'); exit 17");
      var run=await client.StartDesktopAsync(failing,ct);
      Assert(run.Error==null&&run.Running&&run.Id!=failing.Id,"Desktop: confirmed launch returns a distinct private receipt");
      var failedTask=run.TaskId;
      for(int i=0;i<100&&run.Running;i++){
        await Task.Delay(90);
        run=await client.ReadDesktopAsync(run.Id,false,ct);
      }
      Assert(run.Error==null&&!run.Running&&!run.Stopped&&run.ExitCode==17&&
        run.Output.Contains("hello123")&&run.Stderr.Contains("err456"),
        "Desktop: separate stdout, stderr and exit code survive the authenticated host");
      var finished=await client.ReadDesktopAsync(run.Id,true,ct);
      Assert(finished.ExitCode==17&&!finished.Stopped&&finished.Stderr==run.Stderr&&finished.TaskId==failedTask&&run.TaskId==failedTask,
        "Desktop: late stop preserves a completed result");
      var sleeper=Script("Start-Sleep -Seconds 30");
      var one=await client.StartDesktopAsync(sleeper,ct);
      var two=await client.StartDesktopAsync(sleeper,ct);
      var desk=await ReadTaskDesk();
      var wire=HostRequest.Json().Serialize(desk);
      Assert(one.Running&&two.Running&&one.Id!=two.Id&&!wire.Contains(one.Id)&&!wire.Contains(two.Id)&&!wire.Contains(run.Id)&&
        !wire.Contains("hello123")&&!wire.Contains("err456"),"Desktop: no output or receipts on the task list");
      Assert(one.TaskId!=two.TaskId&&desk.Live.Single(t=>t.Row.Record.Id==failing.Id).State.Id==failedTask&&
        desk.Live.Any(t=>t.Row.Record.Id==sleeper.Id&&t.State.Id==one.TaskId)&&
        desk.Live.Any(t=>t.Row.Record.Id==sleeper.Id&&t.State.Id==two.TaskId),
        "Desktop: replaying one script returns a separate task center row for each launch over IPC");
      Assert((await client.ReadDesktopAsync(one.TaskId,true,ct)).Error!=null&&
        (await client.ReadDesktopAsync(sleeper.Id,true,ct)).Error!=null&&
        (await client.ReadDesktopAsync(one.Id,false,ct)).Running&&(await client.ReadDesktopAsync(two.Id,false,ct)).Running,
        "Desktop: task and script identifiers cannot read or stop a process");
      var stopped=await client.ReadDesktopAsync(one.Id,true,ct);
      var other=await client.ReadDesktopAsync(two.Id,false,ct);
      desk=await ReadTaskDesk();
      Assert(stopped.Stopped&&stopped.TaskId==one.TaskId&&other.Running&&other.TaskId==two.TaskId&&
        desk.Live.Single(t=>t.Row.Record.Id==sleeper.Id).State.Id==two.TaskId,
        "Desktop: stopping one invocation leaves the exact other task and receipt intact");
      var stop=await DeskRequest(new DeskAction{Op="stop",Epoch=desk.Epoch,Id=two.TaskId});
      var last=await client.ReadDesktopAsync(two.Id,false,ct);
      Assert(stop.Error==null&&last.Stopped&&last.TaskId==two.TaskId,
        "Desktop: task center cancellation reaches the matching desktop run");
      const string scene="<#EeveePanel:range|秒数|1|60|1|30#>EeveeScene/1;duration|@1;tint|#FFDDCC|0";
      var sceneRun=await client.StartDesktopAsync(EffectRecord.Program(SceneProgram.Host,scene,"离线场景"),ct);
      desk=await ReadTaskDesk();
      Assert(sceneRun.Running&&desk.Live.Any(t=>t.State.Id==sceneRun.TaskId&&t.Row.Record.Origin==SceneProgram.Host),
        "Scene: separate task host accepts and exposes a portable task");
      var changed=await DeskRequest(new DeskAction{Op="set",Epoch=desk.Epoch,Id=sceneRun.TaskId,Index=0,Number=1});
      for(int retry=0;retry<60&&sceneRun.Running;retry++){
        await Task.Delay(100);
        sceneRun=await client.ReadDesktopAsync(sceneRun.Id,false,ct);
      }
      Assert(changed.Error==null&&!sceneRun.Running&&sceneRun.ExitCode==0&&sceneRun.Error==null,
        "Scene: task center adjustments reach a separate renderer over IPC, no shell involved");
    }
    static async Task TestTaskRestart(){
      await TaskHostPipe.CheckTransport();
      Directory.CreateDirectory(folder);
      Environment.SetEnvironmentVariable("EEVEE_HOST_CHECK_DIR",folder);
      Environment.SetEnvironmentVariable("EEVEE_TEST_INSTANCE",Guid.NewGuid().ToString("N"));
      await CheckLegacyDeskTransition();
      Environment.SetEnvironmentVariable("EEVEE_TEST_INSTANCE",Guid.NewGuid().ToString("N"));
      async Task RunActor(string name){
        var info=new ProcessStartInfo(typeof(Checks).Assembly.Location){
          UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder};
        info.EnvironmentVariables["EEVEE_HOST_ACTOR"]=name;
        using(var proc=Process.Start(info)){
          if(!await Task.Run(()=>proc.WaitForExit(25000)))throw new Exception("Timeout client "+name);
          Console.Write(File.ReadAllText(Path.Combine(folder,name+".log")));
          if(proc.ExitCode!=0)throw new Exception("Failed client "+name);
        }
      }
      try{
        await RunActor("start");
        var first=await ProbeHost("inspect");
        string[] ids=first.RecordId.Split(' ');
        var desk=await ReadTaskDesk();
        Assert(desk.Live.Single().State.Id==ids[1]&&desk.Live[0].State.Kind=="script"&&
          desk.Status.Length==1&&!string.IsNullOrEmpty(desk.Status[0])&&
          desk.Recent.Concat(desk.Favorites).All(r=>r.Record.Command==null&&r.Record.SavedBody==null)&&
          desk.Favorites.Single().Record.Script&&(await ProbeHost("inspect")).RecordId==first.RecordId,
          "Desk: live script status and metadata only, host UI remains hidden and the job unchanged");
        if(Environment.GetEnvironmentVariable("EEVEE_HOST_SAMPLE_ID")==null)await CheckEmbeddedClient(ids[1]);
        using(var shell=Process.GetProcessById(int.Parse(ids[2]))){
          var shade=Environment.GetEnvironmentVariable("EEVEE_HOST_SAMPLE_ID")!=null?await CheckShade(shell,1):IntPtr.Zero;
          File.WriteAllText(Path.Combine(folder,"updated"),"");
          await Task.Delay(6500);
          File.WriteAllText(Path.Combine(folder,"online"),"");
          Assert(!shell.HasExited,"Script survives IME downtime with an update pending");
          if(Environment.GetEnvironmentVariable("EEVEE_HOST_UPGRADE")=="1")
            Assert(System.Reflection.AssemblyName.GetAssemblyName(typeof(Checks).Assembly.Location).Version>
              typeof(Checks).Assembly.GetName().Version,"Newer client executable installed while script is running");
          await RunActor("reconnect");
          var second=await ProbeHost("inspect");
          Assert(first.RecordId==second.RecordId&&!shell.HasExited&&second.Running==1,
            "One unchanged host, script PID, start time and panel setting across two real client processes: "+second.RecordId);
          if(shade!=IntPtr.Zero){
            Assert(shade==await CheckShade(shell,1),"Same visible overlay HWND and 1% opacity after reconnect");
            await ProbeHost("adjust-after");
            Assert(shade==await CheckShade(shell,9),"Original visible overlay responds to new client at 9% opacity");
          }
          var current=await ReadTaskDesk();
          var stopped=await DeskRequest(new DeskAction{Op="stop",Epoch=current.Epoch,Id=ids[1]});
          Assert(stopped.Error==null&&!stopped.Active&&shell.WaitForExit(3000),
            "Only the inline center Stop request ends the test process");
        }
        using(var client=new TaskHostClient()){
          var plan=EffectPlan.Parse("start stars","CMD",client.Snapshot());
          client.RecordGenerated(plan);
          Assert(client.Apply(plan)==null,"Typed effect start");
          var snap=client.Snapshot();
          var next=EffectPlan.Parse("set "+snap.Single().Id+" wind=1","CMD",snap);
          client.RecordGenerated(next);
          Assert(client.Apply(next)==null&&client.Apply(next)!=null&&client.Snapshot().Single().Wind==1,
            "Host preserves IDs and rejects a stale edit after reconnect");
          await CheckTaskDesk(next);
          if(Environment.GetEnvironmentVariable("EEVEE_HOST_UPGRADE")!="1")await CheckDesktopRuns(client);
        }
      }finally{
        if(TaskHost.Present(TaskHost.MutexName))await ProbeHost("cleanup");
      }
      for(int i=0;i<50&&TaskHost.Present(TaskHost.MutexName);i++)await Task.Delay(200);
      Assert(!TaskHost.Present(TaskHost.MutexName),"Idle test host retires");
    }
  }
}
#endif
