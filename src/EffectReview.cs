using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using System.Threading;

namespace EeveeIme {
  // A generation policy, never a restriction on existing/edited files. Use the
  // user's request (not the model's labels) to allow an intentional backdrop.
  internal sealed class EffectReview {
    internal const string Prefix="特效检查：";
    internal readonly bool Batch,Requested;
    readonly bool requireWindow,transparent,countdown;
    internal readonly bool ConsoleOnly;
    static Regex Pattern(string value)=>new Regex(value,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,
      TimeSpan.FromMilliseconds(150));
    static readonly Regex console=Pattern(@"(?:仅|只|就在|直接在|在)(?:用|在)?(?:终端|命令行|控制台|PowerShell|cmd)(?:窗口)?(?:里|中|内|上|输出|显示)|纯(?:文字|文本|终端|命令行)|不要(?:弹窗|窗口|图形界面)|\b(?:console.only|terminal.only|in (?:the )?(?:terminal|console))\b");
    static readonly Regex desktop=Pattern(@"屏幕|桌面|悬浮|浮窗|全屏|透明窗|桌面特效|\b(?:desktop|overlay|on.screen)\b");
    static readonly Regex noFill=Pattern(@"(?:不要|去掉|取消|去除|不用|无|别用|别加|没有|不加)(?:任何|显示|纯|有|带)?(?:黑色?|白色?|彩色|纯色|实色)?(?:底色?|背景)|(?<![不半])透明(?:窗口|底|背景)|(?:背景|底色?).{0,5}(?<![不半])透明|镂空|transparent (?:background|overlay)|no background");
    static readonly Regex forbidAlpha=Pattern(@"(?:不要|不用|别用|去掉|取消|关闭|无需)(?:全|完全)?透明|(?:no|without) transparen(?:t|cy)\b");
    static readonly Regex backdrop=Pattern(@"不透明|(?:半透明|黑色?|白色?|红色?|蓝色?|绿色?|灰色?|黄色?|紫色?|粉色?|深色|浅色|彩色|纯色|实色|渐变|自定义|#\w{6})(?:的)?(?:背景|底色?)|(?:背景色?|底色)(?:要|用|为|改成|设为|是|改为|使用|设置为)?(?:半透明|黑|白|红|蓝|绿|灰|黄|紫|粉|深|浅|彩色|渐变|#\w{6})|(?:要有|保留|带有|加上|需要|带)(?:一个)?(?:底色|背景)|(?:opaque|solid|black|white|colou?red|blue|red|gradient|dark|translucent) (?:back(?:ground|drop)|window)");
    static readonly Regex overlay=Pattern(@"\b(?:TransparencyKey|AllowsTransparency|UpdateLayeredWindow)\b|\bTopMost\b[\s\S]{0,280}\b(?:FormBorderStyle|WindowStyle)\b|\b(?:FormBorderStyle|WindowStyle)\b[\s\S]{0,280}\bTopMost\b");
    static readonly Regex filter=Pattern(@"像素化|马赛克|截屏滤镜|全屏滤镜|像素滤镜|拍照|背景图片|壁纸|pixelate|wallpaper");

    internal static EffectReview For(string request,bool batch=false,string prior=null){
      var text=(request??"").Trim();
      if(text.Length>3600)text=text.Substring(0,3600);
      return new EffectReview(text,batch,prior);
    }
    EffectReview(string request,bool batch,string prior){
      Batch=batch;
      ConsoleOnly=console.IsMatch(request)&&!desktop.IsMatch(request);
      countdown=TerminalVisual.CountsDown(request);
      bool named=TerminalVisual.LooksVisual(request);
      bool previous=!string.IsNullOrEmpty(prior)&&overlay.IsMatch(prior);
      Requested=!ConsoleOnly&&(batch||named||previous);
      requireWindow=Requested&&(batch||previous||desktop.IsMatch(request));
      transparent=!filter.IsMatch(request)&&!forbidAlpha.IsMatch(request)&&(noFill.IsMatch(request)||!backdrop.IsMatch(request));
    }

