using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace EeveeIme {
  // Both formats use the same task, timing and panel protocol. Never evaluate
  // free programs here: parsing also runs during preview, history and export.
  internal sealed partial class SceneProgram {
    internal const string Host="EEVEE", Signature="EeveeScene/1", Argument="--scene";
    internal const int Limit=8192,FreeLimit=24000;
    const string FreeSignature="EeveeJS/1";
    internal readonly string JavaScript;
    static partial void CheckJavaScript(string source);
    internal static bool IsFree(string code)=>HasSignature(code,FreeSignature);
    internal static bool IsLegacy(string code)=>HasSignature(code,Signature);
    static bool HasSignature(string code,string signature){
      if(string.IsNullOrEmpty(code)||!ScriptPanel.Marked(code))return false;
      int end=code.IndexOf("#>",StringComparison.Ordinal);
      if(end<0)return false;
      int split=code.IndexOf(';',end+2);
      return split>0&&code.Substring(end+2,split-end-2).Trim()==signature;
    }
    internal sealed class Layer {
      internal string Op,Text="";
      internal double Enabled=1;
      internal double[] Args;
    }
    internal readonly Layer[] Layers;
    internal readonly double Duration;
    SceneProgram(double duration,Layer[] layers,string js=null){Duration=duration;Layers=layers;JavaScript=js;}

    static InvalidOperationException Error(string message)=>new InvalidOperationException("跨平台脚本："+message);
    internal static bool Valid(string code){
      try{Parse(code);return true;}
      catch(InvalidOperationException){return false;}
    }
    internal static SceneProgram Parse(string code){
      bool free=IsFree(code);
      int limit=free?FreeLimit:Limit;
      if(!TerminalCommand.SingleLine(code,limit)||!ScriptPanel.Marked(code)||
         code.IndexOf("[[EEVEE_",StringComparison.OrdinalIgnoreCase)>=0||code.Contains("\u0060\u0060\u0060"))
        throw Error("请提供带调节面板的完整单行脚本，最多 "+limit+" 个字符。");
      try{new UTF8Encoding(false,true).GetByteCount(code);}
      catch(EncoderFallbackException){throw Error("文字编码不完整。");}
      using(var panel=ScriptPanel.Parse(code)){
        var rows=code.Substring(code.IndexOf("#>",StringComparison.Ordinal)+2).Trim().Split(new[]{';'},free?3:11);
        if(free&&rows.Length!=3)throw Error("需要 EeveeJS/1、时长和 draw 函数。");
        if(!free&&(rows.Length<3||rows.Length>10||rows[0].Trim()!=Signature))
          throw Error("需要 EeveeScene/1、时长和 1 到 8 个图层。");
        var used=new bool[panel.Items.Length];
        // Literals are nonnegative. Negative values in the compiled representation
        // encode one-based references, shared with the two native renderers.
        double Operand(string token,double min,double max,string kind="number",bool integer=false){
          if(token.StartsWith("@",StringComparison.Ordinal)){
            if(!int.TryParse(token.Substring(1),NumberStyles.None,CultureInfo.InvariantCulture,out int id)||
               id<1||id>used.Length)throw Error("找不到面板参数 "+token+"。");
            var c=panel.Items[id-1];
            if(kind=="number"?(c.Kind!="range"&&c.Kind!="choice"):kind!=c.Kind)
              throw Error("「"+c.Label+"」的控件类型与图层要求不符。");
            if(c.Min<min||c.Max>max||integer&&(c.Min%1!=0||c.Step%1!=0||c.Max%1!=0))
              throw Error("「"+c.Label+"」的范围应在 "+min+" 到 "+max+(integer?" 的整数":"")+" 之间。");
            used[id-1]=true;
            return -id;
          }
          if(kind=="color"){
            if(token.Length!=7||token[0]!='#'||!int.TryParse(token.Substring(1),NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,out int color))throw Error("颜色应为 #RRGGBB 或引用选色器。");
            return color;
          }
          if(token.Length>16||!decimal.TryParse(token,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out decimal n)||
             n<(decimal)min||n>(decimal)max||integer&&n%1!=0)
            throw Error("数值应在 "+min+" 到 "+max+" 之间"+(integer?"且为整数":"")+"。");
          return (double)n;
        }
        var timing=rows[1].Split('|');
        if(timing.Length!=2||timing[0].Trim()!="duration")throw Error("请用 duration|秒数 设置时长。");
        double duration=Operand(timing[1].Trim(),0,86400,free?"range":"number");
        if(free){
          string js=rows[2].Trim();
          if(js.Length==0)throw Error("缺少 JavaScript 正文。");
          CheckJavaScript(js);
          return new SceneProgram(duration,Array.Empty<Layer>(),js);
        }
        var layers=new Layer[rows.Length-2];
        for(int i=0;i<layers.Length;i++){
          var fields=rows[i+2].Split('|').Select(x=>x.Trim()).ToArray();
          var layer=layers[i]=new Layer{Op=fields[0]};
          int p=1;
          string Next(){
            if(p>=fields.Length||fields[p].Length==0)throw Error("第 "+(i+1)+" 层缺少参数。");
            return fields[p++];
          }
          double Color()=>Operand(Next(),0,0xffffff,"color");
          double Num(double low,double high,bool whole=false)=>Operand(Next(),low,high,"number",whole);
          double Percent()=>Num(0,100);
          switch(layer.Op){
            case "tint":layer.Args=new[]{Color(),Num(0,90)};break;
            case "snow":case "rain":case "stars":case "bubbles":
              layer.Args=new[]{Color(),Num(1,500,true),Num(0,300),Num(1,60),Percent()};break;
            case "text":case "clock":case "countdown":
              if(layer.Op=="text"){
                layer.Text=Next();
                if(layer.Text.Length>120)throw Error("每个文字图层最多 120 个字符。");
              }
              if(layer.Op=="countdown"&&(duration<0?panel.Items[(int)-duration-1].Min:duration)<1)
                throw Error("倒计时的时长和最小时长须至少为 1 秒。");
              layer.Args=new[]{Color(),Num(10,240),Percent(),Percent(),Percent()};break;
            case "buddy":
              layer.Args=new[]{Num(0,8,true),Num(20,400),Percent(),Percent(),Num(0,300),Percent()};break;
            case "circle":case "rect":
              layer.Args=new[]{Color(),Num(1,1200),Num(1,1200),Percent(),Percent(),Percent()};break;
            default:throw Error("第 "+(i+1)+" 层不是支持的绘图指令。");
          }
          if(p<fields.Length)layer.Enabled=Operand(Next(),0,1,"toggle",true);
          if(p!=fields.Length)throw Error("第 "+(i+1)+" 层参数数量不符。");
        }
        int unused=Array.IndexOf(used,false);
        if(unused>=0)throw Error("面板控件「"+panel.Items[unused].Label+"」尚未绑定图层或时长。");
        return new SceneProgram(duration,layers);
      }
    }

    // Only read the private input pipe of a managed launch. No code, paths or
    // data from the user's prompt travel in process arguments.
    internal static int Worker(string expected=null){
      if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EEVEE_PANEL"))||!Console.IsInputRedirected)return 2;
      try{
        using(var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true),false)){
          var buffer=new char[FreeLimit+1];
          int n=input.ReadBlock(buffer,0,buffer.Length);
          string code=new string(buffer,0,n);
          if(n>FreeLimit||expected!=null&&code!=expected||!Valid(code))return 2;
          return SceneRenderer.Run(code);
        }
      }catch(Exception ex)when(ex is IOException||ex is ArgumentException||ex is InvalidOperationException){return 2;}
    }
  }
}
