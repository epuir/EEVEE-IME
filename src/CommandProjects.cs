using System;
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    string catalogId;
    // Explicit project queries have a shared grant, independent of private model context.
    bool ProjectApp(string app)=>ProjectReady&&state.ProjectAccess&&ValidApp(app)&&
      !state.Excluded.Contains(app)&&(state.ProjectAllApps||state.Apps.Contains(app));
    // A query grant alone must not expose other apps' conversations. Include
    // the caller for follow-ups, retaining cross-app sharing only for the list.
    string[] ProjectHistoryApps(string app)=>ContextAllowed&&state.Apps.Contains(app)
      ?state.Apps.Where(ProjectApp).ToArray():new[]{app};
    bool CanQuery(string id,string app)=>ProjectApp(app)&&state.Projects.Any(p=>p.Id==id&&p.AvailableForCommands&&p.Files.Count>0);
    internal string ProjectUnavailable(string app){
      lock(sync){
        if(!ModelReady)return "请在「AI 能力」中配置当前模型";
        if(!WorkspaceCurrent())return "本机项目授权已变化或无法读取，请重新打开工作空间";
        if(!state.ProjectAccess)return "请在工作空间开启「项目查询」";
        if(!ValidApp(app))return "无法识别当前软件，请在原窗口重新打开指令";
        if(state.Excluded.Contains(app))return AppScope.Name(app)+" 已排除，未获项目权限，请检查工作空间的「使用权限」";
        if(!ProjectApp(app))return AppScope.Name(app)+" 未获项目权限，请在工作空间的「使用权限」中允许此软件";
        if(!state.Projects.Any(p=>p.AvailableForCommands&&p.Files.Any()))return "请在工作空间的项目资料库添加文件或文件夹并允许查询";
        return "项目权限已变化，请重新打开指令";
      }
    }
    TaskHint HistoryScope(TaskHint hint,Entry row,string app){
      // Pre-upgrade project turns remain on the originating task only.
      hint.LegacyHistory=row.LegacyProjectId!=null&&state.Pinned&&state.Active==row.Id&&
        row.CommandProjects.Contains(row.LegacyProjectId)&&CanQuery(row.LegacyProjectId,app);
      return hint;
    }
    TaskHint TypingProject(TaskHint task,string app){
      if(task==null||!state.Pinned||state.Active!=task.Id||!state.Apps.Contains(app)||!ProjectApp(app))return task;
      var entry=Active();
      if(entry==null||entry.CommandProjects.Length!=1)return task;
      var id=entry.CommandProjects[0];
      if(!CanQuery(id,app))return task;
      var p=state.Projects.Find(t=>t.Id==id);
      if(project==null||catalogId!=id){catalogId=id;project=new ProjectContext(p.Files,root);}
      bool Current(){lock(sync)return CanQuery(id,app)&&task.Current();}
      return new TaskHint(task.Title,task.Summary,Current,project,task.Id,task.Apps,task.ShareSelections){
        Related=task.Related,Work=task.Work};
    }
    TaskHint ProjectHint(Entry row,string app,bool preferred=false){
      if(row==null||!CanQuery(row.Id,app))return null;
      long generation=revision;
      bool Current(){lock(sync)return CanQuery(row.Id,app)&&generation==revision;}
      return new TaskHint(row.Title,"",Current,new ProjectContext(row.Files,root),row.Id,
        ProjectHistoryApps(app)){ProjectPreferred=preferred,SharedProjectGrant=true};
    }
    internal TaskHint[] ProjectsForCommand(string app){
      lock(sync){
        if(!ProjectApp(app))return Array.Empty<TaskHint>();
        var task=Allowed(app)?(TopicMode?DefaultTopic(app):Active()):null;
        return state.Projects.Where(p=>p.AvailableForCommands&&p.Files.Count>0)
          .Select(p=>ProjectHint(p,app,Prefers(task,p.Id))).OrderByDescending(p=>p.ProjectPreferred).ToArray();
      }
    }
    static bool Prefers(Entry row,string id)=>row!=null&&(row.CommandProjects.Contains(id)||row.SuggestedProjects.Contains(id));
    internal void PreferFor(TaskHint matched,TaskHint[] options){
      lock(sync){
        if(matched==null||!matched.Current())return;
        var row=state.Items.Find(t=>t.Id==matched.Id);
        if(row!=null)foreach(var p in options)p.ProjectPreferred=p.MaterialTask!=null?p.MaterialTask==row.Id:Prefers(row,p.Id);
      }
    }

    // A comparison has its own volatile conversation. Never persist mixed
    // evidence in a task or in either project's history.
    readonly Dictionary<string,string[]> comparisons=new Dictionary<string,string[]>();
    TaskHint ComparisonHint(string app,string id,string[] ids){
      bool linked=id.StartsWith("compare-codex-",StringComparison.Ordinal);
      bool LinkAllowed()=>!linked||Allowed(app)&&state.Apps.Contains(app)&&id.EndsWith("_"+app,StringComparison.Ordinal);
      bool Permitted(string p)=>CanQuery(p,app)||CurrentMaterials(app,p);
      if(!LinkAllowed()||ids.Any(p=>!Permitted(p)))return null;
      bool Current(){lock(sync)return comparisons.ContainsKey(id)&&LinkAllowed()&&ids.All(Permitted);}
      var title=linked?"关联对话 · 临时":ids.Any(IsMaterialId)?"子任务资料 · 临时":ids.Length>1?"项目对比":state.Projects.Find(p=>p.Id==ids[0]).Title+" · 临时";
      return new TaskHint(title,"",Current,null,id,linked?new[]{app}:ProjectHistoryApps(app)){Comparison=ids};
    }
    // A response derived from linked text must not populate either the
    // project's shared history or the same task under a different project.
    internal TaskHint LinkedResult(string app,TaskHint[] used){
      lock(sync){
        if(comparisons.Count>=32)comparisons.Remove(comparisons.Keys.First());
        string key="compare-codex-"+Guid.NewGuid().ToString("N")+"_"+app;
        var ids=used.Select(p=>p.Id).Distinct().ToArray();
        comparisons[key]=ids;
        return ComparisonHint(app,key,ids)??throw new InvalidOperationException(ModelFailure.Changed);
      }
    }
    internal TaskHint ProjectResult(string app,TaskHint before,TaskHint[] used){
      lock(sync){
        if(used.Any(p=>!p.Current()))throw new InvalidOperationException(ModelFailure.Changed);
        // With task memory paused a single project also gets a volatile,
        // permission-checked thread. Never leak it into an ordinary field log.
        if(Allowed(app)&&before?.Comparison==null&&used.Length==1&&used[0].MaterialTask==null)return used[0];
        var ids=(before?.Comparison??Array.Empty<string>()).Concat(used.Select(p=>p.Id)).Distinct().ToArray();
        if(before?.Comparison!=null&&before.Comparison.SequenceEqual(ids))return before;
        if(comparisons.Count>=32)comparisons.Remove(comparisons.Keys.First());
        string key="compare-"+Guid.NewGuid().ToString("N");
        comparisons[key]=ids;
        return ComparisonHint(app,key,ids);
      }
    }
  }
}
