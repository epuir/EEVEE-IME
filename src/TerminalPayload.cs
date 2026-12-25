using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Remove presentation wrappers only. Preserve the actual program, including
  // here-strings, comments, quotes, indentation and line endings.
  internal sealed class TerminalPayload {
    static readonly Regex marker=new Regex(@"\A\[\[[ \t]*EEVEE_PS1[ \t]*\]\][ \t\r\n]*",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex invalid=new Regex(@"\r(?!\n)|[\p{Cc}-[\r\n\t]]|[\p{Cf}\p{Zl}\p{Zp}]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]",
      RegexOptions.CultureInvariant);
    static readonly Regex fence=new Regex(@"(?m)^[ \t]*(?<ticks>\x60{3}|~{3})[ \t]*(?<lang>[a-zA-Z0-9_-]*)[ \t]*\r?$");
    // A short caption immediately before a program is presentation text.
    // Never discard an arbitrary executable line to recover a later command.
    static readonly Regex caption=new Regex(@"\A[\p{L}][\p{L}\p{Nd} ，、,（）()]{1,80}[:：][ \t]*\r?\n");
    internal readonly string Text;
    internal readonly bool Declared;
    internal readonly bool Inline;
    internal readonly bool PowerShell;
    TerminalPayload(string value,bool declared,bool powerShell){
      Text=value;Declared=declared;PowerShell=powerShell;
      Inline=TerminalCommand.SingleLine(value);
    }
    internal static bool ValidScript(string value,int limit=TerminalCommand.Limit)=>
      !string.IsNullOrWhiteSpace(value)&&value.Length<=limit&&!invalid.IsMatch(value)&&
      value.IndexOf("[[EEVEE_",StringComparison.OrdinalIgnoreCase)<0&&
      value.IndexOf("\u0060\u0060\u0060",StringComparison.Ordinal)<0;

    static bool StripMarker(ref string raw){
      var tag=marker.Match(raw);
      if(!tag.Success)return false;
      raw=raw.Substring(tag.Length);
      return true;
    }

    internal static TerminalPayload Read(string raw,string[] choices,int limit,bool conversion=false){
      string value=TerminalCommand.Content(raw,choices).TrimStart('\uFEFF');
      var heading=caption.Match(value);
      if(heading.Success){
        string rest=value.Substring(heading.Length);
        if(marker.IsMatch(rest)||TerminalShell.LooksPowerShell(rest))value=rest;
      }
      bool declared=StripMarker(ref value);
      var blocks=fence.Matches(value);
      bool surrounding=false,psFence=false,cmdFence=false;
      if(blocks.Count>0){
        if(blocks.Count!=2||blocks[0].Groups["ticks"].Value!=blocks[1].Groups["ticks"].Value||
           blocks[1].Groups["lang"].Length!=0)
          throw new InvalidOperationException("请只提供一段完整的终端代码，未保存");
        var open=blocks[0];var close=blocks[1];
        switch(open.Groups["lang"].Value.ToLowerInvariant()){
          case "powershell":case "pwsh":case "ps1":case "ps":psFence=true;break;
          case "cmd":case "dos":case "bat":case "batch":cmdFence=true;break;
          case "":case "shell":case "console":case "text":break;
          default:throw new InvalidOperationException("代码语言与终端不匹配，未保存");
        }
        string outside=value.Substring(0,open.Index)+value.Substring(close.Index+close.Length);
        surrounding=!string.IsNullOrWhiteSpace(outside);
        if(outside.IndexOf("[[EEVEE_",StringComparison.OrdinalIgnoreCase)>=0||
           outside.Contains("\u0060\u0060\u0060"))throw new InvalidOperationException("代码块外有额外指令，未保存");
        int start=open.Index+open.Length+1;
        value=value.Substring(start,close.Index-start).TrimEnd('\r','\n');
        declared|=StripMarker(ref value);
      }
      if(value.Length>limit)throw new InvalidOperationException("命令超过 "+limit+" 个字符，未截断。请缩短命令或调整设置");
      if(!ValidScript(value,limit)||value.Trim().Equals("NONE",StringComparison.OrdinalIgnoreCase)||
         (cmdFence&&declared))
        throw new InvalidOperationException("没有可核对的完整命令，未保存。请提供目标终端和具体需求");
      bool inline=TerminalCommand.SingleLine(value,limit);
      bool ps=!cmdFence&&TerminalShell.LooksPowerShell(value);
      // An explicit format helps disambiguate shells, but a bare paragraph
      // must never be mistaken for the program after a conversion.
      if(surrounding&&!ps&&!declared&&!psFence)
        throw new InvalidOperationException("未能确认说明中的脚本，请只提供一段 PowerShell 代码");
      if(!inline&&!ps&&!declared&&!psFence)
        throw new InvalidOperationException("多行内容需为可识别的 PowerShell 脚本，未填入");
      if(!ps&&(conversion||declared||psFence)){
        if(TerminalShell.TryScriptBody(value,out var body)&&ValidScript(body,limit))
          return new TerminalPayload(body,true,true);
        // A language hint by itself does not make an explanation into code.
        if(!TerminalShell.ExplicitScript(value))
          throw new InvalidOperationException("未取得可核对的 PowerShell 脚本，未保存。请补充目标或改用聊天");
      }
      return new TerminalPayload(value,declared||psFence,ps||declared||psFence);
    }
  }
}
