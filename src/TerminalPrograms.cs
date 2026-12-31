using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;

namespace EeveeIme {
  internal sealed partial class EffectRecord {
    public string Command,ScriptName,DirectoryPath,SavedBody;
    internal bool Script=>Kind=="script";
    const string SavedPrefix="powershell.exe -NoProfile -File \"";
    internal static string DefaultDirectory=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    internal static bool LocalDirectory(string path)=>!string.IsNullOrEmpty(path)&&path.Length<=4096&&
      path.Length>=3&&char.IsLetter(path[0])&&path[1]==':'&&path[2]=='\\'&&!path.Any(char.IsControl);
    internal static EffectRecord Program(string host,string command,string label,string savedBody=null){
      string shell=host;
      if(savedBody!=null)shell="Windows PowerShell";
      else if(host=="终端")shell=TerminalShell.LooksPowerShell(command)||command.Length>TerminalCommand.CmdLine
        ?"Windows PowerShell":"CMD";
      string name=string.IsNullOrWhiteSpace(label)||DialogueBook.IsSensitive(label)?shell+" 命令":
        new string(label.TakeWhile(c=>!char.IsControl(c)&&c!='<'&&c!='>').Take(32).ToArray()).Trim();
      if(name.Length>0&&char.IsHighSurrogate(name[name.Length-1]))name=name.Substring(0,name.Length-1);
      var row=new EffectRecord{Id=Guid.NewGuid().ToString("N"),Kind="script",UtcTicks=DateTime.UtcNow.Ticks,
        ScriptName=name.Length>0?name:shell+" 命令",Origin=shell,Command=command,SavedBody=savedBody,Source=""};
      if(!row.ValidProgram())throw new InvalidOperationException("终端任务格式无效，未执行");
      return row;
    }
    internal bool ValidProgram()=>Script&&Source==""&&Track==null&&FavoriteId==null&&
      (Origin=="CMD"||Origin=="Windows PowerShell"||Origin=="PowerShell 7"||
        Origin==SceneProgram.Host&&SavedBody==null&&SceneProgram.Valid(Command))&&
      TerminalCommand.SingleLine(ScriptName,64)&&TerminalCommand.SingleLine(Command,TerminalCommand.DirectLimit(Origin,TerminalCommand.Limit))&&
      (DirectoryPath==null||LocalDirectory(DirectoryPath))&&
      (SavedBody==null||Origin=="Windows PowerShell"&&TerminalPayload.ValidScript(SavedBody)&&
       Command.StartsWith(SavedPrefix,StringComparison.Ordinal)&&Command.Length>SavedPrefix.Length+1&&Command.EndsWith("\""));
    internal TerminalJob Launch(string folder,bool capture=false,double[] values=null){
      if(!ValidProgram())throw new InvalidOperationException("任务数据无效，请重新生成");
      if(SavedBody==null)return TerminalJob.Start(Origin,Command,DirectoryPath,capture,values);
      // For explicitly saved files, never replay an edited .ps1 as if it were
      // the command the user previewed. Keep the normal PowerShell file policy.
      string file=Command.Substring(SavedPrefix.Length,Command.Length-SavedPrefix.Length-1);
      if(folder==null||!string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)),Path.Combine(Path.GetFullPath(folder),"TerminalScripts"),StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("原脚本路径已变化，请重新生成");
      using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
      using(var reader=new StreamReader(input,new UTF8Encoding(true,true))){
        if(input.Length>3L*TerminalCommand.Limit+3||reader.ReadToEnd()!=SavedBody)
          throw new InvalidOperationException("原脚本内容已变化，请重新检查后生成");
        return TerminalJob.StartSaved(file,DirectoryPath,SavedBody,capture,values);
      }
    }
  }

  internal sealed partial class EffectHub {
    internal ScriptPanel PanelFor(EffectState state)=>state?.Script==true?
      tasks.FirstOrDefault(item=>item.State==state)?.Job?.Panel:null;
    readonly string programFolder;
    readonly DispatcherTimer jobs=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
    internal EffectState[] EffectSnapshot()=>tasks.Where(t=>!t.State.Script).Select(t=>t.State).ToArray();
    internal string RecordPrograms(EffectRecord[] rows)=>library.AddBatch(rows);
    internal string LaunchReceipt(EffectRecord original,string directory)=>LaunchReceipt(original,directory,null);
    string LaunchReceipt(EffectRecord original,string directory,DesktopRunStatus receipt){
      // Forget/clear/expiry invalidates unused launchers, even though a
      // previously started task continues to own its process tree.
      var row=library.Current(original);
      if(row==null||!row.Script||!row.Same(original))return Missing;
      return RunProgram(row,directory,receipt);
    }
    string RunProgram(EffectRecord row,string directory,DesktopRunStatus receipt=null,double[] values=null){
      if(closed||!row.Script)return Missing;
      var spec=row.Copy();
      spec.FavoriteName=null; // Resolve the latest title in the UI, not in the process snapshot.
      spec.DirectoryPath=directory??EffectRecord.DefaultDirectory;
      TerminalJob job;
      try{job=spec.Launch(programFolder,receipt!=null,values);}
      catch(InvalidOperationException ex){return ex.Message;}
      catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||
          ex is NotSupportedException||ex is System.Security.SecurityException){
        return "原脚本或目录不可用，请检查路径和文件权限";
      }
      spec.Executed=true;
      var state=new EffectState{Id="s"+Guid.NewGuid().ToString("N").Substring(0,12),Kind="script",
        Program=spec,Origin=spec.Origin,Started=DateTime.Now};
      if(receipt!=null)receipt.TaskId=state.Id;
      tasks.Add(new Active{State=state,Job=job,DesktopRunId=receipt?.Id});
      library.Executed(row.Id,null,spec.DirectoryPath);
      Refresh();
      return null;
    }
    void CheckJobs(){
      bool changed=false;
      foreach(var t in tasks){
        if(t.Job==null||t.Job.Running||!t.Job.OutputComplete)continue;
        int? code=t.Job.ExitCode;
        var result=FinishDesktop(t,false);
        t.Job.Dispose();t.Job=null;
        t.State=t.State.Next();
        t.State.PlaybackStatus=code==0?(string.IsNullOrWhiteSpace(result?.Stderr)?"已完成":"有错误输出"):
          code.HasValue?"退出码 "+code:"已结束";
        changed=true;
      }
      if(changed)Refresh();
    }
#if CHECK
    internal int JobPid(string id)=>tasks.Single(t=>t.State.Id==id).Job?.ProcessId??0;
#endif
  }
}
