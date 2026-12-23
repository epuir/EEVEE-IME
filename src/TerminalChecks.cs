#if CHECK
using System;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalCommands(ModelService client,Action<bool> toggle){
      var saved=client.TestCodex;
      byte[] frame={1,2,3};
      string prompt="给我一个炫酷的倒计时";
      var power="Write-Host \"a\u0060nb\u0060t$env:OS\"; 1..60 | ForEach-Object { Write-Host '"+new string('=',400)+"' }";
      var cmd="echo "+new string('*',Writing.ResultLimit-5);
      var target=new Native.Target{App="WindowsTerminal.exe",Field=FieldKind.Text};
      Assert(Native.CanInsert(target,cmd)&&!Native.CanInsert(target,cmd+"x")&&!Native.CanInsert(target,"echo OK\r\n")&&
        !Native.CanInsert(new Native.Target{App="notepad.exe"},power),"Terminal: panel insert boundary and existing editor limit");
      foreach(var kind in new[]{FieldKind.Number,FieldKind.Protected,FieldKind.Search,FieldKind.Address,FieldKind.Subject,FieldKind.Chat})
        Assert(TerminalCommand.Host("cmd.exe",kind)==null,"Terminal: keep field restrictions for "+kind);
      Assert(TerminalCommand.Host("mycmd.exe",FieldKind.Text)==null&&TerminalCommand.Host("pwsh.exe.bak",FieldKind.Text)==null,
        "Terminal: require an exact host process");
      int calls=0;
      string answer="",rules="";byte[] received=null;
      Task<string> Probe(string app,Discussion request=null)=>panel.CombinedProbe(request??new Discussion{CanChoose=true,StreamChoices=true},
        app,prompt,FieldKind.Text,frame,CancellationToken.None);
      try{
        toggle(true);
        client.TestCodex=(role,input,image,ct,progress)=>{
          calls++;rules=role;received=image;return Task.FromResult(answer);
        };
        foreach(string app in new[]{"cmd.exe","powershell.exe","pwsh.exe","WindowsTerminal.exe","conhost.exe","openconsole.exe","windowsterminalpreview.exe"}){
          var text=app=="cmd.exe"?cmd:power;
          answer="[[EEVEE_FIELD:命令行]]\n"+text;
          var request=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          int before=calls;
          var result=await Probe(app,request);
          Assert(result.StartsWith("+@\t")&&result.EndsWith("\t"+text,StringComparison.Ordinal)&&result.Length<=2048&&
            !result.Contains("[[EEVEE_")&&calls==before+1&&received==frame&&request.Refill==null&&request.Options==null&&
            rules.Contains("终端命令预览")&&rules.Contains(Writing.VisualInstruction)&&!rules.Contains(CommandChoice.Fill)&&
            !rules.Contains(CommandField.FocusRules),"Terminal: full screenshot and exact long preview for "+app);
        }
        answer="\u0060\u0060\u0060powershell\r\n"+power+"\r\n\u0060\u0060\u0060";
        Assert((await Probe("pwsh.exe")).EndsWith("\t"+power),"Terminal: remove fence but preserve PowerShell escapes and pipes");
        answer=CommandChoice.Enough+"[[EEVEE_FIELD:命令]]\n"+CommandChoice.Tag+"\n"+cmd+CommandChoice.InfoTag+"测试";
        Assert((await Probe("cmd.exe")).EndsWith("\t"+cmd),"Terminal: single legacy candidate bypasses short-value limit");
        answer=power;
        Assert((await Probe("powershell.exe")).EndsWith("\t"+power),"Terminal: untagged command remains byte-for-byte intact");
        foreach(var bad in new[]{cmd+"x","echo 1\necho 2","echo 1\recho 2","echo a\tb","echo a\u2028b","echo a\u202eb",
            "[[EEVEE_FIELD:命令]]","[[EEVEE_FIELD:命令]]echo a[[EEVEE_URL]]","[[EEVEE_FIELD:broken!]]echo a",
            CommandChoice.Tag+"\necho 1\necho 2","\u0060\u0060\u0060cmd\necho a\necho b\n\u0060\u0060\u0060"}){
          answer=bad;
          Assert((await Probe("cmd.exe")).StartsWith("!\t"),"Terminal: reject overflow, control characters, mixed markers or multiple commands");
        }
        answer=CommandField.AskTag+"这是 CMD 还是 PowerShell？";
        Assert((await Probe("windowsterminal.exe")).StartsWith("?@\t"),"Terminal: ambiguous shell remains a question");
        answer=Discussion.Tag+"这条消息显示了剩余时间。";
        var chat=new Discussion{CanChoose=true};
        Assert(await Probe("cmd.exe",chat)==Discussion.Opened&&chat.Answer.Contains("剩余时间"),"Terminal: explanations remain in chat");
        answer="[[EEVEE_FIELD:名称]]"+new string('x',301);
        Assert((await Probe("notepad.exe")).StartsWith("!\t无法确认字段内容")&&rules.Contains(CommandField.FocusRules),
          "Terminal: unchanged 300-unit ordinary field validation");
      }finally{client.TestCodex=saved;toggle(false);}
    }
  }
}
#endif
