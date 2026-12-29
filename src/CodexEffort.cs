using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // The order is shared with the native card and the saved REG_DWORD.
  // Snapshot the preference per request. Never set a process-wide "current"
  // level: concurrent completions and instructions can use different workers.
  internal static partial class ReasoningPolicy {
    internal static readonly string[] Labels={"自动","Low","Medium","High","Ultra"};
    static readonly string[] names={null,"low","medium","high","ultra"};
    static volatile int preference;
    internal static int Default {
      get=>preference;
      set=>preference=value>=0&&value<Labels.Length?value:0;
    }
    internal static string Wire(int level){
      if(level<1||level>=names.Length)throw new ArgumentOutOfRangeException(nameof(level));
      return names[level];
    }
    // The wrapper is opt-in. Legacy clients must never receive a status frame.
    internal static bool Unwrap(ref string message,out int? choice){
      choice=null;
      if(!message.StartsWith("i~E",StringComparison.Ordinal))return true;
      if(message.Length<8||message[3]<'0'||message[3]>'4'||message[4]!='\t'||message[5]!='i')return false;
      choice=message[3]-'0';
      message=message.Substring(5);
      return true;
    }

    // Estimate the work from this request only, before attaching model rules,
    // unrelated history, retrieved text or page contents. Ultra is opt-in.
    static readonly Regex technical=new Regex(@"代码|脚本|函数|算法|调试|报错|编译|性能|重构|实现|优化|故障|数据库|架构|设计方案|\b(?:powershell|javascript|typescript|python|sql|debug|refactor|implement|optimi[sz]e|algorithm|architecture)\b|\x60{3}",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex analysis=new Regex(@"排查|推理|分析|论证|证明|推导|复现|根因|跨库|比较|对比|核对|验证|权衡|审查|评估|审计|\b(?:analy[sz]e|compare|verify|diagnose|investigate|prove|audit|review)\b",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static int Resolve(int? choice,string prompt,bool program,bool image,bool documents,bool address,bool history){
      int selected=choice??Default;
      if((selected>=1&&selected<Labels.Length)||CatalogCode(selected))return selected;
      string text=prompt??"";
      if(documents||text.Length>900)return 3;
      bool inspect=analysis.IsMatch(text);
      if(technical.IsMatch(text)||inspect&&(program||history||image||text.Length>60))return 3;
      if(address&&!inspect&&text.Length<=90)return 1;
      if(program||history||inspect||text.Length>120)return 2;
      var intent=Writing.Classify(text);
      if(intent==Writing.Intent.Inspection)return 2;
      if(!image&&intent==Writing.Intent.Draft)return 1;
      return image||intent==Writing.Intent.Question||text.Length>48?2:1;
    }
  }
}
