using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    // A user grant belongs to the installation. Tasks, contact bindings,
    // snapshots, linked threads and dialogue files still belong to a recipient.
    internal const string WorkspaceFile="project-grants-v1.dat";
    string GrantPath=>Path.Combine(root,WorkspaceFile);
    static readonly byte[] GrantScope=Encoding.UTF8.GetBytes("EEVEE.ProjectGrants.v1");
    string grantJson;
    long grantStamp;
    sealed class Grants {
      public bool Access=true,AllApps=true;
      public string[] Apps=WorkApps,Excluded=Array.Empty<string>();
      public List<Source> Projects=new List<Source>();
    }
    sealed class Source {
      public string Id,Title;
      public bool Enabled;
      public List<ProjectLink> Files;
      internal static Source From(Entry p)=>new Source{Id=p.Id,Title=p.Title,Enabled=p.AvailableForCommands,Files=p.Files};
    }
    static string EncodeGrants(State data)=>StoreJson().Serialize(new Grants{
      Access=data.ProjectAccess,AllApps=data.ProjectAllApps,Apps=data.Apps,Excluded=data.Excluded,
      Projects=data.Projects.Select(Source.From).ToList()});
    static void ApplyGrants(State data,Grants grants){
      if(grants.Projects.Count>MaxTopics||!grants.Apps.All(ValidApp)||!grants.Excluded.All(ValidApp))throw new InvalidDataException();
      var ids=new HashSet<string>(data.Items.Select(t=>t.Id));
      var projects=new List<Entry>();
      foreach(var p in grants.Projects){
        if(!Guid.TryParseExact(p.Id,"N",out _)||!ids.Add(p.Id)||!Safe(p.Title,32)||p.Files.Count>MaxLinks||
          p.Files.Any(f=>string.IsNullOrEmpty(f.Path)||f.Path.Length>255))throw new InvalidDataException();
        var row=new Entry{Id=p.Id,Title=p.Title,Summary="",AvailableForCommands=p.Enabled,Files=p.Files};
        var old=data.Projects.Find(t=>t.Id==row.Id);
        if(old!=null&&row.Files.Count!=0)row.GitNames=old.GitNames;
        projects.Add(row);
      }
      // Unlink private tasks when a different model removed the shared project.
      var removed=data.Projects.Select(p=>p.Id).Except(projects.Select(p=>p.Id)).ToArray();
      foreach(var id in removed)foreach(var task in data.Items){
        if(task.LegacyProjectId==id)task.LegacyProjectId=null;
        task.CommandProjects=Without(task.CommandProjects,id);
        task.SuggestedProjects=Without(task.SuggestedProjects,id);
        task.IgnoredProjects=Without(task.IgnoredProjects,id);
        ForgetMaterialPair(data,task,id);
      }
      data.Projects=projects;data.Apps=grants.Apps;data.Excluded=grants.Excluded;
      data.ProjectAccess=grants.Access;data.ProjectAllApps=grants.AllApps;
      PruneAutoReads(data);PruneCodexLinks(data);
    }
    IEnumerable<string> LegacyStores(){
      yield return Path.Combine(root,FileName);
      var sources=Path.Combine(root,"providers");
      if(!Directory.Exists(sources)||(File.GetAttributes(sources)&FileAttributes.ReparsePoint)!=0)yield break;
      foreach(var dir in Directory.EnumerateDirectories(sources).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){
        if(!Regex.IsMatch(Path.GetFileName(dir),@"^(?:unconfigured|(?:scope|[0-9]+)-[0-9A-Fa-f]{32})$")||
          (File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)continue;
        yield return Path.Combine(dir,FileName);
      }
    }
    Grants MigrateGrants(){
      var merged=new Grants();
      var titles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      bool found=false;
      foreach(string file in LegacyStores()){
        if(!File.Exists(file)||(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)continue;
        var old=file==path?state:ReadPrivateState(file,out _);
        // Never resurrect an older account's grants if the authority file was lost.
        if(old.SharedProjects)throw new InvalidDataException();
        merged.Access&=old.ProjectAccess;
        merged.AllApps&=old.ProjectAllApps;
        merged.Apps=found?merged.Apps.Intersect(old.Apps).ToArray():old.Apps;
        merged.Excluded=merged.Excluded.Union(old.Excluded).ToArray();
        found=true;
        foreach(var p in old.Projects){
          bool SameLink(ProjectLink f,ProjectLink g)=>g.Folder==f.Folder&&string.Equals(g.Path,f.Path,StringComparison.OrdinalIgnoreCase);
          // A project with a private task or binding must keep its stable ID.
          bool simple=p.Files.Count>0&&p.GitNames.Count==0&&!old.Items.Any(t=>
            t.LegacyProjectId==p.Id||Prefers(t,p.Id)||t.IgnoredProjects.Contains(p.Id));
          var duplicate=merged.Projects.Find(q=>q.Id==p.Id||simple&&q.Files.Count==p.Files.Count&&
            string.Equals(q.Title,p.Title,StringComparison.OrdinalIgnoreCase)&&q.Files.All(f=>p.Files.Any(g=>SameLink(f,g))));
          if(duplicate!=null){
            duplicate.Enabled&=p.AvailableForCommands;
            duplicate.Files=duplicate.Files.Where(f=>p.Files.Any(g=>SameLink(f,g))).ToList();
            continue;
          }
          var item=Source.From(p);
          for(int n=2;!titles.Add(item.Title);n++)item.Title=ShortText(p.Title,27)+" ("+n+")";
          merged.Projects.Add(item);
        }
      }
      return found?merged:null;
    }
    void WithWorkspaceLock(Action action){
      using(var gate=new Mutex(false,@"Local\EEVEE_ProjectGrants_v1")){
        try{if(!gate.WaitOne(4000))throw new IOException();}
        catch(AbandonedMutexException){}
        try{action();}finally{gate.ReleaseMutex();}
      }
    }
    string ReadGrants(){
      var info=new FileInfo(GrantPath);
      if(info.Length>2097152||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
      var bytes=ProtectedData.Unprotect(File.ReadAllBytes(info.FullName),GrantScope,DataProtectionScope.CurrentUser);
      return Encoding.UTF8.GetString(bytes);
    }
    void WriteGrants(string json){
      var temp=GrantPath+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        var bytes=Encoding.UTF8.GetBytes(json);
        if(bytes.Length>StoreBytes)throw new InvalidDataException();
        File.WriteAllBytes(temp,ProtectedData.Protect(bytes,GrantScope,DataProtectionScope.CurrentUser));
        if(File.GetLastWriteTimeUtc(temp).Ticks<=grantStamp)
          File.SetLastWriteTimeUtc(temp,new DateTime(grantStamp+TimeSpan.TicksPerMillisecond,DateTimeKind.Utc));
        SettingsFiles.Publish(temp,GrantPath);
      }finally{try{File.Delete(temp);}catch{}}
    }
    long GrantStamp()=>File.Exists(GrantPath)?File.GetLastWriteTimeUtc(GrantPath).Ticks:0;
    void OpenWorkspace(){
      WithWorkspaceLock(()=>{
        if(!File.Exists(GrantPath)){
          var merged=MigrateGrants();
          if(merged==null){grantJson=null;grantStamp=0;return;}
          ApplyGrants(state,merged);
          grantJson=EncodeGrants(state);
          WriteGrants(grantJson);
        }else{
          grantJson=ReadGrants();
          ApplyGrants(state,StoreJson().Deserialize<Grants>(grantJson));
        }
        grantStamp=GrantStamp();
      });
    }
    bool WorkspaceCurrent(){
      if(closed||unreadable)return false;
      try{
        if(GrantStamp()==grantStamp)return true;
        WithWorkspaceLock(()=>{
          var json=ReadGrants();
          ApplyGrants(state,StoreJson().Deserialize<Grants>(json));
          grantJson=json;grantStamp=GrantStamp();
          ProjectIndex.Invalidate(root,false);
          project=null;catalogId=null;revision++;comparisons.Clear();
        });
        return true;
      }catch{return false;}
    }
    void CommitWithWorkspace(State next,string temp){
      var json=EncodeGrants(next);
      if(json==grantJson){
        SettingsFiles.Publish(temp,path);
        return;
      }
      WithWorkspaceLock(()=>{
        if((File.Exists(GrantPath)?ReadGrants():null)!=grantJson)throw new IOException();
        string backup=path+"."+Guid.NewGuid().ToString("N")+".bak";
        bool previous=File.Exists(path);
        if(previous)SettingsFiles.Retry(()=>File.Replace(temp,path,backup));
        else File.Move(temp,path);
        try{WriteGrants(json);}
        catch{
          if(previous)ReplaceTaskFile(backup,path);else File.Delete(path);
          throw;
        }
        if(previous)try{File.Delete(backup);}catch{}
        grantJson=json;grantStamp=GrantStamp();
      });
      ProjectIndex.Invalidate(root);
    }
  }
}