    // Keep prompt guidance and the checks below aligned. A syntax-only parse
    // cannot demonstrate that a program paints visible pixels or terminates.
    internal string Guidance=>ConsoleOnly?"\n本轮按用户要求仅在终端内显示，保留终端输出。":
      "\n桌面特效必须实际显示，不能只输出到控制台。"+
      (transparent?"默认背景完全透明，仅绘制特效，不遮挡桌面。WinForms 使用无边框，先设 BackColor 为未用的键色，再令 TransparencyKey 等于 BackColor。子控件也用透明或同一键色，绘图清屏用同一键色。WPF 使用 WindowStyle=None、AllowsTransparency=True、Background=Transparent。":
        "按用户指定的背景或画面效果绘制。")+
      "把 Label 等可见控件实际添加到窗口（如 $f.Controls.Add($label)），或者在 Paint 中绘制，调用 ShowDialog 或 Application.Run 保持显示。用 [Windows.Forms.Screen]::PrimaryScreen.WorkingArea 获取可用区域。"+
      (countdown?"倒计时要立即显示初值，用 Stopwatch 或固定截止时间每帧计算剩余时间。启动定时器，结束后 Stop 并 Close 窗口。事件中的普通局部变量自减不能跨帧保存。":"");

    internal string Check(List<ScriptBlockAst> scripts,List<string> sources,string command,CancellationToken ct){
      if(ConsoleOnly)return null;
      try{
        // Ordinary utilities (including unrelated GUI programs) are unaffected.
        if(!Requested&&!overlay.IsMatch(command))return null;
        bool surface=false;
        foreach(var source in sources){
          ct.ThrowIfCancellationRequested();
          var error=EffectCSharp.Check(source,transparent,countdown,ct,out var draws);
          if(error!=null)return Prefix+error;
          surface|=draws;
        }
        foreach(var tree in scripts){
          ct.ThrowIfCancellationRequested();
          var error=CheckScript(tree,ct,out var draws);
          if(error!=null)return Prefix+error;
          surface|=draws;
        }
        return requireWindow&&!surface?Prefix+"没有可显示的桌面窗口，请生成完整的 WinForms 或 WPF 特效。":null;
      }catch(RegexMatchTimeoutException){return Prefix+"显示逻辑过于复杂，无法核对，请简化脚本。";}
    }

