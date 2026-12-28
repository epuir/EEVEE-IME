using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
#if CHECK
using System.Linq;
#endif

namespace EeveeIme {
  internal static class TaskReadDialog {
    internal static Task<bool> Ask(string app,string project,string subtask,Func<bool> current,CancellationToken token){
      bool Valid()=>!token.IsCancellationRequested&&current();
      if(!Valid())return Task.FromResult(false);
      var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      var dialog=WindowShot.TaskReadPrompt(AppScope.Name(app),project,subtask,out var deny,out var allow);
      var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
      bool accepted=false;
      timer.Tick+=(s,e)=>{if(!Valid())dialog.Close();};
      deny.Click+=(s,e)=>dialog.Close();
      allow.Click+=(s,e)=>{
        accepted=Valid();
        dialog.Close();
      };
      dialog.Closed+=(s,e)=>{
        timer.Stop();
        done.TrySetResult(accepted&&Valid());
      };
      dialog.Show();
      if(!done.Task.IsCompleted)timer.Start();
      return done.Task;
    }
  }

  internal sealed partial class WindowShot {
    // Retain focus and the original selection in the target app. No keyboard
    // default: pressing Enter in the host must not grant access to a task.
    internal static Window TaskReadPrompt(string app,string project,string subtask,out Button deny,out Button allow){
      var dialog=new Window{
        Name="TaskReadDialog",Title="EEVEE · 子任务资料授权",WindowStyle=WindowStyle.None,
        ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,UseLayoutRounding=true,
        Width=Math.Min(468,SystemParameters.WorkArea.Width-24),MaxHeight=SystemParameters.WorkArea.Height-24,
        ShowActivated=false,ShowInTaskbar=false,Topmost=true,Focusable=false,FontFamily=new FontFamily("Microsoft YaHei UI"),
        WindowStartupLocation=WindowStartupLocation.CenterScreen,AllowsTransparency=true,Background=Brushes.Transparent
      };
      dialog.SourceInitialized+=(s,e)=>{
        var h=new WindowInteropHelper(dialog).Handle;
        SetStyle(h,-20,new IntPtr(GetStyle(h,-20).ToInt64()|0x08000080L));
        HwndSource.FromHwnd(h).AddHook(NoActivate);
      };
      var main=new DockPanel();
      dialog.Content=new Border{Child=main,Padding=new Thickness(20,17,20,17),BorderBrush=SkinUI.Border,
        BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),Background=SkinUI.Paper};
      var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
      DockPanel.SetDock(buttons,Dock.Bottom);main.Children.Add(buttons);
      deny=ActionButton("不允许",false);deny.Name="TaskReadDeny";buttons.Children.Add(deny);
      allow=ActionButton("允许并记住",true);allow.Name="TaskReadAllow";buttons.Children.Add(allow);

      var body=new StackPanel();
      main.Children.Add(new ScrollViewer{Content=body,Focusable=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
      var header=new DockPanel();
      body.Children.Add(header);header.Children.Add(SkinUI.Mascot(46,12));
      var heading=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
      header.Children.Add(heading);
      var title=Label("允许读取这个子任务的资料吗？",18,SkinUI.Ink);
      title.FontWeight=FontWeights.SemiBold;heading.Children.Add(title);
      heading.Children.Add(Label("来自 "+app+" 的 AI 指令",13,SkinUI.Muted));
      var pair=new StackPanel();
      body.Children.Add(new Border{Child=pair,Margin=new Thickness(0,12,0,10),Background=SkinUI.Wash,
        Padding=new Thickness(14,8,14,8),CornerRadius=new CornerRadius(10)});
      pair.Children.Add(Label("项目　"+project,13,SkinUI.Muted));
      var target=Label(subtask,16,SkinUI.Accent);
      target.FontWeight=FontWeights.SemiBold;pair.Children.Add(target);
      body.Children.Add(Label("允许后，在有项目权限的应用中使用 AI 指令时，EEVEE 可按需将此子任务的文件片段、快照摘要、网页片段和勾选的图片发给当前已授权的模型。",14,SkinUI.Ink));
      var note=Label("仅记住此项目下的这个子任务，不改变当前固定任务。可在「工作空间 → 项目资料库」的子任务下撤销授权。",13,SkinUI.Muted);
      note.Margin=new Thickness(0,6,0,0);body.Children.Add(note);
      return dialog;
    }
  }

#if CHECK
  internal static partial class Checks {
    static async Task CheckTaskReadDialog(){
      bool valid=true;
      Task<bool> Ask(CancellationToken token=default(CancellationToken))=>
        TaskReadDialog.Ask("dingtalk.exe","示例项目","修复活动跳转",()=>valid,token);
      Window Prompt(){
        var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Name=="TaskReadDialog");
        dialog.UpdateLayout();
        return dialog;
      }
      var reply=Ask();
      var w=Prompt();
      var allow=ButtonIn(w,"TaskReadAllow");
      Assert(!reply.IsCompleted&&!allow.IsDefault&&!allow.Focusable&&allow.IsVisible&&
        Native.GetForegroundWindow()!=new WindowInteropHelper(w).Handle,"Task consent: no activation or default grant");
      Press(w,"TaskReadDeny");Assert(!await reply,"Task consent: denied by user");
      reply=Ask();Prompt().Close();Assert(!await reply,"Task consent: closing never authorizes");
      reply=Ask();w=Prompt();valid=false;Press(w,"TaskReadAllow");
      Assert(!await reply&&!await Ask(),"Task consent: stale click and stale request fail closed");
      valid=true;
      using(var cancel=new CancellationTokenSource()){
        reply=Ask(cancel.Token);cancel.Cancel();
        Assert(await Task.WhenAny(reply,Task.Delay(3000))==reply&&!await reply,"Task consent: cancellation dismisses the prompt");
      }
      reply=Ask();Press(Prompt(),"TaskReadAllow");Assert(await reply,"Task consent: explicit grant");
    }
  }
#endif
}
