using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // This payload only travels to the authenticated caller holding the receipt
  // for this launch. Never put output or the receipt on an EffectRecord,
  // public desk snapshot, model prompt or persistent task history.
  internal sealed class DesktopRunStatus {
    // Id authorizes private reads and stops. TaskId only selects a row in
    // the task center and is absent when talking to an older desktop host.
    public string Id,TaskId,Error,Output="",Stderr="";
    public int? ExitCode;
    public bool Running,Stopped;
    internal static DesktopRunStatus Failed(string message)=>new DesktopRunStatus{Error=message};
    internal DesktopRunStatus Copy()=>(DesktopRunStatus)MemberwiseClone();
  }

  internal sealed partial class EffectHub {
    // Replaying the same script makes a different process tree. A record ID,
    // a visible task ID and the desktop receipt are never interchangeable.
    readonly Queue<DesktopRunStatus> desktopResults=new Queue<DesktopRunStatus>();
    internal DesktopRunStatus StartDesktop(EffectRecord record){
      if(closed||record==null||!record.ValidProgram()||record.IsFavorite||record.Executed||record.FavoriteName!=null||
          !Guid.TryParseExact(record.Id,"N",out _)||record.UtcTicks<new DateTime(2000,1,1).Ticks||
          record.UtcTicks>DateTime.MaxValue.Ticks||record.Origin=="CMD"||
          record.DirectoryPath!=null&&!string.Equals(record.DirectoryPath,EffectRecord.DefaultDirectory,StringComparison.OrdinalIgnoreCase))
        return DesktopRunStatus.Failed("请重新检查本次要运行的脚本。");
      // ValidProgram has already validated the entire scene. Only shell
      // programs go through the PowerShell parser.
      if(record.Origin!=SceneProgram.Host){
        string problem=TerminalShell.Check(record.Origin,record.SavedBody??record.Command,_=>{},out var scope);
        if(problem!=null||scope==null)return DesktopRunStatus.Failed(problem??"无法核对 PowerShell 脚本，未运行。");
      }
      var row=record.Copy();
      row.DirectoryPath=EffectRecord.DefaultDirectory;
      if(library.Current(row)==null){
        var error=RecordPrograms(new[]{row});
        if(error!=null)return DesktopRunStatus.Failed(error);
      }
      var receipt=new DesktopRunStatus{Id=Guid.NewGuid().ToString("N"),Running=true};
      string failure=LaunchReceipt(row,EffectRecord.DefaultDirectory,receipt);
      return failure==null?receipt:DesktopRunStatus.Failed(failure);
    }
    static DesktopRunStatus DesktopSnapshot(Active item)=>new DesktopRunStatus{
      Id=item.DesktopRunId,TaskId=item.State.Id,Running=true,Output=item.Job.OutputText,Stderr=item.Job.ErrorText
    };
    DesktopRunStatus FinishDesktop(Active item,bool stop){
      if(item.DesktopRunId==null||item.Job==null)return null;
      var result=DesktopSnapshot(item);
      result.Running=false;
      result.Stopped=stop&&item.Job.Running;
      if(!result.Stopped)result.ExitCode=item.Job.ExitCode;
      item.DesktopRunId=null;
      while(desktopResults.Count>=EffectLibrary.Keep)desktopResults.Dequeue();
      desktopResults.Enqueue(result);
      return result;
    }
    internal DesktopRunStatus ReadDesktop(string id,bool stop){
      if(!closed&&Guid.TryParseExact(id,"N",out _)){
        var item=tasks.Find(t=>t.DesktopRunId==id);
        if(item!=null){
          // An exit can race the 450 ms timer or a Stop click. Drain first;
          // do not report a naturally completed script as manually stopped.
          if(!item.Job.Running){
            if(!item.Job.OutputComplete)return DesktopSnapshot(item);
            CheckJobs();
          }else if(stop)Remove(item);
          else return DesktopSnapshot(item);
        }
        var result=desktopResults.FirstOrDefault(r=>r.Id==id);
        if(result!=null)return result.Copy();
      }
      return DesktopRunStatus.Failed("本次运行记录已失效，请在指令中心核对状态。");
    }
    // Same API for the local test host and the out-of-process client.
    internal Task<DesktopRunStatus> StartDesktopAsync(EffectRecord record,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      return Task.FromResult(StartDesktop(record));
    }
    internal Task<DesktopRunStatus> ReadDesktopAsync(string id,bool stop,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      return Task.FromResult(ReadDesktop(id,stop));
    }
  }
}
