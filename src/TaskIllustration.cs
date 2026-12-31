using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace EeveeIme {
  // A still illustration. Only use the original title and declared controls,
  // never load the script, start its renderer or inspect the user's desktop.
  internal sealed class TaskIllustration : FrameworkElement {
    readonly string kind;
    struct Appearance {
      internal double Amount,Speed,Size,Wind,Dim,Warm;
      internal Color Tint;
    }
    readonly Appearance defaults;
    Appearance look;

    internal static TaskIllustration Create(EffectRecord record,ScriptPanel panel=null){
      if(record==null)return null;
      string kind=record.Kind;
      if(record.Script){
        string labels=(record.ScriptName??"")+" ";
        if(panel!=null)foreach(var item in panel.Items)labels+=item.Label+" ";
        bool Has(params string[] words)=>Array.Exists(words,labels.Contains);
        if(Has("护眼","暖色强度"))kind="warm";
        else if(Has("飘雪","雪花","下雪","降雪","扫雪","积雪","暴风雪"))kind="snow";
        else if(Has("星空","星星","星光","繁星","流星"))kind="stars";
        else if(Has("下雨","降雨","雨水","雨滴","雨幕","接雨")&&!Has("代码雨","数字雨","矩阵雨"))kind="rain";
      }
      if(kind!="snow"&&kind!="rain"&&kind!="stars"&&kind!="warm")return null;
      var art=new TaskIllustration(kind,record);
      art.Update(panel);
      return art;
    }

    TaskIllustration(string kind,EffectRecord record){
      this.kind=kind;
      Height=100;IsHitTestVisible=false;
      Color tint=kind=="warm"?Color.FromRgb(255,181,104):Color.FromRgb(243,250,255);
      if(!record.Script&&record.Color?.Length==7&&record.Color[0]=='#'&&
          int.TryParse(record.Color.Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int rgb))
        tint=Rgb(rgb);
      defaults=new Appearance{
        Amount=record.Script?0.3:record.Density/3,Speed=record.Script?0.25:record.Speed/4,
        Wind=record.Script?0:record.Wind/3,Size=.35,Dim=.12,Warm=.18,
        Tint=tint
      };
      Loaded+=(s,e)=>{SkinUI.Changed+=InvalidateVisual;InvalidateVisual();};
      Unloaded+=(s,e)=>SkinUI.Changed-=InvalidateVisual;
    }
    internal void Update(ScriptPanel panel){
      var next=defaults;
      bool enabled=true;
      if(panel!=null)for(int i=0;i<panel.Items.Length;i++){
        var item=panel.Items[i];
        string key=item.Label;
        double v=panel.Value(i);
        if(item.Kind=="range"){
          double fraction=(v-item.Min)/(item.Max-item.Min);
          if(key.Contains("密度")||key.Contains("数量"))next.Amount=fraction;
          else if(key.Contains("速度"))next.Speed=fraction;
          else if(key.Contains("大小"))next.Size=fraction;
          else if(key.Contains("风力"))next.Wind=2*fraction-1;
          else if(key=="降低亮度")next.Dim=Math.Min(.8,Math.Max(0,v/100));
          else if(key=="暖色强度")next.Warm=Math.Min(.8,Math.Max(0,v/100));
        }else if(item.Kind=="toggle"&&key=="开启护眼")enabled=v!=0;
        else if(item.Kind=="color"&&!key.Contains("背景"))next.Tint=Rgb((int)v);
      }
      if(!enabled)next.Dim=next.Warm=0;
      if(look.Equals(next))return;
      look=next;
      InvalidateVisual();
    }

    static Color Rgb(int rgb)=>Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    static Color Blend(Color a,Color b,double t){
      byte Mix(byte x,byte y)=>(byte)(x+(y-x)*t);
      return Color.FromRgb(Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
    }
    protected override void OnRender(DrawingContext dc){
      double w=RenderSize.Width,h=RenderSize.Height;
      if(w<1||h<1)return;
      var box=new Rect(RenderSize);
      dc.PushClip(new RectangleGeometry(box,10,10));
      var skin=SkinUI.Current;
      bool warm=kind=="warm";
      var sky=warm?Color.FromRgb(77,56,84):Color.FromRgb(35,53,86);
      var haze=warm?Color.FromRgb(242,149,103):Color.FromRgb(110,145,193);
      var forest=warm?Color.FromRgb(54,38,53):Color.FromRgb(24,37,62);
      sky=Blend(sky,skin.Dark?skin.Paper:skin.Soft,skin.Dark?0.2:0.28);
      haze=Blend(haze,skin.Dark?skin.Accent:skin.Paper,skin.Dark?0.12:0.34);
      forest=Blend(forest,skin.Dark?skin.Paper:skin.Ink,.21);
      dc.DrawRectangle(new LinearGradientBrush(sky,haze,90),null,box);
      var sun=new Point(w*.74,h*.31);
      var glow=new RadialGradientBrush(Color.FromArgb(102,255,239,201),Color.FromArgb(0,255,239,201));
      dc.DrawEllipse(glow,null,sun,h*.51,h*.51);
      double radius=h*(warm?0.16:0.115);
      dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(255,241,212)),null,sun,radius,radius);
      if(kind=="stars")Particles(dc,w,h);
      var random=new Random(1759);
      for(int layer=0;layer<3;layer++){
        var ridge=new StreamGeometry{FillRule=FillRule.Nonzero};
        double Level(double x)=>h*(.54+layer*.19+.09*Math.Sin(x*.018+layer*7)+
          .052*Math.Cos(x*.038+layer*5)+.018*Math.Sin(x*.085+layer*3));
        using(var g=ridge.Open()){
          void Line(double x,double y)=>g.LineTo(new Point(x,y),false,false);
          g.BeginFigure(new Point(0,h),true,true);
          for(double x=0;x<w;x+=2)Line(x,Level(x)+random.NextDouble()*2);
          Line(w,Level(w));Line(w,h);
          if(layer>0)for(double x=1;x<w;x+=2+random.NextDouble()*6){
            double y=Level(x)+4;
            double tall=5+random.NextDouble()*(layer==1?10:27)*(1-.65*Math.Sin(x/w*Math.PI));
            for(int j=0;j<3;j++){
              double top=y-tall+j*tall*.24,half=tall*(.12+j*.04);
              g.BeginFigure(new Point(x,top),true,true);
              Line(x+half,top+tall*.56);Line(x-half,top+tall*.56);
            }
          }
        }
        dc.DrawGeometry(new SolidColorBrush(Blend(forest,haze,.31*(2-layer))),null,ridge);
      }
      if(warm){
        dc.DrawRectangle(new SolidColorBrush(look.Tint){Opacity=look.Warm},null,box);
        dc.DrawRectangle(new SolidColorBrush(forest){Opacity=look.Dim},null,box);
      }else if(kind!="stars")Particles(dc,w,h);
      dc.Pop();
    }

    void Particles(DrawingContext dc,double w,double h){
      var random=new Random(342);
      var ink=new SolidColorBrush(look.Tint);
      var line=new Pen(ink,1);
      int count=(int)((.06+look.Amount)*w*(kind=="rain"?0.7:1.05));
      for(int i=0;i<count;i++){
        double y=(random.NextDouble()+look.Speed*(.1+random.NextDouble()*.4))%1*h;
        double x=(random.NextDouble()*w+y*look.Wind+w)%w;
        double r=.38+Math.Pow(random.NextDouble(),3)*(1+look.Size*3);
        dc.PushOpacity(.28+random.NextDouble()*.7);
        if(kind=="rain")dc.DrawLine(line,new Point(x,y),new Point(x+(look.Wind-.25)*5,y+4+look.Speed*10));
        else if(kind=="stars"&&i%9==0){
          dc.DrawLine(line,new Point(x-2*r,y),new Point(x+2*r,y));
          dc.DrawLine(line,new Point(x,y-3*r),new Point(x,y+3*r));
        }else dc.DrawEllipse(ink,null,new Point(x,y),r,r);
        dc.Pop();
      }
    }
  }
}
