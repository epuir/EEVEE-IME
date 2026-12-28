using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EeveeIme {
  // The owning task provides the other half of the (project, task) key.
  // Bookmarks are metadata only. A snapshot requires a separate explicit save.
  internal sealed class TaskMaterial {
    internal const int MaxSnapshot=20000,MaxPictures=8;
    public string Id,ProjectId,Path,Label,Snapshot="";
    public string[] Pictures=Array.Empty<string>();
    public bool Folder,Website;
    public long Captured;
  }

  internal sealed partial class TaskBook {
    static Entry LinkedTask(State s,string projectId,string taskId){
      if(!s.Projects.Any(p=>p.Id==projectId))return null;
      var task=s.Items.Find(t=>t.Id==taskId);
      return Prefers(task,projectId)&&!task.IgnoredProjects.Contains(projectId)?task:null;
    }
    internal static bool ReadableMaterials(Entry task,string projectId)=>
      task.Materials.Any(m=>m.ProjectId==projectId&&(!m.Website||m.Captured>0));
    // A bare bookmark cannot carry an old grant into a newly saved snapshot.
    // Unlink, delete and clear all pass through the same atomic library update.
    static void PruneAutoReads(State s){
      foreach(var task in s.Items){
        if(task.AutoReadProjects==null)task.AutoReadProjects=Array.Empty<string>();
        if(task.AutoReadProjects.Length!=0)
          task.AutoReadProjects=task.AutoReadProjects.Distinct()
            .Where(id=>LinkedTask(s,id,task.Id)==task&&ReadableMaterials(task,id)).ToArray();
        if(task.AutoBriefProjects==null)task.AutoBriefProjects=Array.Empty<string>();
        if(task.AutoBriefProjects.Length!=0)
          task.AutoBriefProjects=task.AutoBriefProjects.Distinct()
            .Where(id=>LinkedTask(s,id,task.Id)==task&&HasSnapshot(task,id)).ToArray();
      }
    }
    bool MayGrantRead(Entry task,string projectId)=>ContextAllowed&&task!=null&&!task.Archived&&state.ProjectAccess&&
      state.Projects.Any(p=>p.Id==projectId&&p.AvailableForCommands)&&ReadableMaterials(task,projectId);
    internal bool AutoReadAllowed(string projectId,string taskId){
      lock(sync){
        if(unreadable||closed)return false;
        var task=LinkedTask(state,projectId,taskId);
        return MayGrantRead(task,projectId)&&task.AutoReadProjects.Contains(projectId);
      }
    }
    internal bool SetAutoRead(string projectId,string taskId,bool allow,Func<bool> current=null){
      lock(sync){
        if(unreadable||closed||current!=null&&!current())return false;
        var task=LinkedTask(state,projectId,taskId);
        if(task==null||allow&&!MayGrantRead(task,projectId))return false;
        if(task.AutoReadProjects.Contains(projectId)==allow)return true;
        if(allow){
          // Granting must not invalidate the very command awaiting this confirmation.
          var next=Clone(state);
          next.Items.Find(t=>t.Id==taskId).AutoReadProjects=With(task.AutoReadProjects,projectId);
          if(!Save(next,preserveState:true))return false;
        }else{
          // Revoke outstanding reads and invalidate temporary material conversations.
          if(!ChangeLibrary(s=>s.Items.Find(t=>t.Id==taskId).AutoReadProjects=Without(task.AutoReadProjects,projectId),true))
            return false;
        }
      }
      Changed?.Invoke();
      return true;
    }
    static void ForgetMaterialPair(State s,Entry task,string projectId){
      task.Materials.RemoveAll(m=>m.ProjectId==projectId);
      if(s.Active==task.Id&&s.PinnedProject==projectId)s.PinnedProject=null;
    }
    internal bool OpenProjectTask(string projectId,string taskId){
      lock(sync){
        if(unreadable||closed||LinkedTask(state,projectId,taskId)==null)return false;
        return Change(s=>{
          s.Pinned=true;s.PinnedProject=projectId;s.Active=taskId;s.Latest=null;
          s.Items.Find(t=>t.Id==taskId).Archived=false;
        });
      }
    }
    static bool FitsMaterials(State s){
      // Bound the serialized size including escaping and URL/path metadata.
      // This preserves capacity for summaries even with many large snapshots.
      var data=s.Items.SelectMany(t=>t.Materials).ToArray();
      // An empty array is new in v3. Leave room for its field on v2 stores
      // already at the limit, but charge all actual picture IDs to the budget.
      return Encoding.UTF8.GetByteCount(StoreJson().Serialize(data))<=1000000+data.Length*",\"Pictures\":[]".Length;
    }
    static bool ValidWebsiteLabel(string label,string url)=>!string.IsNullOrWhiteSpace(label)&&
      (label==new Uri(url).Host||label.Length<=64&&!label.Any(c=>char.IsControl(c)||char.IsSurrogate(c))&&
        !label.Contains("://")&&!DialogueBook.IsSensitive(label)&&!ProjectDocuments.Sensitive(label));
    static bool ValidSnapshot(string text){
      if(text==null||text.Length>TaskMaterial.MaxSnapshot||text.IndexOf('\0')>=0)return false;
      try{new UTF8Encoding(false,true).GetByteCount(text);return true;}
      catch(EncoderFallbackException){return false;}
    }
    static void ValidateMaterials(State s){
      if(s.Projects.Any(p=>p.Materials.Count!=0)||!FitsMaterials(s))throw new InvalidDataException();
      var ids=new HashSet<string>();
      var pictures=new HashSet<string>();
      foreach(var task in s.Items){
        foreach(var group in task.Materials.GroupBy(m=>m?.ProjectId)){
          if(LinkedTask(s,group.Key,task.Id)==null||group.Count()>MaxLinks)throw new InvalidDataException();
          var sites=new HashSet<string>(StringComparer.Ordinal);
          var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
          foreach(var m in group){
            if(!Guid.TryParseExact(m.Id,"N",out _)||!ids.Add(m.Id)||string.IsNullOrEmpty(m.Path))throw new InvalidDataException();
            if(m.Pictures==null||m.Pictures.Length>TaskMaterial.MaxPictures||
               m.Pictures.Length>0&&(!m.Website||s.LibraryVersion<3)||
               m.Pictures.Any(id=>!ValidPictureId(id)||!pictures.Add(id)))throw new InvalidDataException();
            if(m.Website){
              if(m.Folder||TaskWebsite.Normalize(m.Path)!=m.Path||!sites.Add(m.Path)||!ValidWebsiteLabel(m.Label,m.Path)||
                 !ValidSnapshot(m.Snapshot)||m.Captured<0||m.Captured>DateTime.MaxValue.Ticks||
                 (m.Snapshot.Length==0&&m.Pictures.Length==0)!=(m.Captured==0))throw new InvalidDataException();
            }else{
              // A file can temporarily be offline. Recheck Local at read time.
              if(m.Path.Length>255||m.Path.Length<4||m.Path[1]!=':'||m.Path[2]!='\\'||m.Path.IndexOf(':',2)>=0||
                 m.Path!=Path.GetFullPath(m.Path)||!paths.Add(m.Path)||!m.Folder&&!ProjectDocuments.Supported(m.Path)||
                 !string.IsNullOrEmpty(m.Snapshot)||m.Captured!=0)throw new InvalidDataException();
              m.Label=new ProjectLink{Path=m.Path,Folder=m.Folder}.Source;
            }
          }
        }
      }
      if(!s.Pinned||LinkedTask(s,s.PinnedProject,s.Active)?.Archived!=false)s.PinnedProject=null;
    }
    internal bool BindTaskFiles(string projectId,string taskId,string[] paths,bool folder){
      lock(sync){
        var task=LinkedTask(state,projectId,taskId);
        if(unreadable||closed||task==null)return false;
        var current=task.Materials.Where(m=>m.ProjectId==projectId).ToArray();
        var files=current.Where(m=>!m.Website).Select(m=>new ProjectLink{Path=m.Path,Folder=m.Folder}).ToArray();
        var list=AddSources(files,paths,folder);
        if(list==null||current.Length+list.Count-files.Length>MaxLinks)return false;
        if(list.Count==files.Length)return true;
        return ChangeLibrary(s=>{
          var row=s.Items.Find(t=>t.Id==taskId);
          foreach(var link in list.Skip(files.Length))row.Materials.Add(new TaskMaterial{
            Id=Guid.NewGuid().ToString("N"),ProjectId=projectId,Path=link.Path,Label=link.Source,Folder=link.Folder});
        },true);
      }
    }
    internal bool BindTaskWebsite(string projectId,string taskId,string label,string url){
      url=TaskWebsite.Normalize(url?.Trim());
      if(url==null)return false;
      label=string.IsNullOrWhiteSpace(label)?new Uri(url).Host:label.Trim();
      if(!ValidWebsiteLabel(label,url))return false;
      lock(sync){
        var task=LinkedTask(state,projectId,taskId);
        if(unreadable||closed||task==null)return false;
        var current=task.Materials.Where(m=>m.ProjectId==projectId).ToArray();
        if(current.Any(m=>m.Website&&m.Path==url))return true;
        if(current.Length>=MaxLinks)return false;
        return ChangeLibrary(s=>s.Items.Find(t=>t.Id==taskId).Materials.Add(new TaskMaterial{
          Id=Guid.NewGuid().ToString("N"),ProjectId=projectId,Path=url,Label=label,Website=true}),true);
      }
    }
    internal bool RemoveTaskMaterial(string projectId,string taskId,string materialId){
      lock(sync){
        var task=LinkedTask(state,projectId,taskId);
        if(task==null||!task.Materials.Any(m=>m.ProjectId==projectId&&m.Id==materialId))return false;
        return ChangeLibrary(s=>s.Items.Find(t=>t.Id==taskId).Materials.RemoveAll(m=>m.ProjectId==projectId&&m.Id==materialId));
      }
    }
    internal bool SaveTaskSnapshot(string projectId,string taskId,string materialId,string text,byte[][] pictures=null){
      pictures=pictures??Array.Empty<byte[]>();
      if(!ValidSnapshot(text)||pictures.Length>TaskMaterial.MaxPictures||!pictures.All(ValidTaskJpeg))return false;
      lock(sync){
        var task=LinkedTask(state,projectId,taskId);
        if(unreadable||closed||task==null||!task.Materials.Any(m=>m.ProjectId==projectId&&m.Id==materialId&&m.Website))return false;
        // New files have unique names. Until the index commit, the entire
        // previous snapshot is still readable and none of these IDs are live.
        var ids=new string[pictures.Length];
        bool saved=false;
        try{
          for(int i=0;i<ids.Length;i++)ids[i]=WriteTaskPicture(projectId,taskId,materialId,pictures[i]);
          saved=ChangeLibrary(s=>{
            var m=s.Items.Find(t=>t.Id==taskId).Materials.Find(x=>x.ProjectId==projectId&&x.Id==materialId);
            m.Snapshot=text;m.Pictures=ids;
            m.Captured=text.Length==0&&ids.Length==0?0:NextCapture(m);
          },true);
          return saved;
        }catch{
          problem="网页快照未能保存，已保留原有内容。";return false;
        }finally{
          if(!saved)foreach(string id in ids)if(id!=null)DeleteTaskPicture(id);
        }
      }
    }
  }
}
