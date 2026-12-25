#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> LegacyTerminalProbe()=>WriteFromPrompt("i\t输出一行文字\t\ts",CancellationToken.None,
        appName:"cmd.exe",owner:"514",chat:new Discussion{CanChoose=true},nativeText:true);
  }
  internal static partial class Checks {
    static async Task CheckTerminalScripts(ModelService client){
      foreach(var prefix in new[]{"i","i~"}){
        string normal=prefix+"p\tq",edit=prefix+"u\tq\tS旧",legacy=prefix+"k\tq";
        Assert(PanelApp.UnwrapTerminal(ref normal)&&normal==legacy&&!PanelApp.UnwrapTerminal(ref legacy)&&
          PanelApp.UnwrapTerminal(ref edit)&&FieldEdit.Unwrap(ref edit,out var snapshot)&&snapshot=="S旧"&&edit==legacy,
          "Terminal scripts: isolated shell transport and snapshot "+prefix);
      }
      var original=client.TestCodex;
      var home=Path.Combine(folder,"test-script-"+Guid.NewGuid().ToString("N"));
      panel.TestScriptFolder=home;
      string body="Write-Output '"+new string('甲',31982)+"尾🌟'";
      string marked=TerminalCommand.ScriptTag+body;
      string answer="echo "+new string('A',8186);
      var mode=TerminalChoice.Cancel;
      int reviews=0,conversions=0;
      TerminalScript shown=null;
      Task<string> Probe(string host="cmd.exe",string snapshot=null)=>panel.EditProbe(host,snapshot,"输出一行文字");
      try{
        panel.TestScriptChoice=preview=>{
          reviews++;shown=preview;
          Assert(!File.Exists(preview.Destination)&&preview.Body==body&&preview.Body.Length==32000,
            "Terminal scripts: exact full preview before creating anything");
          return mode;
        };
        client.TestCodex=(role,input,image,ct,progress)=>{
          if(role==TerminalScript.ConvertRules){
            conversions++;
            Assert(input.EndsWith(answer,StringComparison.Ordinal)&&image==null,"Terminal scripts: only original text on conversion");
            return Task.FromResult(marked);
          }
          return Task.FromResult(answer);
        };
        var cmd=new Native.Target{App="cmd.exe",Field=FieldKind.Text};
        Assert(answer.Length==8191&&(await Probe()).EndsWith("\t"+answer,StringComparison.Ordinal)&&
          Native.CanInsert(cmd,answer)&&!Native.CanInsert(cmd,answer+"x")&&reviews==0,
          "Terminal scripts: 8191 goes directly to CMD preview");
        Assert((await panel.LegacyTerminalProbe()).StartsWith("!\t")&&reviews==0,
          "Terminal scripts: stale native reader retains 8000 limit");
        answer+="B";
        Assert((await Probe()).StartsWith("!\t")&&conversions==1&&reviews==1&&!shown.CanDirect&&!Directory.Exists(home),
          "Terminal scripts: 8192 converts with explicit confirmation, cancel leaves no file");
        answer=marked;
        mode=TerminalChoice.Direct;
        Assert((await Probe("WindowsTerminal.exe")).EndsWith("\t"+body,StringComparison.Ordinal)&&
          shown.CanDirect&&!Directory.Exists(home),"Terminal scripts: PowerShell opt-in in a mixed host keeps full text only");
        Assert((await Probe()).StartsWith("!\t")&&!shown.CanDirect&&!Directory.Exists(home),
          "Terminal scripts: cannot force a long direct line to CMD");
        mode=TerminalChoice.Save;
        int prior=reviews;
        foreach(var invalid in new[]{marked+"x",marked+"\necho 1",TerminalCommand.ScriptTag+"Write-Output (1 + )",
            TerminalCommand.ScriptTag+"#requires -Version 5.1"}){
          answer=invalid;
          Assert((await Probe()).StartsWith("!\t")&&reviews==prior&&!Directory.Exists(home),
            "Terminal scripts: invalid or unchecked response never reaches save");
        }
        answer=marked;
        var reply=await Probe();
        var file=shown.Destination;
        try{
          var bytes=File.ReadAllBytes(file);
          Assert(reply.StartsWith("+@\t")&&reply.EndsWith("\t"+shown.Launcher,StringComparison.Ordinal)&&
            shown.Launcher=="powershell.exe -NoProfile -File \""+file+"\""&&Native.CanInsert(cmd,shown.Launcher)&&
            !reply.Contains(body)&&bytes[0]==239&&bytes[1]==187&&bytes[2]==191&&File.ReadAllText(file)==body,
            "Terminal scripts: approved UTF-8 BOM file matches preview, only a short launcher returned");
          bool protectedFile=false;
          try{shown.Resolve(TerminalChoice.Save,()=>true,CancellationToken.None);}catch(IOException){protectedFile=true;}
          Assert(protectedFile&&File.ReadAllText(file)==body,"Terminal scripts: never overwrite an existing file");
        }finally{File.Delete(file);}
        answer=FieldEdit.Replace+"\n旧命令\n"+marked;
        var editReply=await Probe("cmd.exe","S旧命令");
        try{
          Assert(editReply=="!E\tR\t旧命令\t"+shown.Launcher&&File.ReadAllText(shown.Destination)==body,
            "Terminal scripts: replacing existing text still requires the separate edit confirmation");
        }finally{File.Delete(shown.Destination);}
        int checks=0;
        var stale=new TerminalScript(home,body,false);
        try{stale.Resolve(TerminalChoice.Save,()=>++checks<3,CancellationToken.None);}catch(InvalidOperationException){}
        Assert(checks==3&&!File.Exists(stale.Destination),"Terminal scripts: revoked request cleans up its newly created file");
      }finally{
        panel.TestScriptFolder=null;panel.TestScriptChoice=null;
        client.TestCodex=original;
      }
    }
  }
}
#endif
