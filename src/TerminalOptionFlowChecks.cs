#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<TerminalOption> RepairPreviewProbe(TerminalOption item,CancellationToken ct=default)=>
      RepairOption(item,profile,CommandLimit,1,ct);
  }

  internal static partial class Checks {
    static async Task CheckTerminalOptionFlow(ModelService client){
      var old=panel.TestTerminalOptions;
      var prior=client.TestCodex;
      TerminalOption[] items=null;
      string response="",rules="",input="";
      panel.TestTerminalOptions=values=>items=values;
      client.TestCodex=(role,text,image,token,update)=>{
        rules=role;input=text;return Task.FromResult(TerminalReply(role,response));
      };
      const string prefix="$value='",suffix="末尾'; if($value.EndsWith('末尾')){exit 41};exit 42";
      string Program(int size)=>prefix+new string('伊',size-prefix.Length-suffix.Length)+suffix;
      async Task<string> Request(string result,TerminalSubmission submission,bool pages=true){
        response=result;items=null;
        var chat=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=pages,ScriptChoices=pages};
        var wire=await panel.TerminalTurn("powershell.exe","给出不同的输出方案","",submission,chat);
        if(wire==TerminalOption.Previewed){
          Assert(await panel.DeliverChat(chat,wire,CancellationToken.None)==Discussion.Opened&&
            submission.Launchers==null&&!panel.TestHub.HasTasks,"Options: preview dismisses the card without a ticket");
        }
        return wire;
      }
      try{
        var sample=Program(8035);
        var wire=await Request(sample,new TerminalSubmission{Interactive=true});
        Assert(wire==TerminalOption.Previewed&&items?.Length==1&&items[0].Ready&&items[0].Text==sample&&
          rules.Contains(TerminalCommand.ProgramChoices),"Options: 8035-character script reaches the full preview "+wire.Substring(0,Math.Min(60,wire.Length)));
        string maximum=Program(200000);
        const string broken="Write-Output (1 + )";
        wire=await Request(broken,new TerminalSubmission{Interactive=true,RemainingMs=()=>0});
        Assert(wire==TerminalOption.Previewed&&items?.Length==1&&!items[0].Ready&&items[0].Text==broken&&
          items[0].Record==null&&items[0].Error==TerminalValidation.CheckExpired,
          "Options: validation timeout retains original for repair, without a runnable record");
        string Plan(string body,string name)=>body+CommandChoice.InfoTag+name;
        wire=await Request(CommandChoice.Tag+"\n"+Plan(maximum,"完整方案")+"\n"+Plan(broken,"待修复")+"\n"+Plan("Write-Output 42","简短方案"),
          new TerminalSubmission{Interactive=true});
        Assert(wire==TerminalOption.Previewed&&items?.Length==3&&items[0].Ready&&items[0].Text==maximum&&
          !items[1].Ready&&items[1].Record==null&&items[2].Ready,"Options: full 200000, invalid and short alternatives remain separate "+wire.Substring(0,Math.Min(60,wire.Length)));
        var bad=items[1];
        response=TerminalValidation.Patch+"\n1 + )\n1 + 2)";
        var repaired=await panel.RepairPreviewProbe(bad);
        Assert(repaired.Ready&&repaired.Text=="Write-Output (1 + 2)"&&bad.Text==broken&&!bad.Ready&&
          input.EndsWith(broken)&&!input.Contains("末尾")&&!panel.TestHub.HasTasks,
          "Options: repair submits only the selected script, validates the patch and retains original");
        response="[[EEVEE_REPLACEMENT]]\nWrite-Output (3 + )";
        var invalid=await panel.RepairPreviewProbe(bad);
        Assert(!invalid.Ready&&invalid.Record==null,"Options: an invalid full rewrite remains blocked");
        response="[[EEVEE_REPLACEMENT]]\nWrite-Output 42";
        Assert((await panel.RepairPreviewProbe(bad)).Ready,"Options: a complete rewrite is revalidated");
        var home=Path.Combine(folder,"check-long-options-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var record=items[0].Record;
        using(var hub=new EffectHub(folder:home)){
          Assert(hub.UsePreview(record,false)==null&&hub.PreviewStarred(record)&&!hub.HasTasks,
            "Options: starring a full-size option does not launch it");
          Assert(hub.UsePreview(record,true)==null&&hub.HasTasks,"Options: explicit run launches the chosen script");
          for(int i=0;i<180&&hub.JobPid(hub.Snapshot().Single().Id)!=0;i++)await Task.Delay(100);
          Assert(hub.Status(hub.Snapshot().Single())=="退出码 41","Options: 200000-character preview ran through the Unicode tail");
          hub.CloseAllTasks();
        }
        using(var copy=new EffectHub(folder:home)){
          Assert(copy.Favorites().Single().Command==maximum&&copy.Recent().First().Command==maximum,
            "Options: favorite and recent records survive reopening");
        }
        var small=new TerminalSubmission{Interactive=true};
        wire=await Request(CommandChoice.Tag+"\n"+Plan("Write-Output 10","十")+"\n"+Plan("Write-Output 11","十一"),small);
        Assert(items==null&&small.Launchers?.Length==2,"Options: short choices still use inline launchers");
        string Batch(int count,Func<int,string> generate)=>CommandChoice.Tag+"\n"+string.Join("\n",
          Enumerable.Range(1,count).Select(i=>Plan(generate(i),"做法"+i)));
        string Short(int i)=>"Write-Output "+i;
        var inline=new TerminalSubmission{Interactive=true};
        var packet=Batch(12,Short);
        wire=await Request(packet,inline);
        var fields=wire.Split('\t');
        Assert(items==null&&fields.Length==27&&fields[13]=="做法6"&&fields[14]==Short(6)&&fields[26]==Short(12)&&
          inline.Launchers.Length==12&&inline.Launchers.Distinct().Count()==12&&inline.Frame(wire).EndsWith("\n"+wire)&&
          rules.Contains("自主决定数量")&&!rules.Contains("最多 5 个")&&!panel.TestHub.HasTasks,
          "Options: all twelve named commands have distinct tickets in the same order");
        wire=await Request(packet,new TerminalSubmission{Interactive=true},pages:false);
        Assert(wire==TerminalOption.Previewed&&items?.Length==12&&items[5].Text==Short(6),
          "Options: old clients receive the entire batch in the paged local preview");
        wire=await Request(Batch(12,i=>i==6?broken:i==12?maximum:Short(i)),new TerminalSubmission{Interactive=true});
        Assert(wire==TerminalOption.Previewed&&items?.Length==12&&!items[5].Ready&&items[5].Record==null&&
          items[6].Ready&&items[6].Text==Short(7)&&items[11].Text==maximum&&items[11].Ready,
          "Options: invalid second-page command and intact 200000-unit last choice stay distinct");
        int beyond=TerminalSubmission.TicketCapacity+1;
        wire=await Request(Batch(beyond,Short),new TerminalSubmission{Interactive=true});
        Assert(wire==TerminalOption.Previewed&&items?.Length==beyond&&items.Last().Text==Short(beyond)&&!panel.TestHub.HasTasks,
          "Options: larger batches do not exhaust the ticket cache or discard the tail");
        var validated=await TerminalOption.ParseChoices("Windows PowerShell",
          TerminalChoiceRows.Decode(Enumerable.Range(1,8).Select(i=>Plan(Short(i),"候选"+i)).ToArray()),
          TerminalCommand.Limit,false,()=>true,CancellationToken.None,(s,ps)=>Task.FromResult(s==Short(6)?sample:s),null,null);
        var checkedRows=validated.Select(item=>new CommandChoice(item.Text,item.Name)).ToArray();
        Assert(checkedRows.Length==8&&checkedRows[5].Value==sample&&checkedRows.Last().Value==Short(8)&&TerminalOption.NeedsWindow(checkedRows),
          "Options: a correction growing past the inline budget preserves all other options");
        var mixedShort=new TerminalSubmission{Interactive=true};
        wire=await Request(CommandChoice.Tag+"\n1. Write-Output 91\n"+CommandChoice.InfoTag+"单独一行名称"+
          "\nWrite-Output 92\n"+Plan("Write-Output 93",new string('长',80))+"\nWrite-Output 92",mixedShort);
        fields=wire.Split('\t');
        Assert(items==null&&mixedShort.Launchers?.Length==3&&fields.Length==9&&fields[3]=="单独一行名称"&&
          fields[4]==Short(91)&&fields[5]=="方案 2"&&fields[6]==Short(92)&&fields[7]=="方案 3"&&fields[8]==Short(93),
          "Options: recover numbered, detached and oversized captions without putting metadata in the command");
        wire=await Request(CommandChoice.Tag+"\n"+Short(97)+"\n"+Plan("NONE","无命令")+"\n"+Short(98),
          new TerminalSubmission{Interactive=true});
        Assert(wire==TerminalOption.Previewed&&items?.Length==3&&items[0].Ready&&!items[1].Ready&&
          items[1].Record==null&&items[2].Ready,"Options: a malformed short row cannot hide the other commands or receive a ticket");
        var legacy=new TerminalSubmission{Interactive=false};
        wire=await Request(CommandChoice.Tag+"\n"+Short(10)+"\n"+Plan("NONE","空")+"\n"+Short(11),legacy);
        Assert(legacy.Launchers?.Length==2&&CommandChoice.IsPacket(wire)&&!wire.Contains("NONE")&&wire.Contains(Short(11)),
          "Options: legacy callers receive the remaining valid commands in order");
        bool revoked=false;
        var one=TerminalChoiceRows.Decode(new[]{Short(12),Short(13)});
        try{
          await TerminalOption.ParseChoices("Windows PowerShell",one,2000,false,()=>!revoked,CancellationToken.None,
            (text,ps)=>{revoked=true;return Task.FromResult(text);},null,null);
          Assert(false,"Options: stale request must not return even its valid prefix");
        }catch(InvalidOperationException e){Assert(e.Message==CodexText.Changed,"Options: revoking a request cancels the entire batch");}
        using(var cancelled=new CancellationTokenSource()){
          try{
            await TerminalOption.ParseChoices("Windows PowerShell",one,2000,false,()=>true,cancelled.Token,
              (text,ps)=>{cancelled.Cancel();return Task.FromResult(text);},null,null);
            Assert(false,"Options: cancellation must not return a partial batch");
          }catch(OperationCanceledException){Assert(cancelled.IsCancellationRequested,"Options: user cancellation survives row recovery");}
        }
        const string ticks="\u0060\u0060\u0060",block="if ($true) {\n  Write-Output 82\n}";
        int conversions=0;
        client.TestCodex=(role,text,image,token,update)=>{
          if(role!=TerminalCommand.InlineRules)return Task.FromResult(TerminalReply(role,response));
          conversions++;
          Assert(image==null&&text.Contains(block)&&!text.Contains(Short(81))&&!text.Contains(Short(83)),
            "Options: conversion is isolated to the wrapped program");
          return Task.FromResult("if ($true) { Write-Output 82 }");
        };
        foreach(string wrapped in new[]{block,ticks+"powershell\n"+block+"\n"+ticks}){
          wire=await Request(CommandChoice.Tag+"\n"+Plan(Short(81),"前")+"\n"+Plan(wrapped,"中")+"\n"+Plan(Short(83),"后"),
            new TerminalSubmission{Interactive=true});
          Assert(wire==TerminalOption.Previewed&&items?.Length==3&&items.All(x=>x.Ready)&&items[0].Text==Short(81)&&
            items[1].Text=="if ($true) { Write-Output 82 }"&&items[2].Text==Short(83),
            "Options: wrapped PowerShell stays one rechecked option with both neighbours intact");
        }
        Assert(conversions==2,"Options: no second conversion of intact candidates");
      }finally{client.TestCodex=prior;panel.TestTerminalOptions=old;}
    }
  }
}
#endif
