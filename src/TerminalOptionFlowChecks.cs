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
        rules=role;input=text;return Task.FromResult(response);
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
        var checkedRows=await TerminalInline.Choices("Windows PowerShell",
          Enumerable.Range(1,8).Select(i=>Plan(Short(i),"候选"+i)).ToArray(),TerminalCommand.Limit,
          (s,ps)=>Task.FromResult(s==Short(6)?sample:s));
        Assert(checkedRows.Length==8&&checkedRows[5].Value==sample&&checkedRows.Last().Value==Short(8)&&TerminalOption.NeedsWindow(checkedRows),
          "Options: a correction growing past the inline budget preserves all other options");
      }finally{client.TestCodex=prior;panel.TestTerminalOptions=old;}
    }
  }
}
#endif
