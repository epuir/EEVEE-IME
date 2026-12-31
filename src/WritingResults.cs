using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      async Task<string> VerifyReplacement(){
        // No Finish: an edit awaiting confirmation must not be recorded
        // as a completed turn, used as a candidate, or copied to chat.
        if(edit==null||!beforeSend())return "!\t没有可核对的原文，请选中要修改的文字后重试";
        bool plainEdit=js&&!knownConsole&&answer.Replace("\r\n","\n").StartsWith(CocosConsole.TextEdit+"\n"+FieldEdit.Replace+"\n",StringComparison.Ordinal);
        if(plainEdit)answer=answer.Substring(answer.IndexOf('\n')+1);
        TerminalPayload scriptEdit=null;
        Func<string,string> readScript=null;
        if(terminalReader)readScript=value=>(scriptEdit=TerminalPayload.Read(value,null,shellLimit)).Text;
        string old=edit.Verify(answer,out var replacement,knownConsole?limit:terminal!=null?shellLimit:TerminalCommand.LegacyLimit,readScript,terminal:terminal!=null);
        if(replacement!=null&&terminal!=null)
          replacement=await PrepareTerminal(replacement,null,scriptEdit).ConfigureAwait(false);
        else if(replacement!=null&&js&&!plainEdit){
          // An ambiguous focus can also be a name or a property. Do not
          // guess the language of an untyped replacement in that case.
          if(!knownConsole)return "!\t未确认编辑目标，原文未改。请写明要修改的字段或要求 Console 命令";
          replacement=await ValidateCommand(replacement).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        if(!beforeSend()||replacement==old)return "!\t输入框或内容已变化，原文未改";
        if(replacement!=null&&terminal!=null)await RegisterCommands(new CommandChoice(replacement)).ConfigureAwait(false);
        return replacement==null?"!E\tD\t"+old:"!E\tR\t"+old+"\t"+replacement;
      }

      async Task<string> ReadConsole(){
        if(!js||!answer.TrimStart().StartsWith(CocosConsole.Tag,StringComparison.Ordinal))
          return "!\t无法确认 Cocos Console，请在控制台输入行重新发起指令";
        var result=await CocosConsole.Read(answer,prompt,limit,beforeSend,Repair,
          (int)((level>=3?295000:99000)-requestTime.ElapsedMilliseconds),ct).ConfigureAwait(false);
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        jsOptions=true;picks=result.Rows;explanation=result.Note;purpose=result.Status;
        if(!scriptPages&&picks.Length>CommandChoice.PageSize){
          explanation+="\n旧版输入组件只能显示首屏。更新输入组件后重新打开指令框可查看多页候选。";
          picks=picks.Take(CommandChoice.PageSize).ToArray();
        }
        if(nativeText&&scriptPages&&picks.Sum(p=>(long)p.Cost(true))+101>CocosConsole.ChoiceUnits)
          return await hostApp.KeepLongResult(answer,"JS 候选总长度超过传输容量，已保留原文，未填入。",ct,beforeSend).ConfigureAwait(false);
        return Finish(picks[0].Value,agent?.Evidence);
      }

      async Task<CommandChoice[]> Supplement(CommandChoice[] rows,bool files=false,bool replies=false,string conversation=null){
        // A text-only refill cannot verify an answer against the attached images.
        if(ValueOnly||inspecting||manual||complete||chat?.CanChoose!=true||rows==null||rows.Length==0||rows.Length>=3)return rows;
        int budget=(int)Math.Min(8500,95000-requestTime.ElapsedMilliseconds);
        var options=await ChoiceRefill.Check(rows,field,writer.ContextEnabled?appName:AppScope.Panel,purpose,prompt,writer.ContextEnabled?conversation??explanation:null,
          agent,files,search,replies,budget,(role,text,token)=>hostApp.service.Chat(writer,role,text,600,token,effort:thinking,canSend:beforeSend,reasoningLevel:level),ct,paged).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
        return options;
      }
      async Task<string> Offer(CommandChoice[] rows,bool files=false){
        if(!ValueOnly&&!complete&&chat?.StreamChoices==true&&chat.CanChoose&&
           ChoiceRefill.Eligible(rows,prompt,address,95000-(int)requestTime.ElapsedMilliseconds)){
          SetChoices(rows);
          var initial=visibleWire??Finish(rows[0].Value,agent?.Evidence);
          if(firstId.Length==0||initial.Length>(paged?CommandChoice.PacketUnits:CommandChoice.LegacyUnits))return initial;
          chat.Refill=async ()=>{
            var all=await Supplement(rows,files).ConfigureAwait(false);
            if(all.Length<=rows.Length||!beforeSend())return null;
            ct.ThrowIfCancellationRequested();
            var updated="候选答案\n"+CommandChoice.Describe(all)+(explanation==null?"":"\n说明\n"+explanation);
            if(!log.ExtendChoices(task,firstId,firstRecord,updated,visit,ct,PageRows(all)))return null;
            if(!beforeSend())return null;
            hostApp.sites.Offer(site,firstId,search,all);
            chat.Options=all;chat.ChoosingLink=address;
            return CommandChoice.Encode(firstId,firstContext,all,chat.CanDescribe,paged);
          };
          return initial;
        }
        if(visibleWire!=null)return visibleWire;
        var ready=await Supplement(rows,files).ConfigureAwait(false);
        SetChoices(ready);
        return Finish(ready[0].Value,agent?.Evidence);
      }
      async Task<string> ReadDiscussion(){
        if(knownConsole&&!answer.TrimStart().StartsWith(Discussion.Tag,StringComparison.Ordinal)&&
            !answer.TrimStart().StartsWith(CommandField.AskTag,StringComparison.Ordinal))
          return "!\t未收到可核对的 JS 命令，请重新生成";
        if(chat!=null&&!ValueOnly){
          var note=Discussion.SplitExplanation(ref answer,allowBoth);
          if(note!=null){
            try{explanation=Discussion.CleanReply(note,prompt);}
            catch(ChatFormatError)when(recover){explanation=await Reanswer().ConfigureAwait(false);}
          }
        }
        if(directChoices&&explanation==null)
          choiceLines=CommandChoice.DirectLines(ref answer,prompt,field,appName);
        if(terminalChoices&&answer.Contains(CommandChoice.Tag)){
          string terminalBody=TerminalCommand.Content(answer,null);
          if(terminalBody.StartsWith(CommandChoice.Tag,StringComparison.Ordinal)){
            answer=terminalBody;
            choiceLines=TerminalChoiceRows.Split(ref answer);
          }
        }
        if(chat!=null&&!address&&(!ValueOnly||terminal!=null)){
          if(chat.CanChoose&&choiceLines==null&&(!directChoices||explanation!=null))
            choiceLines=CommandChoice.Split(ref answer,programs:reviewPrograms);
          bool routed=Discussion.Extract(ref answer);
          if(!routed&&!discuss&&answer.Contains(CommandChoice.InfoTag))return "!\t候选简介格式有误，请重试";
          if(sheetReplies&&choiceLines!=null){
            chat.FormulaChoices=CommandChoice.SheetFormulas(ref choiceLines,out chat.RejectedFormula);
            if(chat.FormulaChoices!=null){
              // A field + explanation packet may contain long formulas.
              // Deliver it entirely in chat, never via the 2048-unit pipe.
              if(answer.Contains("[[EEVEE_FIELD"))CommandField.ExtractPurpose(ref answer,true);
              if(explanation!=null){answer=explanation;explanation=null;}
              if(string.IsNullOrWhiteSpace(answer))answer=chat.FormulaChoices.Length>0?
                "请核对公式中的引用，确认后可单独复制。":"未收到可用的公式。";
              routed=true;
            }
          }
          if(choiceLines==null&&!routed&&!discuss&&!answer.TrimStart().StartsWith("[[EEVEE_",StringComparison.Ordinal)&&
             (!CommandField.Accepts(field,answer)||!plainLong&&terminal==null&&!knownConsole&&answer.Length>Writing.ResultLimit))
            routed=true; // Never offer a prose block to a numeric or single-line field.
          if(routed||discuss){
            if(hostApp.profile!=writer)return "!\t"+ModelFailure.Changed;
            discuss=true;
            if(answer.StartsWith(CommandField.AskTag,StringComparison.Ordinal))answer=answer.Substring(CommandField.AskTag.Length);
            var replies=CommandChoice.Parse(choiceLines,field,prompt,search,replies:true,paged:paged);
            SetChoices(chat.FormulaChoices!=null?replies:await Supplement(replies,replies:true,conversation:answer).ConfigureAwait(false));
            if(picks!=null&&string.IsNullOrWhiteSpace(answer))answer="你更想选哪一个？";
            return Finish(Discussion.CleanReply(answer,prompt),agent?.Evidence);
          }
        }
        if(!address&&answer.Contains("[[EEVEE_CHAT"))return "!\t未能识别回答类型，请重试";
        return null;
      }

      async Task<string> ReadFieldAnswer(){
        bool exactProject=chat?.CanChoose==true&&agent!=null&&answer.Contains(CommandChoice.Exact);
        if(exactProject){complete=true;answer=answer.Replace(CommandChoice.Exact,"").Trim();}
        if(explanation!=null||choiceLines!=null||jpeg!=null||agent!=null&&(field==FieldKind.Search||answer.StartsWith(CommandChoice.PeopleTag,StringComparison.Ordinal)))
          purpose=CommandField.ExtractPurpose(ref answer,choiceLines!=null);
        if(directChoices&&ValueOnly&&answer.Contains("[[EEVEE_"))return "!\t候选格式有误，请重新生成";
        if(explanation!=null&&!string.IsNullOrWhiteSpace(answer))
          throw new InvalidOperationException("候选前含有额外文字，未上屏，请重试");
        if(field==FieldKind.Text&&jpeg!=null&&CommandField.Browser(appName)&&answer.TrimStart().StartsWith(CommandField.UrlTag,StringComparison.Ordinal)){
          field=FieldKind.Address;
          answer=answer.TrimStart().Substring(CommandField.UrlTag.Length).Trim();
        }
        if(field==FieldKind.Address&&search!=null)return await ReadNavigation().ConfigureAwait(false);
        var question=CommandField.Clarification(field,answer);
        if(question!=null){
          var replies=CommandChoice.Parse(choiceLines,field,prompt,search,replies:true,paged:paged);
          SetChoices(await Supplement(replies,replies:true,conversation:answer).ConfigureAwait(false));
          if(picks!=null)discuss=true;
          return Finish(question,agent?.Evidence,true);
        }
        if(purpose==CommandChoice.PeoplePurpose&&children.Length>0&&chat?.CanChoose==true){
          var people=agent?.PersonChoices(choiceLines??new[]{answer});
          if(people==null||people.Length==0)
            return Finish("没有从获准的资料中核对到姓名。你想查哪份任务单？",agent?.Evidence,true);
          // Preserve the previous summary fallback for older popups
          // and any roster larger than the message budget.
          picks=paged?CommandChoice.Fit(people,true):ProjectContext.Agent.PersonPopup(people);
          if(people.Length>picks.Length){
            string roster="相关人员 · "+people.Length+" 位\n"+string.Join("\n",people.Select(p=>p.Value+"　"+p.Intro));
            explanation=string.IsNullOrWhiteSpace(explanation)?roster:roster+"\n\n"+explanation;
          }
          return Finish(people[0].Value,agent.Evidence);
        }
        if(agent==null&&ProjectRequest.FileField(purpose)&&!ProjectRequest.Creative(prompt))return UnverifiedProject();
        if(chat?.CanChoose==true&&agent!=null&&ProjectContext.Agent.IsLookup(field,purpose)){
          var terms=choiceLines??new[]{answer};
          var verified=await Task.Run(()=>agent.LookupChoices(terms,purpose,prompt,exactProject,ct),ct).ConfigureAwait(false);
          if(!beforeSend())return "!\t"+ModelFailure.Changed;
          if(verified!=null){
            if(verified.Length==0){
              discuss=true;
              return Finish("没能在当前项目中核对这些名称。你想找哪个模块或版本？",agent.Evidence,true);
            }
            return await Offer(CommandChoice.Fit(verified,paged),true).ConfigureAwait(false);
          }
        }
        if(choiceLines!=null){
          var rows=CommandChoice.Parse(choiceLines,field,prompt,search,scalar:purpose!=null,paged:paged);
          if(rows.Length==0&&explanation!=null){
            discuss=true;
            return Finish(explanation,agent?.Evidence);
          }
          if(rows.Length==0)return "!\t没有适合该输入框的候选，请换个要求再试";
          return await Offer(rows).ConfigureAwait(false);
        }
        if(plainLong&&answer.Length>Writing.Limit)
          return await hostApp.KeepLongResult(answer,"结果超过 20 万字，未填入。",ct,beforeSend).ConfigureAwait(false);
        string text=CommandField.Format(field,answer,prompt,search,purpose!=null,plainLong);
        if(plainLong&&text.Length>Writing.ResultLimit)return Finish(text,agent?.Evidence);
        return await Offer(new[]{new CommandChoice(text)}).ConfigureAwait(false);
      }
    }
  }
}
