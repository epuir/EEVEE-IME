using System.Text.RegularExpressions;

namespace EeveeIme {
  // This gates the save dialog, never a write. Only the current user's request
  // can opt in. A PowerShell fence or [[EEVEE_PS1]] describes a format.
  internal static class TerminalSaveIntent {
    const RegexOptions Options=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static readonly Regex ambiguous=new Regex(
      @"[?？""'“”‘’「」『』\x60$#{}]|\[\[EEVEE_|示例|例如|比如|举例|请问|怎么|如何|为什么|是否|如果|假如|吗(?:$|[，。,])|"+
      @"(?:不|别|勿|禁止|无需|避免|取消)[^。，,；;\r\n]{0,14}(?:保存|另存|生成|创建|写入|文件)|(?:只|仅)(?:要|需)?(?:输出|给|显示|预览|返回)|"+
      @"\b(?:no|not|never|without|avoid|only|how|why|example|if|explain)\b",Options);

    const string psFile=@"(?:[a-z0-9_.-]{1,64}\.ps1|\.?ps1)(?:脚本)?(?:文件)?";
    const string script=@"(?:powershell|ps|终端)?(?:脚本(?:文件)?|命令|代码|"+psFile+@")";
    const string item=@"(?:这|该|当前|刚才的|生成的)?(?:个|段|条|份)?"+script;
    const string target=@"(?:一个|一份)?(?:"+script+@"|文件)";
    // Match requests at clause boundaries. A joined instruction like
    // “做个倒计时保存为文件” must name the save format at the end.
    static readonly Regex chinese=new Regex(
      @"(?:\A|[，。,；;\r\n]|并且?|然后|顺便)(?:请你?|麻烦|帮我|替我|给我|我想要?|我要|再|直接|也|先){0,4}(?:"+
      @"(?:保存|另存)(?:为|成|到|至)?(?:"+item+@"|"+target+@")"+
      @"|(?:把|将)?(?:"+item+@"|它)(?:保存|另存)(?:下来|(?:为|成|到|至)"+target+@")?"+
      @"|(?:生成|创建|写成)(?:一个|一份|个)?(?:(?:\.?ps1|powershell|ps)?脚本文件|\.?ps1文件)"+
      @"|(?:写|做|生成|创建|制作|实现)[^,，。！!；;\r\n：:]{1,96}(?<!图片|日志|排布|输出|结果)(?:保存|另存)(?:为|成)"+target+@")"+
      @"(?:(?:到|在|至)(?:本地|桌面))?(?:吧|一下)?(?=\z|[，。！,；;!\r\n])",Options);
    const string file=@"(?:(?:a|the)\s+)?(?:[\w.-]{1,64}\.ps1|\.?ps1(?:\s+file)?|(?:powershell\s+)?script(?:\s+file)?|file)";
    static readonly Regex english=new Regex(
      @"(?:\A|[,.;!\r\n]|\band\b|\bthen\b)[ \t]*(?:please\s+)?(?:"+
      @"save\s+(?:(?:the|this|my)\s+)?(?:(?:powershell\s+)?script|command)(?:\s+(?:as|to)\s+"+file+@")?"+
      @"|save\s+"+file+@"|(?:save|write)\s+(?:(?:this|it)\s+)?(?:as|to)\s+"+file+
      @"|(?:create|generate|write)\s+(?:a\s+)?(?:\.?ps1(?:\s+file)?|(?:powershell\s+)?script\s+file))\s*(?=\z|[,.!;])",Options);

    internal static bool Requested(string prompt){
      if(string.IsNullOrWhiteSpace(prompt))return false;
      var text=prompt.Trim();
      var compact=Regex.Replace(text,@"[ \t　]+","");
      return !ambiguous.IsMatch(text)&&!ambiguous.IsMatch(compact)&&(chinese.IsMatch(compact)||english.IsMatch(text));
    }
  }
}
