using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;

namespace EeveeIme {
  // The task center must identify the exact snapshot it is displaying.
  // Desktop status/stop uses a separate private, per-launch receipt.
  // No OS process IDs, handles or audio samples are exchanged.
  internal sealed class HostRequest {
    public int Version=1,Skin=-1,Revision;
    public bool? Dark;
    public string Op,Shortcut,Plan,Origin,RecordId,Directory,DesktopId;
    public EffectRecord[] Programs;
    public DeskAction Desk;
    internal static JavaScriptSerializer Json()=>new JavaScriptSerializer{MaxJsonLength=12*1024*1024,RecursionLimit=12};
  }
  internal sealed class HostReply {
    public int Version=1,Running;
    public bool Active,Starred,SupportsDesk,SupportsDesktop;
    public string Error,RecordId;
    public Visual[] States;
    public DeskFrame Desk;
    public DesktopRunStatus Desktop;
    public sealed class Visual {
      public string Id,Kind,Origin,Color,Source;
      public double Speed,Wind,Density,Sensitivity;
      public bool Pile,Paused;
      public int Revision;
      public Visual(){}
      internal Visual(EffectState s){
        Id=s.Id;Kind=s.Kind;Origin=s.Origin;Color=s.Color;Source=s.Source;Speed=s.Speed;
        Wind=s.Wind;Density=s.Density;Sensitivity=s.Sensitivity;Pile=s.Pile;Paused=s.Paused;Revision=s.Revision;
      }
      internal EffectState Restore()=>new EffectState{Id=Id,Kind=Kind,Origin=Origin,Color=Color,Source=Source,
        Speed=Speed,Wind=Wind,Density=Density,Sensitivity=Sensitivity,Pile=Pile,Paused=Paused,Revision=Revision};
    }
  }

