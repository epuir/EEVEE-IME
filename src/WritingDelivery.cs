using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      int referenced=0;
      DialogueBook.FieldVisit visit=null;
      DialogueBook.ContactSession contact=null;
      OwnerMemory.Turn preference=null;
      bool automatic;
      bool? continued;
      ILinkedContext linked;
      string purpose,explanation,scriptHistory,terminalSource;
      bool jsOptions;
      TaskHint matchedTopic;
      TaskHint[] inspectedProjects;
      string firstId,firstRecord,firstContext,visibleWire;
      CommandChoice[] picks,visible;
      bool page;
      PageCandidate[] PageRows(CommandChoice[] rows)=>page?PageCandidate.Capture(rows,search,directHome?.Value??site?.Recall,kept):null;
      CommandChoice[] PageList(CommandChoice[] rows){
        var ordered=SiteNavigation.Prioritize(search.Home,rows,paged);
        if(!(pinned?.Length>0))return ordered;
        var joined=ChoiceRefill.Merge(pinned,ordered,true,paged);
        return joined.Length>pinned.Length?joined:null;
      }
      void SetChoices(CommandChoice[] rows){picks=rows?.Length>1?rows:null;}
      string Finish(string response,string evidence=null,bool asking=false){
        ct.ThrowIfCancellationRequested();
        if(hostApp.profile!=writer||task!=null&&!task.Current()||linked!=null&&!linked.Current)throw new InvalidOperationException(ModelFailure.Changed);
        if(previewOnly){
          if(!asking)return "!\t未收到可核对的终端脚本，未执行。";
          draft.Question=response;
          return TerminalOption.Previewed;
        }
        if(ValueOnly){
          if(picks!=null&&!asking){
            chat.Options=picks;
            chat.ChoosingLink=field==FieldKind.Address;
            var heading=purpose??CommandField.Label(field);
            return CommandChoice.Encode("",ProjectNotice==null?heading:ProjectNotice+" · "+heading,picks,chat.CanDescribe,paged);
          }
          return (asking?"!\t":"+\t")+response;
        }
        // A toolbar discovered from a picture may have started in a task.
        // Keep the navigation conversation out of that task and its field history.
        bool detach=discuss&&field==FieldKind.Address&&task!=null;
        bool links=picks!=null&&field==FieldKind.Address&&!asking;
        // Keep labels and consequences in shared memory. Full-length
        // scripts would overwhelm the history and spill into other prompts.
        string record=submission?.EffectPacket==true?"特效脚本候选\n"+string.Join("\n",picks.Select((p,i)=>(i+1)+". "+p.Label)):
          jsOptions?"JS 候选\n"+string.Join("\n",picks.Select((p,i)=>(i+1)+". "+p.Label+"  "+p.Intro)):
          picks==null?response:((discuss&&!links||asking)?response+"\n可选回复\n":"候选答案\n")+CommandChoice.Describe(picks);
        // Keep machine-specific paths out of follow-up prompts.
        if(scriptHistory!=null)record=scriptHistory;
        if(explanation!=null&&!discuss&&!asking)record+="\n说明\n"+explanation;
        string original=material?.Original??prompt;
        page=address&&field==FieldKind.Address&&nested==null&&CommandField.Browser(appName)&&
          (allowSites||chat?.Following==true&&log.PageQuestion(parent,appName,owner)!=null);
        var linksShown=page&&!asking?picks??new[]{new CommandChoice(response)}:null;
        var room=discuss?chat:explanation!=null&&!asking?(chat.Explanation=new Discussion{Alongside=true,Anchor=chat.Anchor}):null;
        var conversation=field==FieldKind.Address?null:room;
        string id=detach?log.Complete(null,appName,owner,"",original,record,null,ct,asking):
          task!=null||owner!=null?log.Complete(task,appName,owner,parent,original,record,evidence,ct,asking,visit,contact?.Linked==true,
            page,!automatic||continued==true,linksShown==null?null:PageRows(linksShown),
            pageBatch:changingSites,conversation:conversation):"";
        if(site!=null&&!asking&&site.Recall==null)
          hostApp.sites.Offer(site,id,search,picks??new[]{new CommandChoice(response)});
        if(!detach&&!asking){
          log.SaveContact(contact,task,id,parent);
          if(matchedTopic!=null&&id.Length>0)book.LearnProjects(appName,matchedTopic,inspectedProjects);
        }
        if(!asking&&field!=FieldKind.Address)preference?.Complete();
        if(useWork&&!asking&&field!=FieldKind.Address&&id.Length>0&&contact?.Linked!=true&&contact?.Restored!=true&&conversation?.Redacted!=true)
          book.RememberWorkCommand(task,appName,prompt,workTicket);
        if(field!=FieldKind.Address)book.RememberTurn(id,task);
        if(chat!=null){chat.Options=picks;chat.ChoosingLink=links;}
        string label=!address&&field==FieldKind.Address?"网页链接":purpose??CommandField.Label(field);
        string scope=task?.Title??(continued.HasValue?null:visit!=null?"本输入框":"仅本框");
        string state=continued==true?"同框续问":continued==false?"新话题":null;
        // The native card reads the leading address label to disable screenshots.
        string context=string.Join(" · ",new[]{ProjectNotice,terminalSource,label,state,directHome!=null?"官网直达":null,search?.Used==true?"已联网":null,scope,address&&!page?"不保存":null,
          nativeText&&chat?.Summary!=null?"转聊天看摘要":null,referenced>0&&continued!=false?"参考 "+referenced+" 轮":null}.Where(x=>!string.IsNullOrEmpty(x)));
        // Native responses reserve at most 64 UTF-16 units for the status.
        if(context.Length>64)context=context.Substring(0,char.IsHighSurrogate(context[62])?62:63).TrimEnd(' ','·')+"…";
        firstId=id;firstRecord=record;firstContext=context;
        if(nativeText&&chat?.Summary!=null&&id?.Length==32&&conversation?.Redacted!=true)
          hostApp.RememberSummary(writer,id,chat.Summary);
        if(room!=null){
          room.Recipient=writer;room.App=appName;room.Owner=owner;room.Id=id;
          room.Question=conversation?.Question??room.SafeText(original);
          if(!discuss||record!=response||room.Answer==null)room.Answer=room.SafeText(discuss?response:explanation);
          room.Navigation=field==FieldKind.Address;
          if(links)room.Answer="选一个网址查看或复制";
          room.TaskId=detach?null:task?.Id;room.Title=detach?null:task?.Title;room.FieldKey=detach?null:fieldKey;
          room.Status=room.Navigation&&asking?"等你补充":search?.Used==true?"已联网":null;
          if(terminalSource!=null)room.Status=terminalSource;
          if(ProjectNotice!=null)room.Status=room.Status==null?ProjectNotice:ProjectNotice+" · "+room.Status;
          if(level>0&&writer.HasCommandPicker&&!chat.Following)
            room.Status=(room.Status==null?"":room.Status+" · ")+(writer.SupportsEffortPicker?ReasoningPolicy.Display(writer,level):ReasoningPolicy.TextDisplay(writer,thinking))+" · "+requestTime.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
          if(!room.Navigation&&string.IsNullOrEmpty(id)&&room.MemoryIssue==null)room.MemoryIssue="本轮未保存";
          if(room.MemoryNote.Length>0)room.Status=string.IsNullOrEmpty(room.Status)?room.MemoryNote:room.Status+" · "+room.MemoryNote;
          room.Image=shot!=null&&!address;room.Open=true;
          if(!room.Navigation)room.Pictures=pictures;
          if(discuss)return Discussion.Opened;
        }
        if(submission?.EffectPacket==true)return TerminalSubmission.EncodeEffects(id,context,picks);
        if(jsOptions)return CocosConsole.Encode(id,context,picks);
        if(picks!=null&&!asking)return CommandChoice.Encode(id,context,picks,chat?.CanDescribe==true,paged);
        if(owner!=null&&id.Length>0)return (asking?"?@\t":"+@\t")+id+"\t"+context+"\t"+response;
        return (asking?"!\t":"+\t")+response;
      }
    }
  }
}
