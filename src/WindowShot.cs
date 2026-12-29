using System;
using System.IO;
using PixelFormat=System.Drawing.Imaging.PixelFormat;
using Imaging=System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;

namespace EeveeIme {
  // A vision request is bound to the foreground window of the TSF pipe client.
  // No desktop capture, clipboard fallback or screenshot files.
  internal sealed partial class WindowShot {
    [StructLayout(LayoutKind.Sequential)]struct Bounds{public int left,top,right,bottom;}
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out Bounds bounds);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    const uint FullContent=2; // PW_RENDERFULLCONTENT without PW_CLIENTONLY
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetStyle(IntPtr h,int n);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetStyle(IntPtr h,int n,IntPtr value);
    static readonly SemaphoreSlim printing=new SemaphoreSlim(1,1);
    readonly Native.Target target;
    readonly IntPtr panel;
    readonly uint writerEditor;
    // All settings pages share an HWND. Invalidate even a request that
    // straddles a complete visit to the private connections page.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr,object> screens=
      new System.Collections.Concurrent.ConcurrentDictionary<IntPtr,object>();
    static readonly object blocked=new object();
    static object Screen(IntPtr handle)=>screens.TryGetValue(handle,out var value)?value:null;
    internal static void PrivateScreen(IntPtr handle,bool active){
      if(handle!=IntPtr.Zero)screens[handle]=active?blocked:new object();
    }
    internal static void ForgetScreen(IntPtr handle)=>screens.TryRemove(handle,out _);
    readonly object screen;
    bool AllowedScreen=>screen!=blocked&&screen==Screen(target.Window);
    WindowShot(Native.Target t,IntPtr owner=default(IntPtr),uint writer=0){
      target=t;panel=owner;writerEditor=writer;screen=Screen(t.Window);
    }
    internal string DialogueField=>target.DialogueField;
    internal bool? CocosConsole=>target.CocosConsole;
    internal bool SiteWindow=>Native.SiteWindow(target);
    internal string ConversationWindow=>target.Process+"/"+target.Window.ToInt64();
    internal Task<FieldKind> Field(FieldKind scope,CancellationToken ct)=>CommandField.Detect(target,scope,ct);
    public string ApplicationName=>string.IsNullOrEmpty(target.App)?"当前应用":AppScope.Name(target.App);
    internal Native.Target EditorTarget=>target;
    bool sheetPanel,blenderPanel;
    internal static WindowShot ForPanel(Native.Target origin,IntPtr owner,bool sheet=false,bool blender=false){
      if(origin==null||owner==IntPtr.Zero||origin.Window==owner||origin.Process==0||origin.Focus==IntPtr.Zero)return null;
      var shot=new WindowShot(origin,owner){sheetPanel=sheet,blenderPanel=blender};
      return shot.CurrentForWriting()?shot:null;
    }
    internal static WindowShot BindWriting(uint client,string handle,string focus){
      if(!long.TryParse(focus,out var field)||field<=0)return null;
      var shot=Bind(client,handle,writing:true);
      // WPS can put the document canvas and frame in separate processes.
      // Bind the exact TSF caller and focus, never any editor with that name.
      if(shot==null&&client!=0&&long.TryParse(handle,out var id)&&id>0){
        var t=Native.Capture(IntPtr.Zero);
        if(t!=null&&t.Window.ToInt64()==id&&t.Focus.ToInt64()==field&&
            t.Process!=client&&SheetCommand.Wps(t.App)&&
            Native.GetWindowThreadProcessId(t.Focus,out var owner)!=0&&owner==client&&
            SheetCommand.Wps(AppScope.FromProcess(client))&&AppScope.SameOfficeFolder(t.Process,client)){
          bool writer=WpsWriter.IsDocument(t,client);
          if(!writer&&!SheetTarget.IsSheetHost(t))return null;
          var exact=new WindowShot(t,writer:writer?client:0);
          if(exact.CurrentForWriting())shot=exact;
        }
      }
      return shot!=null&&shot.target.Focus.ToInt64()==field?shot:null;
    }
    internal static WindowShot Bind(uint client,string handle,bool writing=false){
      if(client==0||!long.TryParse(handle,out var id)||id<=0)return null;
      var t=Native.Capture(IntPtr.Zero);
      if(t==null||t.Process!=client||t.Window.ToInt64()!=id)return null;
      var shot=new WindowShot(t);
      return (writing?shot.CurrentForWriting():shot.Current())?shot:null;
    }
#if CHECK
    Func<bool> testActive,testAlive;
    Func<byte[]> testFrame;
    internal Action TestAfterPixels;
    internal bool TestCaptureBlocked;
    internal static WindowShot ForTest(string app,Func<bool> valid,Func<byte[]> frame,bool? cocosConsole=null,Func<bool> alive=null,IntPtr window=default){
      return new WindowShot(new Native.Target{App=app,CocosConsole=cocosConsole,Window=window}){testActive=valid,testFrame=frame,testAlive=alive};
    }
#endif
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
    // Display affinity prevents reading pixels. Keep identity and private-screen
    // checks even when a command can proceed with the user's text alone.
    internal bool CaptureAllowed(){
#if CHECK
      if(testActive!=null)return !TestCaptureBlocked;
#endif
      return !GetWindowDisplayAffinity(target.Window,out uint affinity)||affinity==0;
    }
    internal bool OriginAlive()=>WritingOriginAlive()&&CaptureAllowed();
    internal bool WritingOriginAlive(){
      if(!AllowedScreen)return false;
#if CHECK
      if(testActive!=null)return testAlive?.Invoke()??true;
#endif
      return GetWindowThreadProcessId(target.Window,out uint process)!=0&&process==target.Process&&
        (writerEditor==0||WpsWriter.IsDocument(target,writerEditor));
    }
    public bool Current()=>CurrentForWriting()&&CaptureAllowed();
    internal bool CurrentForWriting(){
      if(!AllowedScreen)return false;
#if CHECK
      if(testActive!=null)return testActive();
#endif
      if(!IsWindowVisible(target.Window)||IsIconic(target.Window)||
         (writerEditor!=0&&(!IsWindowVisible(target.Focus)||!WpsWriter.IsDocument(target,writerEditor))))return false;
      if(panel!=IntPtr.Zero){
        // The hotkey panel owns the foreground. Keep the original application
        // and input field, never pick another window behind the panel.
        return Native.GetForegroundWindow()==panel&&
          (Native.SameTarget(target)||sheetPanel&&Native.InactiveSheet(target)||blenderPanel&&Native.InactiveBlender(target));
      }
      var t=Native.Capture(IntPtr.Zero);
      return t!=null&&t.Window==target.Window&&t.Process==target.Process&&t.Focus==target.Focus;
    }

