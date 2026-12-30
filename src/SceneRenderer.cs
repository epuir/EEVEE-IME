using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen=System.Windows.Forms.Screen;

namespace EeveeIme {
  // The task host and exported player launch this same renderer in an isolated
  // STA child. Only this playback path creates free-program VMs.
  internal static class SceneRenderer {
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    internal static int Run(string script){
      try{
        try{SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
        var scene=SceneProgram.Parse(script);
        string name=Environment.GetEnvironmentVariable("EEVEE_PANEL");
        const string prefix=@"Local\EEVEE.Panel.";
        if(name==null||!name.StartsWith(prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name.Substring(prefix.Length),"N",out _))
          throw new InvalidOperationException("未找到此场景的调节面板。");
        using(var panel=ScriptPanel.Parse(script)){
          if(panel==null)throw new InvalidOperationException("场景缺少调节参数。");
          using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.Read))
          using(var view=map.CreateViewAccessor(0,panel.Items.Length*sizeof(double),MemoryMappedFileAccess.Read))
          using(var free=scene.JavaScript==null?null:new FreeRenderer(name))
            new Playback(scene,panel,view,free).Play();
        }
        return 0;
      }catch(Exception ex){
        using(var err=new StreamWriter(Console.OpenStandardError(),new UTF8Encoding(false)))
          err.WriteLine("无法显示桌面场景。"+ex.GetBaseException().Message);
        return 1;
      }
    }

