using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Screen=System.Windows.Forms.Screen;

namespace EeveeIme {
  // One simulation per task, with a separate floor for each monitor.
  internal sealed class TaskParticles:IDisposable {
    readonly bool preview;
    readonly Random random;
    readonly List<Field> fields=new List<Field>();
    readonly Stopwatch clock=new Stopwatch();
    EffectState state;
    Palette palette;
    double time;
    bool shown,disposed;
    internal int Count=>fields.Sum(f=>f.Drops.Count);
    internal double Deposit=>fields.Sum(f=>f.Depth?.Average()??0);
    internal double Reaction{get;private set;}
#if CHECK
    internal Window[] Hosts=>fields.Select(f=>f.Host).ToArray();
#endif

    internal TaskParticles(bool preview=false){
      this.preview=preview;
      random=new Random(preview?3181:Guid.NewGuid().GetHashCode());
      if(preview)fields.Add(new Field(this,960,540));
    }
    internal void Apply(EffectState next){
      if(disposed)return;
      if(state==null||state.Color!=next.Color||state.Kind!=next.Kind)palette=new Palette(next);
      state=next;
      foreach(var f in fields){f.Populate();f.InvalidateVisual();}
      UpdateClock();
    }
    internal void Show(){
      if(disposed||shown||preview)return;
      shown=true;
      try{
        foreach(var monitor in Screen.AllScreens){
          var field=new Field(this,0,0);
          fields.Add(field);
          field.Open(monitor);
        }
        UpdateClock();
      }catch{Dispose();throw;}
    }
    void UpdateClock(){
      bool run=shown&&state!=null&&!state.Paused&&!disposed;
      if(run==clock.IsRunning)return;
      if(run){clock.Restart();CompositionTarget.Rendering+=Render;}
      else{CompositionTarget.Rendering-=Render;clock.Stop();}
    }
    void Render(object sender,EventArgs e){
      double seconds=clock.Elapsed.TotalSeconds;
      if(seconds<1.0/64)return;
      clock.Restart();
      Advance(Math.Min(.1,seconds)); // Avoid catching up after sleep or a blocked UI thread.
    }
    internal void Pulse(double signal){
      if(disposed||state==null)return;
      if(!(signal>0)){Reaction=0;return;}
      if(state.Paused)return;
      Reaction=Math.Max(Reaction,Math.Min(1,signal*state.Sensitivity));
    }
    internal void Advance(double seconds){
      if(disposed||state==null||state.Paused||!(seconds>0)||double.IsInfinity(seconds))return;
      while(seconds>0){
        double step=Math.Min(seconds,1.0/30);
        double dt=step*state.Speed*(1+1.15*Reaction);
        time+=dt;
        foreach(var f in fields)f.Step(dt);
        Reaction*=Math.Exp(-4*step);
        seconds-=step;
      }
      foreach(var f in fields)f.InvalidateVisual();
    }
    internal BitmapSource PreviewFrame(){
      if(!preview||disposed)throw new InvalidOperationException();
      var f=fields[0];
      var visual=new DrawingVisual();
      using(var dc=visual.RenderOpen())f.Draw(dc);
      var frame=new RenderTargetBitmap((int)f.W,(int)f.H,96,96,PixelFormats.Pbgra32);
      frame.Render(visual);
      frame.Freeze();
      return frame;
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      UpdateClock();
      foreach(var f in fields)f.Host?.Close();
      fields.Clear();
    }

