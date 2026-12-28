using System;
using System.Threading.Tasks;

namespace EeveeIme {
  // Formatting tags describe the language, never whether a file was requested.
  // This path cannot open a window, save a script or invoke a command.
  internal static class TerminalInline {
    const string Unfit="无法生成可直接填入的单行命令。请精简要求，或明确说「保存为 .ps1」";

    static bool Fits(string host,string line,bool ps,int limit){
      if(!TerminalCommand.SingleLine(line,TerminalCommand.DirectLimit(host,limit)))return false;
      if(host=="CMD")return !ps;
      return host!="终端"||ps||line.Length<=TerminalCommand.CmdLine;
    }

    internal static async Task<string> Prepare(string host,TerminalPayload payload,int limit,
      Func<string,bool,Task<string>> validate,Func<string,Task<string>> rewrite){
      string line=payload.Text;
      bool ps=payload.PowerShell;
      // A short wrapper can already be used verbatim. Only unwrap the exact
      // literal argument form when a mixed host needs a long PowerShell line.
      if(host=="终端"&&!ps&&line.Length>TerminalCommand.CmdLine&&TerminalShell.TryScriptBody(line,out var inner)){
        line=inner;ps=true;
      }
      for(int pass=0;pass<2;pass++){
        if(Fits(host,line,ps,limit)){
          bool script=host=="终端"&&ps||payload.Declared&&host=="Windows PowerShell";
          line=await validate(line,script).ConfigureAwait(false);
          if(Fits(host,line,ps,limit))return line;
        }
        // Recheck a rewritten or repaired value. Never join physical lines,
        // truncate a command, or silently fall through to a file launcher.
        if(pass!=0||rewrite==null)break;
        var single=await rewrite(line).ConfigureAwait(false);
        if(string.IsNullOrWhiteSpace(single)||single.Trim().Equals("NONE",StringComparison.OrdinalIgnoreCase))break;
        payload=TerminalPayload.Read(single,null,limit,conversion:host!="CMD");
        line=payload.Text;ps=payload.PowerShell;
      }
      throw new InvalidOperationException(Unfit);
    }
  }
}
