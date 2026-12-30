using System;
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  internal sealed partial class DialogueBook {
    // A failed commit never creates a persistent handle. Only the live chat
    // holds these masked excerpts. No task list, other window or native field
    // can look them up by id. The last durable parent is kept separately.
    internal sealed class ChatTail {
      internal object Session,Grant;
      internal string TaskId,App,Owner,Parent;
      internal Turn[] Turns;
    }
    object chatSession=new object();
    readonly Dictionary<string,object> chatGrants=new Dictionary<string,object>();
    object ChatGrant(string key){
      if(key==null)return null;
      if(!chatGrants.TryGetValue(key,out var grant))chatGrants.Add(key,grant=new object());
      return grant;
    }
    internal bool CanUseTail(ChatTail tail,TaskHint task,string app,string owner){
      if(tail==null)return true;
      lock(io)return tail.Session==chatSession&&tail.TaskId==task?.Id&&tail.Grant==ChatGrant(task?.Id)&&
        tail.Owner==owner&&tail.App==app&&tail.Turns.All(t=>Allowed(t,task,owner));
    }
    void KeepChat(Discussion chat,TaskHint task,string app,string owner,Turn row,string reason){
      if(chat==null)return;
      var prior=chat.Tail;
      var recent=prior?.Turns??Array.Empty<Turn>();
      var entry=new Turn{Id=row.Id,Parent=recent.LastOrDefault()?.Id??row.Parent,Time=row.Time,App=row.App,
        ShortQuestion=Excerpt(row.ShortQuestion,1850),ShortAnswer=Excerpt(row.ShortAnswer,1850),
        Asking=row.Asking,Project=row.Project,Contact=row.Contact};
      chat.HistoryShortened|=recent.Length>=4||entry.ShortQuestion!=row.ShortQuestion||entry.ShortAnswer!=row.ShortAnswer;
      chat.Tail=new ChatTail{Session=chatSession,Grant=ChatGrant(task?.Id),TaskId=task?.Id,Owner=owner,App=app,
        Parent=prior?.Parent??row.Parent,Turns=recent.Skip(Math.Max(0,recent.Length-3)).Concat(new[]{entry}).ToArray()};
      chat.MemoryIssue=reason;
    }
  }
}