    sealed class Drop {
      internal double X,Y,Z,Phase,Rate;
      internal int Variant;
    }
    sealed class Field:FrameworkElement {
      [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetStyle(IntPtr hwnd,int index);
      [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetStyle(IntPtr hwnd,int index,IntPtr value);
      [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr z,int x,int y,int w,int h,uint flags);
      const long Passive=0x08000000|0x80|0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
      readonly TaskParticles task;
      internal readonly List<Drop> Drops=new List<Drop>();
      internal Window Host;
      internal double W,H;
      internal double[] Depth;
      StreamGeometry floor;
      internal Field(TaskParticles owner,double width,double height){
        task=owner;
        IsHitTestVisible=false;
        Resize(width,height);
        SizeChanged+=(s,e)=>Resize(e.NewSize.Width,e.NewSize.Height);
      }
      internal void Open(Screen monitor){
        Host=new Window{
          WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
          ShowActivated=false,Focusable=false,IsHitTestVisible=false,Topmost=true,
          AllowsTransparency=true,Background=Brushes.Transparent,Content=this,Opacity=0
        };
        // Only the owning task may dismiss this surface. A close request to
        // one display must not leave an invisible, still-running simulation.
        Host.Closing+=(s,e)=>{if(!task.disposed)e.Cancel=true;};
        var hwnd=new WindowInteropHelper(Host).EnsureHandle();
        SetStyle(hwnd,-20,new IntPtr(GetStyle(hwnd,-20).ToInt64()|Passive));
        // SetWindowPos uses physical pixels. The content gets its actual DIP size after the move.
        var b=monitor.Bounds;
        const uint passiveMove=0x14; // NOZORDER | NOACTIVATE
        void Position(){
          if((GetStyle(hwnd,-20).ToInt64()&Passive)!=Passive||
             !SetWindowPos(hwnd,IntPtr.Zero,b.X,b.Y,b.Width,b.Height,passiveMove))
            throw new InvalidOperationException("无法创建可穿透的桌面特效窗口。");
        }
        Position();
        Host.Show();
        Position();
#if !CHECK
        Host.Opacity=1;
#endif
      }
      void Resize(double w,double h){
        if(w<=0||h<=0)return;
        foreach(var d in Drops){d.X*=w/W;d.Y*=h/H;}
        W=w;H=h;
        var old=Depth;
        Depth=new double[(int)Math.Ceiling(W/8)+1];
        if(old!=null)for(int i=0;i<Depth.Length;i++)Depth[i]=old[i*(old.Length-1)/(Depth.Length-1)];
        floor=null;
        Populate();
        InvalidateVisual();
      }
      internal void Populate(){
        if(task.state==null||W<=0)return;
        int count=(int)Math.Round(Math.Min(800,Math.Max(36,W*H/6100))*task.state.Density);
        if(count<Drops.Count)Drops.RemoveRange(count,Drops.Count-count);
        while(Drops.Count<count){
          var d=new Drop();
          Reset(d,true);
          Drops.Add(d);
        }
      }
      void Reset(Drop d,bool scatter){
        var r=task.random;
        d.X=r.NextDouble()*W;
        d.Y=scatter?r.NextDouble()*H:-10-r.NextDouble()*18;
        d.Z=r.NextDouble();
        d.Phase=r.NextDouble()*Math.PI*2;
        d.Rate=.7+r.NextDouble()*.65;
        d.Variant=r.Next(60);
      }
      internal void Step(double dt){
        var s=task.state;
        double t=task.time,wind=72*s.Wind;
        double gust=15*Math.Sin(.57*t)+9*Math.Sin(1.13*t);
        foreach(var d in Drops){
          double z=d.Z,phase=t*d.Rate+d.Phase;
          double vx=wind,vy;
          switch(s.Kind){
            case "rain": vy=360+380*z;break;
            case "stars": vy=7+17*z;vx+=6*Math.Sin(phase);break;
            case "confetti": vy=68+90*z;vx+=54*Math.Sin(3*phase)+gust;break;
            default:
              vx+=gust+31*Math.Sin(1.48*phase)+9*Math.Sin(phase*2.6);
              vy=(29+70*z)*d.Rate+7*Math.Cos(phase*1.73);
              break;
          }
          d.X+=dt*vx*(.65+.65*z);
          d.X-=W*Math.Floor(d.X/W);
          d.Y+=dt*vy;
          int bin=(int)Math.Round(d.X/W*(Depth.Length-1));
          if(d.Y<H-(s.Pile?Depth[bin]:-12))continue;
          if(s.Pile)Land(bin,z);
          Reset(d,false);
        }
      }
      void Land(int bin,double z){
        // Spread each impact across its neighbors. Local saturation keeps a low, rolling ridge.
        for(int i=Math.Max(0,bin-4);i<=Math.Min(Depth.Length-1,bin+4);i++){
          double q=(i-bin)/4.5;
          double limit=Math.Min(H*.075,40+5*Math.Sin(.14*i)+3*Math.Cos(.42*i));
          Depth[i]+=(.7+1.6*z)*(1-q*q)*(1-q*q)*Math.Max(0,1-Depth[i]/limit);
        }
        floor=null;
      }
      StreamGeometry Ridge(){
        var path=new StreamGeometry();
        using(var ctx=path.Open()){
          double dx=W/(Depth.Length-1);
          ctx.BeginFigure(new Point(0,H),true,false);
          ctx.LineTo(new Point(0,H-Depth[0]),false,false);
          for(int i=0;i<Depth.Length-1;i++)
            ctx.QuadraticBezierTo(new Point(i*dx,H-Depth[i]),
              new Point((i+.5)*dx,H-(Depth[i]+Depth[i+1])*.5),true,true);
          ctx.LineTo(new Point(W,H-Depth[Depth.Length-1]),true,true);
          ctx.LineTo(new Point(W,H),false,false);
        }
        path.Freeze();
        return path;
      }
      protected override void OnRender(DrawingContext dc)=>Draw(dc);
      internal void Draw(DrawingContext dc){
        var s=task.state;
        if(s==null||Depth==null)return;
        var p=task.palette;
        double beat=task.Reaction;
        foreach(var d in Drops){
          double z=d.Z,t=task.time*d.Rate+d.Phase;
          if(s.Kind=="rain"){
            double length=.026*(1+beat*.8);
            dc.DrawLine(p.Rain[(int)(3*z)],new Point(d.X,d.Y),
              new Point(d.X-72*s.Wind*(.65+.65*z)*length,d.Y-(360+380*z)*length));
            continue;
          }
          int frame=0;
          double r;
          if(s.Kind=="confetti"){
            frame=(d.Variant%p.Colors)*12+(int)(t*5)%12;
            r=4+5*z;
          }else if(s.Kind=="stars"){
            r=(3+8*z)*(.74+.32*Math.Sin(t*2.2));
          }else{
            bool crystal=z>.61&&d.Variant%3!=0;
            frame=crystal?2+(int)(t*3)%12:z<.4||d.Variant%7==0?0:1;
            r=crystal?3+6*z:1.25+3.9*z;
          }
          r*=1+beat*.72;
          dc.DrawImage(p.Sprites[frame],new Rect(d.X-r,d.Y-r,r*2,r*2));
        }
        if(s.Pile&&Depth.Any(v=>v>0))dc.DrawGeometry(p.Bank,p.Rim,floor??(floor=Ridge()));
      }
    }

    // Reuse frozen drawings for all flakes, rotations and colors, including the headless renderer.
    sealed class Palette {
      internal readonly List<ImageSource> Sprites=new List<ImageSource>();
      internal readonly Pen[] Rain=new Pen[3];
      internal readonly int Colors;
      internal readonly Brush Bank;
      internal readonly Pen Rim;
      static Color Alpha(Color c,byte a)=>Color.FromArgb(a,c.R,c.G,c.B);
      internal Palette(EffectState s){
        bool auto=s.Color=="auto";
        var tint=!auto?(Color)ColorConverter.ConvertFromString(s.Color):
          s.Kind=="rain"?Color.FromRgb(126,203,255):s.Kind=="stars"?Color.FromRgb(255,223,137):
          s.Kind=="confetti"?Color.FromRgb(255,168,198):Color.FromRgb(235,248,255);
        var ice=auto&&s.Kind=="snow"?Color.FromRgb(115,178,226):tint;
        Bank=new LinearGradientBrush(Alpha(tint,215),Alpha(ice,125),90);
        Rim=new Pen(new SolidColorBrush(Alpha(tint,245)),1.35);
        Bank.Freeze();Rim.Freeze();
        if(s.Kind=="rain"){
          for(int i=0;i<3;i++){
            Rain[i]=new Pen(new SolidColorBrush(Alpha(tint,(byte)(70+i*52))),.75+.45*i);
            Rain[i].Freeze();
          }
        }else if(s.Kind=="confetti"){
          var colors=auto?new[]{tint,Color.FromRgb(255,200,79),Color.FromRgb(79,207,243),
            Color.FromRgb(121,229,176),Color.FromRgb(179,141,254)}:new[]{tint};
          Colors=colors.Length;
          foreach(var color in colors)for(int i=0;i<12;i++){
            double flip=Math.Sin(i*Math.PI/6);
            Add(i*15,dc=>dc.DrawRoundedRectangle(new SolidColorBrush(Alpha(color,flip<0?(byte)155:(byte)238)),
              null,new Rect(-6,-1-2*Math.Abs(flip),12,2+4*Math.Abs(flip)),.75,.75));
          }
        }else{
          var halo=new RadialGradientBrush(Alpha(tint,245),Alpha(ice,0));
          var core=new SolidColorBrush(tint);
          if(s.Kind=="stars"){
            var star=Geometry.Parse("M0,-10 Q.6,-.7 7,0 Q.6,.7 0,10 Q-.6,.7 -7,0 Q-.6,-.7 0,-10 Z");
            Add(0,dc=>{dc.DrawEllipse(halo,null,new Point(),10,10);dc.DrawGeometry(core,null,star);});
          }else{
            // Keep white flakes legible over pale documents as well as dark wallpaper.
            if(auto)halo.GradientStops.Add(new GradientStop(Alpha(Color.FromRgb(71,139,201),126),.64));
            Add(0,dc=>dc.DrawEllipse(halo,null,new Point(),10,10));
            Add(0,dc=>{
              dc.DrawEllipse(halo,null,new Point(),10,10);
              dc.DrawEllipse(core,null,new Point(),5,5);
            });
            var line=new Pen(core,1.55){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            for(int i=0;i<12;i++)Add(i*5,dc=>{
              dc.DrawEllipse(halo,null,new Point(),10,10);
              for(int j=0;j<6;j++){
                dc.PushTransform(new RotateTransform(j*60));
                dc.DrawLine(line,new Point(),new Point(0,-8.7));
                dc.DrawLine(line,new Point(0,-4.6),new Point(-2.6,-6.7));
                dc.DrawLine(line,new Point(0,-4.6),new Point(2.6,-6.7));
                dc.Pop();
              }
            });
          }
        }
      }
      void Add(double angle,Action<DrawingContext> draw){
        var group=new DrawingGroup();
        using(var dc=group.Open()){
          dc.DrawRectangle(Brushes.Transparent,null,new Rect(-10,-10,20,20));
          dc.PushTransform(new RotateTransform(angle));
          draw(dc);
          dc.Pop();
        }
        var sprite=new DrawingImage(group);
        sprite.Freeze();
        Sprites.Add(sprite);
      }
    }
  }
}
