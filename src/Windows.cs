using System;
using System.Text;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
namespace EeveeIme{
  internal static class Native{
    [DllImport("user32.dll")]internal static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
    [DllImport("user32.dll")]internal static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]internal static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]internal static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint id,ref GUI info);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder name,int length);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,Stroke[] inputs,int size);
    [StructLayout(LayoutKind.Sequential)]
    struct GUI{
      public int size,flags;
      public IntPtr active,focus,capture,menu,move,caret;
      public int x,y,r,b;
    }
    // The executable targets x64. INPUT is 40 bytes including the union.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Stroke{
      [FieldOffset(0)]public uint type;
      [FieldOffset(10)]public ushort unicode;
      [FieldOffset(12)]public uint flags;
    }
    internal sealed class Target{
      public IntPtr Window,Focus;public uint Process;
      public string App;
    }
    static IntPtr FocusOf(IntPtr win){
      uint pid;var thread=GetWindowThreadProcessId(win,out pid);
      var g=new GUI{size=Marshal.SizeOf(typeof(GUI))};
      return thread!=0&&GetGUIThreadInfo(thread,ref g)?g.focus:IntPtr.Zero;
    }
    static bool IsPassword(IntPtr hwnd){
      var name=new StringBuilder(128);GetClassName(hwnd,name,name.Capacity);
      return name.ToString().IndexOf("edit",StringComparison.OrdinalIgnoreCase)>=0&&(GetStyle(hwnd,-16).ToInt64()&32)!=0;
    }
    public static Target Capture(IntPtr self){
      var hwnd=GetForegroundWindow();
      if(hwnd==IntPtr.Zero||hwnd==self)return null;
      uint pid;GetWindowThreadProcessId(hwnd,out pid);
      var focus=FocusOf(hwnd);if(focus==IntPtr.Zero||IsPassword(focus))return null;
      try{
        using(var p=System.Diagnostics.Process.GetProcessById((int)pid)){
          string name=p.ProcessName;
          if(name.Length>20)name=name.Substring(0,20);
          return new Target{Window=hwnd,Focus=focus,Process=pid,App=name};
        }
      }catch{return null;}
    }
    public static async Task<bool> Insert(Target t,string text){
      if(t==null||string.IsNullOrWhiteSpace(text)||!IsWindow(t.Window)||text.Length>300)return false;
      foreach(char c in text)if(char.IsControl(c)||c=='\u2028'||c=='\u2029')return false;
      uint pid;GetWindowThreadProcessId(t.Window,out pid);
      if(t.Process!=pid)return false;
      SetForegroundWindow(t.Window);
      for(int i=0;i<24;i++){
        await Task.Delay(17);
        if(GetForegroundWindow()!=t.Window)continue;
        if(GetAsyncKeyState(0x11)<0||GetAsyncKeyState(0x12)<0||GetAsyncKeyState(0x10)<0||GetAsyncKeyState(0x5b)<0||GetAsyncKeyState(0x5c)<0)continue;
        if(FocusOf(t.Window)!=t.Focus||IsPassword(t.Focus))return false;
        var strokes=new Stroke[text.Length*2];
        for(int j=0;j<text.Length;j++){
          strokes[j*2]=new Stroke{type=1,unicode=text[j],flags=4};
          strokes[j*2+1]=new Stroke{type=1,unicode=text[j],flags=6};
        }
        if(GetForegroundWindow()!=t.Window)return false;
        return SendInput((uint)strokes.Length,strokes,40)==(uint)strokes.Length;
      }
      return false;
    }
  }
}