    sealed class Surface:FrameworkElement {
      [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetStyle(IntPtr hwnd,int index);
      [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int SetStyle(IntPtr hwnd,int index,int value);
      [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hwnd,IntPtr z,int x,int y,int width,int height,uint flags);
      const int Passive=0x08000000|0x80|0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
      internal readonly Window Host;
      internal readonly System.Drawing.Rectangle Bounds;
      internal readonly DrawingVisual Frame=new DrawingVisual();
      internal FreeRenderer.Machine Machine;
      protected override int VisualChildrenCount=>1;
      protected override Visual GetVisualChild(int index)=>index==0?Frame:throw new ArgumentOutOfRangeException(nameof(index));
      internal Surface(Screen monitor){
        Bounds=monitor.Bounds;
        AddVisualChild(Frame);
        Host=new Window{
          WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
          ShowActivated=false,Focusable=false,IsHitTestVisible=false,Topmost=true,
          AllowsTransparency=true,Background=Brushes.Transparent,Content=this,Opacity=0
        };
      }
      internal void Open(){
        IntPtr hwnd=new WindowInteropHelper(Host).EnsureHandle();
        SetStyle(hwnd,-20,GetStyle(hwnd,-20)|Passive);
        // Place the HWND in screen pixels, then draw the content in WPF DIPs.
        void Position(){
          if((GetStyle(hwnd,-20)&Passive)!=Passive||
            !SetWindowPos(hwnd,IntPtr.Zero,Bounds.X,Bounds.Y,Bounds.Width,Bounds.Height,0x14))
            throw new InvalidOperationException("无法创建鼠标可穿透的场景窗口。");
        }
        Position();Host.Show();Position();
        Host.Opacity=1;
      }
    }

    sealed class Playback {
      readonly SceneProgram scene;
      readonly ScriptPanel panel;
      readonly MemoryMappedViewAccessor view;
      readonly FreeRenderer free;
      readonly List<Surface> surfaces=new List<Surface>();
      readonly DispatcherFrame loop=new DispatcherFrame();
      readonly Stopwatch watch=new Stopwatch();
      readonly double[] values,travel;
      double last,nextScreenCheck;
      long lastSecond=-1;
      bool dirty=true;
      internal Playback(SceneProgram scene,ScriptPanel panel,MemoryMappedViewAccessor view,FreeRenderer free){
        this.scene=scene;this.panel=panel;this.view=view;this.free=free;
        // A zero from the map must be validated even on the very first tick.
        values=Array.ConvertAll(panel.Items,item=>double.NaN);
        travel=free==null?new double[scene.Layers.Length]:null;
      }
      void RefreshDisplays(){
        var screens=Screen.AllScreens;
        if(screens.Length==0)throw new InvalidOperationException("没有可用的显示器。");
        if(surfaces.Count==screens.Length){
          int i=0;
          while(i<screens.Length&&surfaces[i].Bounds==screens[i].Bounds)i++;
          if(i==screens.Length)return;
        }
        CloseDisplays();
        foreach(var screen in screens){
          var surface=new Surface(screen);
          surfaces.Add(surface);
          surface.SizeChanged+=(s,e)=>dirty=true;
          surface.Open();
        }
        dirty=true;
      }
      void CloseDisplays(){
        foreach(var surface in surfaces)surface.Machine?.Dispose();
        foreach(var surface in surfaces)surface.Host.Close();
        surfaces.Clear();
      }
      internal void Play(){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
        Exception error=null;
        timer.Tick+=(s,e)=>{
          try{Update();}
          catch(Exception ex){error=ex;loop.Continue=false;}
        };
        try{
          RefreshDisplays();
          Update();
          watch.Start();
          timer.Start();
          Dispatcher.PushFrame(loop);
          if(error!=null)throw error;
        }finally{
          timer.Stop();CloseDisplays();
        }
      }
      void Update(){
        double seconds=watch.Elapsed.TotalSeconds;
        if(seconds>=nextScreenCheck){
          RefreshDisplays();
          nextScreenCheck=seconds+1;
        }
        for(int i=0;i<values.Length;i++){
          double number=view.ReadDouble(i*sizeof(double));
          if(number==values[i])continue;
          values[i]=panel.Items[i].Snap(number);
          dirty=true;
        }
        double duration=Value(scene.Duration,values);
        if(duration>0&&seconds>=duration){loop.Continue=false;return;}
        if(free!=null){
          var cursor=System.Windows.Forms.Cursor.Position;
          foreach(var surface in surfaces){
            if(!surface.Host.IsVisible){loop.Continue=false;return;}
            double width=surface.ActualWidth,height=surface.ActualHeight;
            if(width<=0||height<=0)continue;
            var area=surface.Bounds;
            double x=-1,y=-1;
            if(area.Contains(cursor)){
              x=(cursor.X-area.Left)*width/area.Width;
              y=(cursor.Y-area.Top)*height/area.Height;
            }
            if(surface.Machine==null)surface.Machine=new FreeRenderer.Machine(free,scene.JavaScript);
            surface.Machine.Draw(surface.Frame,seconds,width,height,values,x,y,VisualTreeHelper.GetDpi(surface).PixelsPerDip);
          }
          return;
        }
        DateTime now=DateTime.Now;
        long second=now.Ticks/TimeSpan.TicksPerSecond;
        for(int i=0;i<scene.Layers.Length;i++){
          var layer=scene.Layers[i];
          if(Value(layer.Enabled,values)==0)continue;
          // Integrate speed so moving a slider never teleports the layer.
          double speed=Speed(layer,values);
          travel[i]+=speed*(seconds-last);
          dirty|=speed!=0||layer.Op=="clock"&&second!=lastSecond||
            layer.Op=="countdown"&&Math.Ceiling(duration-seconds)!=Math.Ceiling(duration-last);
        }
        last=seconds;lastSecond=second;
        foreach(var surface in surfaces){
          if(!surface.Host.IsVisible){loop.Continue=false;return;}
          if(!dirty)continue;
          using(var dc=surface.Frame.RenderOpen())Paint(dc,scene,values,seconds,surface.ActualWidth,surface.ActualHeight,
            now,travel,VisualTreeHelper.GetDpi(surface).PixelsPerDip);
        }
        dirty=false;
      }
    }

    static double Value(double argument,double[] values)=>argument<0?values[(int)(-argument)-1]:argument;
    static double Speed(SceneProgram.Layer layer,double[] values){
      switch(layer.Op){
        case "snow":case "rain":case "stars":case "bubbles":return Value(layer.Args[2],values);
        case "buddy":return Value(layer.Args[4],values);
        default:return 0;
      }
    }
    static SolidColorBrush Ink(int rgb){
      var brush=new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
      brush.Freeze();
      return brush;
    }
    // Headless previews are strictly declarative. Never evaluate a program
    // during preview, validation, storage, or export.
    internal static DrawingVisual Draw(SceneProgram scene,double[] values,double seconds,double width,double height){
      var visual=new DrawingVisual();
      if(scene.JavaScript!=null)return visual;
      using(var dc=visual.RenderOpen())
        Paint(dc,scene,values,seconds,width,height,DateTime.Now,null,1);
      return visual;
    }
    static void Paint(DrawingContext dc,SceneProgram scene,double[] values,double seconds,double width,double height,
                      DateTime now,double[] travel,double dpi){
      if(width<=0||height<=0)return;
      double duration=Value(scene.Duration,values);
      if(duration>0&&seconds>=duration)return;
      var viewport=new Rect(0,0,width,height);
      dc.PushClip(new RectangleGeometry(viewport));
      for(int i=0;i<scene.Layers.Length;i++){
        var layer=scene.Layers[i];
        if(Value(layer.Enabled,values)==0)continue;
        double Arg(int index)=>Value(layer.Args[index],values);
        double opacity=Arg(layer.Args.Length-1)/100;
        if(opacity<=0)continue;
        double distance=travel==null?seconds*Speed(layer,values):travel[i];
        int color=(int)Arg(0);
        dc.PushOpacity(opacity);
        switch(layer.Op){
          case "tint":
            dc.DrawRectangle(Ink(color),null,viewport);
            break;
          case "snow":case "rain":case "stars":case "bubbles":
            Particles(dc,layer.Op,color,(int)Arg(1),Arg(3),i,distance,width,height);
            break;
          case "countdown":case "text":case "clock":{
            var content=layer.Op=="text"?layer.Text:layer.Op=="clock"?now.ToString("HH:mm:ss",CultureInfo.InvariantCulture):
              Math.Ceiling(Math.Max(0,duration-seconds)).ToString(CultureInfo.InvariantCulture);
            var text=new FormattedText(content,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
              new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal),
              Arg(1),new SolidColorBrush(Color.FromArgb(140,0,0,0)),dpi);
            double x=width*Arg(2)/100-text.Width/2,y=height*Arg(3)/100-text.Height/2;
            dc.DrawText(text,new Point(x+1,y+Math.Max(1,Arg(1)/32)));
            text.SetForegroundBrush(Ink(color));
            dc.DrawText(text,new Point(x,y));
            break;
          }
          case "buddy":{
            double size=Math.Min(Math.Min(width,height),Arg(1)),span=width-size;
            double left=Math.Min(span,Math.Max(0,width*Arg(2)/100-size/2));
            double top=Math.Min(height-size,Math.Max(0,height*Arg(3)/100-size/2));
            if(span>0)left=span-Math.Abs((left+distance)%(2*span)-span);
            dc.DrawImage(SkinCatalog.Get(color).Buddy,new Rect(left,top,size,size));
            break;
          }
          case "circle":case "rect":{
            double x=width*Arg(3)/100,y=height*Arg(4)/100,w=Arg(1),h=Arg(2);
            if(layer.Op=="circle")dc.DrawEllipse(Ink(color),null,new Point(x,y),w/2,h/2);
            else dc.DrawRectangle(Ink(color),null,new Rect(x-w/2,y-h/2,w,h));
            break;
          }
          default:throw new InvalidOperationException("无法识别场景图层。");
        }
        dc.Pop();
      }
      dc.Pop();
    }

