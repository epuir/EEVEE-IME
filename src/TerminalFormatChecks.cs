#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckPowerShellFormats(ModelService client){
      const string prompt="我想要3d的效果的2d的效果不好";
      const string ticks="\u0060\u0060\u0060";
      string Fence(string value,string language="PowerShell")=>ticks+language+"\r\n"+value+"\r\n"+ticks;
      string sample="[Console]::WriteLine('3D "+new string('旋',9200)+" 终点🌟')";
      var host="WindowsTerminal.exe";
      var cmd="echo "+new string('A',9000);
      foreach(string valid in new[]{"[Console]::WriteLine('三维')","1..10 | ForEach-Object { $_ }","& { Write-Output '3D' }",
          "# comment\r\n$points = @(1,2,3)","Get-Date","Write-Output (1 + )","[Console]::WriteLine("})
        Assert(TerminalShell.LooksPowerShell(valid),"PS format: structural recognition includes repairable PowerShell");
      foreach(string other in new[]{"echo abc","echo \"$(Get-Date)\"","NONE","这是完整代码","cmd /c echo hi",
          "pwsh -Command \"Write-Output 1\"","powershell.exe -NoProfile -c \"Get-Date\""})
        Assert(!TerminalShell.LooksPowerShell(other),"PS format: do not guess from text, CMD or embedded programs");
      foreach(string extra in new[]{" -File x.ps1"," -Command \"Write-Output '%TEMP%'\"",
          " -Command \"Get-Date\" && echo next"," -Command \"Get-Date\" > out.txt",
          " -ExecutionPolicy RemoteSigned -c \"Get-Date\""," -Command \"Write-Output '!val!'\""})
        Assert(!TerminalShell.TryScriptBody("powershell.exe"+extra,out _),"PS format: do not discard flags, expansion or shell operations");
      var source="powershell.exe -NoProfile -Command \""+sample+"\"";
      Assert(TerminalShell.TryScriptBody(source,out var inner)&&inner==sample,"PS format: exact single Windows argument round-trip");
      var original=client.TestCodex;
      string home=Path.Combine(folder,"ps-format-"+Guid.NewGuid().ToString("N"));
      string first="",converted="";
      TerminalScript preview=null;
      int conversions=0;
      TerminalChoice choice=TerminalChoice.Direct;
      panel.TestScriptFolder=home;
      panel.TestScriptChoice=script=>{preview=script;return choice;};
      bool save=false;
      Task<string> Probe(string app,string snapshot=null){
        preview=null;
        return panel.EditProbe(app,snapshot,prompt+(save?"，保存为 .ps1":""));
      }
      try{
        client.TestCodex=(role,text,image,ct,progress)=>{
          if(role==TerminalCommand.InlineRules){
            conversions++;
            Assert(text.EndsWith(cmd,StringComparison.Ordinal)&&image==null,"PS format: isolated single-line fallback receives just the command");
            return Task.FromResult(converted);
          }
          if(role==TerminalValidation.RepairRules)return Task.FromResult(TerminalValidation.Patch+"\n1 + )\n1 + 2)");
          return Task.FromResult(TerminalReply(role,first));
        };
        var forms=new[]{sample,Fence(sample),"生成的脚本如下。\n"+Fence(sample,"ps1")+"\n请先预览。",
          Fence("[[eevee_ps1]]\r\n"+sample),"[[EEVEE_PS1]]\n"+Fence(sample,""),source,
          "完整的 PowerShell 脚本如下：\r\n"+sample,Fence(source,"ps1")};
        foreach(var format in forms){
          first=format;
          var result=await Probe(host);
          Assert(conversions==0&&preview==null&&result.EndsWith("\t"+sample,StringComparison.Ordinal),
            "PS format: 3D request recovers a direct long candidate locally, no dialog or conversion");
        }
        first=cmd;
        foreach(var format in forms){
          converted=format;
          int before=conversions;
          string result=await Probe(host);
          Assert(conversions==before+1&&preview==null&&result.EndsWith("\t"+sample,StringComparison.Ordinal),
            "PS format: inline retry accepts the same direct candidate with or without a tag or fence");
        }
        foreach(var bad in new[]{"NONE","未能转换","This cannot be converted",Fence("我无法完成转换"),Fence(sample)+"\r\n"+Fence("Get-Date"),
            Fence("Get-Date","js"),ticks+"PS1\nGet-Date","Write-Output 'x'\u202e","Write-Output 'x'\0",Fence("NONE")}){
          converted=bad;
          Assert((await Probe(host)).StartsWith("!\t")&&preview==null&&!Directory.Exists(home),
            "PS format: ambiguous, unsupported, incomplete or invisible text cannot be saved");
        }
        first=Fence("Write-Output 42");save=true;
        choice=TerminalChoice.Cancel;
        Assert((await Probe("cmd.exe")).StartsWith("!\t")&&preview?.Body=="Write-Output 42"&&!preview.CanDirect,
          "PS format: a short standalone PS script is not pasted literally into CMD");
        save=false;
        Assert((await Probe("powershell.exe")).EndsWith("\tWrite-Output 42",StringComparison.Ordinal)&&preview==null,
          "PS format: a simple PS command stays directly usable in PowerShell");
        string multiline="$label=@'\r\n3D 旋转\r\n'@\r\n# 保留注释和缩进\r\n\tWrite-Output $label";
        first=Fence(multiline);save=true;
        choice=TerminalChoice.Direct;
        Assert((await Probe(host)).StartsWith("!\t")&&preview?.Body==multiline&&!preview.CanDirect&&!Directory.Exists(home),
          "PS format: a multiline here-string never flows directly to a terminal");
        choice=TerminalChoice.Save;
        first=FieldEdit.Replace+"\r\n原命令\r\n"+Fence(multiline);
        var reply=await Probe("cmd.exe","S原命令");
        try{
          Assert(preview!=null&&reply=="!E\tR\t原命令\t"+preview.Launcher&&File.ReadAllText(preview.Destination)==multiline&&
            TerminalCommand.SingleLine(preview.Launcher),"PS format: keep CRLF and indentation, only replace with an approved file launcher");
        }finally{if(preview!=null)File.Delete(preview.Destination);}
        Assert((await Probe(host,"S不匹配")).StartsWith("!\t")&&preview==null,
          "PS format: never offer to save after stale selection");
        choice=TerminalChoice.Cancel;
        first=Fence("$v=1\nWrite-Output (1 + )");
        await Probe(host);
        Assert(preview?.Body=="$v=1\nWrite-Output (1 + 2)"&&!preview.CanDirect,
          "PS format: recheck a local repair without flattening the script");
      }finally{
        panel.TestScriptFolder=null;panel.TestScriptChoice=null;client.TestCodex=original;
      }
    }
  }
}
#endif
