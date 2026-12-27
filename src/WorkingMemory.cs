using System;
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  // Volatile, scoped to the current helper, never serialized into State.
  // All access is under TaskBook.sync. Only committed, classified inputs or
  // successful first-party command turns can produce these rows.
  internal sealed partial class TaskBook {
    internal sealed class WorkItem {
      internal string Id,App,Text,Kind;
      internal DateTime Time;
      internal string TaskId,Batch,Focus;
      internal WorkItem Copy()=>(WorkItem)MemberwiseClone();
    }
    internal sealed class WorkView {
      internal bool Enabled,Available,Cloud;
      internal string Id,Title="",Summary="",Preference="",Focus="",App="";
      internal string[] Projects=Array.Empty<string>();
      internal Entry[] Tasks=Array.Empty<Entry>();
      internal WorkItem[] Items=Array.Empty<WorkItem>();
    }
    readonly List<WorkItem> work=new List<WorkItem>();
    long workVersion=1;
#if CHECK
    internal Func<DateTime> TestWorkClock;
#endif
    DateTime WorkNow(){
#if CHECK
      if(TestWorkClock!=null)return TestWorkClock();
#endif
      return DateTime.UtcNow;
    }
    internal long WorkTicket(){
      lock(sync)return !closed&&state.Enabled&&!state.WorkPaused?workVersion:0;
    }
    // A focus note can describe several apps. If any of its source rows
    // disappears, the note can no longer be shared by the surviving rows.
    void PruneWork(Predicate<WorkItem> remove){
      HashSet<string> batches=null;
      work.RemoveAll(item=>{
        if(!remove(item))return false;
        if(item.Focus.Length>0){
          if(batches==null)batches=new HashSet<string>();
          batches.Add(item.Batch);
        }
        return true;
      });
      if(batches!=null)foreach(var item in work)if(batches.Contains(item.Batch))item.Focus="";
    }
    internal void ExpireWork(){
      lock(sync){
        if(work.Count==0)return;
        if(closed||!state.Enabled){work.Clear();return;}
        DateTime now=WorkNow();
        PruneWork(x=>x.Time>now||now-x.Time>=TimeSpan.FromMinutes(30));
      }
    }
    // Never carry old material into a different project under a reused task.
    void ReconcileWork(State before){
      if(closed||!state.Enabled){work.Clear();return;}
      var stale=new HashSet<string>();
      foreach(var row in before.Items){
        var current=state.Items.Find(x=>x.Id==row.Id);
        if(current==null||current.Archived||!current.CommandProjects.SequenceEqual(row.CommandProjects))
          stale.Add(row.Id);
      }
      PruneWork(w=>stale.Contains(w.TaskId)||!Allowed(w.App)||
        !state.Apps.Contains(w.App)&&state.Items.Any(x=>x.Id==w.TaskId&&x.CommandProjects.Length>0));
    }
    static string CleanWork(string text){
      if(string.IsNullOrWhiteSpace(text)||text.Length>720||text.IndexOfAny(new[]{'\n','\r','\t'})>=0)return null;
      string value=CommandText(text);
      return value!=null&&value.Length<=120?value:null;
    }
    void AddWork(string id,string app,string text,string kind,DateTime time,string focus,string batch,long ticket){
      if(ticket==0||ticket!=workVersion||state.WorkPaused||!Allowed(app)||string.IsNullOrEmpty(id))return;
      var row=state.Items.Find(x=>x.Id==id);
      if(row==null||row.Archived||row.CommandProjects.Length>0&&!state.Apps.Contains(app))return;
      var value=CleanWork(text);
      var now=WorkNow();
      if(value==null||time>now||now-time>=TimeSpan.FromMinutes(30))return;
      ExpireWork();
      var last=work.LastOrDefault(w=>w.TaskId==id);
      if(last!=null&&last.App==app&&last.Text==value&&last.Kind==kind&&Math.Abs((time-last.Time).TotalSeconds)<15)return;
      // Several commits can share the same Windows clock tick. Preserve
      // their input order even if an older batch finishes asynchronously.
      int slot=work.FindLastIndex(x=>x.Time<=time)+1;
      work.Insert(slot,new WorkItem{Id=Guid.NewGuid().ToString("N"),App=app,TaskId=id,Text=value,Kind=kind,Time=time,
        Focus=focus??"",Batch=batch});
      if(work.Count(w=>w.TaskId==id)>24){
        var oldest=work.First(w=>w.TaskId==id);
        PruneWork(w=>w==oldest);
      }
      if(work.Count>128){
        var oldest=work[0];
        PruneWork(w=>w==oldest);
      }
    }
    // The task classifier has already chosen a task for each item. Never
    // expose the pending batch before this decision, even for pinned tasks.
    void RememberWork(Entry row,IEnumerable<Fragment> fragments,string focus){
      if(state.WorkPaused||closed)return;
      var items=fragments.Where(f=>!f.Command).ToArray();
      if(items.Length==0)return;
      var batch=Guid.NewGuid().ToString("N");
      var note=CleanWork(focus);
      if(note==null)note=CleanWork(row.Summary);
      if(note!=null&&items.Any(f=>note.Contains(f.Text)&&f.Text.Length>=6))note=null;
      foreach(var f in items)
        AddWork(row.Id,f.App,f.Text,"确认上屏",f.Time,ShortText(note,64),batch,f.WorkTicket);
      if(work.Count(w=>w.Batch==batch)!=items.Length)
        foreach(var w in work)if(w.Batch==batch)w.Focus="";
    }
    internal void RememberWorkCommand(TaskHint task,string app,string prompt,long ticket){
      if(task==null||ticket==0)return;
      lock(sync){
        if(!task.Current()||ticket!=workVersion)return;
        AddWork(task.Id,app,prompt,"AI 指令",WorkNow(),"",Guid.NewGuid().ToString("N"),ticket);
      }
    }
    // No I/O or model invocation on the spelling path. Attach reads just a
    // small set of already produced summaries. Literal items require a command.
    TaskHint WithWork(TaskHint hint){
      if(!state.WorkPaused&&hint!=null&&hint.Id!=null){
        long version=workVersion;
        hint.Work=(full)=>WorkContext(hint,version,full);
      }
      return hint;
    }
    string WorkContext(TaskHint hint,long version,bool full){
      lock(sync){
        if(version!=workVersion||state.WorkPaused||!hint.Current())return "";
        ExpireWork();
        var items=work.AsEnumerable().Reverse().Where(w=>w.TaskId==hint.Id&&hint.Apps.Contains(w.App)&&Allowed(w.App));
        if(full&&hint.ShareSelections){
          var recent=items.Take(8).Reverse().Select(w=>new{
            时间=w.Time.ToLocalTime().ToString("HH:mm"),来源=AppScope.Name(w.App),类型=w.Kind,内容=w.Text}).ToArray();
          return recent.Length>0?Json().Serialize(recent):"";
        }
        var notes=items.Select(w=>w.Focus).Where(f=>f.Length>0&&!hint.Brief.Contains(f)).Distinct().Take(2).ToArray();
        return notes.Length>0?Json().Serialize(notes):"";
      }
    }
    internal WorkView WorkSnapshot(string preferredId=null){
      lock(sync){
        ExpireWork();
        var view=new WorkView{Enabled=!state.WorkPaused,Available=!closed&&state.Enabled&&!unreadable,Cloud=state.CodexSummary};
        view.Tasks=state.Items.Where(t=>!Archived(t,WorkNow().Ticks)).Select(t=>new Entry{Id=t.Id,Title=t.Title}).ToArray();
        string[] order={preferredId,manualTopic,state.Pinned&&state.Latest==null?state.Active:null,
          work.LastOrDefault()?.TaskId,state.Latest,state.Active};
        view.Id=order.FirstOrDefault(id=>id!=null&&view.Tasks.Any(t=>t.Id==id))??view.Tasks.FirstOrDefault()?.Id;
        if(view.Id==null)return view;
        var row=state.Items.Find(t=>t.Id==view.Id);
        view.Title=row.Title;view.Summary=row.Summary;view.Preference=row.Preference??"";
        view.Projects=state.Projects.Where(p=>Prefers(row,p.Id)).Select(p=>p.Title).ToArray();
        view.Items=work.AsEnumerable().Reverse().Where(w=>w.TaskId==row.Id).Select(w=>w.Copy()).ToArray();
        view.App=view.Items.FirstOrDefault()?.App??"";
        view.Focus=view.Items.FirstOrDefault(w=>w.Focus.Length>0)?.Focus??"";
        return view;
      }
    }
    internal bool EnableWork(bool enabled){
      lock(sync){
        if(closed||unreadable)return false;
        if(state.WorkPaused==!enabled)return true;
        var next=Clone(state);next.WorkPaused=!enabled;
        if(!Save(next))return false;
        workVersion++;
        return true;
      }
    }
    internal bool EditWork(string taskId,string rowId,string text){
      var value=CleanWork(text);
      return value!=null&&ChangeWorkItem(taskId,rowId,value);
    }
    internal bool RemoveWork(string taskId,string rowId)=>ChangeWorkItem(taskId,rowId,null);
    bool ChangeWorkItem(string taskId,string rowId,string replacement){
      lock(sync){
        ExpireWork();
        var item=work.Find(x=>x.TaskId==taskId&&x.Id==rowId);
        if(item==null)return false;
        foreach(var sibling in work.Where(x=>x.Batch==item.Batch))sibling.Focus="";
        if(replacement==null)work.Remove(item);
        else{item.Text=replacement;item.Kind="手动纠正";}
        workVersion++;
        return true;
      }
    }
    internal void ClearWork(string taskId){
      lock(sync){
        if(taskId==null||!state.Items.Any(x=>x.Id==taskId))return;
        work.RemoveAll(w=>w.TaskId==taskId);workVersion++;
      }
    }
    internal void ClearAllWork(){
      lock(sync){work.Clear();workVersion++;}
    }
  }
}
