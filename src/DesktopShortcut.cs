using System;
using System.Runtime.InteropServices;
using System.Text;

namespace EeveeIme {
  // The command opener is an ordinary typing key. Register it only while
  // the shell desktop itself has keyboard focus, never as a global binding.
  // These accessibility events report focus changes, not keystrokes.
  internal sealed class DesktopShortcut : IDisposable {
    readonly IntPtr owner;
    readonly int id,code;
    readonly WinEvent changed;
    IntPtr foregroundEvents,desktopEvents;
    uint desktopThread;
    bool registered;
    const uint Foreground=3,MoveSizeEnd=11,Focus=0x8005,StateChange=0x800a;
    const uint GetEditControl=0x1018,GetSelectedCount=0x1032;
    const int MovingOrMenu=0x2|0x4|0x8|0x10;
    internal DesktopShortcut(IntPtr owner,int id,int code){
      this.owner=owner;this.id=id;this.code=code;
      changed=OnChange;
      foregroundEvents=SetWinEventHook(Foreground,MoveSizeEnd,IntPtr.Zero,changed,0,0,0);
      Refresh();
    }
    void OnChange(IntPtr hook,uint kind,IntPtr window,int obj,int child,uint thread,uint time){
      if(kind==Foreground||desktopThread!=0)Refresh();
    }
    static string Class(IntPtr handle){
      var name=new StringBuilder(64);
      return GetClassName(handle,name,name.Capacity)>0?name.ToString():"";
    }
    static uint ShellThread(IntPtr window){
      if(window==IntPtr.Zero||Native.GetWindowThreadProcessId(GetShellWindow(),out uint shell)==0)return 0;
      uint thread=Native.GetWindowThreadProcessId(window,out uint pid);
      if(thread==0||pid!=shell)return 0;
      string name=Class(window);
      return name=="Progman"||name=="WorkerW"?thread:0;
    }
    // A list view hosted by an Explorer folder is not the desktop. A
    // focused rename editor, selection, menu, drag or hung shell fails closed.
    static bool Empty(IntPtr list,uint request)=>
      SendMessageTimeoutW(list,request,IntPtr.Zero,IntPtr.Zero,3,20,out var result)!=IntPtr.Zero&&result==IntPtr.Zero;
    static bool Blank(IntPtr window,uint thread){
      var info=new GuiThread{Size=Marshal.SizeOf<GuiThread>()};
      if(!GetGUIThreadInfo(thread,ref info)||(info.Flags&MovingOrMenu)!=0||info.Active!=window||info.Focus==IntPtr.Zero||
         info.Menu!=IntPtr.Zero||info.Move!=IntPtr.Zero||info.Capture!=IntPtr.Zero||info.Caret!=IntPtr.Zero)return false;
      var view=GetParent(info.Focus);
      return view!=IntPtr.Zero&&GetParent(view)==window&&Class(view)=="SHELLDLL_DefView"&&
        Class(info.Focus)=="SysListView32"&&Native.GetWindowThreadProcessId(info.Focus,out _)==thread&&
        Empty(info.Focus,GetEditControl)&&Empty(info.Focus,GetSelectedCount)&&Native.GetForegroundWindow()==window;
    }
    void Watch(uint thread){
      if(thread==desktopThread)return;
      Release();
      if(desktopEvents!=IntPtr.Zero)UnhookWinEvent(desktopEvents);
      desktopEvents=thread==0?IntPtr.Zero:SetWinEventHook(Focus,StateChange,IntPtr.Zero,changed,0,thread,0);
      desktopThread=desktopEvents==IntPtr.Zero?0:thread;
    }
    void Release(){
      if(registered)Native.UnregisterHotKey(owner,id);
      registered=false;
    }
    void Refresh(){
      if(foregroundEvents==IntPtr.Zero)return;
      var window=Native.GetForegroundWindow();
      Watch(ShellThread(window));
      if(desktopThread==0||!Blank(window,desktopThread)){Release();return;}
      if(!registered)registered=Native.RegisterHotKey(owner,id,0x4000u|(uint)(code>>8),(uint)(code&255));
    }
    internal bool CanOpen(){
      if(!registered)return false;
      Refresh();
      return registered;
    }
    public void Dispose(){
      Watch(0);
      if(foregroundEvents!=IntPtr.Zero)UnhookWinEvent(foregroundEvents);
      foregroundEvents=IntPtr.Zero;
    }
    delegate void WinEvent(IntPtr hook,uint kind,IntPtr window,int obj,int child,uint thread,uint time);
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThread {
      internal int Size,Flags;
      internal IntPtr Active,Focus,Capture,Menu,Move,Caret;
      internal int Left,Top,Right,Bottom;
    }
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder text,int size);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref GuiThread info);
    [DllImport("user32.dll",ExactSpelling=true)]
    static extern IntPtr SendMessageTimeoutW(IntPtr window,uint message,IntPtr w,IntPtr l,uint flags,uint timeout,out IntPtr result);
    [DllImport("user32.dll")]
    static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,WinEvent callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
  }
}
