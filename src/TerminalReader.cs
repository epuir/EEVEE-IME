using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace EeveeIme {
  // No clipboard, console attachment or scroll/selection changes. Resolve a
  // single provider in the original HWND, both before and after reading.
  internal static class TerminalReader {
    const int Lines=100,Chars=24000,Budget=1800;
    const string Changed="终端窗口或分屏已切换，请回到原终端重试";
    const string Protected="当前不是可读取的终端输入区，未发送文字或截图";
    static readonly SemaphoreSlim slots=new SemaphoreSlim(2,2);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int size);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    sealed class Refused:InvalidOperationException {
      internal Refused(string reason):base(reason){}
    }
    // One binding per request, including any retry. A timed-out UIA call
    // may still be unwinding, but cannot replace the first identified pane.
    internal sealed class Pane {
      string key;
      internal Pane(string initial){key=initial;}
      internal string Key=>Volatile.Read(ref key);
      internal void Bind(string actual){
        if(string.IsNullOrEmpty(actual))throw new Refused(Changed);
        var original=Interlocked.CompareExchange(ref key,actual,null);
        if(original!=null&&original!=actual)throw new Refused(Changed);
      }
    }
    static bool Classic(Native.Target t){
      var name=new StringBuilder(80);
      return GetClassName(t.Window,name,name.Capacity)>0&&name.ToString()=="ConsoleWindowClass";
    }
    static bool Document(AutomationElement el,bool classic){
      var info=el.Current;
      return classic?info.ControlType==ControlType.Document:
        info.ClassName=="TermControl"&&(info.ControlType==ControlType.Text||info.ControlType==ControlType.Document);
    }
    static readonly PropertyCondition document=new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document);
    static readonly PropertyCondition control=new PropertyCondition(AutomationElement.ClassNameProperty,"TermControl");
    // ConsoleWindowClass HWNDs belong to the shell, while the root UIA
    // provider and its Document commonly belong to a separate conhost.exe.
    // Obtain that provider from this exact HWND, never by finding a process.
    static int Provider(Native.Target t,AutomationElement window,bool classic){
      if(window==null)throw new Refused(Changed);
      int pid=window.Current.ProcessId;
      if(pid==t.Process)return pid;
      if(!classic||window.Current.NativeWindowHandle!=t.Window.ToInt32())throw new Refused(Changed);
      string exe=AppScope.FromProcess((uint)pid);
      if(exe!="conhost.exe"&&exe!="openconsole.exe")throw new Refused(Changed);
      return pid;
    }
    static AutomationElement Resolve(Native.Target t,AutomationElement el,bool classic,int pid){
      if(el==null)return null;
      if(el.Current.ProcessId!=pid)throw new Refused(Changed);
      if(el.Current.IsPassword)throw new Refused(Protected);
      if(Document(el,classic))return el;
      // Legacy conhost can give focus to the top-level window. Only its
      // single direct Document child is eligible. Never search an edit box.
      if(classic&&el.Current.NativeWindowHandle==t.Window.ToInt32()&&el.Current.ControlType==ControlType.Window)
        return el.FindFirst(TreeScope.Children,document);
      if(el.Current.ControlType==ControlType.Window||el.Current.ControlType==ControlType.Pane)return null;
      throw new Refused(Protected);
    }
    // Called by the existing background field probe before the hotkey panel
    // takes focus. This resolves the pane identity only and never its text.
    internal static int[] Runtime(Native.Target t,AutomationElement el){
      try{
        bool classic=Classic(t);
        int pid=classic?Provider(t,AutomationElement.FromHandle(t.Window),true):(int)t.Process;
        var active=Resolve(t,el,classic,pid);
        return active!=null&&active.Current.ProcessId==pid&&!active.Current.IsPassword&&
          !active.Current.IsOffscreen?active.GetRuntimeId():null;
      }catch{return null;}
    }
    static string Identity(Native.Target t,AutomationElement el,int pid){
      if(el.Current.ProcessId!=pid||el.Current.IsOffscreen)throw new Refused(Changed);
      if(!el.Current.IsEnabled||el.Current.IsPassword)throw new Refused(Protected);
      return CommandField.FieldKey(t,FieldKind.Text,el.GetRuntimeId(),false);
    }
    static AutomationElement Select(Native.Target t,bool panel,bool classic,Pane pane){
      var window=AutomationElement.FromHandle(t.Window);
      var pid=Provider(t,window,classic);
      if(!panel){
        var active=Resolve(t,AutomationElement.FocusedElement,classic,pid);
        if(active==null)return null;
        // FocusedElement is authoritative. Some providers only advertise
        // keyboard focus on the containing HWND, not on the text child.
        pane.Bind(Identity(t,active,pid));
      }
      // Never inspect the text of siblings. A provider may reuse one window
      // handle and OS keyboard focus across tabs and split panes.
      var nodes=window.FindAll(classic?TreeScope.Children:TreeScope.Descendants,classic?document:control);
      if(nodes.Count==0)return null;
      var key=pane.Key;
      AutomationElement match=null;
      foreach(AutomationElement el in nodes){
        if(!Document(el,classic)||el.Current.IsOffscreen)continue;
        var id=Identity(t,el,pid);
        if(id==null||key!=null&&id!=key)continue;
        if(match!=null||!classic&&key==null)throw new Refused(Changed);
        match=el;
      }
      if(match==null)throw new Refused(Changed);
      if(key==null)pane.Bind(Identity(t,match,pid));
      return match;
    }
    internal static string Tail(string value){
      if(string.IsNullOrWhiteSpace(value))return null;
      var plain=value.Replace("\r\n","\n").Replace('\r','\n').TrimEnd();
      int start=Math.Max(0,plain.Length-Chars),rows=1;
      for(int i=plain.Length-1;i>=start;i--){
        if(plain[i]=='\n'&&++rows>Lines){start=i+1;break;}
      }
      if(start>0&&char.IsLowSurrogate(plain[start]))++start;
      return plain.Substring(start);
    }
    static string ReadRange(TextPattern pattern,Action guard){
      var selection=pattern.GetSelection();
      var cursor=selection?.Length==1?selection[0]:null;
      // Both Microsoft providers expose a degenerate range at the cursor
      // when nothing is selected. This avoids thousands of blank rows at
      // the end of some console buffers. Do not read an arbitrary selection.
      if(cursor==null||cursor.CompareEndpoints(TextPatternRangeEndpoint.Start,cursor,TextPatternRangeEndpoint.End)!=0)
        cursor=pattern.DocumentRange;
      if(cursor==null)return null;
      for(int count=Lines;count>0;count/=2){
        guard();
        var range=cursor.Clone();
        range.MoveEndpointByRange(TextPatternRangeEndpoint.Start,cursor,TextPatternRangeEndpoint.End);
        if(range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start,TextUnit.Line,-count)>=0)return null;
        guard();
        // GetText truncates from the right. Narrow the range instead of
        // returning a stale prefix that can omit the most recent error.
        var text=range.GetText(Chars+1);
        if(text==null||text.Length<=Chars)return Tail(text);
      }
      return null;
    }
    static string Probe(Native.Target t,bool panel,Action guard,Pane pane,bool verifyOnly){
      guard();
      if(!Native.SameTarget(t)||!panel&&Native.GetForegroundWindow()!=t.Window||
         AppScope.FromProcess(t.Process)!=t.App)throw new Refused(Changed);
      if(GetWindowDisplayAffinity(t.Window,out uint affinity)&&affinity!=0)throw new Refused(Protected);
      bool classic=Classic(t);
      var el=Select(t,panel,classic,pane);
      if(el==null)return null;
      guard();
      if(verifyOnly)return pane.Key;
      if(!el.TryGetCurrentPattern(TextPattern.Pattern,out var provider))return null;
      guard();
      var text=ReadRange((TextPattern)provider,guard);
      guard();
      if(!Native.SameTarget(t)||Select(t,panel,classic,pane)==null)throw new Refused(Changed);
      return text;
    }
    // Some UIA providers block indefinitely. Keep the slot occupied until
    // the actual COM call returns and discard late results unconditionally.
    internal static async Task<string> Read(Native.Target t,bool panel,Func<bool> current,CancellationToken ct,
        Pane pane=null,bool verifyOnly=false){
      ct.ThrowIfCancellationRequested();
      if(t==null||t.Window==IntPtr.Zero||t.Focus==IntPtr.Zero||t.Process==0||
         t.Field!=FieldKind.Text||TerminalCommand.Host(t.App,t.Field)==null||current==null)throw new Refused(Protected);
      if(pane==null)pane=new Pane(t.DialogueField);
      if(verifyOnly&&string.IsNullOrEmpty(pane.Key))throw new Refused(Changed);
      if(t.DialogueField!=null)pane.Bind(t.DialogueField);
      var clock=Stopwatch.StartNew();
      void Guard(){
        ct.ThrowIfCancellationRequested();
        if(clock.ElapsedMilliseconds>=Budget)throw new TimeoutException();
        if(!current())throw new Refused(Changed);
      }
      if(!slots.Wait(0))return null;
      Refused refused=null;
      var read=Task.Run(()=>{
        try{return Probe(t,panel,Guard,pane,verifyOnly);}
        // No task fault can surface after the caller's timeout/cancellation.
        catch(Refused e){refused=e;return null;}
        catch(Exception e) when(e is UnauthorizedAccessException||e is System.Security.SecurityException||
            e is ElementNotEnabledException||e.HResult==unchecked((int)0x80070005)){
          refused=new Refused(Protected);return null;
        }
        catch(Exception){return null;}
        finally{slots.Release();}
      });
      var done=await Task.WhenAny(read,Task.Delay(Budget,ct)).ConfigureAwait(false);
      ct.ThrowIfCancellationRequested();
      if(!current())throw new Refused(Changed);
      if(done!=read)throw new TimeoutException();
      var result=await read.ConfigureAwait(false);
      if(refused!=null)throw refused;
      if(clock.ElapsedMilliseconds>=Budget)throw new TimeoutException();
      return result;
    }
  }
}
