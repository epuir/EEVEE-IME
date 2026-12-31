using System;
using System.Linq;
using System.Text;
using System.Threading;

namespace EeveeIme {
  internal sealed class GitBinding {
    public string Name{get;set;}
    public string Qualifier{get;set;}
    public string Account{get;set;}
    internal string Key=>Name+(string.IsNullOrEmpty(Qualifier)?"":"|"+Qualifier);
    internal string Display=>Name+(string.IsNullOrEmpty(Qualifier)?"":" · "+Qualifier);
    internal bool Same(GitBinding other)=>other!=null&&Key==other.Key&&Account==other.Account;
    internal bool Valid()=>!string.IsNullOrEmpty(Name)&&GitIdentity.Name(Name)==Name&&HistoryQuery.ValidAuthor(Account)&&
      Qualifier!=null&&Qualifier==Qualifier.Trim()&&!Qualifier.Contains("|")&&!Qualifier.Any(char.IsControl)&&
      Key.Length<=110&&!DialogueBook.IsSensitive(Key)&&!DialogueBook.IsSensitive(Account);
    internal static GitBinding From(string label,string account){
      var parts=label.Split(new[]{'|'},2);
      return new GitBinding{Name=parts[0],Qualifier=parts.Length==2?parts[1].Trim():"",Account=account};
    }
  }

  internal sealed partial class TaskBook {
    // Reverse lookup for a verified commit author. A bare search name must
    // be unique in both directions in this project, including qualifiers.
    internal string ContributorName(TaskHint project,string account){
      lock(sync){
        if(!ContextAllowed||project?.Files==null||!project.Current()||!ProjectApp("dingtalk.exe"))return null;
        var directory=state.Projects.Find(p=>p.Id==project.Id)?.GitNames;
        if(directory==null)return null;
        var hits=directory.Where(b=>b.Account.Equals(account,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if(hits.Length!=1||!hits[0].Valid()||directory.Count(b=>b.Name==hits[0].Name)!=1)return null;
        return hits[0].Name;
      }
    }
    // Only one exact association is returned. The encrypted project directory
    // is deliberately absent from TaskHint, topic summaries and tool menus.
    internal GitBinding FindBinding(TaskHint task,string label,out bool canRemember){
      canRemember=false;
      lock(sync){
        if(!ContextAllowed||task?.Files==null||!task.Current()||!ProjectApp("dingtalk.exe"))return null;
        var row=state.Projects.Find(t=>t.Id==task.Id);
        var key=GitBinding.From(label,"");
        var names=row?.GitNames.Where(b=>b.Name==key.Name).ToList();
        if(names==null)return null;
        // An ambiguous bare name gets a one-time picker, never a wildcard.
        canRemember=key.Qualifier!=""||names.Count==0;
        var hit=names.FirstOrDefault(b=>b.Key==key.Key);
        if(hit==null&&names.Count==1&&(names[0].Qualifier==""||key.Qualifier==""))hit=names[0];
        return hit==null?null:GitBinding.From(hit.Key,hit.Account);
      }
    }
    internal bool EditBinding(string projectId,GitBinding previous,GitBinding next,TaskHint fromPicker=null){
      lock(sync){
        if(closed||unreadable||projectId==null||next==null&&previous==null||next!=null&&!next.Valid())return false;
        if(fromPicker!=null&&(!ContextAllowed||!ProjectApp("dingtalk.exe")||
          fromPicker.Files==null||fromPicker.Id!=projectId||!fromPicker.Current()))return false;
        var candidate=Clone(state);
        var row=candidate.Projects.Find(t=>t.Id==projectId);
        if(row==null||row.Files.Count==0)return false;
        if(previous!=null&&row.GitNames.RemoveAll(b=>b.Same(previous))!=1)return false;
        if(next!=null){
          var conflict=row.GitNames.FirstOrDefault(b=>b.Name==next.Name&&(next.Qualifier==""||b.Qualifier==""||b.Key==next.Key));
          if(conflict!=null)return fromPicker!=null&&conflict.Same(next);
          row.GitNames.Add(GitBinding.From(next.Key,next.Account));
          try{if(Encoding.UTF8.GetByteCount(Json().Serialize(candidate))>1000000)return false;}
          catch(InvalidOperationException){return false;}
        }
        if(!Save(candidate))return false;
        // Invalidate old confirmations on edits, but never interrupt the
        // first query that just received the user's author choice.
        if(fromPicker==null)revision++;
      }
      Changed?.Invoke();
      return true;
    }
  }

  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      TaskBook bindingStore;
      TaskHint fixedTask;
      string originalPrompt;
      internal string BindingNotice{get;private set;}
      internal void UseDingTalk(TaskBook store,TaskHint task,string prompt){
        bindingStore=store;fixedTask=task;originalPrompt=prompt;
      }
      internal string[] LocalAuthors(CancellationToken ct){
        Index(ct);
        return scope.History.Select(e=>e.Author).Where(HistoryQuery.ValidAuthor).Where(name=>!DialogueBook.IsSensitive(name))
          .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
      }
      string BindingKey(string input){
        if(bindingStore==null||string.IsNullOrEmpty(input)||GitIdentity.Name(input)!=input)return null;
        if(contact!=null&&!contact.Blocked&&contact.Person==input)return contact.Label;
        // Without a direct chat accept only a name explicitly typed by the user.
        return originalPrompt.IndexOf(input,StringComparison.Ordinal)>=0?input:null;
      }
    }
  }
}
