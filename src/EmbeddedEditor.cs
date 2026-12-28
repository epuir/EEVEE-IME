using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace EeveeIme {
  // A single native focus window may contain several virtual editors. Keep
  // only the original window identity, the UIA runtime ID and screen bounds.
  // Never query a caption, a pattern's contents, the selection or the text.
  internal sealed class EmbeddedEditor {
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr window,out uint affinity);
    static readonly SemaphoreSlim slots=new SemaphoreSlim(2,2);
    const int Budget=600;
    internal readonly Native.Target Target;
    internal readonly Rect Bounds;
    internal readonly bool Detached;
    readonly int[] runtime;

    EmbeddedEditor(Native.Target target,int[] id,Rect bounds,bool detached){
      Target=target;runtime=id;Bounds=bounds;Detached=detached;
    }
#if CHECK
    internal static EmbeddedEditor Fixture()=>new EmbeddedEditor(new Native.Target{App="demo.exe"},
      new[]{42,77},new Rect(64,80,288,48),true);
#endif
    static bool Active(Native.Target t)=>
      t!=null&&t.Process!=0&&t.Window!=IntPtr.Zero&&t.Focus!=IntPtr.Zero&&t.Field!=FieldKind.Protected&&
      CommandField.Current(t)&&GetAncestor(t.Focus,2)==t.Window&&IsWindowVisible(t.Focus)&&
      Native.GetWindowThreadProcessId(t.Focus,out var pid)!=0&&pid==t.Process&&!Native.SingleEditor(t)&&
      (!GetWindowDisplayAffinity(t.Window,out var affinity)||affinity==0);

    internal static bool Eligible(bool focused,bool enabled,bool offscreen,object password,object readOnly,
      int hwnd,int[] id,Rect bounds,Rect host){
      return focused&&enabled&&!offscreen&&false.Equals(password)&&false.Equals(readOnly)&&
        hwnd==0&&id!=null&&id.Length>0&&id.Length<=64&&bounds.Width>0&&bounds.Height>0&&
        !double.IsInfinity(bounds.Width)&&!double.IsInfinity(bounds.Height)&&
        host.Contains(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
    }
    internal static bool Matches(int[] first,int[] second)=>first!=null&&first.Length>0&&
      second!=null&&first.SequenceEqual(second);
    static bool Dialog(AutomationElement node){
      if(node.Current.NativeWindowHandle!=0)return false;
      if(node.Current.ControlType==ControlType.Window||
         true.Equals(node.GetCurrentPropertyValue(WindowPattern.IsModalProperty,true)))return true;
      // Older UIAutomationClient assemblies do not expose UIA_IsDialogPropertyId.
      var dialog=AutomationProperty.LookupById(30174);
      return dialog!=null&&true.Equals(node.GetCurrentPropertyValue(dialog,true));
    }
    static EmbeddedEditor Probe(Native.Target target,Stopwatch elapsed){
      bool Live()=>elapsed.ElapsedMilliseconds<Budget&&Active(target);
      if(!Live())return null;
      var active=AutomationElement.FocusedElement;
      if(active==null||active.Current.ProcessId!=target.Process||active.Current.IsPassword)return null;
      var type=active.Current.ControlType;
      bool outer=type==ControlType.Window||type==ControlType.Document;
      if(!outer&&type!=ControlType.Edit)return null;

      var host=AutomationElement.FromHandle(target.Focus);
      if(host==null||host.Current.ProcessId!=target.Process||host.Current.IsPassword||!Live())return null;
      var edits=host.FindAll(TreeScope.Descendants,new AndCondition(
        new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit),
        new PropertyCondition(AutomationElement.HasKeyboardFocusProperty,true)));
      // Reject ambiguity before filtering password or read-only controls.
      if(edits.Count!=1||!Live())return null;
      var edit=edits[0];
      var info=edit.Current;
      if(info.ProcessId!=target.Process||info.ControlType!=ControlType.Edit)return null;
      var id=edit.GetRuntimeId();
      var bounds=info.BoundingRectangle;
      if(!Eligible(info.HasKeyboardFocus,info.IsEnabled,info.IsOffscreen,
          edit.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true),
          edit.GetCurrentPropertyValue(ValuePattern.IsReadOnlyProperty,true),
          info.NativeWindowHandle,id,bounds,host.Current.BoundingRectangle))return null;

      // The reported UIA focus must be the edit itself or one of its
      // containers. Another document in the same process is not sufficient.
      var focusId=active.GetRuntimeId();
      bool related=Matches(id,focusId),dialog=false;
      var node=edit;
      for(int depth=0;depth<48&&elapsed.ElapsedMilliseconds<Budget;depth++){
        node=TreeWalker.RawViewWalker.GetParent(node);
        if(node==null||node.Current.ProcessId!=target.Process||node.Current.IsPassword)return null;
        if(outer&&!related)related=Matches(node.GetRuntimeId(),focusId);
        int hwnd=node.Current.NativeWindowHandle;
        if(hwnd!=0){
          if(hwnd!=target.Focus.ToInt32()||!related||!edit.Current.HasKeyboardFocus||!Live())return null;
          return new EmbeddedEditor(target,id,bounds,outer||dialog);
        }
        if(!outer&&!dialog)dialog=Dialog(node);
      }
      return null;
    }

    internal static async Task<EmbeddedEditor> Find(Native.Target t){
      if(t==null||t.Window==IntPtr.Zero||t.Focus==IntPtr.Zero||t.Process==0||t.Field==FieldKind.Protected)return null;
      var snapshot=new Native.Target{Window=t.Window,Focus=t.Focus,Process=t.Process,App=t.App,Field=t.Field};
      if(!slots.Wait(0))return null;
      // A stalled provider retains its slot until the COM call actually
      // returns. A late result cannot publish or update an editor binding.
      var elapsed=Stopwatch.StartNew();
      var read=Task.Run(()=>{
        try{return Probe(snapshot,elapsed);}
        catch{return null;}
        finally{slots.Release();}
      });
      if(await Task.WhenAny(read,Task.Delay(Budget)).ConfigureAwait(false)!=read)return null;
      var editor=await read.ConfigureAwait(false);
      return editor!=null&&elapsed.ElapsedMilliseconds<Budget&&Active(snapshot)?editor:null;
    }
    internal async Task<bool> Current(){
      var next=await Find(Target).ConfigureAwait(false);
      return next!=null&&Matches(runtime,next.runtime);
    }
  }
}
