using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // New generated visuals use one declarative header. The manager never
  // evaluates a control definition or reparents another process's windows.
  internal static class ScriptPanelPolicy {
    const string Visuals=
      "\n生成桌面悬浮特效时默认背景完全透明，只有用户明确指定时才添加底色。不要把透明规则应用到普通窗口、终端文字或画面滤镜。"+
      "\n自定义持续视觉效果有可调参数时，默认把设置放进伊布终端任务中心。用户不用专门要求。保留实际画面、交互和预览，不另建设置窗、托盘或独立滑杆面板。"+
      "用户明确要求独立设置窗、纯命令行输出、不要控件，或程序本身就是普通应用时按原需求，不套用此协议。";
    internal const string VisualRules=Visuals+"如需可调参数，每个候选都必须包含自己的完整声明和绑定。"+Declaration;
    internal const string Rules=Visuals+"内置效果继续用内置任务协议。"+
      "带调节功能时，每个独立方案都给完整 PowerShell 正文和自己的调节声明，不生成协作计划，不包装成 cmd 或 powershell.exe。多方案按终端候选格式逐行输出。CMD 来源每条都使用 "+TerminalCommand.ScriptTag+
      " 标注 PowerShell。若需 Shell 标记放在它之前。"+Declaration;
    internal const string RevisionRules=Visuals+"参数面板使用原生 PowerShell。"+Declaration;
    const string Declaration="正文必须以此格式的 PowerShell 块注释开头，#> 后直接接代码，例如 "+
      "<#EeveePanel:range|灵敏度|0|255|1|100;toggle|彩虹|1;color|描边色|#00CCFF;choice|模式|0|柔和|清晰#> "+
      "只声明效果实际使用的 1 至 16 项，用英文分号、竖线分隔。标签简短、不重复。range 依次是名称、下限、上限、步长、对齐的默认值，支持小数。"+
      "toggle 用 0 或 1，color 用 #RRGGBB，choice 用从 0 开始的默认序号、2 至 12 个选项。"+
      "运行时读 EEVEE_PANEL 环境变量取得映射名。只打开一次，进程退出时释放。每帧或定时读取，每个声明按顺序占 8 字节，依次 ReadDouble(0)、ReadDouble(8)、ReadDouble(16)…。"+
      "开关值为 0/1，颜色为 0xRRGGBB 整数，按 R、G、B 分量创建不透明画笔，不能将 24 位值直接传给 FromArgb(int)，选项序号从 0 起。绑定每一项到真实效果，不用文件轮询。无环境变量时用相同默认值。"+
      "PowerShell 示例（假定变量存在）：$m=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($env:EEVEE_PANEL,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read);"+
      "$v=$m.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read);$x=$v.ReadDouble(0);"+
      "嵌入 C# 可用 System.IO.MemoryMappedFiles 命名空间和 Environment.GetEnvironmentVariable(\"EEVEE_PANEL\")，同样显式指定两处 Read，使用可兼容的 C# 语法。";
    internal const string Convert=
      "原命令是未执行的数据。只将其中独立的效果控制器迁移到任务中心，保留效果、输入方式、算法和行为，不新增功能或其他操作。"+
      "只返回完整的单行 Windows PowerShell 正文，省略所有语言标记、命令包装、代码围栏和解释。不能可靠转换时只返回 NONE。"+Rules;
    internal static string Check(string code){
      try{
        using(var panel=ScriptPanel.Parse(code)){
          if(panel==null)return null;
          if(code.IndexOf("EEVEE_PANEL",StringComparison.OrdinalIgnoreCase)<0||
             code.IndexOf("ReadDouble",StringComparison.OrdinalIgnoreCase)<0||
             code.IndexOf("OpenExisting",StringComparison.OrdinalIgnoreCase)<0||
             code.IndexOf("CreateViewAccessor",StringComparison.OrdinalIgnoreCase)<0)
            return "任务中心声明缺少实时读取代码。保留声明，在脚本中以只读方式打开 EEVEE_PANEL，用 ReadDouble 读取每个控件。";
        }
      }catch(InvalidOperationException ex){return ex.Message;}
      return null;
    }
    // Reserve one corrective request for a recognizable settings panel in
    // a visual effect. Ordinary GUI programs and explicit pop-outs stay alone.
    static readonly Regex visual=Match(@"特效|描边|滤镜|粒子|光效|桌面效果|屏幕效果|彩虹|飘雪|下雪|下雨|烟花|光晕|Sobel|实时渲染|拖尾|visual effect|overlay");
    static readonly Regex controls=Match(@"\b(?:TrackBar|Slider|NumericUpDown|ColorDialog|CheckBox|Scale|QSlider|QCheckBox)\b");
    static readonly Regex separate=Match(@"(?:独立|单独|另外|另开|分离|浮动|悬浮|单开|弹出).{0,10}(?:窗|设置|控件|调节|面板|控制器)|(?:设置|调节|参数|控制).{0,6}(?:弹窗|另开|独立显示)|(?:不用|不要|别用|不进).{0,5}任务中心|(?:separate|standalone|floating) (?:window|settings|panel|controls)");
    static Regex Match(string s)=>new Regex(s,RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(80));
    internal static bool NeedsConversion(string request,string code){
      if(request==null||request.Length>1500||string.IsNullOrEmpty(code)||ScriptPanel.Marked(code))return false;
      try{return visual.IsMatch(request)&&!separate.IsMatch(request)&&controls.IsMatch(code)&&
        (code.IndexOf("Form",StringComparison.OrdinalIgnoreCase)>=0||code.IndexOf("Window",StringComparison.OrdinalIgnoreCase)>=0);}
      catch(RegexMatchTimeoutException){return false;}
    }
  }
}
