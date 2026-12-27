#if CHECK
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace EeveeIme {
  internal static partial class Checks {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr GetProp(IntPtr hwnd,string key);
    [DllImport("user32.dll")]
    static extern IntPtr SetActiveWindow(IntPtr hwnd);

    // Use a private offscreen window on this thread's input queue. No OS
    // keystrokes, foreground requests, real tasks, or network calls.
    static void CheckInternalIme(){
      Click("NavTasks");Click("WorkspaceTasks");panel.Window.UpdateLayout();
      Assert(InternalIme.Eligible(panel.Window,Box("WorkTitle")),"Internal: workspace task title accepts EEVEE");
      Click("QuickCompose");panel.Window.UpdateLayout();
      Assert(!InternalIme.Eligible(panel.Window,Box("Keys")),"Internal: panel spelling field keeps its own composition");

      var owner=new Window{WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,Width=540,Height=640,
        Top=-4000,Left=-6000,WindowStartupLocation=WindowStartupLocation.Manual};
      new InternalIme(owner);
      var controls=new DockPanel();
      var regular=new TextBox();InternalIme.Allow(regular);
      var raw=new TextBox();
      var secret=new PasswordBox();
      foreach(Control c in new Control[]{regular,raw,secret}){
        DockPanel.SetDock(c,Dock.Top);
        controls.Children.Add(c);
      }
      var source=EffectRecord.Program("Windows PowerShell","Write-Output 'demo'","输入测试");
      var talk=new TerminalDiscussionView(source.Title,source,"",()=>null,_=>null,()=>{},()=>{});
      var prompt=(TextBox)talk.Root.FindName("Prompt");
      controls.Children.Add(talk.Root);
      owner.Content=controls;
      IntPtr Handle(Window w)=>new WindowInteropHelper(w).Handle;
      bool Marked(Window w)=>GetProp(Handle(w),"EEVEE.Discussion.Input.v1")==Handle(w);
      void Move(Window w,Control box){
        w.UpdateLayout();SetActiveWindow(Handle(w));box.Focus();
        Assert(w.IsActive&&box.IsKeyboardFocused,"Internal: focused "+box.GetType().Name+" "+box.Name);
      }
      try{
        owner.Show();
        Move(owner,prompt);
        Assert(Marked(owner),"Internal: task discussion sets native composer marker");
        prompt.IsReadOnly=true;
        Assert(!Marked(owner),"Internal: pending request removes the marker");
        prompt.IsReadOnly=false;
        Assert(Marked(owner),"Internal: draft is editable again without refocusing");
        Move(owner,regular);
        Assert(Marked(owner),"Internal: another opted-in editor works on the same HWND");
        InputMethod.SetIsInputMethodEnabled(regular,false);
        Assert(!Marked(owner),"Internal: IME-disabled field revokes composition");
        InputMethod.SetIsInputMethodEnabled(regular,true);
        Assert(Marked(owner),"Internal: field can re-enable composition");
        Move(owner,raw);
        Assert(!Marked(owner),"Internal: unmarked raw input never inherits the marker");
        Move(owner,prompt);Move(owner,secret);
        Assert(!Marked(owner),"Internal: password field never inherits the marker");
        Move(owner,prompt);
        controls.Children.Remove(talk.Root);owner.UpdateLayout();
        Assert(!Marked(owner),"Internal: unmounting discussion clears its original window");
        Move(owner,raw);
        Assert(!Marked(owner),"Internal: list controls do not inherit the discussion marker");
        controls.Children.Add(talk.Root);Move(owner,prompt);
        Assert(Marked(owner),"Internal: resuming discussion in place restores composition");
      }finally{talk.Dispose();owner.Close();}
    }
  }
}
#endif
