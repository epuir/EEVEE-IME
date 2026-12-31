using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;

namespace EeveeIme {
  internal sealed class PageActions {
    internal readonly Func<string> Build,Stitch;
    internal PageActions(Func<string> build,Func<string> stitch){Build=build;Stitch=stitch;}
  }

  // Describes an answer on its way to the UI. Never retain the window image
  // or the original editor itself. A room has no way to write to the editor.
  internal sealed class Discussion {
    internal const string Opened="~\tchat",Tag="[[EEVEE_CHAT]]";
    internal const string Route=
      "\n输出去向先于字段格式。根据用户真正想得到的结果，自主判断本次是讨论问题，还是制作一份可以填入目标的内容。"+
      "如果用户想听解释、分析、评估或建议，答案是给操作者看的，特别是当前控件只接受一个数值、名称或短值时，"+
      "请先写 [[EEVEE_CHAT]] 再直接回答问题，聊天回答不受控件格式限制。画面或字段是讨论对象时，不要擅自改值。"+
      "如果想得到可粘贴的文案、回复、翻译、命名、计算结果或特定字段值，即使用户用问句表达、内容很长，也按原来的填入规则，不加聊天标记。"+
      "正在替用户写给别人的提问也应交付可用文本。向用户澄清时仍按原澄清规则。聊天标记不可与字段或网址标记并用。";
    internal const string ExplainTag="[[EEVEE_EXPLAIN]]";
    internal const string CombinedRules=
      "\n最后决定交付方式，以下补充规则优先于单一输出和聊天回复选项。结合输入位置、界面线索、用户意图和查证结果，独立判断两件事："+
      "①能给用户什么可直接填入此处且有助于达成目标的值？②是否还需要给操作者看解释、依据、位置或操作建议？"+
      "两者都有就同时交付，问句也一样。尤其定位某项内容时，在查找框中给能直接命中目标的原文、名称、编号等不同检索入口，按精确度排序，位置和出处单独说明。"+
      "结合焦点判断查找对象是内容还是资源文件。内容检索只给实际词值，不用文件的竖线格式；证据不足不编造，不承诺当前文档一定命中。"+
      "双输出严格按以下顺序，标记各占一行，不加聊天标记或可选回复：\n[[EEVEE_FIELD:用途]]\n"+CommandChoice.Tag+
      "\n可直接填的值"+CommandChoice.InfoTag+"这个值的用途\n"+ExplainTag+"\n给用户看的解释。"+
      "将用途替换为具体字段用途。候选数量沿用填入规则。优先给不同且有依据的入口，按用户指定数量优先。仅有一项也保留候选标记。每项只用于填入，说明段只用于聊天。"+
      "只需填入时保持原来的单值或候选格式。只想咨询、当前字段不适合输入、用户要求不要填、或缺少可信值时只聊天或澄清。不要为了显示候选擅自建议修改原值。"+
      "地址栏按网址专用规则处理，禁止双输出。";
    // Split only the explicit protocol, never mine numbers or fragments of
    // prose for insertable values. Unmarked answers retain their old route.
    internal static string SplitExplanation(ref string answer,bool allowed){
      int pos=answer.IndexOf(ExplainTag,StringComparison.Ordinal);
      if(pos<0)return null;
      string head=answer.Substring(0,pos).Trim();
      if(!allowed||!head.Contains(CommandChoice.Tag)||head.Contains(Tag)||head.Contains(CommandField.AskTag)||
          head.Contains(CommandField.UrlTag)||head.IndexOf(CommandChoice.Tag,StringComparison.Ordinal)!=head.LastIndexOf(CommandChoice.Tag,StringComparison.Ordinal))
        throw new InvalidOperationException("未能分开候选与解释，请重试");
      string note=answer.Substring(pos+ExplainTag.Length);
      answer=head;
      return note;
    }
    internal Discussion Explanation;
    internal ModelProfile Recipient;
    internal bool InteractiveApi;
    internal bool PlainCard;
    // Verified address rows may arrive during search. The optional Refill
    // still runs at most once, after the primary generation has finished.
    internal Action<string,CommandChoice[]> Progress;
    internal ChatAttachment[] Documents;
    internal AttachedPicture[] Pictures;
    internal Discussion ForSubmit(){
      var copy=(Discussion)MemberwiseClone();
      // Only images visible in this draft may accompany a new message.
      copy.Image=false;
      copy.Pictures=null;
      copy.FormulaChoices=null;
      copy.RejectedFormula=false;
      copy.Summary=null;
      copy.StreamSummary=null;
      return copy;
    }
    internal Action<string> StreamText,StreamSummary,ContextStatus;
    // Display only. Neither a submitted draft nor a saved reply contains it.
    internal string Summary;
    internal int? EffortChoice;
    internal Thinking? TextThinkingChoice;
    internal Action<int> EffortStatus;
    internal bool StreamChoices,PagedChoices,ScriptChoices;
    internal Func<Task<string>> Refill;
    internal async Task<string> MoreChoices(CancellationToken ct){
      var next=Interlocked.Exchange(ref Refill,null);
      if(next==null)return null;
      try{
        ct.ThrowIfCancellationRequested();
        var updated=await next().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return updated;
      }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
       catch(Exception){return null;}
    }
    internal bool Alongside;
    internal System.Drawing.Point? Anchor;
    internal const string ChatRules=
      "\n当前为独立聊天，没有上屏操作。直接用自然语言回应用户，结合上下文解释需要判断的地方。用户要成品时直接给成品。"+
      "忽略对原输入框格式、只填一个值、只给网址和字段用途标记的要求。不得声称修改了原界面。"+
      "回答用易读的纯文本和自然段，不要输出字段、聊天或追问协议标记。若只有文字历史，不得声称看到新截图。";
    internal bool Force,Following,Open,Image,Navigation,CanChoose,ChoosingLink,CanDescribe;
    internal bool LocalProfile;
    internal bool ExternalQuery;
    internal DialogueBook.ChatTail Tail;
    internal bool Redacted,HistoryShortened,HistoryUnavailable;
    internal string MemoryIssue;
    internal string SafeText(string text){
      string safe=ChatRedaction.Mask(text);
      Redacted|=safe!=text;
      return safe;
    }
    internal string MemoryNote{
      get{
        var notes=new List<string>();
        if(Redacted)notes.Add("敏感内容已脱敏");
        if(MemoryIssue!=null)notes.Add(MemoryIssue+"，可在本窗口继续");
        if(HistoryUnavailable)notes.Add("未读到已保存的历史");
        if(HistoryShortened)notes.Add("历史仅引用部分内容");
        return string.Join(" · ",notes);
      }
    }
    internal ExternalContact Peer;
    internal CommandChoice[] Options;
    // Deliberately excluded from Next(), the draft and dialogue records.
    internal CommandChoice[] FormulaChoices;
    internal bool RejectedFormula;
    internal PageActions Pages;
    // Positive numbers identify a selected value. A rejection refers to the
    // whole turn, never to the visually highlighted default.
    internal int ParentChoice;
    // Null is an ordinary command. An empty string means replace all
    // destinations. A nonempty value contains only broker-issued row handles.
    internal string PageSelection;
    internal bool RejectNext;
    internal static bool ReadParent(ref string id,Discussion request){
      if(id.Length==0)return true;
      if(request?.CanChoose==true&&id.Length>=35&&id.Substring(32,3)=="#0:"){
        var refs=id.Substring(35);
        if(!PageCandidate.ValidSelection(refs,4)||!request.PagedChoices&&refs.StartsWith("@",StringComparison.Ordinal)||
           !Guid.TryParseExact(id.Substring(0,32),"N",out _))return false;
        request.PageSelection=refs;
        id=id.Substring(0,34);
      }
      if(request?.CanChoose==true&&id.Length>=34&&id.Length<=(request.ScriptChoices?39:37)&&id[32]=='#'){
        int index=0;
        if(id.Length>34&&id[33]=='0')return false;
        for(int i=33;i<id.Length;i++){
          if(id[i]<'0'||id[i]>'9')return false;
          index=index*10+(id[i]-'0');
        }
        if(index>(request.ScriptChoices?CocosConsole.ChoiceUnits/4:request.PagedChoices?CommandChoice.MaxRows:CommandChoice.PageSize))return false;
        request.ParentChoice=index==0?-1:index;id=id.Substring(0,32);
      }
      return Guid.TryParseExact(id,"N",out _);
    }
    internal string Owner,App,FieldKey,TaskId,Title,Id,Question,Answer,Status;
    internal Discussion Next()=>new Discussion{Recipient=Recipient,InteractiveApi=true,Force=true,Following=true,CanChoose=true,PagedChoices=true,ParentChoice=RejectNext?-1:0,Navigation=Navigation,TaskId=TaskId,Owner=Owner,App=App,FieldKey=FieldKey,
      Peer=ExternalQuery?Peer:null,Tail=Tail};
    // The prefix tells us how to dismiss the card, not whether to ask
    // the model for an answer for the operator. i3/i4 already carry field scope.
    internal static bool Unwrap(ref string message,out Discussion request){
      bool detailed=message.StartsWith("ie\t",StringComparison.Ordinal)||message.StartsWith("if\t",StringComparison.Ordinal);
      bool choices=detailed||message.StartsWith("ib\t",StringComparison.Ordinal)||message.StartsWith("id\t",StringComparison.Ordinal);
      bool tagged=choices||message.StartsWith("ia\t",StringComparison.Ordinal)||message.StartsWith("ic\t",StringComparison.Ordinal);
      bool force=tagged&&(message[1]=='c'||message[1]=='d'||message[1]=='f');
      if(tagged)message=message.Substring(3);
      bool scoped=Writing.ScopedCommand(message);
      request=scoped?new Discussion{Force=force,CanChoose=choices,CanDescribe=detailed}:null;
      return tagged;
    }
    // A legacy preview would treat an unknown acknowledgement as a failed
    // request. Use its non-inserting status channel and preserve the draft.
    internal static string Acknowledge(string result,bool supported)=>
      !supported&&result==Opened?"!\t已转到独立聊天，按 "+Shortcuts.Label("Cancel")+" 关闭旧框":result;
    internal static bool Extract(ref string answer){
      var t=(answer??"").TrimStart();
      if(!t.StartsWith(Tag,StringComparison.Ordinal))return false;
      answer=t.Substring(Tag.Length).Trim();
      return true;
    }
    internal static string CleanReply(string answer,string question)=>ChatRecovery.Body(answer,question);
  }

