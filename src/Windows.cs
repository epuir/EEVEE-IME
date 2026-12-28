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
      [FieldOffset(8)]public ushort virtualKey;
      [FieldOffset(10)]public ushort unicode;
      [FieldOffset(12)]public uint flags;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int size);
    internal static bool SiteWindow(Target t){
      if(t==null||t.Process==0||GetWindowThreadProcessId(t.Window,out var pid)==0||pid!=t.Process)return false;
      var text=new StringBuilder(1024);
      int n=GetWindowText(t.Window,text,text.Capacity);
      return n>0&&n<text.Capacity-1&&!RecentPagePolicy.PrivateWindow(text.ToString());
    }
    internal sealed class Target{
      public IntPtr Window,Focus;public uint Process;
      public string App;
      public FieldKind Field;
      internal bool? CocosConsole;
      internal string EditorHint;
      internal FocusBox Selection;
      internal string DialogueField;
      internal EmbeddedEditor Embedded;
    }
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr hwnd,ref System.Drawing.Point point);
    internal static FocusBox CaretPosition(Target t){
      uint thread=GetWindowThreadProcessId(t.Window,out var pid);
      var g=new GUI{size=Marshal.SizeOf(typeof(GUI))};
      if(thread==0||pid!=t.Process||!GetGUIThreadInfo(thread,ref g)||g.focus!=t.Focus||
         g.caret==IntPtr.Zero||g.caret!=t.Focus||g.b<=g.y)return null;
      var origin=new System.Drawing.Point(g.x,g.y);
      if(!ClientToScreen(g.caret,ref origin))return null;
      return WindowShot.Relative(t.Window,new System.Windows.Rect(origin.X,origin.Y,Math.Max(0,g.r-g.x),g.b-g.y));
    }
    static IntPtr FocusOf(IntPtr win){
      uint pid;var thread=GetWindowThreadProcessId(win,out pid);
      var g=new GUI{size=Marshal.SizeOf(typeof(GUI))};
      return thread!=0&&GetGUIThreadInfo(thread,ref g)?g.focus:IntPtr.Zero;
    }
    internal static bool SingleEditor(Target t){
      if(t.Focus==t.Window||GetWindowThreadProcessId(t.Focus,out var pid)==0||pid!=t.Process)return false;
      var name=new StringBuilder(128);
      if(GetClassName(t.Focus,name,name.Capacity)==0)return false;
      string cls=name.ToString();
      return cls.Equals("Edit",StringComparison.OrdinalIgnoreCase)||cls.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase);
    }
    static bool IsPassword(IntPtr hwnd){
      var name=new StringBuilder(128);GetClassName(hwnd,name,name.Capacity);
      return name.ToString().IndexOf("edit",StringComparison.OrdinalIgnoreCase)>=0&&(GetStyle(hwnd,-16).ToInt64()&32)!=0;
    }
    public static bool SameTarget(Target t){
      return t!=null&&IsWindow(t.Window)&&IsWindow(t.Focus)&&
        GetWindowThreadProcessId(t.Window,out uint pid)!=0&&pid==t.Process&&
        FocusOf(t.Window)==t.Focus&&!IsPassword(t.Focus);
    }
    // Excel can report no keyboard focus while the hotkey panel is active.
    // Accept only the original verified spreadsheet, never a different focus.
    internal static bool InactiveSheet(Target t)=>t!=null&&IsWindow(t.Focus)&&
      FocusOf(t.Window)==IntPtr.Zero&&!IsPassword(t.Focus)&&SheetTarget.IsSheetHost(t);
    internal static bool InactiveBlender(Target t)=>t!=null&&t.Window==t.Focus&&IsWindow(t.Window)&&
      GetWindowThreadProcessId(t.Window,out var pid)!=0&&pid==t.Process&&BlenderCommand.Host(AppScope.FromProcess(pid))&&
      FocusOf(t.Window)==IntPtr.Zero&&!IsPassword(t.Focus);
    public static Target Capture(IntPtr self){
      var hwnd=GetForegroundWindow();
      if(hwnd==IntPtr.Zero||hwnd==self)return null;
      uint pid;GetWindowThreadProcessId(hwnd,out pid);
      var focus=FocusOf(hwnd);if(focus==IntPtr.Zero||IsPassword(focus))return null;
      return new Target{Window=hwnd,Focus=focus,Process=pid,App=AppScope.FromProcess(pid)};
    }
    internal static bool CanInsert(Target t,string text,bool consoleCode=false){
      if(string.IsNullOrWhiteSpace(text))return false;
      // A virtual edit can only receive plain, single-line text. Never route
      // a command or a launch ticket through a virtual editor.
      if(t?.Embedded!=null)return !consoleCode&&CanInsert(null,text);
      if(consoleCode)return t!=null&&CocosFocus.IsApp(t.App)&&t.Field==FieldKind.Text&&
        t.CocosConsole!=false&&CocosConsole.SingleLine(text,PanelApp.DirectCommandLimit);
      var terminal=t==null?null:TerminalCommand.Host(t.App,t.Field);
      if(terminal!=null)return TerminalCommand.SingleLine(text,terminal=="CMD"?TerminalCommand.CmdLine:PanelApp.DirectCommandLimit);
      if(t?.Field==FieldKind.Address&&CommandField.Browser(t.App)&&PublicSearch.PublicUrl(text))return true;
      if(text.Length>300)return false;
      foreach(char c in text)if(char.IsControl(c)||c=='\u2028'||c=='\u2029')return false;
      return true;
    }
    static bool ModifierDown()=>GetAsyncKeyState(0x11)<0||GetAsyncKeyState(0x12)<0||
      GetAsyncKeyState(0x10)<0||GetAsyncKeyState(0x5b)<0||GetAsyncKeyState(0x5c)<0;
    // A browser can reuse its HWND for the toolbar and the page. Re-identify
    // the editor after restoring focus, without reading the current address.
    static async Task<bool> SameAddressBar(Target original){
      if(original==null||original.Embedded!=null||original.Field!=FieldKind.Address||
         !CommandField.Browser(original.App)||!CommandField.Current(original))return false;
      var live=new Target{App=original.App,Window=original.Window,Focus=original.Focus,Process=original.Process};
      return await CommandField.Detect(live,FieldKind.Text,System.Threading.CancellationToken.None)==FieldKind.Address&&
        (original.DialogueField==null||live.DialogueField==original.DialogueField)&&CommandField.Current(original);
    }
    public static async Task<bool> Insert(Target t,string text,bool consoleCode=false,bool verifiedAddress=false){
      if(t==null||!IsWindow(t.Window)||!CanInsert(t,text,consoleCode))return false;
      uint pid;GetWindowThreadProcessId(t.Window,out pid);
      if(t.Process!=pid)return false;
      SetForegroundWindow(t.Window);
      for(int i=0;i<24;i++){
        await Task.Delay(17);
        if(GetForegroundWindow()!=t.Window)continue;
        if(ModifierDown())continue;
        if(FocusOf(t.Window)!=t.Focus||IsPassword(t.Focus))return false;
        if(t.Embedded!=null&&(!ReferenceEquals(t,t.Embedded.Target)||!await t.Embedded.Current()))return false;
        if(verifiedAddress&&(consoleCode||!PublicSearch.PublicUrl(text)||!await SameAddressBar(t)))return false;
        // Replace the old URL instead of appending to it. The selection and
        // Unicode text are a single input batch. Never synthesize Enter.
        var strokes=new Stroke[text.Length*2+(verifiedAddress?4:0)];
        int offset=0;
        if(verifiedAddress){
          strokes[offset++]=new Stroke{type=1,virtualKey=0x11};
          strokes[offset++]=new Stroke{type=1,virtualKey=0x41};
          strokes[offset++]=new Stroke{type=1,virtualKey=0x41,flags=2};
          strokes[offset++]=new Stroke{type=1,virtualKey=0x11,flags=2};
        }
        for(int j=0;j<text.Length;j++){
          strokes[offset+j*2]=new Stroke{type=1,unicode=text[j],flags=4};
          strokes[offset+j*2+1]=new Stroke{type=1,unicode=text[j],flags=6};
        }
        if(!CommandField.Current(t)||ModifierDown())return false;
        return SendInput((uint)strokes.Length,strokes,40)==(uint)strokes.Length;
      }
      return false;
    }
  }
}