    internal static byte[] Encode(Drawing.Bitmap frame){
      int w=frame.Width,h=frame.Height;
      // Some GPU-backed hosts return a flat black or white surface.
      bool varied=false;
      var first=frame.GetPixel(0,0).ToArgb();
      for(int y=0;y<h&&!varied;y+=Math.Max(1,h/60))
        for(int x=0;x<w;x+=Math.Max(1,w/80))if(frame.GetPixel(x,y).ToArgb()!=first){varied=true;break;}
      if(!varied)return null;
      // Keep small text readable. Try native pixels first and only scale the
      // entire frame when necessary to stay below the existing transport cap.
      const int limit=2*1024*1024;
      var jpeg=Array.Find(Imaging.ImageCodecInfo.GetImageEncoders(),c=>c.FormatID==Imaging.ImageFormat.Jpeg.Guid);
      if(jpeg==null)return null;
      double scale=1;
      for(int attempt=0;attempt<4;attempt++){
        using(var scaled=attempt==0?null:new Drawing.Bitmap(Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(h*scale)),PixelFormat.Format24bppRgb))
        using(var bytes=new MemoryStream())
        using(var settings=new Imaging.EncoderParameters(1)){
          if(scaled!=null)using(var g=Drawing.Graphics.FromImage(scaled)){
            g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(frame,0,0,scaled.Width,scaled.Height);
          }
          settings.Param[0]=new Imaging.EncoderParameter(Imaging.Encoder.Quality,attempt==0?91L:83L);
          (scaled??frame).Save(bytes,jpeg,settings);
          if(bytes.Length<=limit)return bytes.ToArray();
          scale*=Math.Min(0.9,Math.Sqrt((double)limit/bytes.Length)*0.95);
        }
      }
      return null;
    }
    // For contact lookups, encode only the top band of the verified window.
    // Never fall back to the entire conversation when the title is unreadable.
    static byte[] EncodeHeader(Drawing.Bitmap frame,IntPtr window){
      uint dpi=window==IntPtr.Zero?96:GetDpiForWindow(window);
      if(dpi==0)return null;
      int height=Math.Min(frame.Height/4,(int)Math.Round(112*Math.Min(dpi,384u)/96.0));
      if(height<48||frame.Width<240)return null;
      using(var header=frame.Clone(new Drawing.Rectangle(0,0,frame.Width,height),PixelFormat.Format24bppRgb))
        return Encode(header);
    }
    internal static byte[] Render(IntPtr window,Func<bool> confirmPixels=null,bool chatHeader=false){
      var before=Screen(window);
      if(before==blocked)return null;
      // Print the single original top-level HWND, including its non-client
      // title and borders. Never composite other windows or copy the desktop.
      if(window==IntPtr.Zero||window==GetDesktopWindow()||window==GetShellWindow()||
        !IsWindowVisible(window)||IsIconic(window)||(GetWindowDisplayAffinity(window,out var affinity)&&affinity!=0)||
        !GetWindowRect(window,out var rect))return null;
      int w=rect.right-rect.left,h=rect.bottom-rect.top;
      if(w<80||h<60||(long)w*h>18000000)return null;
      using(var frame=new Drawing.Bitmap(w,h,PixelFormat.Format24bppRgb)){
        using(var g=Drawing.Graphics.FromImage(frame)){
          g.Clear(Drawing.Color.Black);
          var dc=g.GetHdc();
          try{if(!PrintWindow(window,dc,FullContent))return null;}
          finally{g.ReleaseHdc(dc);}
        }
        if(!GetWindowRect(window,out var after)||after.right-after.left!=w||after.bottom-after.top!=h)return null;
        // Verify the source while the window pixels are still in our local
        // bitmap. JPEG encoding can outlast the foreground focus by seconds.
        if(before!=Screen(window)||confirmPixels!=null&&!confirmPixels())return null;
        return chatHeader?EncodeHeader(frame,window):Encode(frame);
      }
    }
    public async Task<byte[]> Capture(CancellationToken ct,bool background=false,bool chatHeader=false){
#if CHECK
      if(testFrame!=null){
        ct.ThrowIfCancellationRequested();
        if(!Current())return null;
        var frame=testFrame();
        if(!Current())return null;
        if(chatHeader&&frame!=null){
          using(var data=new MemoryStream(frame,false))
          using(var image=new Drawing.Bitmap(data))frame=EncodeHeader(image,IntPtr.Zero);
        }
        TestAfterPixels?.Invoke();
        return (background?OriginAlive():Current())?frame:null;
      }
#endif
      if(!Current()||!printing.Wait(0))return null;
      // PrintWindow is synchronous and a hung app can fail to return.
      var work=Task.Run(()=>{
        try{return !ct.IsCancellationRequested&&Current()?Render(target.Window,background?Current:null,chatHeader):null;}
        catch{return null;}
        finally{printing.Release();}
      });
      if(await Task.WhenAny(work,Task.Delay(2200,ct)).ConfigureAwait(false)!=work)return null;
      var result=await work.ConfigureAwait(false);
      ct.ThrowIfCancellationRequested();
      return (background?OriginAlive():Current())?result:null;
    }

    static TextBlock Label(string text,int size,Brush ink)=>new TextBlock{Text=text,FontSize=size,
      Foreground=ink,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,4)};
    static Button ActionButton(string text,bool primary){
      var style=new Style(typeof(Button),Application.Current.MainWindow?.TryFindResource(typeof(Button)) as Style);
      style.Setters.Add(new Setter(Control.BackgroundProperty,new DynamicResourceExtension(primary?"Accent":"Soft")));
      style.Setters.Add(new Setter(Control.ForegroundProperty,new DynamicResourceExtension(primary?"OnAccent":"Ink")));
      return new Button{Style=style,Content=text,Focusable=false,IsTabStop=false,Padding=new Thickness(14,8,14,8),
        Margin=new Thickness(9,0,0,0),FontSize=14,BorderThickness=new Thickness(0),Cursor=System.Windows.Input.Cursors.Hand};
    }
    internal static Task<VisionMode> Review(byte[] jpeg,string spelling,string ctx,string pins,
                                      Func<bool> current,CancellationToken ct,string selected,string assistant=null,string reader=null,string writer=null){
      ct.ThrowIfCancellationRequested();
      if(!current())return Task.FromResult(VisionMode.Cancel);
      var image=new BitmapImage();
      using(var bytes=new MemoryStream(jpeg,false)){
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=bytes;image.EndInit();image.Freeze();
      }
      var dialog=new Window{
        Title="EEVEE · 截图预览",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
        Width=Math.Min(780,SystemParameters.WorkArea.Width-24),Height=Math.Min(660,SystemParameters.WorkArea.Height-24),
        ShowActivated=false,ShowInTaskbar=false,Topmost=true,Focusable=false,FontFamily=new FontFamily("Microsoft YaHei UI"),
        WindowStartupLocation=WindowStartupLocation.CenterScreen,AllowsTransparency=true,Background=Brushes.Transparent
      };
      // The TSF host retains focus, including when one of the buttons is clicked.
      dialog.SourceInitialized+=(s,e)=>{
        var h=new WindowInteropHelper(dialog).Handle;
        SetStyle(h,-20,new IntPtr(GetStyle(h,-20).ToInt64()|0x08000080L));
        HwndSource.FromHwnd(h).AddHook(NoActivate);
      };
      var main=new DockPanel();
      dialog.Content=new Border{Child=main,Padding=new Thickness(22,17,22,18),BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(16),Background=SkinUI.Paper};
      var top=new DockPanel();
      DockPanel.SetDock(top,Dock.Top);main.Children.Add(top);
      var mascot=SkinUI.Mascot(53,13);
      top.Children.Add(mascot);
      var header=new StackPanel();top.Children.Add(header);
      bool split=!string.IsNullOrEmpty(assistant);
      bool choose=!split&&!string.IsNullOrEmpty(reader)&&!string.IsNullOrEmpty(writer);
      var title=Label(split?"检查截图，确认双模型补全":choose?"检查截图，选择本次发送方式":"检查截图，确认后发给 "+selected,20,SkinUI.Ink);
      title.FontWeight=FontWeights.SemiBold;header.Children.Add(title);
      header.Children.Add(Label(split?"截图发给 "+assistant+" 识别，摘要和下方文字交给 "+selected+" 补全。请检查敏感信息。":
        choose?"单模型使用 "+reader+" 看图并补全。双模型先由 "+reader+" 看图，再把摘要和下方文字发给 "+writer+"。":
        "确认后发送预览图、拼音、锁定字和下方前文。请检查敏感信息。",13,SkinUI.Muted));
      var bottom=new StackPanel();
      DockPanel.SetDock(bottom,Dock.Bottom);main.Children.Add(bottom);
      var details=new StackPanel();
      details.Children.Add(Label("拼音　"+spelling+(pins==null?"":"　　锁定　"+pins),14,SkinUI.Accent));
      details.Children.Add(Label(string.IsNullOrEmpty(ctx)?"没有附加前文":"前文　"+ctx,13,SkinUI.Ink));
      bottom.Children.Add(new ScrollViewer{Content=details,MaxHeight=120,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
      bottom.Children.Add(Label(split?"本次会调用两个模型，可能分别计费。取消不会发送。":
        choose?"点击下方按钮即发送，双模型会调用两次。请检查敏感信息。":"确认后发给当前模型，需支持图片输入，可能产生费用。",12,SkinUI.Muted));
      var buttons=new WrapPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
      bottom.Children.Add(buttons);
      var cancel=ActionButton("取消  "+Shortcuts.Label("Cancel"),false);cancel.Name="CancelShot";buttons.Children.Add(cancel);
      var preview=new Image{Source=image,Stretch=Stretch.Uniform};
      main.Children.Add(new Border{Child=preview,Background=SkinUI.Soft,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,10,0,10)});
      var done=new TaskCompletionSource<VisionMode>(TaskCreationOptions.RunContinuationsAsynchronously);
      bool closed=false;
      var accepted=VisionMode.Cancel;
      var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
      var until=DateTime.UtcNow.AddSeconds(30);
      timer.Tick+=(s,e)=>{if(!closed&&(!current()||DateTime.UtcNow>=until))dialog.Close();};
      cancel.Click+=(s,e)=>dialog.Close();
      void AddSend(string name,string caption,VisionMode route){
        var button=ActionButton(caption,route==VisionMode.Max||route==VisionMode.Selected);
        button.Name=name;
        button.Click+=(s,e)=>{
          if(closed)return;
          if(DateTime.UtcNow<until&&!ct.IsCancellationRequested&&current())accepted=route;
          dialog.Close();
        };
        buttons.Children.Add(button);
      }
      if(!choose)AddSend("SendSelected",split?"确认双模型补全":selected?.Length>26?"确认发送":"发送至 "+selected,VisionMode.Selected);
      else{
        AddSend("SendShot","仅识图模型",VisionMode.ReaderOnly);
        AddSend("SendPro","双模型 · 不思考",VisionMode.Pair);
        AddSend("SendLight","双模型 · 轻量",VisionMode.Light);
        AddSend("SendDeep","双模型 · 深度",VisionMode.Deep);
        AddSend("SendMax","双模型 · 最高",VisionMode.Max);
      }
      var reg=ct.Register(()=>dialog.Dispatcher.BeginInvoke(new Action(()=>{if(!closed)dialog.Close();})));
      dialog.Closed+=(s,e)=>{
        closed=true;timer.Stop();reg.Dispose();preview.Source=null;
        done.TrySetResult(ct.IsCancellationRequested?VisionMode.Cancel:accepted);
      };
      dialog.Show();timer.Start();
      return done.Task;
    }
    static IntPtr NoActivate(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
      if(msg==0x21){handled=true;return new IntPtr(3);}
      return IntPtr.Zero;
    }
  }
}