  internal sealed partial class DialogueBook {
    internal Discussion ResumeTask(TaskHint task,string id){
      if(task==null||!task.Current()||id!=null&&!Guid.TryParseExact(id,"N",out _))return null;
      lock(io){
        var row=Load(task.Id).LastOrDefault(t=>(id==null||id==t.Id)&&Allowed(t,task,"panel"));
        if(row==null)return null;
        string q=row.Question,a=row.Answer,e=row.Evidence;
        ChatRedaction.MaskTurn(ref q,ref a,ref e);
        return new Discussion{App=row.App,Owner="panel",TaskId=task.Id,Title=task.Title,Id=row.Id,
          Question=q,Answer=a,Redacted=q!=row.Question||a!=row.Answer,Status="已恢复问答"};
      }
    }
    // Recover an existing preview from the same authorized application. The
    // client sends only the opaque handle, never an answer, path or task ID.
    internal Discussion Transfer(TaskHint task,string owner,string app,string id){
      if(string.IsNullOrEmpty(owner)||!Guid.TryParseExact(id,"N",out _))return null;
      // An address-bar turn stays isolated even when the browser has an active task.
      if(task!=null&&PageQuestion(id,app,owner)!=null)task=null;
      if(task!=null&&!task.Current())return null;
      lock(io){
        var turn=(task==null?isolated:Load(task.Id)).FirstOrDefault(t=>t.Id==id&&Allowed(t,task,owner)&&(task==null||t.App==app));
        if(turn==null||turn.PageApp!=null&&turn.PageApp!=app)return null;
        string prefix=(task?.Id??"-")+"|"+owner+"|";
        var slot=fields.FirstOrDefault(x=>x.Value.Id==id&&x.Key.StartsWith(prefix,StringComparison.Ordinal)).Key;
        string q=turn.Question,a=turn.Answer,e=turn.Evidence;
        if(turn.PageApp==null)ChatRedaction.MaskTurn(ref q,ref a,ref e);
        return new Discussion{App=app,Owner=owner,Question=q,Answer=a,Redacted=q!=turn.Question||a!=turn.Answer,Id=id,
          Navigation=turn.PageApp==app&&turn.PageApp!=null,
          TaskId=task?.Id,Title=task?.Title,FieldKey=slot?.Substring(prefix.Length),Status="来自结果预览"};
      }
    }
  }

