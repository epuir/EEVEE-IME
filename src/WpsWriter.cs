using System;
using System.Runtime.InteropServices;
using System.Text;

namespace EeveeIme {
  // WPS Writer 12 hosts the OpusApp frame and the _WwG document canvas
  // in two wps.exe processes. Never accept a floating dialog or a sibling
  // control belonging to the same installation as the active document.
  internal static class WpsWriter {
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr hwnd,uint flag);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder name,int length);
    static string ClassName(IntPtr hwnd){
      var name=new StringBuilder(128);
      return GetClassName(hwnd,name,name.Capacity)>0?name.ToString():null;
    }
    internal static bool DocumentClasses(string frame,string editor)=>frame=="OpusApp"&&editor=="_WwG";
    internal static bool IsDocument(Native.Target t,uint caller){
      if(t==null||t.Process==0||caller==0||caller==t.Process||t.Window==IntPtr.Zero||
         t.Focus==IntPtr.Zero||t.Focus==t.Window||t.App!="wps.exe"||t.Field==FieldKind.Protected)return false;
      return Native.GetWindowThreadProcessId(t.Window,out var root)!=0&&root==t.Process&&
        Native.GetWindowThreadProcessId(t.Focus,out var editor)!=0&&editor==caller&&
        GetAncestor(t.Focus,2)==t.Window&&IsWindowEnabled(t.Window)&&IsWindowEnabled(t.Focus)&&
        DocumentClasses(ClassName(t.Window),ClassName(t.Focus))&&
        AppScope.FromProcess(root)=="wps.exe"&&AppScope.FromProcess(editor)=="wps.exe"&&
        AppScope.SameOfficeFolder(root,editor);
    }
  }
}
