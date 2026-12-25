using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Short-lived evidence for one request. Never put raw output into the
  // dialogue book, use it as a command, or try to resolve paths from it.
  internal sealed class TerminalExcerpt {
    internal string Text="",Shell;
    internal bool Error,Redacted,Sensitive;
    const int Rows=100,Limit=8000;
    static Regex Rule(string pattern)=>new Regex(pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,
      TimeSpan.FromMilliseconds(50));
    static readonly Regex prompt=Rule(
      @"^\s*(?:\([^()]{1,64}\)\s*)?(?:(?<ps>PS)(?:\s+[^>]{1,512})?|[a-z]:[\\/][^>]{0,512})>+(?<body>.*)$");
    static readonly Regex error=Rule(
      @"\b(?:\w*(?:Error|Exception)|Traceback|CategoryInfo|FullyQualifiedErrorId|fatal|failed|failure|denied|unauthorized)\b"+
      @"|\b(?:not recognized|not found|cannot find|cannot be loaded|no such file|does not exist|unexpected token|"+
      @"incorrect syntax|syntax of the command|exit code\s*[:=]?\s*[1-9])\b|^npm ERR!"+
      @"|报错|错误|异常|失败|不是内部或外部命令|无法将|无法识别|不能识别|找不到|无法加载|拒绝访问|未能|不存在|语法不正确|无效的参数");
    static readonly Regex success=Rule(@"\b0\s*(?:errors?|failures?|failed)\b|(?<!\d)0\s*(?:个|条)?\s*(?:错误|异常|失败)|\bno errors?\b");
    static readonly Regex home=Rule(@"(?:[a-z]:)?[\\/](?:Users|Documents and Settings|home)[\\/][^\\/<>|:*?""'\r\n]+");
    static readonly Regex keyStart=Rule(@"-{3,}BEGIN [A-Z0-9 ]{0,48}PRIVATE KEY");
    static readonly Regex keyEnd=Rule(@"-{3,}END [A-Z0-9 ]{0,48}PRIVATE KEY");
    static readonly Regex secret=Rule(
      @"\bEEVEE-IME\.exe|--task\b|\b[0-9a-f]{32,}\b|\b(?:AKIA|ASIA)[A-Z0-9]{16}\b|"+
      @"(?:authorization|cookie|access[_ -]?key|api[_ -]?key|token|password|passwd|passphrase|secret|private[_ -]?key|密码|"+
      @"密钥|验证码|口令)['""\]]{0,4}\s*[:=：]|(?:^|\s)(?:--?(?:token|password|passwd|secret|api-key|user)|/p|/pass)\b"+
      @"|\b(?:Bearer|Basic)\s+\S|(?:https?|ssh|ftp)://[^\s/]{1,256}@|https?://[^\s?]{1,512}\?\S+|"+
      @"(?<![A-Za-z0-9_])(?:gh[pousr]_|github_pat_|sk-|eyJ|xox[baprs]-)[A-Za-z0-9_.-]{7,}"+
      @"|(?<![A-Za-z0-9+/=_-])[A-Za-z0-9+/=_-]{64,}");
    static readonly Regex nextValue=Rule(@"(?:authorization|cookie|token|password|passwd|passphrase|secret|api[_ -]?key|密钥|密码|验证码|口令)['""\]]{0,4}\s*[:=：]\s*['""]?$|--task\s*$");
    static readonly Regex wrapped=Rule(@"--task\s+[a-f0-9]{32}|\b[0-9a-f]{32}\s+run\b|"+
      @"(?:(?<![\w-])(?:gh[pousr]_|github_pat_|sk-|eyJ|xox[baprs]-)[A-Za-z0-9_.-]{7,}"+
      @"|\b(?:Basic|Bearer)\s+[A-Za-z0-9+/=_.-]+)(?=$|['"";,)])");
    static readonly Regex unsafeControls=Rule(
      @"(?:\x1b\]|\x9d)[^\x07\x1b\r\n]*(?:\x07|\x1b\\)?|(?:\x1b\[|\x9b)[0-?]*[ -/]*[@-~]|[\p{Cf}\x00-\x08\x0b\x0c\x0e-\x1f\x7f-\x9f]");

    // Replace the complete sensitive line. Removing just a recognized prefix
    // can leave the rest of a shell-quoted value or a PEM block exposed.
    void Scrub(string[] lines,bool[] masked){
      int key=-1;
      bool next=false;
      for(int i=0;i<lines.Length;i++){
        var line=lines[i];
        if(i>0){
          // The console can wrap an opaque launcher ticket or token at
          // the right edge. Look across the boundary, not across the pane.
          var prior=lines[i-1];
          var end=prior.Substring(Math.Max(0,prior.Length-96));
          var joint=end+line.Substring(0,Math.Min(96,line.Length));
          for(var m=wrapped.Match(joint);m.Success&&m.Index<end.Length;m=m.NextMatch()){
            if(m.Index+m.Length<=end.Length)continue;
            masked[i-1]=masked[i]=true;
            break;
          }
        }
        if(keyStart.IsMatch(line))key=i;
        bool hide=masked[i]||key>=0||next||secret.IsMatch(line)||TerminalRequestPrivacy.IsSensitive(line);
        next=next&&line.Length==0||nextValue.IsMatch(line);
        if(keyEnd.IsMatch(line)){
          // A clipped buffer may start in the middle of a key.
          if(key<0)for(int j=0;j<i;j++)masked[j]=true;
          key=-1;hide=true;
        }
        if(hide){masked[i]=true;Redacted=Sensitive=true;continue;}
        lines[i]=home.Replace(line,"[用户目录]");
        if(lines[i]!=line)Redacted=true;
      }
    }
    static string Cut(string value,int a,int b){
      if(a>0&&char.IsLowSurrogate(value[a]))a++;
      if(b<value.Length&&char.IsHighSurrogate(value[b-1]))b--;
      return value.Substring(a,b-a);
    }
    static string Compact(string text,int anchor){
      if(text.Length<=Limit)return text;
      const string omitted=" …[中间已省略]… ";
      if(anchor>=2200&&anchor<text.Length-3500)
        return Cut(text,0,1800)+omitted+Cut(text,anchor-400,anchor+2900)+omitted+Cut(text,text.Length-2800,text.Length);
      int head=anchor>=text.Length-3500?2400:4200;
      return Cut(text,0,head)+omitted+Cut(text,text.Length-7900+head,text.Length);
    }
    internal static TerminalExcerpt From(string raw)=>From(raw,true);
    internal static TerminalExcerpt From(string raw,bool preferError){
      if(string.IsNullOrWhiteSpace(raw))return null;
      var result=new TerminalExcerpt();
      try{
        // Bound work independently of the accessibility provider. A partial
        // first line is not a reliable command or a safe credential boundary.
        if(raw.Length>65536){
          int at=raw.IndexOfAny(new[]{'\r','\n'},raw.Length-65536);
          if(at<0)return new TerminalExcerpt{Sensitive=true,Redacted=true};
          raw=raw.Substring(at+1);
        }
        raw=unsafeControls.Replace(raw,"").Replace("\r\n","\n").Replace('\r','\n').TrimEnd();
        if(raw.Length==0)return null;
        var lines=raw.Split('\n');
        if(lines.Length>Rows)lines=lines.Skip(lines.Length-Rows).ToArray();
        int n=lines.Length;
        var starts=new List<int>();
        var shells=new string[n];
        var emptyPrompt=new bool[n];
        for(int i=0;i<n;i++){
          lines[i]=lines[i].TrimEnd();
          var hit=prompt.Match(lines[i]);
          if(!hit.Success)continue;
          shells[i]=hit.Groups["ps"].Success?"PowerShell":"CMD";
          emptyPrompt[i]=string.IsNullOrWhiteSpace(hit.Groups["body"].Value);
          if(i==n-1)result.Shell=shells[i];
          starts.Add(i);
        }
        bool[] masked=new bool[n];
        result.Scrub(lines,masked);
        // Drop the current empty prompt (and any empty prompts above it).
        while(n>0){
          if(string.IsNullOrWhiteSpace(lines[n-1])){n--;continue;}
          if(!emptyPrompt[n-1])break;
          n--;starts.RemoveAt(starts.Count-1);
        }
        int start=0,end=n,anchor=-1;
        for(int k=starts.Count-1;k>=Math.Max(0,starts.Count-3);k--){
          int a=starts[k],b=k==starts.Count-1?n:starts[k+1];
          if(result.Shell!=null&&shells[a]!=result.Shell||shells[a]!=shells[starts.Last()]||k<starts.Count-1&&n-b>24)break;
          if(k==starts.Count-1)start=a;
          int at=FindError(a+1,b);
          if(at>=0){start=a;end=b;anchor=at;break;}
          if(!preferError)break;
        }
        if(starts.Count==0){
          // Without a reliable prompt, prefer the final diagnostic. Preserve
          // the start of a nearby traceback, but not arbitrary older output.
          for(int i=n-1;i>=0;i--)if(IsError(i)){anchor=i;break;}
          start=anchor>=0?Math.Max(0,anchor-5):Math.Max(0,n-20);
          for(int i=anchor-1;i>=Math.Max(0,anchor-40);i--){
            if(!lines[i].TrimStart().StartsWith("Traceback (",StringComparison.Ordinal))continue;
            start=Math.Max(0,i-1);break;
          }
        }else if(result.Shell!=null&&result.Shell!=shells[starts.Last()])end=0;
        bool IsError(int i)=>!masked[i]&&error.IsMatch(success.Replace(lines[i],""));
        int FindError(int a,int b){
          for(int i=a;i<b;i++)if(IsError(i))return i;
          return -1;
        }
        var output=new StringBuilder();
        int offset=-1;
        bool visible=false;
        for(int i=start;i<end;i++){
          if(masked[i]&&i>start&&masked[i-1])continue;
          if(i==anchor)offset=output.Length;
          if(!masked[i]&&!string.IsNullOrWhiteSpace(lines[i]))visible=true;
          if(output.Length>0)output.Append('\n');
          output.Append(masked[i]?"[已隐藏敏感行]":lines[i]);
        }
        if(!visible)return result.Sensitive?result:null;
        result.Text=Compact(output.ToString().TrimEnd(),offset);
        result.Error=anchor>=0;
        return result;
      }catch(RegexMatchTimeoutException){
        return new TerminalExcerpt{Sensitive=true,Redacted=true};
      }
    }
  }
}