  internal partial class PanelApp {
    // Transfer only after the dialogue book confirms the original owner.
    // No summary is written to the dialogue log or the native insertion wire.
    readonly Queue<(string Session,string Id,string Text)> turnSummaries=new Queue<(string,string,string)>();
    void RememberSummary(ModelProfile writer,string id,string text){
      lock(turnSummaries){
        if(profile!=writer||!writer.ShowSummary)return;
        while(turnSummaries.Count>=10)turnSummaries.Dequeue();
        turnSummaries.Enqueue((writer.Session,id,text));
      }
    }
    string RecallSummary(ModelProfile writer,string id){
      lock(turnSummaries)return writer.ShowSummary?turnSummaries.FirstOrDefault(x=>x.Session==writer.Session&&x.Id==id).Text:null;
    }
    readonly HashSet<DiscussionWindow> discussions=new HashSet<DiscussionWindow>();
    internal bool InDiscussion=>discussions.Count!=0||pageWindows.Count!=0||stitchWindows.Count!=0||terminalTalk?.Busy==true;
    internal event Action LastDiscussionClosed;
    void CloseDiscussions(){
      foreach(var room in discussions.ToArray())room.View.Close();
      foreach(var window in pageWindows.Values.ToArray())window.Close();
      foreach(var window in stitchWindows.Values.ToArray())window.Close();
    }
    // Bind the saved turn, never the current selection or an unsent draft.
    PageActions ActionsForPage(string id,string app,string owner){
      if(string.IsNullOrEmpty(id)||!CanBuildPage(id,app,owner))return null;
      return new PageActions(()=>StartPage(id,app,owner),()=>StartStitch(id,app,owner));
    }
    void BindPage(Discussion turn){
      turn.Pages=turn.Navigation?ActionsForPage(turn.Id,turn.App,turn.Owner):null;
    }
    async Task<string> ResumeDiscussion(string id,CancellationToken ct){
      try{
        var book=taskBook;
        var task=book.Hint(AppScope.Panel);
        var turn=await Task.Run(()=>book.Dialogues.ResumeTask(task,id),ct).ConfigureAwait(false);
        if(turn==null||!task.Current())return "!\t当前任务没有可恢复的问答";
        return await OpenChat(turn,ct,true).ConfigureAwait(false);
      }catch(OperationCanceledException){throw;}
       catch{return "!\t无法恢复原问答，请检查对话任务";}
    }
    async void ResumeLatest(){
      if(!profile.Configured){OpenSettings();return;}
      var answer=await ResumeDiscussion(null,CancellationToken.None);
      if(answer!=Discussion.Opened&&!closing)MessageBox.Show(answer.Substring(2),"EEVEE");
    }
    void NewDiscussion(){
      if(!profile.Configured){OpenSettings();return;}
      var task=profile.ContextEnabled?taskBook.Hint(AppScope.Panel):null;
      try{Present(new Discussion{App=AppScope.Panel,Owner="panel",TaskId=task?.Id,Title=task?.Title,Id=""},true);}
      catch{MessageBox.Show("聊天窗口未打开，请确认当前任务和模型后重试","EEVEE");}
    }
    internal DiscussionWindow Present(Discussion first,bool activate){
      if(first.Recipient==null)first.Recipient=profile;
      var previous=first.Navigation?null:taskBook.ForTurn(first.App,first.Id,first.TaskId);
      if(closing||!profile.Configured||first.Recipient!=profile||
         (profile.ContextEnabled||previous?.Comparison!=null?previous?.Id:null)!=first.TaskId)throw new InvalidOperationException(ModelFailure.Changed);
      BindPage(first);
      // The dispatcher owns both lookup and creation, even when several
      // background commands finish at once. Never bypass the grant check above.
      var shared=discussions.FirstOrDefault(d=>d.Accepts(first));
      if(shared!=null){
        shared.Receive(first,activate);
        return shared;
      }
      var room=new DiscussionWindow(first,Discuss,activate,discussions.Count,owner,()=>!closing&&profile==first.Recipient);
      room.View.Closed+=(s,e)=>{
        discussions.Remove(room);
        if(!InDiscussion)LastDiscussionClosed?.Invoke();
      };
      room.View.Show();
      discussions.Add(room);
      return room;
    }
    async Task<string> OpenChat(Discussion first,CancellationToken ct,bool activate=false){
      try{
        if(first==null)return "!\t原问答已清除或任务已切换";
        await Window.Dispatcher.InvokeAsync(()=>{ct.ThrowIfCancellationRequested();Present(first,activate);});
        return Discussion.Opened;
      }catch(OperationCanceledException){throw;}
       catch{return "!\t聊天窗口未打开，请确认当前任务和模型后重试";}
    }
    // The companion window never owns the candidate array or the original
    // editor. A failed presentation must not consume a usable preview.
    internal async Task<string> DeliverChat(Discussion request,string result,CancellationToken ct,bool supported=true){
      // The grid owns its own confirmation UI. Dismiss the input card
      // through the existing non-inserting acknowledgement.
      if(result==SheetCommand.Previewed||result==BlenderCommand.Previewed||result==TerminalOption.Previewed)return Discussion.Opened;
      if(result==Discussion.Opened)return Discussion.Acknowledge(await OpenChat(request,ct).ConfigureAwait(false),supported);
      if(request?.Explanation!=null&&(result.StartsWith("+",StringComparison.Ordinal)||result.StartsWith("~@",StringComparison.Ordinal)||result.StartsWith("~#",StringComparison.Ordinal)||result.StartsWith(CocosConsole.Wire,StringComparison.Ordinal))){
        ct.ThrowIfCancellationRequested();
        var opened=await OpenChat(request.Explanation,ct).ConfigureAwait(false);
        if(opened!=Discussion.Opened){
          var parts=result.Split(new[]{'\t'},4);
          if(parts.Length==4)result=parts[0]+"\t"+parts[1]+"\t说明窗未打开\t"+parts[3];
        }
      }
      return result;
    }
    async Task<Discussion> Discuss(Discussion previous,string input,CancellationToken ct){
      if(!profile.Configured||closing||previous.Recipient!=null&&previous.Recipient!=profile)throw new InvalidOperationException("当前模型已切换，请重新打开聊天");
      var next=previous.Next();
      next.Documents=previous.Documents;
      next.Pictures=previous.Pictures;
      next.StreamText=previous.StreamText;
      next.StreamSummary=previous.StreamSummary;
      next.ContextStatus=previous.ContextStatus;
      next.EffortChoice=previous.EffortChoice;
      next.TextThinkingChoice=previous.TextThinkingChoice;
      next.EffortStatus=previous.EffortStatus;
      string result;
      try{
        result=await Task.Run(()=>GenerateCommand(new WritingRequest{
          AppName=previous.App,Parent=previous.Id??"",Owner=previous.Owner,FieldKey=previous.FieldKey,
          Field=previous.Navigation?FieldKind.Address:FieldKind.Text,Chat=next,DirectText=input??""
        },ct),ct);
      }finally{
        next.Documents=null;next.StreamText=null;next.StreamSummary=null;next.ContextStatus=null;next.EffortStatus=null;
      }
      ct.ThrowIfCancellationRequested();
      if(result.StartsWith("!\t"))throw new InvalidOperationException(result.Substring(2));
      if(!next.Open||string.IsNullOrEmpty(next.Answer))throw new InvalidOperationException("未收到聊天回答，请重试");
      BindPage(next);
      return next;
    }
  }
}
