using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal sealed partial class GuidePractice {
    // A local WPF drawing surface. No shell, persistent task or overlay window.
    sealed class NightSky:FrameworkElement {
      static readonly Brush Sky=new LinearGradientBrush(Color.FromRgb(22,30,70),Color.FromRgb(85,133,190),90);
      static readonly Brush Dusk=new LinearGradientBrush(Color.FromRgb(35,33,77),Color.FromRgb(148,99,154),90);
      static readonly Brush Ridge=new SolidColorBrush(Color.FromRgb(58,79,132));
      static readonly Brush Forest=new SolidColorBrush(Color.FromRgb(30,46,87));
      static readonly Brush Near=new SolidColorBrush(Color.FromRgb(19,30,64));
      static readonly Brush Cloud=new SolidColorBrush(Color.FromArgb(50,231,241,255));
      static readonly Brush Gold=new SolidColorBrush(Color.FromRgb(255,222,139));
      static readonly Geometry Spark=Geometry.Parse("M0,-1 Q0.12,-0.12 0.76,0 Q0.12,0.12 0,1 Q-0.12,0.12 -0.76,0 Q-0.12,-0.12 0,-1 Z");
      static readonly Geometry Pine=Geometry.Parse("M0,-1 L.22,-.58 .12,-.6 .32,-.25 .2,-.28 .4,0 -.4,0 -.2,-.28 -.32,-.25 -.12,-.6 -.22,-.58 Z");
      static readonly Geometry FarHill=Geometry.Parse("M0,123 L63,82 110,108 161,76 231,111 267,98 311,120 395,78 426,99 487,72 580,124 580,160 0,160 Z");
      static readonly Geometry LowHill=Geometry.Parse("M0,88 Q181,145 294,135 T580,100 L580,160 0,160 Z");
      internal int Mode=-1;
      internal double Seconds;
      static void Draw(DrawingContext dc,Geometry shape,Brush brush,double x,double y,double size){
        dc.PushTransform(new MatrixTransform(size,0,0,size,x,y));
        dc.DrawGeometry(brush,null,shape);
        dc.Pop();
      }
      protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);
        double t=SystemParameters.ClientAreaAnimation?Seconds:0;
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize),11,11));
        dc.PushTransform(new ScaleTransform(RenderSize.Width/580,RenderSize.Height/160));
        dc.DrawRectangle(Mode==1?Dusk:Sky,null,new Rect(0,0,580,160));
        var moon=new Point(492,46);
        dc.DrawEllipse(Cloud,null,moon,29,29);
        dc.DrawEllipse(Cloud,null,moon,22,22);
        dc.DrawEllipse(Brushes.AntiqueWhite,null,moon,16,16);
        for(int i=1;i<82;i++){
          double x=(i*197)%579,y=(i*i*47+i*29)%105;
          if(i%6==0&&(Mode!=2||Math.Abs(290-x)>60)){
            double size=Mode==1?5+3*Math.Sin(t*3+i*2.4):2.8;
            Draw(dc,Spark,i%2==0?Gold:Brushes.White,x,y,size);
          }else{
            double r=(i%3+1)*.46;
            dc.DrawEllipse(i%3==0?Brushes.White:Cloud,null,new Point(x,y),r,r);
          }
        }
        dc.DrawGeometry(Ridge,null,FarHill);
        dc.DrawGeometry(Forest,null,LowHill);
        for(int i=0;i<36;i++){
          double x=(i*139)%602-10;
          Draw(dc,Pine,Near,x,163,15+((i*23)%35)+Math.Pow(Math.Abs(x-290)/45,2));
        }
        if(Mode==0)for(int i=1;i<=96;i++){
          double r=1+(i%4)*.56;
          double y=(i*89+t*(20+13*r))%176-8;
          double x=(i*233)%599+9*Math.Sin(i+t*1.3)-9;
          dc.DrawEllipse(i%5==0?Cloud:Brushes.White,null,new Point(x,y),r,r);
        }
        dc.Pop();
        dc.Pop();
      }
    }
    NightSky sky;
    TextBlock digits;
    UniformGrid effects;
    Button stop;
    DispatcherTimer playback;
    readonly Stopwatch elapsed=new Stopwatch();
    void BuildStage(){
      sky=new NightSky();
      digits=Text("",48,Brushes.White);
      digits.FontWeight=FontWeights.SemiBold;
      digits.HorizontalAlignment=HorizontalAlignment.Center;
      var stage=new Grid{Height=148,Margin=new Thickness(0,11,0,11)};
      stage.Children.Add(sky);stage.Children.Add(digits);
      root.Children.Add(stage);
      var buttons=new DockPanel();
      root.Children.Add(buttons);
      stop=MakeButton("停止",()=>EndStage(true));
      stop.IsEnabled=false;
      DockPanel.SetDock(stop,Dock.Right);
      buttons.Children.Add(stop);
      effects=new UniformGrid{Columns=3,Rows=1};
      buttons.Children.Add(effects);
      foreach(var name in new[]{"飘雪","星星","10 秒倒计时"}){
        int index=effects.Children.Count;
        var option=MakeButton(name,()=>Play(index));
        option.Margin=new Thickness(0,0,7,0);
        effects.Children.Add(option);
      }
      help.Text="只在这里播放，自动结束。不会运行脚本或改动桌面。";
      playback=new DispatcherTimer(DispatcherPriority.Background);
      playback.Tick+=(s,e)=>Frame(elapsed.Elapsed.TotalSeconds);
    }
    void Play(int mode){
      if(disposed||!IsVisible)return;
      StopStage();
      sky.Mode=mode;
      var active=(Button)effects.Children[mode];
      active.Background=SkinUI.Accent;
      active.Foreground=SkinUI.OnAccent;
      stop.IsEnabled=true;
      elapsed.Restart();
      playback.Interval=TimeSpan.FromMilliseconds(mode==2||!SystemParameters.ClientAreaAnimation?100:33);
      Frame(0);
      playback.Start();
    }
    void Frame(double seconds){
      if(disposed||sky.Mode<0)return;
      int remaining=(sky.Mode==2?10:6)-(int)seconds;
      if(remaining<=0){EndStage(false);return;}
      sky.Seconds=seconds;
      sky.InvalidateVisual();
      string count=remaining.ToString();
      if(sky.Mode==2)digits.Text=count;
      help.Text="正在预览 · "+count+" 秒后自动结束，也可以点「停止」。";
    }
    void StopStage(){
      if(sky==null||sky.Mode<0)return;
      playback.Stop();
      elapsed.Reset();
      var active=(Button)effects.Children[sky.Mode];
      active.Background=SkinUI.Soft;
      active.ClearValue(Control.ForegroundProperty);
      sky.Mode=-1;
      sky.InvalidateVisual();
      digits.Text="";
      stop.IsEnabled=false;
      help.Text="已停止预览。可以再选一个效果。";
    }
    void EndStage(bool manual){
      if(sky.Mode<0)return;
      StopStage();
      help.Text="实际使用时，在任务中心的「当前」页可以调节或关闭任务。";
      Finish(manual?"已停止预览。":"预览已自动结束。");
    }
  }
}
