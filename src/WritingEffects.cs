using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    // Both command surfaces honor the planner's original deadline, settings,
    // role grants and cancellation. Only the caller decides how to preview the result.
    async Task<(string Command,int Parts)> BuildTeam(ModelProfile writer,string proposal,string prompt,int limit,int level,
        Thinking thinking,Func<bool> current,Action<string> progress,bool shareable,long elapsed,CancellationToken ct){
      bool Active()=>terminalTeams&&writer.ContextEnabled&&current();
      if(progress==null||!Active())throw new InvalidOperationException("终端协作未启用或设置已变化，未生成任务。");
      using(var work=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        work.CancelAfter((int)Math.Max(1,ModelFailure.TerminalCapMs-elapsed));
        try{
#if CHECK
          if(TestTeamAsk!=null)return await new TerminalTeam(limit,Active,progress,TestTeamAsk).Run(proposal,prompt,work.Token).ConfigureAwait(false);
#endif
          return await TerminalTeam.Generate(writer,proposal,prompt,limit,level,Active,progress,work.Token,
#if CHECK
            model:service,
#endif
            allowPartners:shareable,thinking:thinking).ConfigureAwait(false);
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested&&work.IsCancellationRequested){
          throw new InvalidOperationException("协作已满 30 分钟，未生成不完整的任务。请精简要求后重试");
        }
      }
    }

    sealed partial class CommandTurn {
      Task<string> CheckOption(string host,string code,bool strict)=>
        TerminalValidation.Preview(host,code,beforeSend,Repair,status=>purpose=host+" · "+status,
          TerminalValidation.CheckMs,ct,TerminalCommand.DirectLimit(host,shellLimit),requireCheck:strict,
          repairBudget:TerminalValidation.RepairTime(ReasoningPolicy.Budget(writer,thinking)),remainingMs:submission?.RemainingMs,progress:submission?.TeamProgress,effect:effectReview);
      async Task<string> ReadEffects(){
        runShell=visualHost;
        async Task<string> RefillVisual(string role,string input){
          if(submission.RemainingMs!=null&&submission.RemainingMs()<5000)return "";
          submission.TeamProgress?.Invoke("补充特效方案");
          return await hostApp.service.Chat(writer,role,input,ProgramTokens,ct,effort:thinking,canSend:CanReanswer,longCommand:true,independent:previewOnly,
            reasoningLevel:level,teamProgress:n=>submission.TeamProgress?.Invoke("补充方案 · "+n+" 字")).ConfigureAwait(false);
        }
        var batch=await visual.Generate(answer,runShell,shellLimit,CanReanswer,ct,
          (host,code)=>CheckOption(host,code,true),RewriteInline,RefillVisual).ConfigureAwait(false);
        if(!CanReanswer())return "!\t"+ModelFailure.Changed;
        if(batch.Ask!=null){
          purpose="特效 · 请补充";
          return Finish(batch.Ask,agent?.Evidence,true);
        }
        var options=batch.Items;
        if(previewOnly&&options.Length==0&&batch.Failed?.Length>0)return draft.Show(batch.Failed);
        if(options.Length==0)return "!\t"+(batch.Error??"当前模型未返回完整特效脚本，请重试或补充需求");
        if(previewOnly)return draft.Show(options);
        // Do not truncate a checked batch that needs the full review window.
        if(options.Sum(o=>o.Text.Length+o.Name.Length+2)+100>TerminalSubmission.EffectLimit)
          return await hostApp.ReviewPrograms(options,writer,shellLimit,level,ct,beforeSend,effectReview,thinking).ConfigureAwait(false);
        var commands=options.Select(o=>new CommandChoice(o.Text,o.Name)).ToArray();
        submission.Launchers=await hostApp.Window.Dispatcher.InvokeAsync(()=>{
          if(!CanReanswer())throw new InvalidOperationException(ModelFailure.Changed);
          return hostApp.RegisterPrograms(terminal,options.Select(o=>o.Record).ToArray(),ct);
        });
        if(!CanReanswer())return "!\t"+ModelFailure.Changed;
        if(commands.Length>1){
          picks=commands;submission.EffectPacket=true;
          purpose="特效 · 单击填入，回车运行";
        }else purpose="特效 · 仅一项通过校验，确认填入";
        return Finish(commands[0].Value,agent?.Evidence);
      }

      async Task<string> GenerateTeam(){
        if(!answer.TrimStart().StartsWith(TerminalTeamPlan.Tag,StringComparison.Ordinal))return "!\t协作计划格式不完整，请重新生成";
        if(teamStatus==null||!beforeSend())return "!\t终端协作未启用或窗口已变化，未生成任务";
        var generated=await hostApp.BuildTeam(writer,answer.Trim(),prompt,shellLimit,level,thinking,beforeSend,teamStatus,
          PlainRequest&&search?.Used!=true,requestTime.ElapsedMilliseconds,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        runShell="Windows PowerShell";
        var joined=await PrepareTerminal(TerminalCommand.ScriptTag+generated.Command,null).ConfigureAwait(false);
        if(previewOnly)return draft.Show(TerminalOption.Validated(runShell,joined,generated.Parts==1?"单人生成":generated.Parts+" 个模块已合并"));
        await RegisterCommands(new CommandChoice(joined)).ConfigureAwait(false);
        purpose=(generated.Parts==1?"已转单人生成":generated.Parts+" 个模块已合并")+" · "+purpose;
        return Finish(joined,agent?.Evidence);
      }

      async Task<string> ScheduleTask(){
        var proposal=answer.Trim();
        if(!proposal.StartsWith(EffectPlan.Tag,StringComparison.Ordinal))return "!\t任务指令格式不完整，请重新生成";
        var action=EffectPlan.Parse(proposal.Substring(EffectPlan.Tag.Length).Trim(),terminal,liveTasks);
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        string launch=await hostApp.Window.Dispatcher.InvokeAsync(()=>hostApp.RegisterTask(action,terminal,shellLimit,ct));
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        scriptHistory="终端任务候选（待用户执行）："+action.Command;
        purpose=action.Label+" · 填入后回车";
        return Finish(launch);
      }
    }
  }
}