  internal static partial class TaskHost {
    internal static string MutexName=>@"Local\"+TaskHostPipe.InstanceName;
    internal static bool Present(string name){
      try{if(Mutex.TryOpenExisting(name,out var mutex)){mutex.Dispose();return true;}}
      catch(UnauthorizedAccessException){return true;}
      return false;
    }
#if CHECK
    static bool Online()=>File.Exists(Path.Combine(Environment.GetEnvironmentVariable("EEVEE_HOST_CHECK_DIR"),"online"));
#else
    static bool Online()=>Present(@"Local\EeveeIme_TS_221_B27D");
#endif
    static bool Updated(){
      try{
        var self=Assembly.GetExecutingAssembly();
#if CHECK
        if(Environment.GetEnvironmentVariable("EEVEE_HOST_UPGRADE")!="1")
          return File.Exists(Path.Combine(Environment.GetEnvironmentVariable("EEVEE_HOST_CHECK_DIR"),"updated"));
        var installed=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,AppDomain.CurrentDomain.FriendlyName);
#else
        var installed=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"EEVEE-IME.exe");
#endif
        return AssemblyName.GetAssemblyName(installed).Version>self.GetName().Version;
      }catch{return false;}
    }
    internal static int Run(Application app,string folder){
      using(var singleton=new Mutex(true,MutexName,out var owner)){
        if(!owner)return 0;
        using(var marker=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\EEVEE.TerminalHost."+Process.GetCurrentProcess().Id)){
          app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
          Directory.CreateDirectory(folder);
          using(var hub=new EffectHub(
#if CHECK
            preview:true,
#endif
            folder:folder))
          using(var surface=new TaskHostSurface(hub)){
            var desk=new DeskServer(hub);
            var idle=Stopwatch.StartNew();
            bool retiring=false;
            async Task<string> Respond(string wire,CancellationToken ct){
              var json=HostRequest.Json();
              var request=json.Deserialize<HostRequest>(wire);
              if(request==null||request.Version!=1)throw new InvalidDataException();
              var reply=await app.Dispatcher.InvokeAsync(()=>{
                ct.ThrowIfCancellationRequested();
                if(retiring)throw new OperationCanceledException();
                if(request.Op!="status")idle.Restart();
                surface.Update(Online());
                var result=new HostReply{SupportsDesk=true,SupportsDesktop=true};
                try{
                  if(request.Op=="desk")desk.Handle(request.Desk,result);
                  else Execute(hub,request,result);
                }
                catch(InvalidOperationException){result.Error="任务或记录已变化，请查看任务中心后重试";}
                result.Active=hub.HasTasks;
                result.Running=hub.RunningCount;
                return result;
              },DispatcherPriority.Normal,ct);
              return json.Serialize(reply);
            }
            using(var listener=new TaskHostPipe(Respond)){
              var poll=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
              poll.Tick+=(s,e)=>{
                var online=Online();
                surface.Update(online);
                // Task lifetime is independent of client connections, keyboard
                // state, and IME updates. A paused task is still owned here.
                if(hub.Busy||LongResultWindow.InUse||listener.Busy){idle.Restart();return;}
                if(idle.Elapsed.TotalSeconds<5||online&&idle.Elapsed.TotalMinutes<2&&!Updated())return;
                retiring=true;
                poll.Stop();
                app.Shutdown();
              };
              poll.Start();
              try{return app.Run();}
              finally{poll.Stop();}
            }
          }
        }
      }
    }

    static void Execute(EffectHub hub,HostRequest req,HostReply reply){
      switch(req.Op){
        case "status":return;
        case "desktop-read":case "desktop-stop":
          if(req.Programs!=null)throw new InvalidOperationException();
          reply.Desktop=hub.ReadDesktop(req.DesktopId,req.Op=="desktop-stop");return;
        case "open":reply.Error=TerminalLink.Request();return; // Legacy activation only.
        case "login":
          using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())
            hub.RestoreTerminalLogin(new System.Security.Principal.WindowsPrincipal(identity).IsInRole(
              System.Security.Principal.WindowsBuiltInRole.Administrator));
          return;
        case "snapshot":
          reply.States=hub.EffectSnapshot().Select(s=>new HostReply.Visual(s)).ToArray();return;
        case "record-plan":
        case "apply":{
          var plan=EffectPlan.Parse(req.Plan,req.Origin,hub.EffectSnapshot());
          if((plan.Before?.Revision??0)!=req.Revision)throw EffectPlan.Changed();
          if(req.Op=="record-plan"){
            hub.RecordGenerated(plan);reply.RecordId=plan.RecordId;return;
          }
          plan.RecordId=req.RecordId;
          if(plan.Action=="start"&&plan.After.Music){
            // The local file chooser may easily outlive a launcher's reply.
            Application.Current.Dispatcher.BeginInvoke(new Action(()=>hub.ApplyMusic(plan)));
            return;
          }
          reply.Error=hub.Apply(plan);return;
        }
#if CHECK
        case "probe":CheckHostRequest(hub,req,reply);return;
#endif
        case "record":
        case "redeem":
        case "starred":
        case "star":
        case "desktop-launch":
        case "preview":break;
        default:throw new InvalidOperationException();
      }
      var rows=req.Programs;
      if(rows==null||rows.Length==0||rows.Length>TerminalSubmission.TicketCapacity||
        req.Op!="record"&&rows.Length!=1||rows.Any(row=>row==null||!row.ValidProgram()||
        !Guid.TryParseExact(row.Id,"N",out _)||row.Created.Year<2000||row.FavoriteName!=null||row.Executed)||
        rows.Select(r=>r.Id).Distinct().Count()!=rows.Length)throw new InvalidOperationException();
      var first=rows[0];
      switch(req.Op){
        case "record":reply.Error=hub.RecordPrograms(rows);break;
        case "desktop-launch":
          if(req.DesktopId!=null||req.Directory!=null)throw new InvalidOperationException();
          reply.Desktop=hub.StartDesktop(first);break;
        case "redeem":
          if(req.Directory!=null&&!EffectRecord.LocalDirectory(req.Directory))throw new InvalidOperationException();
          reply.Error=hub.LaunchReceipt(first,req.Directory);break;
        case "starred":reply.Starred=hub.PreviewStarred(first);break;
        case "star":case "preview":reply.Error=hub.UsePreview(first,req.Op=="preview");break;
      }
    }
  }
  internal sealed partial class EffectHub {
    internal void ApplyMusic(EffectPlan plan){
      string error=Apply(plan);
      if(error!=null)Error?.Invoke(error);
    }
  }
}
