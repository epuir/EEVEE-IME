using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // A link grants access to one local thread, never to a directory or all
  // threads which happen to have the same name. Only metadata is persisted.
  internal sealed class CodexBinding {
    public string Id,TaskId,ProjectId,ThreadId,Title,Folder;
    public bool Paused;
    internal CodexBinding Copy()=>(CodexBinding)MemberwiseClone();
    internal bool Same(CodexBinding other)=>other!=null&&Id==other.Id&&ThreadId==other.ThreadId&&
      TaskId==other.TaskId&&ProjectId==other.ProjectId;
  }
  internal sealed class CodexTarget {
    internal string TaskId,ProjectId,Title,Summary;
    internal bool Current;
    public override string ToString()=>Title;
  }
  internal static class CodexLinkIO {
#if CHECK
    internal static Func<string,CancellationToken,Task<LinkedThreadPage>> TestList;
    internal static Func<string,CancellationToken,Task<string>> TestRead;
    internal static Func<string,string,CancellationToken,Task> TestSend;
#endif
    internal static Task<LinkedThreadPage> List(ModelProfile profile,string cursor,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
#if CHECK
      if(TestList!=null)return TestList(cursor,ct);
#endif
      return ConversationLinks.Require(profile).List(profile,cursor,ct);
    }
    internal static Task<string> Read(ModelProfile profile,string id,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
#if CHECK
      if(TestRead!=null)return TestRead(id,ct);
#endif
      return ConversationLinks.Require(profile).Read(profile,id,ct);
    }
    internal static Task Send(ModelProfile profile,string id,string text,CancellationToken ct,Func<bool> current){
      ct.ThrowIfCancellationRequested();
      if(!current())throw new InvalidOperationException("关联或模型已变化，请重新预览。");
#if CHECK
      if(TestSend!=null)return TestSend(id,text,ct);
#endif
      return ConversationLinks.Require(profile).Send(profile,id,text,ct,current);
    }
  }
  internal sealed partial class TaskBook {
    static bool CodexScope(State s,string task,string project){
      var row=s.Items.Find(t=>t.Id==task);
      return row!=null&&(project==null||LinkedTask(s,project,task)!=null);
    }
    static void PruneCodexLinks(State s){
      if(s.CodexLinks==null){s.CodexLinks=new List<CodexBinding>();return;}
      var ids=new HashSet<string>();
      s.CodexLinks.RemoveAll(b=>b==null||!Guid.TryParseExact(b.Id,"N",out _)||!ConversationLinks.ValidId(b.ThreadId)||
        string.IsNullOrWhiteSpace(b.Title)||b.Title.Length>256||b.Title.Any(char.IsControl)||b.Folder?.Length>256||
        !CodexScope(s,b.TaskId,b.ProjectId)||!ids.Add(b.Id));
    }
    internal CodexTarget[] CodexTargets(){
      lock(sync){
        if(!ContextAllowed||ConversationLinks.For(taskModel)==null)return Array.Empty<CodexTarget>();
        var targets=new List<CodexTarget>();
        foreach(var task in state.Items.Where(t=>!t.Archived).OrderByDescending(t=>t.Last)){
          var parents=state.Projects.Where(p=>LinkedTask(state,p.Id,task.Id)!=null).ToArray();
          void Add(Entry p){
            targets.Add(new CodexTarget{TaskId=task.Id,ProjectId=p?.Id,
              Title=p==null?task.Title:p.Title+"  /  "+task.Title,Summary=task.Summary??"",
              Current=state.Active==task.Id&&(state.PinnedProject==p?.Id||state.PinnedProject==null&&parents.Length==1)});
          }
          if(parents.Length==0)Add(null);
          foreach(var parent in parents)Add(parent);
        }
        return targets.OrderByDescending(t=>t.Current).ToArray();
      }
    }
    internal CodexBinding[] CodexBindings(){
      lock(sync)return !ContextAllowed||ConversationLinks.For(taskModel)==null?Array.Empty<CodexBinding>():state.CodexLinks.Select(b=>b.Copy()).ToArray();
    }
    internal bool BindCodex(CodexTarget target,LinkedThreadItem item){
      if(target==null||item==null||!ConversationLinks.ValidId(item.Id)||string.IsNullOrWhiteSpace(item.Title)||
         item.Title.Length>256||item.Title.Any(char.IsControl)||item.Folder?.Length>256)return false;
      lock(sync){
        if(ConversationLinks.For(taskModel)?.ValidThread(item.Id)!=true||!CodexTargets().Any(t=>t.TaskId==target.TaskId&&t.ProjectId==target.ProjectId&&t.Title==target.Title)||
          state.CodexLinks.Any(b=>b.TaskId==target.TaskId&&b.ProjectId==target.ProjectId&&b.ThreadId==item.Id))return false;
        return ChangeLibrary(s=>s.CodexLinks.Add(new CodexBinding{Id=Guid.NewGuid().ToString("N"),TaskId=target.TaskId,
          ProjectId=target.ProjectId,ThreadId=item.Id,Title=item.Title,Folder=item.Folder??""}),true);
      }
    }
    internal bool PauseCodex(string id,bool pause){
      lock(sync)return state.CodexLinks.Any(b=>b.Id==id)&&ChangeLibrary(s=>s.CodexLinks.Find(b=>b.Id==id).Paused=pause,true);
    }
    internal bool UnbindCodex(string id){
      lock(sync)return state.CodexLinks.Any(b=>b.Id==id)&&ChangeLibrary(s=>s.CodexLinks.RemoveAll(b=>b.Id==id),true);
    }
    internal Task SendCodex(CodexBinding link,string editedBody,Func<bool> current,CancellationToken ct){
      if(link==null||link.Paused||current==null||string.IsNullOrWhiteSpace(editedBody)||editedBody.Length>3000||
         editedBody.Any(c=>char.IsControl(c)&&c!='\r'&&c!='\n'&&c!='\t')||DialogueBook.IsSensitive(editedBody))
        throw new InvalidOperationException("请检查摘要，移除敏感信息或无效字符，最多 3,000 字。");
      var selected=link.Copy();
      long generation;
      ModelProfile recipient;
      lock(sync){
        recipient=taskModel;
        if(!ContextAllowed||ConversationLinks.For(taskModel)==null)throw new InvalidOperationException(ModelFailure.Changed);
        generation=revision;
      }
      bool Valid(){
        if(!current()||ct.IsCancellationRequested)return false;
        lock(sync)return recipient==taskModel&&!closed&&!unreadable&&generation==revision&&state.CodexLinks.Any(b=>!b.Paused&&b.Same(selected))&&
          CodexTargets().Any(t=>t.TaskId==selected.TaskId&&t.ProjectId==selected.ProjectId);
      }
      return CodexLinkIO.Send(recipient,selected.ThreadId,editedBody,ct,Valid);
    }
    // Called exclusively by the explicit command path. A topic with more
    // than one project needs an unambiguous project+task selection.
    internal CodexLinkContext LinkedContext(string app,TaskHint hint){
      if(hint==null||hint.Comparison!=null)return null;
      lock(sync){
        if(state.CodexLinks.Count==0||!Allowed(app)||ConversationLinks.For(taskModel)==null||!hint.Current())return null;
        string task=hint.MaterialTask??hint.Id;
        var row=state.Items.Find(t=>t.Id==task&&!t.Archived);
        if(row==null)return null;
        string project=hint.MaterialParent??(state.Pinned&&state.Active==task?state.PinnedProject:null);
        var parents=state.Projects.Where(p=>LinkedTask(state,p.Id,task)!=null).ToArray();
        if(project==null&&parents.Length==1)project=parents[0].Id;
        if(project==null&&parents.Length!=0)return null;
        long generation=revision;
        var recipient=taskModel;
        var transport=ConversationLinks.Require(recipient);
        bool Valid(){
          lock(sync)return recipient==taskModel&&!closed&&!unreadable&&generation==revision&&Allowed(app)&&state.Apps.Contains(app)&&hint.Current()&&
            (project==null||ProjectApp(app)&&state.Projects.Any(p=>p.Id==project&&p.AvailableForCommands));
        }
        if(!Valid())return null;
        var rows=state.CodexLinks.Where(b=>!b.Paused&&transport.ValidThread(b.ThreadId)&&b.TaskId==task&&b.ProjectId==project).Select(b=>b.Copy()).ToArray();
        return rows.Length==0?null:new CodexLinkContext(recipient,rows,Valid);
      }
    }
  }
}