    // Stable per-layer positions keep the first N particles unchanged when
    // density changes. Depth modulates size and velocity without a frame cache.
    static void Particles(DrawingContext dc,string op,int color,int count,double size,int index,double distance,double w,double h){
      // Same sequence and draw order as Standalone/Mac/SceneMath.h.
      uint seed=1+3001u*(uint)index;
      double Sample(){
        unchecked{
          uint n=seed++;
          n=(n^(n>>16))*0x7feb352du;
          n=(n^(n>>15))*0x846ca68bu;
          return (n^(n>>16))/4294967296.0;
        }
      }
      var brush=Ink(color);
      var rain=new Pen(brush,Math.Max(.8,size*.18)){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
      var rim=new Pen(brush,Math.Max(.8,size*.055));
      var mist=new SolidColorBrush(brush.Color){Opacity=.18};
      rain.Freeze();rim.Freeze();mist.Freeze();
      double band=h+size*8;
      for(int n=0;n<count;n++){
        double depth=.42+.58*Sample(),phase=Sample()*2*Math.PI;
        double x=Sample()*w,y=Sample(),r=size*depth/2;
        if(op=="stars"){
          r*=.65+.35*Math.Sin(distance*.04+phase);
          var center=new Point(x,y*h);
          dc.DrawEllipse(mist,null,center,2*r,2*r);
          dc.DrawEllipse(brush,null,center,r,.23*r);
          dc.DrawEllipse(brush,null,center,.23*r,r);
        }else if(op=="rain"){
          y=(y*band+distance*depth)%band-4*size;
          dc.DrawLine(rain,new Point(x+r,y),new Point(x,y+8*r));
        }else{
          x+=Math.Sin(phase+distance*.018)*Math.Min(24,w*.03);
          y=(y*band+distance*depth)%band-4*size;
          if(op=="snow"){
            dc.DrawEllipse(mist,null,new Point(x,y),r*1.7,r*1.7);
            dc.DrawEllipse(brush,null,new Point(x,y),r,r);
          }else{
            y=h-y;
            dc.DrawEllipse(mist,rim,new Point(x,y),r,r);
            dc.DrawEllipse(brush,null,new Point(x-r*.34,y-r*.37),r*.19,r*.16);
          }
        }
      }
    }
  }
}
