using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    // A brief is a disposable, encrypted derivative. Its delivery can never
    // rewrite the task index or roll back a more recent capture.
    const int MaxBriefBytes=128*1024;
    readonly HashSet<string> pendingBriefDeletes=new HashSet<string>();
    long lastCapture;
    byte[] indexVersion;
    static byte[] IndexVersion(byte[] bytes){
      using(var hash=SHA256.Create())return hash.ComputeHash(bytes);
    }
    static bool HasSnapshot(Entry row,string project)=>row.Materials.Any(m=>
      m.ProjectId==project&&m.Website&&m.Captured>0);
    static bool CanBrief(State data,Entry row,string project)=>row!=null&&!row.Archived&&
      data.ProjectAccess&&data.Projects.Any(p=>p.Id==project&&p.AvailableForCommands)&&HasSnapshot(row,project);
    internal bool BriefAllowed(string project,string task){
      lock(sync){
        if(!WorkspaceCurrent())return false;
        bool Granted(State data){
          var row=LinkedTask(data,project,task);
          return CanBrief(data,row,project)&&row.AutoBriefProjects.Contains(project);
        }
        if(!Granted(state))return false;
        try{
          using(var index=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            var latest=CommittedIndex(index);
            return latest==state||Granted(latest);
          }
        }catch{return false;}
      }
    }
    internal bool SetBriefAllowed(string project,string task,bool allow){
      lock(sync){
        if(!WorkspaceCurrent())return false;
        var row=LinkedTask(state,project,task);
        if(row==null||allow&&(!ContextAllowed||!CanBrief(state,row,project)))return false;
        // A separate instance used to backfill a summary cannot silently
        // overwrite edits or permissions saved by the running application.
        try{
          if(new FileInfo(path).Length>2097152||!IndexVersion(File.ReadAllBytes(path)).SequenceEqual(indexVersion))return false;
        }catch{return false;}
        if(row.AutoBriefProjects.Contains(project)==allow)return true;
        var next=Clone(state);
        next.Items.Find(t=>t.Id==task).AutoBriefProjects=allow?
          With(row.AutoBriefProjects,project):Without(row.AutoBriefProjects,project);
        if(!Save(next,preserveState:true))return false;
      }
      Changed?.Invoke();
      return true;
    }
    static bool MatchesBrief(State data,string project,string task,string site,long captured,bool generating){
      if(captured<=0||!ValidPictureId(site))return false;
      var row=LinkedTask(data,project,task);
      return row!=null&&(!generating||CanBrief(data,row,project))&&
        row.Materials.Any(m=>m.ProjectId==project&&m.Id==site&&m.Website&&m.Captured==captured);
    }
    // Normally the in-memory index is authoritative. A second instance may
    // still hold the previous copy after a recapture or revocation, however.
    State CommittedIndex(FileStream index){
      if(index.Length<1||index.Length>2097152)throw new InvalidDataException();
      byte[] disk;
      using(var reader=new BinaryReader(index,Encoding.UTF8,true))disk=reader.ReadBytes((int)index.Length);
      if(IndexVersion(disk).SequenceEqual(indexVersion))return state;
      var raw=ProtectedData.Unprotect(disk,null,DataProtectionScope.CurrentUser);
      var latest=StoreJson().Deserialize<State>(Encoding.UTF8.GetString(raw));
      if(grantJson!=null)ApplyGrants(latest,StoreJson().Deserialize<Grants>(grantJson));
      return latest;
    }
    bool CurrentCapture(string project,string task,string site,long captured,bool generating){
      if(!WorkspaceCurrent()||!MatchesBrief(state,project,task,site,captured,generating))return false;
      try{
        using(var index=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
          var latest=CommittedIndex(index);
          return latest==state||MatchesBrief(latest,project,task,site,captured,generating);
        }
      }catch{return false;}
    }
    internal bool BriefCurrent(string project,string task,string site,long captured){
      lock(sync)return CurrentCapture(project,task,site,captured,true);
    }
    internal bool HasBrief(string site,long captured)=>ValidPictureId(site)&&captured>0&&File.Exists(BriefFile(site,captured));
    string BriefFile(string site,long captured){
      if(!ValidPictureId(site)||captured<=0)throw new InvalidDataException();
      return Path.Combine(Path.GetDirectoryName(path),"task-brief-"+site+"-"+captured.ToString("x16",CultureInfo.InvariantCulture)+".dat");
    }
    static byte[] BriefScope(string project,string task,string site,long captured)=>
      Encoding.UTF8.GetBytes("EEVEE.TaskBrief.v1/"+project+"/"+task+"/"+site+"/"+captured.ToString(CultureInfo.InvariantCulture));
    long NextCapture(TaskMaterial material){
      // DateTime.UtcNow can repeat, notably on rapid clear/re-save cycles.
      lastCapture=Math.Max(lastCapture,Math.Max(material.Captured,DateTime.UtcNow.Ticks-1));
      do{
        if(lastCapture>=DateTime.MaxValue.Ticks)throw new InvalidDataException();
        lastCapture++;
      }while(File.Exists(BriefFile(material.Id,lastCapture)));
      return lastCapture;
    }
    IEnumerable<string> BriefFiles(State data)=>data.Items.SelectMany(t=>t.Materials)
      .Where(m=>m.Website&&m.Captured>0).Select(m=>BriefFile(m.Id,m.Captured));
    void DeleteBriefs(string[] obsolete){
      // Only remove files derived from the last committed index. If a viewer
      // holds a file open, retry on the next successful save or on disposal.
      foreach(var file in obsolete.Concat(pendingBriefDeletes.ToArray())){
        try{File.Delete(file);pendingBriefDeletes.Remove(file);}
        catch{pendingBriefDeletes.Add(file);}
      }
    }
    internal TaskBrief ReadBrief(string project,string task,string site,long captured){
      lock(sync){
        if(!ValidPictureId(site)||captured<=0)return null;
        try{
          var file=BriefFile(site,captured);
          if(!File.Exists(file)||!CurrentCapture(project,task,site,captured,false)||
            (File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return null;
          using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
          using(var reader=new BinaryReader(stream)){
            if(stream.Length<1||stream.Length>MaxBriefBytes)return null;
            byte[] raw=ProtectedData.Unprotect(reader.ReadBytes((int)stream.Length),
              BriefScope(project,task,site,captured),DataProtectionScope.CurrentUser);
            var brief=Json().Deserialize<TaskBrief>(Encoding.UTF8.GetString(raw));
            return brief!=null&&brief.Valid()?brief:null;
          }
        }catch{return null;}
      }
    }
    internal bool SaveBrief(string project,string task,string site,long captured,TaskBrief brief,Func<bool> current=null){
      lock(sync){
        if(!WorkspaceCurrent()||!MatchesBrief(state,project,task,site,captured,true)||brief==null)return false;
        string file=BriefFile(site,captured);
        // Stay on the same volume for atomic replacement, without duplicating
        // the capture ID in a temporary path under a provider directory.
        string tmp=Path.Combine(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".tmp");
        try{
          if(!brief.Valid()||current!=null&&!current())return false;
          byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json().Serialize(brief)),
            BriefScope(project,task,site,captured),DataProtectionScope.CurrentUser);
          if(bytes.Length>MaxBriefBytes)return false;
          using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            output.Write(bytes,0,bytes.Length);
            output.Flush(true);
          }
          // Validate against the actual committed snapshot even when this is
          // a second process. Hold the index read lock only for final publish.
          using(var index=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(!WorkspaceCurrent()||!MatchesBrief(CommittedIndex(index),project,task,site,captured,true))return false;
            if(current!=null&&!current())return false;
            if(File.Exists(file)){
              if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return false;
              ReplaceTaskFile(tmp,file);
            }else File.Move(tmp,file);
          }
          return true;
        }catch{return false;}
        finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
      }
    }
  }
}
