using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    // Same user-encrypted atomic store, separate lifetimes. Opening an old
    // database never rewrites it. The next successful save commits both lists.
    static void MigrateLibrary(State data){
      if(data.Projects.Count!=0)throw new InvalidDataException();
      var pinned=data.Pinned?data.Items.Find(t=>t.Id==data.Active&&!t.Archived&&t.Files.Count!=0):null;
      var allowed=new HashSet<string>();
      if(pinned!=null){
        allowed.Add(pinned.Id);
        if(data.Topics&&data.CodexSummary)allowed.UnionWith(pinned.CommandProjects);
      }
      bool hadFiles=data.Items.Any(t=>t.Files.Count>0);
      data.ProjectAccess=!hadFiles||data.Enabled&&pinned!=null;
      foreach(var task in data.Items){
        task.CommandProjects=Array.Empty<string>();
        if(task.Files.Count==0)continue;
        // Stable even if the helper exits before any settings are saved.
        string id;
        using(var hash=SHA256.Create())
          id=new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes("EEVEE.Project:"+task.Id)).Take(16).ToArray()).ToString("N");
        data.Projects.Add(new Entry{Id=id,Title=task.Title,Summary="",Files=task.Files,GitNames=task.GitNames,
          AvailableForCommands=!task.Archived&&allowed.Contains(task.Id)});
        task.Files=new List<ProjectLink>();
        task.GitNames=new List<GitBinding>();
        task.LegacyProjectId=id;
        task.CommandProjects=new[]{id};
      }
      data.LibraryVersion=1;
    }
    bool ValidProjectName(string title,string except=null)=>Safe(title,32)&&!DialogueBook.IsSensitive(title)&&
      !title.Any(c=>c=='/'||c=='\\')&&!state.Projects.Any(p=>p.Id!=except&&string.Equals(p.Title,title,StringComparison.OrdinalIgnoreCase));
    static List<ProjectLink> AddSources(IEnumerable<ProjectLink> current,IEnumerable<string> paths,bool directory){
      if(paths==null)return null;
      try{
        var list=current.ToList();
        var add=paths.Select(p=>Path.GetFullPath(p).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(add.Length==0||add.Length>MaxLinks||add.Any(p=>p.Length>255||!ProjectDocuments.Local(p,directory)))return null;
        foreach(string path in add)if(!list.Any(f=>string.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase)))
          list.Add(new ProjectLink{Path=path,Folder=directory});
        return list.Count>MaxLinks?null:list;
      }catch(Exception e)when(e is ArgumentException||e is IOException||e is UnauthorizedAccessException||e is NotSupportedException){return null;}
    }
    internal string CreateProject(string title)=>CreateProject(title,null,false);
    internal string CreateProject(string title,string[] paths,bool folder){
      title=title?.Trim();
      var files=paths==null?new List<ProjectLink>():AddSources(Array.Empty<ProjectLink>(),paths,folder);
      lock(sync){
        if(files==null||unreadable||closed||state.Projects.Count>=MaxTopics||!ValidProjectName(title))return null;
        var id=Guid.NewGuid().ToString("N");
        return ChangeLibrary(s=>s.Projects.Add(new Entry{Id=id,Title=title,Summary="",AvailableForCommands=true,Files=files}))?id:null;
      }
    }
    internal bool RenameProject(string id,string title){
      title=title?.Trim();
      lock(sync)return state.Projects.Any(t=>t.Id==id)&&ValidProjectName(title,id)&&
        ChangeLibrary(s=>s.Projects.Find(t=>t.Id==id).Title=title);
    }
    internal bool EnableProjectAccess(bool enabled)=>ChangeLibrary(s=>s.ProjectAccess=enabled);
    internal bool EnableProjectAllApps(bool enabled)=>ChangeLibrary(s=>s.ProjectAllApps=enabled);
    internal bool EnableProject(string id,bool allow){
      lock(sync)return state.Projects.Any(t=>t.Id==id)&&ChangeLibrary(s=>s.Projects.Find(t=>t.Id==id).AvailableForCommands=allow);
    }
    internal bool Bind(string id,IEnumerable<string> paths,bool directory){
      lock(sync){
        var row=state.Projects.Find(t=>t.Id==id);
        if(row==null||unreadable||closed)return false;
        var list=AddSources(row.Files,paths,directory);
        return list!=null&&ChangeLibrary(s=>s.Projects.Find(t=>t.Id==id).Files=list);
      }
    }
    internal bool DeleteProject(string id)=>RemoveSource(id,null);
    internal bool Unbind(string id,string path)=>path!=null&&RemoveSource(id,path);
    bool RemoveSource(string id,string path){
      string[] legacy;
      DialogueBook log;
      lock(sync){
        var row=state.Projects.Find(t=>t.Id==id);
        if(row==null||path!=null&&!row.Files.Any(f=>f.Path==path))return false;
        legacy=state.Items.Where(t=>t.LegacyProjectId==id).Select(t=>t.Id).ToArray();
        log=Dialogues;
        if(!ChangeLibrary(s=>{
          var entry=s.Projects.Find(t=>t.Id==id);
          if(path==null)s.Projects.Remove(entry);
          else{
            entry.Files.RemoveAll(f=>f.Path==path);
            if(entry.Files.Count==0)entry.GitNames.Clear();
          }
          foreach(var item in s.Items){
            if(item.LegacyProjectId==id)item.LegacyProjectId=null;
            // Removing a project's last shared source must not remove an
            // inferred link on which the user has already bound task data.
            if(path!=null&&(entry.Files.Count!=0||item.Materials.Any(m=>m.ProjectId==id)))continue;
            item.SuggestedProjects=Without(item.SuggestedProjects,id);
            if(path==null||!item.CommandProjects.Contains(id))ForgetMaterialPair(s,item,id);
            if(path!=null)continue;
            item.CommandProjects=Without(item.CommandProjects,id);
            item.IgnoredProjects=Without(item.IgnoredProjects,id);
          }
        }))return false;
      }
      // DialogueBook takes its own lock and validates hints via TaskBook.
      // Never call it while holding the state lock.
      foreach(var key in legacy)log.Unbind(key);
      log.Clear(id);
      return true;
    }
    static string[] Without(string[] ids,string id)=>ids.Where(x=>x!=id).ToArray();
    static string[] With(string[] ids,string id)=>ids.Concat(new[]{id}).Distinct().ToArray();
    internal bool CreateProjectTask(string projectId,string title){
      lock(sync){
        if(!state.Projects.Any(p=>p.Id==projectId))return false;
        var task=NewTask(title);
        if(task==null)return false;
        task.CommandProjects=new[]{projectId};
        // Persist the task and its link together, keeping the current conversation.
        return ChangeLibrary(s=>s.Items.Insert(0,task));
      }
    }
    internal bool SetCommandProject(string taskId,string projectId,bool associate){
      lock(sync){
        if(!state.Items.Any(t=>t.Id==taskId)||!state.Projects.Any(p=>p.Id==projectId))return false;
        return ChangeLibrary(s=>{
          var task=s.Items.Find(t=>t.Id==taskId);
          task.CommandProjects=associate?With(task.CommandProjects,projectId):Without(task.CommandProjects,projectId);
          task.SuggestedProjects=Without(task.SuggestedProjects,projectId);
          task.IgnoredProjects=associate?Without(task.IgnoredProjects,projectId):With(task.IgnoredProjects,projectId);
          if(!associate)ForgetMaterialPair(s,task,projectId);
        });
      }
    }
    // Auto-links affect ordering only. Never make a file available to typing
    // from an inferred association, or populate the classifier with file data.
    internal void LearnProjects(string app,TaskHint match,TaskHint[] used){
      if(match==null||used==null||used.Length==0)return;
      lock(sync){
        if(!Allowed(app)||!ProjectApp(app)||!match.Current()||used.Any(p=>!p.Current()))return;
        var row=state.Items.Find(t=>t.Id==match.Id&&!t.Archived);
        if(row==null)return;
        var ids=used.Select(p=>p.Id).Where(id=>CanQuery(id,app)&&!row.CommandProjects.Contains(id)&&
          !row.SuggestedProjects.Contains(id)&&!row.IgnoredProjects.Contains(id)).ToArray();
        if(ids.Length==0)return;
        var data=Clone(state);
        data.Items.Find(t=>t.Id==match.Id).SuggestedProjects=row.SuggestedProjects.Concat(ids).Distinct().ToArray();
        if(!Save(data))return;
      }
      Changed?.Invoke();
    }
  }
}
