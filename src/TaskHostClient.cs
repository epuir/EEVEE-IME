using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EeveeIme {
  // This object owns a connection, never the jobs. Disposing a panel or
  // restarting the IME only cancels work that has not reached the host.
  internal sealed class TaskHostClient : IDisposable {
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly DispatcherTimer poll=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(2)};
    internal event Action Changed;
    internal event Action<string> Error;
    internal int RunningCount{get;private set;}
    internal string CenterShortcut{get;set;}
    internal bool HasTasks{get;private set;}
    bool reading;
    long sequence,applied;
    const string Unavailable="未收到任务中心回复，请先查看当前任务，避免重复运行。";
    internal TaskHostClient(){
      poll.Tick+=(s,e)=>Refresh();
      poll.Start();
      poll.Dispatcher.BeginInvoke(new Action(Refresh),DispatcherPriority.Background);
    }
    static void Start(){
      var exe=Assembly.GetExecutingAssembly().Location;
      using(var child=Process.Start(new ProcessStartInfo(exe,"--task-host"){
        UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)
      })){}
    }
    internal static async Task<HostReply> Send(HostRequest request,CancellationToken ct,bool start=true){
      var json=HostRequest.Json();
      string text=json.Serialize(request),answer;
      try{answer=await TaskHostPipe.Call(text,start?150:300,6000,ct).ConfigureAwait(false);}
      catch(TimeoutException)when(start){
        ct.ThrowIfCancellationRequested();
        // Only an unconnected call may be retried. A mutex elects a single
        // owner even if two cards issue their first request together.
        Start();
        answer=await TaskHostPipe.Call(text,5000,6000,ct).ConfigureAwait(false);
      }
      var reply=json.Deserialize<HostReply>(answer);
      if(reply==null||reply.Version!=1)throw new InvalidDataException();
      return reply;
    }
    HostRequest Prepare(HostRequest q){
      q.Shortcut=CenterShortcut;
      q.Skin=SkinUI.Current.Id;
      q.Dark=SkinUI.Current.Dark;
      return q;
    }
    void Observe(HostReply response,long index){
      if(stop.IsCancellationRequested||index<applied)return;
      applied=index;
      if(RunningCount==response.Running&&HasTasks==response.Active)return;
      RunningCount=response.Running;
      HasTasks=response.Active;
      Changed?.Invoke();
    }
    internal void SyncAppearance()=>Refresh();
    async void Refresh(){
      if(reading||stop.IsCancellationRequested)return;
      reading=true;
      try{
        var index=++sequence;
        if(!TaskHost.Present(TaskHost.MutexName)){Observe(new HostReply(),index);return;}
        Observe(await Send(Prepare(new HostRequest{Op="status"}),stop.Token,false),index);
      }catch(Exception){/* A missed poll cannot change task ownership. */}
      finally{reading=false;}
    }
    async void NotifyHost(string op){
      if(stop.IsCancellationRequested)return;
      try{
        var index=++sequence;
        var result=await Send(Prepare(new HostRequest{Op=op}),stop.Token);
        Observe(result,index);
        if(result.Error!=null)Error?.Invoke(result.Error);
      }catch(Exception){if(!stop.IsCancellationRequested)Error?.Invoke(Unavailable);}
    }
    internal Task<HostReply> DeskAsync(DeskAction action,CancellationToken ct,bool start=false)=>
      Send(Prepare(new HostRequest{Op=action==null?"status":"desk",Desk=action}),ct,start);
    internal Task<DesktopRunStatus> StartDesktopAsync(EffectRecord record,CancellationToken ct)=>
      DesktopAsync(new HostRequest{Op="desktop-launch",Programs=new[]{record?.Copy()}},ct);
    internal Task<DesktopRunStatus> ReadDesktopAsync(string id,bool stop,CancellationToken ct)=>
      DesktopAsync(new HostRequest{Op=stop?"desktop-stop":"desktop-read",DesktopId=id},ct);
    async Task<DesktopRunStatus> DesktopAsync(HostRequest request,CancellationToken ct){
      using(var scope=CancellationTokenSource.CreateLinkedTokenSource(stop.Token,ct)){
        var token=scope.Token;
        token.ThrowIfCancellationRequested();
        try{
          if(request.Op=="desktop-launch"){
            // Never send a script to a legacy host. Only a read-only probe
            // may start a host. Never replay a launch or stop on timeout.
            var probe=await Send(Prepare(new HostRequest{Op="status"}),token);
            if(!probe.SupportsDesktop)
              return DesktopRunStatus.Failed("旧版任务后台仍在运行。请等原任务结束、后台更新后再试。");
          }
          var index=++sequence;
          var reply=await Send(Prepare(request),token,false);
          Observe(reply,index);
          if(reply.Error!=null)return DesktopRunStatus.Failed(reply.Error);
          var result=reply.Desktop;
          if(result==null||result.Error==null&&(!Guid.TryParseExact(result.Id,"N",out _)||
             request.Op!="desktop-launch"&&request.DesktopId!=result.Id))return DesktopRunStatus.Failed(Unavailable);
          return result;
        }catch(Exception){
          token.ThrowIfCancellationRequested();
          return DesktopRunStatus.Failed(Unavailable);
        }
      }
    }
    internal void RestoreTerminalLogin(bool elevated){
      if(elevated){Error?.Invoke("管理员模式下已跳过开机自启任务。");return;}
      NotifyHost("login");
    }
    HostReply Request(HostRequest q){
      var index=++sequence;
      try{
        var reply=Send(Prepare(q),stop.Token).GetAwaiter().GetResult();
        Observe(reply,index);
        return reply;
      }catch(Exception){return new HostReply{Error=Unavailable};}
    }
    internal EffectState[] Snapshot()=>EffectSnapshot();
    internal EffectState[] EffectSnapshot(){
      if(!TaskHost.Present(TaskHost.MutexName))return Array.Empty<EffectState>();
      var result=Request(new HostRequest{Op="snapshot"});
      if(result.States==null)throw new InvalidOperationException(result.Error??Unavailable);
      return result.States.Select(v=>v.Restore()).ToArray();
    }
    static HostRequest Plan(string op,EffectPlan plan)=>new HostRequest{Op=op,
      Origin=plan.Origin,Plan=plan.Command,Revision=plan.Before?.Revision??0,RecordId=plan.RecordId};
    internal void RecordGenerated(EffectPlan plan){
      var reply=Request(Plan("record-plan",plan));
      if(reply.Error!=null)throw new InvalidOperationException(reply.Error);
      plan.RecordId=reply.RecordId;
    }
    internal string Apply(EffectPlan plan)=>Request(Plan("apply",plan)).Error;
    internal string RecordPrograms(EffectRecord[] rows)=>Request(new HostRequest{Op="record",Programs=rows}).Error;
    internal string LaunchReceipt(EffectRecord row,string directory)=>
      Request(new HostRequest{Op="redeem",Programs=new[]{row},Directory=directory}).Error;
    internal string UsePreview(EffectRecord row,bool run)=>
      Request(new HostRequest{Op=run?"preview":"star",Programs=new[]{row}}).Error;
    internal bool PreviewStarred(EffectRecord row)=>Request(new HostRequest{Op="starred",Programs=new[]{row}}).Starred;
    public void Dispose(){poll.Stop();stop.Cancel();stop.Dispose();}
  }
}
