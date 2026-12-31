using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      Action<string> stream,streamText;
      bool scriptProgress,shared,recover,chatQuestion,retried;
      bool timedOut,unavailable;
      string unverified;
      const int ProgramTokens=8192;
      System.Diagnostics.Stopwatch started;

      // A collaborator never receives the assembled prompt, a field edit,
      // previous turn, shell transcript or project evidence. OwnerMemory.Turn
      // only appends a fixed style instruction to the original writer. Its
      // presence does not imply that the user attached text for the reviewer.
      bool PlainRequest=>ReviewableRequest&&!manual&&shot==null&&request.Shot==null;
      bool ReviewableRequest=>!discuss&&!address&&!inspecting&&material==null&&task==null&&agent==null&&linked==null&&
        parent.Length==0&&request.Parent.Length==0&&historyChars==0&&!automatic&&contact==null&&
        edit==null&&nested==null&&terminalSnapshot==null&&
        !(liveTasks?.Length>0)&&ModelService.ShareableText(originalPrompt,4000);

      void UpdateSummary(string value){
        if(chat==null||hostApp.closing||hostApp.profile!=writer||ct.IsCancellationRequested)return;
        chat.Summary=value;
        chat.StreamSummary?.Invoke(value);
      }
      bool CanReanswer()=>!hostApp.closing&&!ct.IsCancellationRequested&&writer==hostApp.profile&&
        (task==null||task.Current())&&(linked==null||linked.Current)&&
        (agent==null||agent.Available&&!agent.MaterialDeclined)&&(beforeSend==null||beforeSend());
      async Task<string> Reanswer(){
        ct.ThrowIfCancellationRequested();
        if(!recover||retried)throw new ChatFormatError();
        if(!CanReanswer())throw new InvalidOperationException(ModelFailure.Changed);
        retried=true;
        chat.ContextStatus?.Invoke("正在重新生成回答…");
        // Reuse this request's immutable input. No new window capture, project
        // query, web search, stale reply, or second write to history.
        string second;
        try{
          second=await hostApp.service.Chat(writer,ChatRecovery.RetryRules,content,1152,ct,jpeg,effort:thinking,
            canSend:CanReanswer,detail:detail,documents:material,reasoningLevel:level,pictures:pictures,
            visionPrompt:material==null?prompt:null,automaticScreenshot:jpeg!=null,visionFocus:shot?.Selection).ConfigureAwait(false);
        }catch(Exception e)when(ModelFailure.EmptyCompletion(e)){throw new ChatFormatError();}
        ct.ThrowIfCancellationRequested();
        if(!CanReanswer())throw new InvalidOperationException(ModelFailure.Changed);
        // This turn is display-only. Never feed the result to command,
        // replacement, URL, task or choice parsers.
        return Discussion.CleanReply(second,prompt);
      }
      async Task<string> Generate(){
        StreamNavigation();
        if(discuss&&!address&&chat.Following&&!RequiresProof){
          streamText=partial=>{
            if(ct.IsCancellationRequested||chat.StreamText==null)return;
            int marker=partial.IndexOf("[[EEVEE_",StringComparison.Ordinal);
            chat.StreamText(marker<0?partial:partial.Substring(0,marker));
          };
        }
        if(material!=null)material.Attach(ref instruction,ref content,historyChars,chat?.ContextStatus);
        else if(chat?.ContextStatus!=null)chat.ContextStatus("本轮 "+prompt.Length.ToString("N0")+" 字 · 历史 "+historyChars.ToString("N0")+" 字");
        // Progress controls the transport clock, never permission to start a team.
        scriptProgress=(largeProgram||js)&&stream==null&&streamText==null&&
          search?.PageTopic==null&&search?.LinkOnly!=true&&search?.NavigationQuery==null;
        shared=!previewOnly&&!scriptProgress&&level<=1&&agent==null&&search==null&&material==null&&streamText==null;
        if(shared)await hostApp.smart.WaitAsync(ct).ConfigureAwait(false);
        // Only hold the parsed, pre-rewrite program while preparing a preview.
        // Never recover protocol frames, task tickets or intermediate patches.
        unverified=null;
        runShell=terminal;
        recover=visual==null&&chat!=null&&!ValueOnly&&!address;
        chatQuestion=recover&&(discuss||Writing.Analyze(prompt));
        try{
          var error=await AskModel().ConfigureAwait(false);
          if(error!=null)return error;
          if(answer?.Contains(CommandToolSession.Marker)==true)
            return request.ToolSession?.Select(answer,automatic||contact?.Previous!=null&&!contact.Explicit)??CommandToolSession.Invalid;
          error=ResolveProject();
          if(error!=null)return error;
          if(projectFiles)return await VerifiedFileAnswer().ConfigureAwait(false);
          if(MissingProof)return UnverifiedProject();
          if(typed){
            var handled=await ReadTypedAnswer().ConfigureAwait(false);
            if(handled!=null)return handled;
          }
          if(visual!=null)return await ReadEffects().ConfigureAwait(false);
          if(terminal!=null){
            var clarification=ReadTerminalHeader();
            if(clarification!=null)return clarification;
            if(previewOnly&&(FieldEdit.Proposed(answer)||answer.Contains(CocosConsole.Tag)||answer.Contains(EffectPlan.Tag)))
              return "!\t收到非脚本操作，未运行或修改任何任务。请重新生成";
            if(answer.Contains(TerminalTeamPlan.Tag))return await GenerateTeam().ConfigureAwait(false);
            if(liveTasks!=null&&answer.Contains(EffectPlan.Tag))return await ScheduleTask().ConfigureAwait(false);
          }
          if(FieldEdit.Proposed(answer))return await VerifyReplacement().ConfigureAwait(false);
          complete=(directChoices||terminal!=null||js)&&CommandChoice.ReadEnough(ref answer);
          if(js)answer=CocosConsole.Unwrap(answer);
          if(answer.Contains(CocosConsole.Tag))return await ReadConsole().ConfigureAwait(false);
          var chatReply=await ReadDiscussion().ConfigureAwait(false);
          if(chatReply!=null)return chatReply;
          if(terminal!=null)return await ReadTerminalAnswer().ConfigureAwait(false);
          return await ReadFieldAnswer().ConfigureAwait(false);
        }catch(ChatFormatError)when(recover&&!retried&&unverified==null&&visibleWire==null){
          if(RequiresProof||QueryState==ProjectRead.Matched)return UnverifiedProject();
          var second=await Reanswer().ConfigureAwait(false);
          discuss=true;picks=null;explanation=null;
          return Finish(second);
        }catch(Exception e)when(unverified!=null&&!ct.IsCancellationRequested&&e.Message!=ModelFailure.Changed){
          // Preserve the original without registering it or issuing a launcher.
          string reason=e.Message==TerminalValidation.CheckExpired||e.Message==TerminalValidation.RepairExpired
            ?e.Message:e is OperationCanceledException||e is TimeoutException||ModelFailure.SearchTimedOut(e)
            ?"命令处理超时":"命令未通过检查或转换失败";
          if(reviewPrograms&&unverified.Length<=shellLimit){
            if(e is InvalidOperationException&&e.Message.StartsWith("命令未通过校验，未填入。",StringComparison.Ordinal))
              reason=e.Message;
            var failed=TerminalOption.Failed(runShell,unverified,"原始脚本",reason);
            if(previewOnly)return draft.Show(failed);
            return await hostApp.ReviewPrograms(new[]{failed},writer,shellLimit,level,ct,beforeSend,effectReview,thinking).ConfigureAwait(false);
          }
          if(previewOnly)return "!\t"+reason;
          return await hostApp.KeepLongResult(unverified,reason+"。以下是原始代码，仅供检查和复制，请勿直接运行。",ct,
            ()=>!hostApp.closing&&beforeSend(),unverifiedCommand:true).ConfigureAwait(false);
        }finally{if(shared)hostApp.smart.Release();}
      }

      async Task<string> AskModel(){
        started=System.Diagnostics.Stopwatch.StartNew();
        // The navigation budget includes time queued for a worker. Preserve
        // completed search events even when final text generation times out.
        try{
          using(var first=address?CancellationTokenSource.CreateLinkedTokenSource(ct):null){
            first?.CancelAfter(ExtendedLookup?180000:ReasoningPolicy.Priority(writer,level)==3?90000:28000);
            Action<int> report=scriptProgress?n=>submission?.TeamProgress?.Invoke("生成中 · "+n+" 字"):null;
            if(address)answer=await Navigate(instruction,content,1152,first.Token).ConfigureAwait(false);
            else answer=await hostApp.service.Chat(writer,instruction,content,largeProgram?ProgramTokens:1152,ct,jpeg,effort:thinking,independent:previewOnly,
              onLines:stream,canSend:beforeSend,agent:agent,search:search,detail:detail,documents:material,
              streamText:streamText,longCommand:longCommand||plainLong||typed||scriptProgress,reasoningLevel:level,
              teamProgress:report,pictures:pictures,linked:linked,summary:UpdateSummary,visionPrompt:material==null?prompt:null,
              automaticScreenshot:jpeg!=null,visionFocus:shot?.Selection,business:discuss&&chat?.Following==true,
              review:PlainRequest||ReviewableRequest&&writer.ReviewImageDrafts,reviewPrompt:originalPrompt).ConfigureAwait(false);
          }
        }catch(Exception e)when(chatQuestion&&ModelFailure.EmptyCompletion(e)){
          throw new ChatFormatError();
        }catch(Exception e)when(!previewOnly&&scriptProgress&&(ModelFailure.GenerationTimedOut(e)||ModelFailure.GenerationInterrupted(e))){
          ct.ThrowIfCancellationRequested();
          var fragment=ModelFailure.Unfinished(e);
          if(string.IsNullOrWhiteSpace(fragment))return "!\t"+e.Message;
          var resume=largeProgram&&!saveScript?hostApp.ResumeScript(writer,terminal,shellLimit,level,originalPrompt,fragment,thinking):null;
          return await hostApp.KeepLongResult(fragment,e.Message+"。以下是未完成的内容，未填入或执行。",ct,beforeSend,
            unverifiedCommand:true,resume:resume).ConfigureAwait(false);
        }catch(Exception e)when((nativeText||typed)&&!string.IsNullOrWhiteSpace(ModelFailure.Unfinished(e))){
          var partial=ModelFailure.Unfinished(e);
          if(blender&&(partial.Contains("[[EEVEE_INPUT:BLENDER]]")||BlenderCommand.Source(partial)||BlenderCommand.Modeling(originalPrompt)||BlenderCommand.Repair(originalPrompt)&&BlenderCommand.Source(originalPrompt)))
            return await hostApp.ShowBlender(editorOrigin,python,writer,level,originalPrompt,partial,true,beforeSend,ct,thinking:thinking).ConfigureAwait(false);
          return await hostApp.KeepLongResult(ModelFailure.Unfinished(e),"模型达到输出上限，内容不完整，未填入。",ct,beforeSend).ConfigureAwait(false);
        }catch(OperationCanceledException)when(address&&!ct.IsCancellationRequested){
          timedOut=unavailable=true;answer="NONE";
        }catch(Exception e)when(address&&ModelFailure.SearchUnavailable(e)){
          timedOut=ModelFailure.SearchTimedOut(e);unavailable=true;answer="NONE";
        }
        ct.ThrowIfCancellationRequested();
        if(hostApp.profile!=writer)return "!\t模型已切换，请重新发送指令";
        if(task!=null&&!task.Current()||route&&!agent.Available)return "!\t任务已切换，请重新生成";
        if(agent?.MaterialDeclined==true)return "!\t未授权读取子任务，本次查询已取消";
        if((panelOrigin!=null||shot!=null||inspecting)&&!beforeSend())return "!\t"+ModelFailure.Changed;
        return null;
      }

      string ResolveProject(){
        // Terminal parameter questions may legitimately be wrapped in CHAT.
        // Leave command protocols intact until their own parsers run.
        if(recover&&terminal==null&&!knownConsole)
          answer=ChatRecovery.Envelope(answer,discuss,automatic||contact?.Previous!=null&&!contact.Explicit,chatQuestion?prompt:null);
        if(automatic||contact?.Previous!=null&&!contact.Explicit){
          continued=DialogueBook.ReadDecision(ref answer);
          if(continued==false){
            parent="";
            agent?.DiscardContact();
          }
        }
        if(linked?.Used==true){
          if(!linked.Current)return "!\t"+ModelFailure.Changed;
          task=book.LinkedResult(appName,agent?.SelectedProjects??Array.Empty<TaskHint>());
          parent="";
          visit=log.MoveVisit(visit,task,owner,fieldKey);
          useWork=false;
        }else if(route){
          // Do not scan a project catalog merely to validate an ordinary
          // search suggestion. Store tool-derived turns only in that project.
          if(chat?.CanChoose==true&&!discuss&&contact?.Blocked!=true)agent.PrepareLookup(field,answer);
          bool queried=agent.SelectedProject!=null;
          TaskHint selected;
          if(queried){
            var used=agent.SelectedProjects;
            selected=book.ProjectResult(appName,task,used);
            if(task!=null&&(plan.MatchedTask==task.Id||!book.ActiveTopics&&task.Files==null&&task.Comparison==null)){
              matchedTopic=task;
              inspectedProjects=used;
            }
          }else{
            priorQuery=agent.ReadStatus;
            agent=null;
            selected=task?.Comparison==null?plan.Finish?.Invoke():null;
          }
          if((queried||selected!=null)&&selected?.Id!=task?.Id){
            task=selected;
            parent="";
            referenced=0;
            visit=log.MoveVisit(visit,task,owner,fieldKey);
          }
        }
        if(contact?.Restored==true&&!contact.Blocked&&task?.Id==contact.PreviousTask.Id){
          parent=contact.Previous.TurnId;
          continued=true;
          referenced=Math.Max(referenced,1);
        }
        return null;
      }

      async Task<string> ReadTypedAnswer(){
        var inputPlan=InputPlan.Read(answer);
        if(blender&&BlenderCommand.WantsScript(inputPlan,answer,originalPrompt,BlenderCommand.Repair(originalPrompt)&&BlenderCommand.Source(originalPrompt))){
          return await hostApp.ShowBlender(editorOrigin,python,writer,level,originalPrompt,inputPlan?.Body??answer,false,beforeSend,ct,thinking:thinking).ConfigureAwait(false);
        }
        if(inputPlan!=null){
          if(beforeSend!=null&&!beforeSend())return "!\t"+ModelFailure.Changed;
          // Tabs carry protocol fields. Don't replace them with spaces or
          // interpret arbitrary data as a field replacement or a command.
          var body=inputPlan.Body;
          bool positioned=shot!=null||editorOrigin.EditorTarget.EditorHint==(inputPlan.Kind=="FORMULA"?"公式栏":"代码编辑器");
          if(inputPlan.NeedsPreview(plainLong,positioned)||
             !editorOrigin.Current()||edit!=null||sheetHost)
            return await hostApp.KeepLongResult(body,inputPlan.Label+" · 已保留原始格式，请确认位置后复制。",ct,beforeSend).ConfigureAwait(false);
          purpose=inputPlan.Label;
          return Finish(body.Replace("\r\n","\n").Replace('\r','\n'),agent?.Evidence);
        }
        return null;
      }
    }
  }
}
