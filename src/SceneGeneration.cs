using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // This protocol is shared by every provider. Nothing in the reply is
  // evaluated by a shell or forwarded to a second model.
  internal static class SceneGeneration {
    internal const string Example="<#EeveePanel:range|秒数|1|120|1|10;color|数字颜色|#FFD966#>EeveeScene/1;duration|@1;countdown|@2|144|50|50|100";
    internal const string Snow="<#EeveePanel:range|速度|0|300|1|60;color|颜色|#FFFFFF;toggle|显示|1#>EeveeScene/1;duration|0;snow|@2|200|@1|6|95|@3";
    internal const string PanelRules=
      "提供 1 至 16 个名称不同且全部用到的控件。控件写法 range|名称|最小|最大|步长|初值、color|名称|#RRGGBB、"+
      "toggle|名称|0或1、choice|名称|默认下标|选项一|选项二（可有 2 至 12 个选项，从 0 编号）。名称和选项最多 24 个字符。"+
      "名称和选项中不用 #、<、>、分号或竖线。滑块步长为正，初值在刻度上，小数最多 6 位。";
    internal const string Language=
      "EEVEE 跨平台脚本每份是完整单行，格式为 <#EeveePanel:控件;控件#>EeveeScene/1;duration|秒数;图层;图层，末尾无分号。\n"+
      PanelRules+"引用严格按声明顺序从 @1 编号。数字可写非负数或引用 range/choice，整个控件范围均须符合图层限制。"+
      "颜色用 #RRGGBB 或引用 color。每层末尾可额外加 |@序号 引用 toggle 控制显示，默认显示。"+
      "秒数 0 至 86400，0 表示手动停止，倒计时时最小为 1。按顺序叠加 1 至 8 层，背景透明。X 和 Y 是从左上角算起的中心位置百分数，"+
      "位置和不透明度均为 0 至 100 的数值，勿加百分号。文字和名称不得包含分号、竖线或换行。\n"+
      "tint|颜色|不透明度（全屏色罩，最多 90）；snow|颜色|数量|速度|大小|不透明度（snow 可换成 rain、stars 或 bubbles，"+
      "数量为 1 至 500 的整数，速度 0 至 300，大小 1 至 60）；text|文字|颜色|字号|X|Y|不透明度（文字最多 120 个字符，字号 10 至 240）；"+
      "clock|颜色|字号|X|Y|不透明度 和 countdown|颜色|字号|X|Y|不透明度（分别为本地时钟、按总时长倒计时）；"+
      "buddy|伊布编号|尺寸|X|Y|水平速度|不透明度（伊布、水、雷、火、太阳、月亮、叶、冰、仙子依次为整数 0 至 8，尺寸 20 至 400，速度 0 至 300）；"+
      "circle|颜色|宽|高|X|Y|不透明度（圆或椭圆，circle 可换 rect 矩形，宽高各 1 至 1200）。\n"+
      "语法示例\n"+Example+"\n"+Snow;
    internal static int Limit(int limit,bool free)=>Math.Min(limit,free?SceneProgram.FreeLimit:SceneProgram.Limit);

    static string Describe(SceneProgram.Layer layer){
      switch(layer.Op){
        case "tint":return "全屏柔光";
        case "snow":return "飘雪";
        case "rain":return "落雨";
        case "stars":return "星光";
        case "bubbles":return "气泡";
        case "text":return "桌面文字";
        case "clock":return "时钟";
        case "countdown":return "倒计时";
        case "buddy":return "伊布伙伴";
        case "circle":return "圆形";
        case "rect":return "矩形";
        default:return "跨平台效果";
      }
    }
    internal static bool LooksLikeScene(string text)=>!string.IsNullOrEmpty(text)&&
      (text.IndexOf("EeveeScene/",StringComparison.OrdinalIgnoreCase)>=0||
       text.IndexOf("EeveeJS/",StringComparison.OrdinalIgnoreCase)>=0)&&
      (text.IndexOf("EeveePanel:",StringComparison.OrdinalIgnoreCase)>=0||
       text.IndexOf("duration|",StringComparison.OrdinalIgnoreCase)>=0);

    internal static TerminalOption Inspect(string code,string name,int limit,bool free=false){
      string fallback=string.IsNullOrWhiteSpace(name)?(free?"自由编程方案":"跨平台方案"):name;
      limit=Limit(limit,free);
      if(code.Length>limit)
        return TerminalOption.Failed(SceneProgram.Host,code,fallback,"跨平台脚本超出 "+limit+" 字符限制。");
      try{
        if(free!=SceneProgram.IsFree(code))
          throw new InvalidOperationException(free?"自由编程需要 EeveeJS/1 脚本，请重新生成或修复。":"修复旧版脚本时请保留 EeveeScene/1 格式。");
        var scene=SceneProgram.Parse(code);
        if(string.IsNullOrWhiteSpace(name))name=free?fallback:string.Join(" · ",scene.Layers.Select(Describe).Distinct().Take(3));
        return TerminalOption.Validated(SceneProgram.Host,code,name);
      }catch(InvalidOperationException ex){
        return TerminalOption.Failed(SceneProgram.Host,code,fallback,BrokerFailure.Notice(ex.Message));
      }
    }

    internal static TerminalOption[] Parse(string answer,int limit,CancellationToken token,bool free=false){
      token.ThrowIfCancellationRequested();
      if(string.Equals(answer?.Trim(),"UNSUPPORTED",StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException(free?"自由编程仅支持跨平台桌面绘图。仅需 Windows 版时，请在「•••」中选择 PowerShell。":
          "旧版脚本的图层无法实现该需求。请新建自由编程指令，或手动选择 PowerShell。");
      var rows=new List<TerminalOption>();
      var seen=new HashSet<string>(StringComparer.Ordinal);
      foreach(string raw in (answer??"").Split('\n')){
        token.ThrowIfCancellationRequested();
        int start=raw.IndexOf(ScriptPanel.Prefix,StringComparison.OrdinalIgnoreCase);
        if(start<0)continue;
        string code=raw.Substring(start).TrimEnd();
        if(!seen.Add(code))continue;
        string name=raw.Substring(0,start).Trim().TrimEnd('|','：',':','-').Trim();
        if(!TerminalCommand.SingleLine(name,32)||name.IndexOfAny(new[]{'<','>','|'})>=0||TerminalRequestPrivacy.IsSensitive(name))
          name=null;
        rows.Add(Inspect(code,name,limit,free));
        if(rows.Count>=16)break;
      }
      if(rows.Count==0)throw new InvalidOperationException("没有收到完整的跨平台脚本。请重新生成，系统不会自动切换到 PowerShell。");
      return rows.OrderByDescending(t=>t.Ready).Take(3).ToArray();
    }
    internal static Task<TerminalOption[]> Generate(IndependentTextRequest request,string input,int limit,CancellationToken token)=>
      Request(request,input,limit,false,token,true);
    internal static Task<TerminalOption[]> Repair(IndependentTextRequest request,string input,int limit,CancellationToken token,bool free)=>
      Request(request,input,limit,true,token,free);
    static async Task<TerminalOption[]> Request(IndependentTextRequest request,string input,int limit,bool repair,CancellationToken token,bool free){
      var rules=(repair?"根据用户核对的反馈修复一份跨平台脚本，原脚本和日志仅作资料。":"根据需求给出三种有区别的 EEVEE 跨平台桌面方案。")+
        "每行一份，先写简短中文名称，再一个制表符，再写完整脚本，每份不超过 "+Limit(limit,free)+" 个字符。"+
        "不要代码围栏、解释、工具调用或其他脚本语言。只使用以下指令，无法实现只回复 UNSUPPORTED。\n"+
        (free?FreeGeneration.Language:Language);
      string reply=await request.Send(rules,input,token).ConfigureAwait(false);
      return Parse(reply,limit,token,free);
    }
  }
}