    static bool Is(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static string Name(Ast a)=>(a as VariableExpressionAst)?.VariablePath.UserPath;
    static string Member(MemberExpressionAst a)=>(a.Member as StringConstantExpressionAst)?.Value;
    static readonly Regex create=Pattern(@"^(?:\(?\s*New-Object\s+(?:-TypeName\s+)?['""]?|\[)(?:System\.)?(?:Windows\.Forms\.(?<form>Form)|Windows\.(?<wpf>Window)|(?:Windows\.(?:Forms\.|Controls\.))?(?<child>Label|PictureBox|Panel|TextBlock|Canvas|Grid|Border|Image|UserControl)|(?:Windows\.(?:Forms\.|Threading\.))?(?<timer>Timer|DispatcherTimer))\b");
    static readonly Regex alphaZero=Pattern(@"^(?:0+(?:\.0+)?|\[float\]0)$");
    static readonly Regex transparentBrush=Pattern(@"(?:^['""]?|[:.])Transparent['""]?$|^['""]?#00[0-9a-f]{6}['""]?$");
    static readonly Regex markup=Pattern(@"<Window\b[^>]{0,4096}>");
    static readonly Regex timed=Pattern(@"\b(?:Stopwatch|Elapsed(?:Milliseconds|Seconds)?|TotalSeconds|UtcNow|Get-Date|Now|TickCount(?:64)?|AddSeconds)\b");
    static readonly Regex update=Pattern(@"(?:^|\W)(?:\+\+|--)\s*\$([\w]+)|\$([\w]+)\s*(?:--|\+\+|-=|\+=|=\s*\$\2\s*[-+])");
    static string Normal(string value)=>value?.Trim().Trim('\'','"').Replace("System.Drawing.","Drawing.").Replace(" ","");
    static bool SameColor(string a,string b)=>a!=null&&b!=null&&Is(Normal(a),Normal(b));
    const string MissingChild="创建了显示控件却未将它加入窗口，请用 Controls.Add、Parent 或 WPF Content 挂载。";
    const string MissingKey="窗体缺少有效透明背景，请先设置 BackColor，再将 TransparencyKey 设为相同的颜色。";
    const string NoClock="倒计时必须持续更新并在结束时关闭窗口，请使用已启动的计时器和 Close。";
    const string BadClock="计时器回调中的局部计数每次会重置，请改用 Stopwatch、截止时间或跨帧保存的状态。";

    // Read syntax nodes only. Never evaluate a PowerShell expression, load a
    // generated assembly or open a window to check untrusted model output.
    string CheckScript(ScriptBlockAst root,CancellationToken ct,out bool surface){
      surface=false;
      var forms=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var windows=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var controls=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var timers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var defined=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
      var properties=new Dictionary<string,AssignmentStatementAst>(StringComparer.OrdinalIgnoreCase);
      var methods=new List<InvokeMemberExpressionAst>();
      bool attached=false,paint=false,show=false,close=false,started=false,live=false,hasXaml=false;
      foreach(var node in root.FindAll(a=>a is AssignmentStatementAst||a is MemberExpressionAst||a is StringConstantExpressionAst,true)){
        ct.ThrowIfCancellationRequested();
        if(node is AssignmentStatementAst assignment){
          string name=Name(assignment.Left);
          if(name!=null){
            if(!defined.ContainsKey(name))defined.Add(name,assignment.Extent.StartOffset);
            var type=create.Match(assignment.Right.Extent.Text);
            if(type.Success){
              if(type.Groups["form"].Success)forms.Add(name);
              if(type.Groups["wpf"].Success)windows.Add(name);
              if(type.Groups["child"].Success)controls.Add(name);
              if(type.Groups["timer"].Success)timers.Add(name);
            }
          }else if(assignment.Left is MemberExpressionAst field){
            string prop=Member(field),owner=Name(field.Expression);
            if(owner!=null&&prop!=null)properties[owner+"."+prop]=assignment;
            if(Is(prop,"Parent")||Is(prop,"Content")||Is(prop,"Child")||Is(prop,"Controls"))attached=true;
            if((Is(prop,"Enabled")||Is(prop,"IsEnabled"))&&timers.Contains(owner)&&Is(assignment.Right.Extent.Text,"$true"))started=true;
          }
        }else if(node is InvokeMemberExpressionAst call){
          methods.Add(call);
          string method=Member(call);
          if(Is(method,"Show")||Is(method,"ShowDialog")||Is(method,"Run"))show=true;
          if(Is(method,"Close")||Is(method,"Shutdown")||Is(method,"Exit")||Is(method,"ExitThread"))close=true;
          if(Is(method,"Add_Paint")||Is(method,"CreateGraphics")||Is(method,"UpdateLayeredWindow"))paint=true;
          if(Is(method,"Start")&&timers.Contains(Name(call.Expression)))started=true;
          if((Is(method,"Add")||Is(method,"AddRange")||Is(method,"AddChild"))&&
              (call.Expression is MemberExpressionAst list&&(Is(Member(list),"Controls")||Is(Member(list),"Children"))||Is(method,"AddChild")))attached=true;
          if(Is(method,"Run")||Is(method,"ShowDialog")||Is(method,"DoEvents")||Is(method,"PushFrame"))live=true;
        }else if(node is MemberExpressionAst access&&access.Static&&access.Expression is MemberExpressionAst screen&&
                 Is(Member(screen),"PrimaryScreen")&&(Is(Member(access),"Bounds")||Is(Member(access),"WorkingArea")))
          return "PrimaryScreen 是对象，请用 .Bounds 或 .WorkingArea，不能用双冒号读取坐标。";
        else if(node is StringConstantExpressionAst literal&&literal.Value.Length>10&&literal.Value.IndexOf("<Window",StringComparison.OrdinalIgnoreCase)>=0){
          var tag=markup.Match(literal.Value);
          if(tag.Success){
            hasXaml=true;
            var head=tag.Value.Replace(" ","").Replace("'","\"").ToLowerInvariant();
            if(transparent&&(!head.Contains("allowstransparency=\"true\"")||!head.Contains("windowstyle=\"none\"")||
              !head.Contains("background=\"transparent\"")&&!head.Contains("background=\"#00000000\"")))
              return "WPF 窗口需要 WindowStyle=None、AllowsTransparency=True 和透明 Background。";
          }
        }
      }
      if(forms.Count+windows.Count==0&&!hasXaml)return null;
      surface=true;
      if(!show||!live)return "没有保持窗口显示，请使用 ShowDialog、Application.Run 或有效的消息循环。";
      if(!hasXaml&&!paint&&!attached)
        return controls.Count>0?MissingChild:"窗口中没有挂载显示内容或绘图事件，运行后会是空窗。";
      AssignmentStatementAst Prop(string obj,string key)=>properties.TryGetValue(obj+"."+key,out var item)?item:null;
      string Value(string obj,string key)=>Prop(obj,key)?.Right.Extent.Text;
      foreach(string obj in forms.Concat(windows)){
        if(alphaZero.IsMatch(Value(obj,"Opacity")??""))return "窗口整体透明度为零，特效也会不可见。";
        if(!transparent)continue;
        if(windows.Contains(obj)){
          if(!Is(Value(obj,"AllowsTransparency"),"$true")||!Is(Normal(Value(obj,"WindowStyle"))?.Split(':').Last(),"None")||
             !transparentBrush.IsMatch(Value(obj,"Background")??""))return "WPF 窗口要允许透明，设无边框和透明背景。";
          continue;
        }
        var key=Prop(obj,"TransparencyKey");
        var back=Prop(obj,"BackColor");
        if(key==null||back==null)return MissingKey;
        string bg=back.Right.Extent.Text,mask=key.Right.Extent.Text;
        bool linked=Is(mask,"$"+obj+".BackColor")&&back.Extent.StartOffset<key.Extent.StartOffset||
          Is(bg,"$"+obj+".TransparencyKey")&&key.Extent.StartOffset<back.Extent.StartOffset;
        if(!linked&&!SameColor(bg,mask))return MissingKey;
        bool KeyColor(string value)=>Is(value,"$"+obj+".BackColor")||Is(value,"$"+obj+".TransparencyKey")||
          SameColor(value,bg)||SameColor(value,mask);
        if(forms.Count==1){
          foreach(var child in controls){
            string color=Value(child,"BackColor");
            if(color!=null&&!transparentBrush.IsMatch(color)&&!KeyColor(color)&&
               Is(Normal(Value(child,"Dock"))?.Split(':').Last(),"Fill"))return "铺满窗口的控件使用了不透明底色，请使用透明背景或窗体的透明键色。";
            string ink=Value(child,"ForeColor");
            if(ink!=null&&KeyColor(ink))return "文字颜色与透明键色相同，文字会被隐藏。";
          }
          foreach(var call in methods.Where(m=>Is(Member(m),"Clear")&&m.Arguments?.Count==1)){
            string color=call.Arguments[0].Extent.Text;
            if(!KeyColor(color)&&!transparentBrush.IsMatch(color)&&color.IndexOf("Color]::",StringComparison.OrdinalIgnoreCase)>=0)
              return "绘图清屏色与窗口透明键色不同，背景会变成实色。";
          }
        }
      }
      if(timers.Count>0&&!started)return "定时器未启动，请在窗口显示时启动定时器。";
      if(countdown){
        if(!close)return NoClock;
        foreach(var call in methods.Where(m=>Is(Member(m),"Add_Tick")&&m.Arguments?.Count>0)){
          string body=call.Arguments[0].Extent.Text;
          if(timed.IsMatch(body))continue;
          foreach(Match change in update.Matches(body)){
            string name=change.Groups[1].Success?change.Groups[1].Value:change.Groups[2].Value;
            if(defined.TryGetValue(name,out var at)&&at<call.Extent.StartOffset)return BadClock;
          }
        }
        if(timers.Count==0&&!timed.IsMatch(root.Extent.Text))return NoClock;
      }
      return null;
    }
  }
}
