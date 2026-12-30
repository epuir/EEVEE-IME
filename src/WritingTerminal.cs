using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      string ReadTerminalHeader(){
        if(effectCard&&TerminalVisual.Question(answer) is string inlineQuestion){
          if(!beforeSend())return "!\t"+ModelFailure.Changed;
          return Finish(inlineQuestion,agent?.Evidence,true);
        }
        // Only a complete terminal envelope authorizes command parsing.
        // A missing or partial marker is never a request to run ordinary text.
        const string marker="[[TERMINAL]]";
        if(answer.StartsWith(marker+"\n",StringComparison.Ordinal)||answer.StartsWith(marker+"\r\n",StringComparison.Ordinal)){
          answer=answer.Substring(marker.Length).TrimStart();
        }else{
          if(!beforeSend())return "!\t"+ModelFailure.Changed;
          var question=TerminalCommand.Question(answer);
          if(question!=null)return Finish(question,agent?.Evidence,true);
          if(chat==null||!Discussion.Extract(ref answer))
            return "!\t未确认终端命令格式，未填入或执行。请重新生成";
          discuss=true;
          return Finish(Discussion.CleanReply(answer,prompt),agent?.Evidence);
        }
        if(identifyShell)runShell=TerminalSubmission.ReadShell(ref answer);
        else if(terminalReader&&answer.StartsWith("[[SHELL:",StringComparison.OrdinalIgnoreCase)){
          var shell=TerminalSubmission.ReadShell(ref answer);
          if(shell=="终端"||shell!=runShell)return "!\t模型返回的脚本解释器与 "+runShell+" 不匹配";
        }
        if(runShell=="终端"&&excerpt?.Shell!=null)runShell=excerpt.Shell=="CMD"?"CMD":"Windows PowerShell";
        if(terminal!=null&&!(terminalChoices&&answer.TrimStart().StartsWith(CommandChoice.Tag,StringComparison.Ordinal))&&
           TerminalCommand.Question(answer) is string terminalQuestion){
          if(!beforeSend())return "!\t"+ModelFailure.Changed;
          return Finish(terminalQuestion,agent?.Evidence,true);
        }
        return null;
      }

      bool ManagedPowerShell=>reviewPrograms&&(runShell=="Windows PowerShell"||runShell=="PowerShell 7");
      Task<string> Repair(string role,string input,CancellationToken token){
        // Check the entire outbound repair request, including the diagnostic.
        if(terminal!=null)RequireShareableScript(input);
        return hostApp.service.Chat(writer,role,input,700,token,effort:thinking,canSend:beforeSend,longCommand:terminal!=null,reasoningLevel:level,independent:previewOnly);
      }
      void RequireShareableScript(string text){
        // Managed scripts can originate from terminal context or a desktop
        // draft. Keep the legacy, standalone inline formatter unchanged.
        if(largeProgram&&TerminalRequestPrivacy.IsSensitive(text))
          throw new InvalidOperationException("脚本或诊断可能含敏感信息，已跳过自动修复和转换。");
      }
      async Task<string> ValidateCommand(string command,bool script=false){
        string host=script?"Windows PowerShell":runShell??CocosConsole.Host;
        string label=script&&terminal=="终端"&&!saveScript?"仅 PowerShell":host;
        bool standalone=terminal!=null&&unverified==null;
        if(standalone)unverified=command;
        var checkedText=await TerminalValidation.Preview(host,command,beforeSend,Repair,
          status=>purpose=label+" · "+status,TerminalValidation.CheckMs,ct,terminal==null?limit:shellLimit,
          requireCheck:script||ManagedPowerShell||reviewPrograms&&command.Length>TerminalOption.InlineLimit,
          repairBudget:TerminalValidation.RepairTime(ReasoningPolicy.Budget(writer,thinking)),remainingMs:submission?.RemainingMs,
          progress:submission?.TeamProgress,effect:effectReview).ConfigureAwait(false);
        if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
        if(standalone)unverified=null;
        return checkedText;
      }
      bool ReviewCurrent()=>!ct.IsCancellationRequested&&beforeSend();
      async Task<string> RewriteInline(string original){
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
        RequireShareableScript(original);
        string host=runShell=="终端"?"Windows PowerShell 5.1":runShell;
        string converted=await hostApp.service.Chat(writer,TerminalCommand.InlineRules+
          (ScriptPanel.Marked(original)?"保留开头的 <#EeveePanel:...#> 注释和完整的 ReadDouble 控件绑定。":""),
          "目标："+host+"，上限 "+TerminalCommand.DirectLimit(runShell,shellLimit)+" 字符。原命令如下。\n"+original,
          1152,ct,effort:thinking,canSend:beforeSend,longCommand:longCommand,reasoningLevel:level,independent:previewOnly).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
        return converted;
      }
      async Task RegisterCommands(params CommandChoice[] commands){
        if(previewOnly)throw new InvalidOperationException("桌面预览不能直接注册命令。");
        if(submission==null||!terminalReader)return;
        if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
        var records=commands.Select(x=>EffectRecord.Program(runShell,x.Value,
          string.IsNullOrEmpty(x.Label)?prompt:x.Label,saveScript?scriptHistory:null)).ToArray();
        submission.Launchers=await hostApp.Window.Dispatcher.InvokeAsync(()=>hostApp.RegisterPrograms(terminal,records,ct));
        purpose=(records.Any(row=>ScriptPanel.Marked(row.SavedBody??row.Command))?
          "任务中心可调":"任务中心")+" · 填入后回车运行 · "+purpose;
      }
      async Task<string> PrepareTerminal(string raw,string[] rows,TerminalPayload parsed=null){
        if(!terminalReader)return await ValidateCommand(TerminalCommand.Parse(raw,rows,shellLimit)).ConfigureAwait(false);
        var payload=parsed??TerminalPayload.Read(raw,rows,shellLimit);
        if(ManagedPowerShell&&!payload.PowerShell&&!TerminalChoiceRows.Recognized(payload.Text))
          throw new InvalidOperationException("无法识别独立命令，请核对原文。");
        unverified=payload.Text;
        // A visual may have arrived as a legacy Form with its own
        // settings. Convert once, before validation and registration.
        if(largeProgram&&!saveScript&&!inspecting&&ScriptPanelPolicy.NeedsConversion(prompt,payload.Text)){
          if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
          RequireShareableScript(payload.Text);
          string migrated=await hostApp.service.Chat(writer,ScriptPanelPolicy.Convert,
            "目标："+(runShell=="PowerShell 7"?runShell:"Windows PowerShell 5.1")+"，最多 "+shellLimit+" 字符。\n原命令：\n"+payload.Text,
            1152,ct,effort:thinking,canSend:beforeSend,longCommand:true,reasoningLevel:level,independent:previewOnly).ConfigureAwait(false);
          ct.ThrowIfCancellationRequested();
          if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
          var next=TerminalPayload.Read(migrated,null,shellLimit,conversion:true);
          if(!ScriptPanel.Marked(next.Text))throw new InvalidOperationException("未能把参数放入任务中心，已保留原始代码");
          payload=next;
        }
        if(ScriptPanel.Marked(payload.Text)){
          if(!largeProgram||!payload.PowerShell)throw new InvalidOperationException("可调参数需要任务中心的 PowerShell 脚本");
          if(runShell=="CMD"||runShell=="终端")runShell="Windows PowerShell";
        }
        // The launcher still targets the original terminal. Only switch
        // the independent job for a clearly identified PowerShell body.
        if(largeProgram&&!saveScript&&runShell=="CMD"&&payload.PowerShell&&
           (payload.Declared||payload.Text.Length>TerminalCommand.CmdLine))
          runShell="Windows PowerShell";
        if(largeProgram&&!saveScript&&runShell=="CMD"&&payload.Text.Length>TerminalCommand.CmdLine&&
           TerminalShell.TryScriptBody(payload.Text,out var bodyText)){
          payload=TerminalPayload.Read(TerminalCommand.ScriptTag+bodyText,null,shellLimit);
          runShell="Windows PowerShell";
        }
        if(!saveScript){
          var prepared=await TerminalInline.Prepare(runShell,payload,shellLimit,ValidateCommand,RewriteInline).ConfigureAwait(false);
          if(ScriptPanel.Marked(payload.Text)&&!ScriptPanel.Marked(prepared))
            throw new InvalidOperationException("转成单行时丢失了任务参数，请重新生成");
          unverified=null;
          return prepared;
        }
        string line=payload.Text;
        if(!payload.PowerShell){
          // Unwrap only a single, unambiguous Windows argument. Shell
          // expansion and compound CMD commands still require conversion.
          if(TerminalShell.TryScriptBody(line,out var inner))line=inner;
          else{
            if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
            RequireShareableScript(line);
            string converted=await hostApp.service.Chat(writer,TerminalScript.ConvertRules,
              "上限 "+shellLimit+" 字符，原终端为 "+terminal+"。\n"+line,1152,ct,effort:thinking,canSend:beforeSend,longCommand:true,reasoningLevel:level).ConfigureAwait(false);
            line=TerminalPayload.Read(converted,null,shellLimit,conversion:true).Text;
          }
        }
        string body=await ValidateCommand(line,true).ConfigureAwait(false);
        unverified=null;
        // Waiting for a user must not block ordinary typing or other cards.
        if(shared){hostApp.smart.Release();shared=false;}
        var selected=await hostApp.ReviewScript(body,terminal!="CMD"&&TerminalCommand.SingleLine(body,shellLimit),ReviewCurrent,ct).ConfigureAwait(false);
        if(selected!=body){scriptHistory=body;purpose="已保存脚本 · 仅填入短命令";}
        return selected;
      }
      async Task<string> ReadTerminalAnswer(){
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        if(terminalChoices&&choiceLines?.Length>0&&string.IsNullOrWhiteSpace(answer)){
          var rows=TerminalChoiceRows.Decode(choiceLines);
          if(rows.Length==0)return "!\t未收到完整命令，请重新生成";
          bool preview=reviewPrograms&&TerminalOption.NeedsWindow(rows,scriptPages);
          // Each candidate owns its validation and repair. A failed row
          // must never enter the single-command fallback or receive a ticket.
          var variants=await TerminalOption.ParseChoices(runShell,rows,shellLimit,preview||ManagedPowerShell,beforeSend,ct,
            (text,ps)=>CheckOption(ps?"Windows PowerShell":runShell,text,ps),
            (host,text)=>CheckOption(host,text,true),RewriteInline).ConfigureAwait(false);
          if(previewOnly)return draft.Show(variants);
          var commands=variants.Where(x=>x.Ready).Select(x=>new CommandChoice(x.Text,x.Name)).ToArray();
          if(reviewPrograms&&(preview||commands.Length<variants.Length||TerminalOption.NeedsWindow(commands,scriptPages))){
            // A repair can outgrow the small packet. Retain the checked
            // versions and recheck inline rows against the preview's shell.
            if(!preview&&!ManagedPowerShell)for(int i=0;i<variants.Length;i++){
              if(!beforeSend())throw new InvalidOperationException(ModelFailure.Changed);
              var item=variants[i];
              if(item.Ready)variants[i]=await TerminalOption.Inspect(runShell,item.Text,item.Name,shellLimit,ct,effect:effectReview).ConfigureAwait(false);
            }
            return await hostApp.ReviewPrograms(variants,writer,shellLimit,level,ct,beforeSend,effectReview,thinking).ConfigureAwait(false);
          }
          if(commands.Length==0)return "!\t没有通过校验的完整命令，未填入";
          if(TerminalOption.NeedsWindow(commands,scriptPages))commands=new[]{commands[0]};
          await RegisterCommands(commands).ConfigureAwait(false);
          if(commands.Length==1)return Finish(commands[0].Value,agent?.Evidence);
          picks=commands;
          purpose=submission!=null?"任务中心 · 填入后回车运行":"终端命令 · 只填入，不执行";
          return Finish(picks[0].Value,agent?.Evidence);
        }
        // Repair sees only the candidate and a static diagnostic, never
        // the screenshot, project tools or the conversation history.
        string command;
        try{command=await PrepareTerminal(answer,choiceLines).ConfigureAwait(false);}
        catch(OversizedCommand ex)when(!previewOnly&&largeProgram&&unverified==null){
          return await hostApp.KeepLongResult(ex.Body,"超过本次命令长度上限，未注册为任务，也未执行。",ct,beforeSend).ConfigureAwait(false);
        }
        if(previewOnly)return draft.Show(TerminalOption.Validated(runShell,command,prompt));
        if(reviewPrograms&&command.Length>TerminalOption.InlineLimit){
          var option=TerminalOption.Validated(runShell,command,prompt);
          return await hostApp.ReviewPrograms(new[]{option},writer,shellLimit,level,ct,beforeSend,effectReview,thinking).ConfigureAwait(false);
        }
        await RegisterCommands(new CommandChoice(command)).ConfigureAwait(false);
        return Finish(command,agent?.Evidence);
      }
    }
  }
}
