using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      // One instance per submitted request. A background turn keeps its original
      // target, model, and permissions. No state is shared with another turn.
      readonly PanelApp hostApp;
      readonly WritingRequest request;
      readonly CancellationToken ct;
      readonly ModelProfile writer;
      readonly TaskBook book;
      readonly DialogueBook log;
      readonly long workspaceEpoch,workTicket;
      readonly System.Diagnostics.Stopwatch requestTime=System.Diagnostics.Stopwatch.StartNew();
      readonly Thinking thinking;
      readonly int effortChoice;
      Action<int> reportEffort;
      int level,historyChars;
      readonly string appName,owner,fieldKey,spelling;
      readonly Native.Target panelOrigin;
      readonly bool allowSites,jsClient,nativeText,terminalClient,longText,manual,address,changingSites,paged,scriptPages;
      readonly WindowShot terminalOrigin,sheetOrigin,editorOrigin;
      readonly bool? terminalMode;
      readonly string terminalSnapshot;
      readonly TerminalSubmission submission;
      TerminalDraft draft=>submission?.Draft;
      bool previewOnly=>draft!=null;
      readonly NestedCommand nested;
      readonly AttachedPicture[] pictures;
      WindowShot shot;
      FieldEdit edit;
      FieldKind field;
      bool? consoleFocus;
      Discussion chat;
      // This capability is negotiated by the input component. A value-only
      // card cannot consume conversation IDs, an explanation or a follow-up.
      bool ValueOnly=>chat?.PlainCard==true&&!discuss&&!manual&&material==null&&request.Parent.Length==0;
      string prompt,parent,originalPrompt;
      LongText material;
      TaskHint task;
      bool useWork,discuss;
      byte[] jpeg,detail;
      Func<bool> beforeSend;
      string instruction,content,answer;
      string[] choiceLines;
      bool complete;
      bool SameOrigin()=>!hostApp.closing&&hostApp.profile==writer&&(panelOrigin==null||hostApp.target==panelOrigin);

      internal CommandTurn(PanelApp ownerApp,WritingRequest source,ModelProfile model,CancellationToken cancellation){
        hostApp=ownerApp;request=source;writer=model;ct=cancellation;
        book=ownerApp.taskBook;log=book.Dialogues;workspaceEpoch=book.ModelEpoch;
        workTicket=book.WorkTicket();
        shot=request.Shot;panelOrigin=request.PanelOrigin;
        appName=request.AppName;parent=request.Parent;owner=request.Owner;
        field=request.Field;fieldKey=request.FieldKey;chat=request.Chat;
        allowSites=request.AllowSites;edit=request.Edit;jsClient=request.JsClient;
        consoleFocus=request.ConsoleFocus;nativeText=request.NativeText;
        nested=request.Nested;terminalClient=request.TerminalClient;submission=request.Submission;
        longText=request.LongText;terminalOrigin=request.TerminalOrigin;terminalMode=request.TerminalMode;
        sheetOrigin=request.SheetOrigin;editorOrigin=request.EditorOrigin;terminalSnapshot=request.TerminalSnapshot;
        prompt=request.prompt;spelling=request.spelling;
        pictures=chat?.Pictures;
        manual=pictures?.Length>0;
        effortChoice=chat?.EffortChoice??(writer.SupportsEffortPicker?ReasoningPolicy.DefaultCode(writer):0);
        reportEffort=chat?.EffortStatus;
        thinking=chat?.TextThinkingChoice??writer.CommandThinking;
        address=field==FieldKind.Address;
        changingSites=chat?.PageSelection!=null;
        discuss=chat?.Force==true;
        paged=chat?.PagedChoices==true;
        scriptPages=!nativeText||chat?.ScriptChoices==true;
        beforeSend=SameOrigin;
      }

      internal async Task<string> Run(){
        try{
          ct.ThrowIfCancellationRequested();
          if(hostApp.profile!=writer||book.ModelEpoch!=workspaceEpoch)return "!\t模型已切换，请重新发送指令";
          // The isolated desktop editor has no foreground document, screenshot,
          // terminal transcript, chat, history or task context to bind.
          if(previewOnly){
            originalPrompt=content=prompt;
            instruction=TerminalCommand.DesktopContext;
          }else{
            var error=BindConversation()??await hostApp.PreparePrompt(request,ct).ConfigureAwait(false);
            if(error!=null)return error;
            prompt=request.prompt;material=request.Material;originalPrompt=material?.Original??prompt;
            var routed=await RouteRequest().ConfigureAwait(false);
            if(routed!=null)return routed;
          }
          var early=await PrepareTarget().ConfigureAwait(false);
          if(early==null&&!previewOnly)early=await ReadContext().ConfigureAwait(false)??await BindProjects().ConfigureAwait(false);
          if(early!=null)return early;
          if(nested!=null)return await GenerateNested().ConfigureAwait(false);
          var question=await ReadHistoryAndIntent().ConfigureAwait(false)??await AssemblePrompt().ConfigureAwait(false);
          if(question!=null)return question;
          return await Generate().ConfigureAwait(false);
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
         catch(Exception e){
          ct.ThrowIfCancellationRequested();
          BrokerLog.Write("command-failed",e);
          var reason=e is InvalidOperationException||e is ArgumentException?ModelService.Error(e):
           BrokerFailure.Describe(BrokerFailure.Stage.Generate,e);
          return visibleWire??"!\t"+BrokerFailure.Notice(reason);
         }
      }

      string BindConversation(){
        task=address||!writer.ContextEnabled&&parent.Length==0&&chat?.Following!=true?null:
          book.ForTurn(appName,parent,chat?.Following==true?chat.TaskId:null);
        if(!writer.ContextEnabled&&task?.Comparison==null)task=null;
        if(chat?.Following==true&&task?.Id!=chat.TaskId)return "!\t任务已切换，请回到原任务或新建聊天";
        if(address&&chat?.Force==true&&!chat.Navigation)return "!\t地址栏只用于导航，可在托盘新建聊天";
        if(changingSites){
          if(!address||!allowSites||!nativeText||!chat.CanChoose||chat.ParentChoice>=0||chat.Force||
             shot!=null||log.PageQuestion(parent,appName,owner)==null)
            return "!\t原网址列表已失效，请重新查询";
          kept=chat.PageSelection.Length==0?Array.Empty<PageCandidate>():
            log.ChosenPages(parent,appName,owner,chat.PageSelection);
          if(kept==null||kept.Length>=5)return "!\t请取消无效或多余的勾选后重试";
          pinned=kept.Select(p=>new CommandChoice(p.Url,CommandChoice.Clean(p.Label,30)?p.Label:"",p.Intro)).ToArray();
        }
        return null;
      }

      async Task<string> RouteRequest(){
        // Route only a direct question, before taking a screenshot, reading
        // project context or interpreting attachments and generated commands.
        if(nested==null&&material==null&&!manual&&!terminalClient&&terminalOrigin==null&&
            !(jsClient&&CocosFocus.IsApp(appName)&&consoleFocus!=false)&&
            (field==FieldKind.Text||field==FieldKind.Chat)&&TerminalCommand.Host(appName,field)==null&&
            ExternalQuestion.Parse(prompt) is ExternalQuestion externalQuestion){
          var answer=await hostApp.AskExternal(externalQuestion,writer,chat,prompt,appName,owner,parent,task,shot,
            ()=>panelOrigin==null||hostApp.target==panelOrigin,ct).ConfigureAwait(false);
          if(answer!=null)return answer;
        }
        // Show the profile in a local-only answer. Never insert it in the
        // caller's chat or put it into a task, screenshot or model prompt.
        if(nested==null&&material==null&&(field==FieldKind.Text||field==FieldKind.Chat)&&OwnerMemory.IsQuery(prompt)){
          if(chat==null||!hostApp.profile.Configured)return "!\t请从托盘菜单打开「主人记忆」查看";
          chat.App=appName;chat.Owner=owner;chat.TaskId=task?.Id;chat.Title=task?.Title;
          chat.Id=parent;chat.Question=prompt;chat.Answer=hostApp.owner.Describe();
          chat.Status="主人记忆 · 仅本机";chat.Open=true;chat.LocalProfile=true;
          return Discussion.Opened;
        }
#if CHECK
        if(nested==null&&hostApp.TestWriter!=null){
          string prior=log.Read(task,owner,parent,prompt,n=>referenced=n);
          if(parent.Length>0&&!prior.Contains("直接上文"))throw new InvalidOperationException(DialogueBook.Expired);
          if(prompt=="777125"&&Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"){
            SetChoices(Enumerable.Range(1,8).Select(i=>new CommandChoice("Item"+i)).ToArray());
            return Finish(picks[0].Value);
          }
          return Finish(CommandField.Format(field,await hostApp.TestWriter(prompt,spelling,ct).ConfigureAwait(false),prompt,search));
        }
#endif
        if(hostApp.profile!=writer)return "!\t模型已切换，请重新发送指令";
        if(!writer.Configured)return "!\t请先在 AI 能力中配置模型，未发送指令";
        // Tabular results never pass through the single-value field parser
        // or the generic TSF text insertion / field-replacement protocol.
        if(sheetOrigin!=null&&writer.ContextEnabled&&!discuss&&chat?.Following!=true&&nested==null&&material==null&&
            SheetCommand.Intent(appName,field,prompt) is SheetCommand sheet&&sheetOrigin.SheetWindow()){
          level=ReasoningPolicy.Resolve(effortChoice,prompt,false,manual||shot!=null,false,false,false);
          reportEffort?.Invoke(level);
          return await hostApp.WriteSheet(sheet,sheetOrigin,shot!=null,pictures,prompt,writer,level,ct,thinking).ConfigureAwait(false);
        }
        // Resolve an address-book hit before any observation, conversation
        // context or provider call. Explicit follow-ups still use the model.
        if(writer.ContextEnabled&&address&&nested==null&&allowSites&&parent.Length==0&&!discuss&&CommandField.Browser(appName)){
          site=hostApp.sites.Begin(prompt,owner);
          if(site?.Recall!=null){
            visit=log.BeginField(null,owner,fieldKey);
            purpose="网址 · 官网记忆";
            return Finish(site.Recall);
          }
        }
        if(address&&!CommandField.Browser(appName))return "!\t请在浏览器地址栏查找网址";
        return null;
      }
    }
  }
}
