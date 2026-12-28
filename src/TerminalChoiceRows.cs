using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Decode only the terminal CHOICES payload. Never infer alternatives from a
  // free-form answer, split on shell operators, or paste a label into code.
  internal static class TerminalChoiceRows {
    const string Info=CommandChoice.InfoTag;
    static readonly Regex number=new Regex(@"\A(?:[-*•]|\d{1,3}[.)、])[ \t]+");
    static readonly Regex native=new Regex(@"\A(?:[a-z0-9_.-]+\.exe|cmd|powershell|pwsh|python\d*|py|node|git|npm|dotnet|ping|ipconfig|netstat|tasklist|whoami|ver|echo|dir|type|set|start|where|tree|systeminfo|cls|cd|mkdir|copy|move|findstr)(?:[ \t./]|\z)",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex fence=new Regex(@"\A(?<ticks>\x60{3}|~{3})[ \t]*[\w-]*\z");

    // Only recover a wrapped PowerShell statement if a labelled boundary
    // closes the statement. Do not turn its inner lines into alternatives.
    static bool Incomplete(string text){
      if(text.Length>TerminalCommand.Limit||TerminalShell.HasDirective(text))return false;
      System.Management.Automation.Language.Parser.ParseInput(text,out _,out var errors);
      return errors.Any(e=>e.IncompleteInput);
    }

    internal static string[] Split(ref string answer){
      int at=answer.IndexOf(CommandChoice.Tag,StringComparison.Ordinal);
      if(at<0)return null;
      var lines=answer.Substring(at+CommandChoice.Tag.Length).Replace("\r\n","\n").Split('\n');
      answer=answer.Substring(0,at).Trim();
      var rows=new List<string>();int scanned=-1;
      for(int i=0;i<lines.Length;i++){
        var line=lines[i].Trim();
        if(line.Length==0||line==CommandChoice.Tag)continue;
        // An isolated caption belongs to the preceding complete candidate.
        if(line.StartsWith(Info,StringComparison.Ordinal)){
          if(rows.Count>0&&rows[rows.Count-1].IndexOf(Info,StringComparison.Ordinal)<0)rows[rows.Count-1]+=line;
          continue;
        }
        var block=fence.Match(line);
        if(block.Success){
          int start=i++;
          string ticks=block.Groups["ticks"].Value;
          while(i<lines.Length&&lines[i].Trim()!=ticks&&!lines[i].Trim().StartsWith(ticks+Info,StringComparison.Ordinal))i++;
          if(i==lines.Length){
            // Keep an unterminated block non-runnable. Do not extract its body as commands.
            rows.Add(string.Join("\n",lines,start,i-start));break;
          }
          string end=lines[i].Trim().Substring(ticks.Length);
          if(end.Length==0&&i-start>2&&Enumerable.Range(start+1,i-start-1).All(k=>lines[k].Contains(Info))){
            for(int k=start+1;k<i;k++)rows.Add(lines[k].Trim());
            continue;
          }
          string body=string.Join("\n",lines,start+1,i-start-1);
          int mark=body.IndexOf(Info,StringComparison.Ordinal);
          if(mark>=0&&mark>body.LastIndexOf('\n')){
            end=body.Substring(mark);body=body.Substring(0,mark);
          }
          line=lines[start].Trim()+"\n"+body+"\n"+ticks+end;
        }else{
          if(line==TerminalCommand.ScriptTag&&i+1<lines.Length)line+=lines[++i].Trim();
          if(i>scanned&&i+1<lines.Length&&!line.Contains(Info)&&Incomplete(line)){
            int last=i+1;
            while(last<lines.Length&&!lines[last].Contains(Info)&&!fence.IsMatch(lines[last].Trim()))last++;
            scanned=last;
            if(last<lines.Length&&lines[last].Contains(Info)){
              string joined=line+"\n"+string.Join("\n",lines,i+1,last-i);
              string code=joined.Substring(0,joined.IndexOf(Info,StringComparison.Ordinal));
              if(code.Length<=TerminalCommand.Limit&&!TerminalShell.HasDirective(code)&&!Incomplete(code)){
                line=joined;i=last;
              }
            }
          }
        }
        rows.Add(line);
      }
      return rows.ToArray();
    }

    internal static bool Recognized(string text)=>native.IsMatch(text)||TerminalShell.LooksPowerShell(text)||TerminalShell.ExplicitScript(text);

    internal static CommandChoice[] Decode(string[] lines){
      var rows=new List<CommandChoice>();
      var index=new Dictionary<string,int>(StringComparer.Ordinal);
      foreach(var raw in lines){
        var line=raw.Trim();
        int mark=line.IndexOf(Info,StringComparison.Ordinal);
        var code=(mark<0?line:line.Substring(0,mark)).TrimEnd();
        if(code.Length==0)continue;
        var prefix=number.Match(code);
        if(prefix.Success&&Recognized(code.Substring(prefix.Length)))code=code.Substring(prefix.Length);
        string label="";
        if(mark>=0){
          // Duplicate delimiters are metadata, never part of the executable.
          foreach(string part in line.Substring(mark+Info.Length).Split(new[]{Info},StringSplitOptions.RemoveEmptyEntries)){
            CommandChoice.TakeIntro(Info+part,out var candidate);
            if(CommandChoice.Clean(candidate,30)&&!candidate.Contains(">")){label=candidate;break;}
          }
        }
        if(index.TryGetValue(code,out var prior)){
          if(rows[prior].Label.Length==0&&label.Length>0)rows[prior]=new CommandChoice(code,label);
          continue;
        }
        index.Add(code,rows.Count);
        rows.Add(new CommandChoice(code,label));
      }
      return rows.ToArray();
    }
  }
}
