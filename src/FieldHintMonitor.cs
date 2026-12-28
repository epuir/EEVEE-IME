using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Pixel=System.Drawing.Point;

namespace EeveeIme {
  // Mouse only. No global keyboard hook, accessibility subscription, screenshots,
  // or continuously running timer. A stationary click starts a short-lived probe.
  internal sealed class FieldHintMonitor:IDisposable {
    [StructLayout(LayoutKind.Sequential)]
    struct Device{public ushort page,usage;public uint flags;public IntPtr target;}
    // The broker is x64. RAWINPUTHEADER is 24 bytes, RAWMOUSE.usButtonFlags at +4.
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct MousePacket{[FieldOffset(0)]public uint type;[FieldOffset(28)]public ushort buttons;}
    [StructLayout(LayoutKind.Sequential)]struct LastInput{public uint size,time;}
    [DllImport("user32.dll")]static extern bool RegisterRawInputDevices(ref Device device,uint count,uint size);
    [DllImport("user32.dll")]static extern uint GetRawInputData(IntPtr h,uint mode,out MousePacket data,ref uint size,uint header);
    [DllImport("user32.dll")]static extern bool GetLastInputInfo(ref LastInput data);
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Pixel pos);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    [DllImport("kernel32.dll")]static extern uint GetCurrentProcessId();
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(65)};
    readonly HwndSource source;
    readonly uint self=GetCurrentProcessId();
    static readonly SemaphoreSlim probing=new SemaphoreSlim(1,1);
    FieldHintWindow popup;
    readonly Action<EmbeddedEditor> open;
    readonly Func<string> shortcut;
    Native.Target target;
    Pixel? pressed;
    Pixel click,lastPos;
    IntPtr window;
    int generation,start;
    uint lastActivity;
    bool disposed;
    internal bool Listening{get;private set;}
    static bool Register(IntPtr h){
      var dev=new Device{page=1,usage=2,flags=h==IntPtr.Zero?1u:0x100u,target=h}; // REMOVE or INPUTSINK
      return RegisterRawInputDevices(ref dev,1,(uint)Marshal.SizeOf(typeof(Device)));
    }
    internal FieldHintMonitor(IntPtr hwnd,Action<EmbeddedEditor> open=null,Func<string> shortcut=null){
      this.open=open;this.shortcut=shortcut;
      source=HwndSource.FromHwnd(hwnd);
      timer.Tick+=Tick;
      source.AddHook(Mouse);
      Listening=Register(hwnd);
    }
    internal static bool IsClick(Pixel from,Pixel to)=>Math.Abs(from.X-to.X)<=SystemParameters.MinimumHorizontalDragDistance&&
      Math.Abs(from.Y-to.Y)<=SystemParameters.MinimumVerticalDragDistance;
    IntPtr Mouse(IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled){
      if(disposed||msg!=0xff)return IntPtr.Zero;
      uint size=48;
      if(GetRawInputData(lp,0x10000003,out var packet,ref size,24)!=48||packet.type!=0||packet.buttons==0)return IntPtr.Zero;
      try{
        if(packet.buttons==1&&popup!=null&&GetCursorPos(out var cursor)&&popup.OverButton(cursor)){
          pressed=null;return IntPtr.Zero;
        }
        Clear();
        var down=pressed;pressed=null;
        if(!GetCursorPos(out var p))return IntPtr.Zero;
        if(packet.buttons==1)pressed=p;
        else if(packet.buttons==2&&down.HasValue&&IsClick(down.Value,p)){
          window=Native.GetForegroundWindow();
          if(window==IntPtr.Zero||Native.GetWindowThreadProcessId(window,out var pid)==0||pid==self)return IntPtr.Zero;
          var last=new LastInput{size=8};
          if(!GetLastInputInfo(ref last))return IntPtr.Zero;
          click=lastPos=p;lastActivity=last.time;start=Environment.TickCount;
          timer.Start();
        }
      }catch{Clear();}
      return IntPtr.Zero; // retain default WM_INPUT processing
    }
    // A changed last-input timestamp with a stationary pointer means typing
    // or a navigation key. No key code or text is collected.
    bool Current(){
      var last=new LastInput{size=8};
      if(disposed||!timer.IsEnabled||Native.GetForegroundWindow()!=window||
         !GetLastInputInfo(ref last)||!GetCursorPos(out var pos)||
         last.time!=lastActivity&&pos==lastPos)return false;
      lastPos=pos;lastActivity=last.time;
      return target==null||CommandField.Current(target);
    }
    async void Tick(object sender,EventArgs args){
      int serial=generation;
      try{
        int age=unchecked(Environment.TickCount-start);
        if(!Current()||age>3600){Clear();return;}
        if(age<260||target!=null)return;
        target=Native.Capture(source.Handle);
        if(target==null||target.Window!=window||target.Process==self||target.App==null||
           GetWindowDisplayAffinity(window,out var protection)&&protection!=0||!probing.Wait(0)){
          Clear();return;
        }
        var original=target;var point=click;
        // A click can open a virtual dialog away from the actual click.
        // Only the unique, focused edit is eligible. No keyboard interception.
        var embedded=open!=null&&original.Focus==original.Window?
          EmbeddedEditor.Find(original):Task.FromResult<EmbeddedEditor>(null);
        var read=Task.Run(()=>{
          Rect bounds=Rect.Empty;FieldHint hint=null;
          try{hint=FieldHint.Read(original,point,out bounds);}
          catch{}finally{probing.Release();}
          return new{hint,bounds};
        });
        var done=await Task.WhenAny(read,Task.Delay(650));
        var editor=await embedded;
        if(serial!=generation)return;
        if(editor?.Detached==true&&Current()){
          if(popup==null)popup=new FieldHintWindow();
          popup.Offer(editor.Bounds,shortcut?.Invoke()??"",()=>{Clear();open(editor);});
          return;
        }
        if(done!=read||!Current()||read.Result.hint==null||!read.Result.bounds.Contains(point.X,point.Y)){
          Clear();return;
        }
        if(popup==null)popup=new FieldHintWindow();
        popup.Present(read.Result.hint,read.Result.bounds,point);
      }catch{if(serial==generation)Clear();}
    }
    void Clear(){
      generation++;timer.Stop();target=null;
      if(popup?.IsVisible==true)popup.Clear();
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;Clear();timer.Tick-=Tick;
      if(Listening)Register(IntPtr.Zero);
      Listening=false;
      if(!source.IsDisposed)source.RemoveHook(Mouse);
      popup?.Close();popup=null;
    }
  }
}
