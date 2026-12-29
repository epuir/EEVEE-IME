#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalInline(ModelService client){
      const string mixed="WindowsTerminal.exe",cmd="cmd.exe";
      const string prefix="& { Write-Output '",tail="尾🌟' }";
      // Reproduce the length and shape of the reported script without any
      // user data or executable window code. No text is sent to a terminal.
      string body=prefix+new string('演',23688-prefix.Length-tail.Length)+tail;
      string first=TerminalCommand.ScriptTag+body,rewrite="NONE";
      var saved=client.TestCodex;
      var directory=Path.Combine(folder,"inline-"+Guid.NewGuid().ToString("N"));
      panel.TestScriptFolder=directory;
      int reviews=0,rewrites=0,calls=0;
      panel.TestScriptChoice=script=>{reviews++;return TerminalChoice.Cancel;};
      Task<string> Probe(string app=mixed,string prompt="做一个特效",string snapshot=null)=>panel.EditProbe(app,snapshot,prompt);
      try{
        client.TestCodex=(rules,text,image,ct,progress)=>{
          calls++;
          if(rules==TerminalCommand.InlineRules){
            rewrites++;
            Assert(image==null&&!text.Contains("做一个特效")&&!text.Contains("原窗口"),
              "Terminal inline: single-line rewrite has no image or request history");
            return Task.FromResult(rewrite);
          }
          return Task.FromResult(TerminalReply(rules,first));
        };
        var wire=await Probe();
        Assert(body.Length==23688&&wire.StartsWith("+@\t")&&wire.Contains("仅 PowerShell")&&
          wire.EndsWith("\t"+body,StringComparison.Ordinal)&&wire==PanelApp.FitReply(wire,true,terminal:true)&&
          calls==1&&reviews==0&&!Directory.Exists(directory),
          "Terminal inline: 23688-unit PowerShell goes straight to a complete candidate in one call");
        first=FieldEdit.Replace+"\n旧命令\n"+TerminalCommand.ScriptTag+body;
        Assert(await Probe(mixed,"替换之前的命令，不保存脚本","S旧命令")=="!E\tR\t旧命令\t"+body&&reviews==0,
          "Terminal inline: confirm editing separately, no file prompt");
        first="echo "+new string('a',8187);rewrite="echo ok";
        Assert((await Probe(cmd)).EndsWith("\techo ok")&&rewrites==1&&reviews==0,
          "Terminal inline: too long for CMD requests one shorter candidate");
        rewrite=first;
        Assert((await Probe(cmd)).StartsWith("!\t")&&rewrites==2&&reviews==0,
          "Terminal inline: no repeated conversion, truncation or saving an oversized CMD result");
        first=TerminalCommand.ScriptTag+"Write-Output 42";rewrite="echo 42";
        Assert((await Probe(cmd)).EndsWith("\techo 42")&&rewrites==3,
          "Terminal inline: do not insert raw PowerShell into a known CMD host");
        first="Write-Output 1\nWrite-Output 2";rewrite="Write-Output 1; Write-Output 2";
        Assert((await Probe()).EndsWith("\t"+rewrite)&&rewrites==4,
          "Terminal inline: multiline becomes a rechecked single-line candidate without file I/O");
        rewrite=first;
        Assert((await Probe()).StartsWith("!\t")&&rewrites==5,"Terminal inline: reject multiline retry");
        first="Write-Output 'password=example'\nWrite-Output 1";
        rewrite=first.Replace("\n","; ");
        Assert((await Probe()).EndsWith("\t"+rewrite,StringComparison.Ordinal)&&rewrites==6&&reviews==0,
          "Terminal inline: generated password-like strings survive a checked single-line rewrite");
        string options=CommandChoice.Tag+"\nGet-Process | Select-Object -First 3"+CommandChoice.InfoTag+
          "前三项\nGet-Process | Sort-Object CPU"+CommandChoice.InfoTag+"按 CPU 排序";
        first=options;
        var chat=new Discussion{CanChoose=true,CanDescribe=true};
        wire=await panel.CombinedProbe(chat,mixed,"给我两种查看进程的命令",FieldKind.Text,null,CancellationToken.None);
        Assert(wire.StartsWith("~@\t")&&wire.Length<=2048&&chat.Options?.Length==2&&chat.Options[0].Label=="前三项"&&
          chat.Options[0].Value=="Get-Process | Select-Object -First 3"&&chat.Options[1].Value=="Get-Process | Sort-Object CPU"&&
          PanelApp.FitReply(wire,true,terminal:true)==wire,
          "Terminal inline: named alternatives keep each pipeline and only its own command");
        first=options.Replace("Get-Process | Sort-Object CPU","Get-Process | Select-Object -First 3");
        Assert((await Probe()).EndsWith("\tGet-Process | Select-Object -First 3")&&reviews==0&&!Directory.Exists(directory),
          "Terminal inline: duplicate alternatives collapse into one complete command without saving");
        first=options.Replace("Get-Process | Select-Object -First 3",body);
        var oversizedList=await Probe();
        Assert(oversizedList.StartsWith("+@\t")&&oversizedList.EndsWith("\t"+body,StringComparison.Ordinal)&&
          PanelApp.FitReply(oversizedList,true,terminal:true)==oversizedList&&reviews==0,
          "Terminal inline: a long first choice uses the single-command frame without clipping");
        first=TerminalCommand.ScriptTag+"Write-Output 42";
        Assert((await Probe("powershell.exe","帮我保存脚本")).StartsWith("!\t")&&reviews==1&&!Directory.Exists(directory),
          "Terminal inline: explicit save request opens confirmation even for a short PowerShell line");
      }finally{
        panel.TestScriptFolder=null;panel.TestScriptChoice=null;client.TestCodex=saved;
      }
    }
  }
}
#endif
