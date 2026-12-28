#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalPreviewWindow(){
      TerminalOption Option(string name,string text,string error=null)=>new TerminalOption{
        Host="Windows PowerShell",Name=name,Text=text,Error=error
      };
      // A surrogate pair would straddle the first page if sliced blindly.
      var first=Option("完整输出",new string('x',11999)+"🌞"+new string('y',187999));
      var broken=Option("分组统计","Write-Output (2 +","表达式尚未结束");
      var repaired=Option("分组统计","Write-Output (2 + 3)");
      var other=Option("按日期汇总","Get-Date\r\nWrite-Output '今日汇总'");
      var choices=new TerminalOption[12];
      choices[0]=first;choices[1]=broken;choices[2]=other;
      for(int i=3;i<choices.Length;i++)choices[i]=Option("输出第 "+(i+1)+" 项","Write-Output "+(i+1));
      string copied=null;
      TerminalOption executed=null,requested=null,star=null;
      var response=new TaskCompletionSource<TerminalOption>();
      CancellationToken token=CancellationToken.None;
      int runs=0,stars=0,repairs=0,opened=0,confirmations=0;
      bool allow=false;
      var window=TerminalPreviewWindow.CreateCore(choices,
        (item,cancel)=>{repairs++;requested=item;token=cancel;return response.Task;},
        item=>{runs++;executed=item;return null;},
        item=>{stars++;star=item;return "";},item=>item==star,()=>opened++,
        text=>copied=text,(owner,item,name)=>{confirmations++;return allow;});
      T Element<T>(string name)where T:FrameworkElement=>(T)window.FindName(name);
      Button ButtonAt(string name)=>Element<Button>(name);
      void Press(string name)=>ButtonAt(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      try{
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-6000;window.Top=-3000;window.ShowInTaskbar=false;
        window.Show();window.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        var body=Element<TextBox>("PreviewText");
        var versions=Element<ComboBox>("ScriptVersion");
        var run=ButtonAt("RunScript");var favorite=ButtonAt("FavoriteScript");
        var repair=ButtonAt("RepairScript");
        var source=PresentationSource.FromVisual(window);
        void KeyDown(Key key,UIElement target=null)=>(target??window).RaiseEvent(
          new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        void Wheel(UIElement target,int delta)=>target.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){
          RoutedEvent=Mouse.PreviewMouseWheelEvent
        });
        var position=Element<TextBlock>("OptionPosition");
        Assert(body.IsReadOnly&&!window.ShowActivated&&!run.IsDefault&&run.IsEnabled&&
          body.Text.Length==11999&&runs==0&&repairs==0&&stars==0&&!ButtonAt("PreviousOptions").IsEnabled&&
          ButtonAt("NextOptions").IsEnabled&&position.Text.Contains("1 / 12")&&window.FindName("ScriptOption6")==null,
          "Script preview: no automatic task, repair or favorite, 200k text is paged safely");
        Press("NextPage");Press("CopyAll");
        Assert(body.Text.StartsWith("🌞")&&copied==first.Text&&ButtonAt("PreviousPage").IsEnabled,
          "Script preview: full copy never depends on the displayed page");
        Press("RunScript");
        Assert(confirmations==1&&runs==0,"Script preview: declining confirmation cannot launch anything");
        allow=true;Press("RunScript");Press("FavoriteScript");Press("FavoriteScript");
        Assert(runs==1&&executed==first&&stars==1&&star==first&&!favorite.IsEnabled,
          "Script preview: confirm and favorite act on the entire selection exactly once");
        Assert(AutomationProperties.GetName(ButtonAt("ScriptOption2")).Contains("待修复")&&
          !AutomationProperties.GetName(ButtonAt("ScriptOption1")).Contains("待修复"),
          "Script preview: flag an invalid neighbour without selecting it");
        Press("ScriptOption2");Press("RunScript");Press("FavoriteScript");
        Assert(!run.IsEnabled&&!favorite.IsEnabled&&repair.IsEnabled&&runs==1&&stars==1&&
          confirmations==2&&Element<TextBlock>("ScriptStatus").Text==broken.Error,
          "Script preview: unverified code remains available without a runnable action");
        Press("RepairScript");Press("RunScript");Press("ScriptOption1");Press("NextOptions");KeyDown(Key.PageDown);
        Assert(!run.IsEnabled&&requested==broken&&runs==1&&!token.IsCancellationRequested&&body.Text==broken.Text,
          "Script preview: a pending repair cannot execute or switch its target");
        response.SetResult(repaired);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(versions.Items.Count==2&&versions.SelectedIndex==1&&body.Text==repaired.Text&&
          run.IsEnabled&&favorite.IsEnabled&&runs==1&&repairs==1,
          "Script preview: repaired version becomes visible but is not executed");
        window.UpdateLayout();
        var frame=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        frame.Render(window);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(frame));
        using(var output=File.Create(Path.Combine(where,"terminal-preview.png")))png.Save(output);
        versions.SelectedIndex=0;Press("CopyAll");
        Assert(!run.IsEnabled&&copied==broken.Text&&body.Text==broken.Text,
          "Script preview: original remains unchanged and can be selected again");
        versions.SelectedIndex=1;Press("RunScript");
        Assert(executed==repaired&&runs==2&&confirmations==3,
          "Script preview: repaired code requires its own confirmation");
        Press("ScriptOption1");
        Assert(body.Text.StartsWith("🌞")&&!favorite.IsEnabled&&versions.Items.Count==1,
          "Script preview: switching back restores the first candidate's page and favorite");
        Press("ScriptOption3");Press("TaskCenter");
        response=new TaskCompletionSource<TerminalOption>();
        Press("RepairScript");response.SetException(new InvalidOperationException("暂时无法修复"));
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Press("CopyAll");
        Assert(copied==other.Text&&versions.Items.Count==1&&opened==1&&requested==other&&runs==2,
          "Script preview: failed repair retains source and does not affect other candidates");
        response=new TaskCompletionSource<TerminalOption>();
        Press("RepairScript");Press("RepairScript");
        Assert(token.IsCancellationRequested&&repairs==3,"Script preview: cancel stops the current repair");
        response.SetResult(repaired);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(versions.Items.Count==1&&run.IsEnabled,"Script preview: a late cancelled result is discarded");
        Press("NextOptions");
        Assert(body.Text==choices[5].Text&&position.Text.Contains("2 / 3")&&
          AutomationProperties.GetName(ButtonAt("ScriptOption1")).Contains(choices[5].Name),
          "Script preview: paging selects the next five scripts and refreshes slot labels");
        KeyDown(Key.NumPad5);Press("CopyAll");
        Assert(copied==choices[9].Text,"Script preview: page-local numeric keypad selects script ten");
        KeyDown(Key.Down);
        Assert(body.Text==choices[10].Text&&!ButtonAt("NextOptions").IsEnabled&&
          !ButtonAt("ScriptOption3").IsVisible&&position.Text.Contains("3 / 3"),
          "Script preview: arrows cross pages, with no stale slots on the partial last page");
        KeyDown(Key.D5);KeyDown(Key.PageDown);Press("ScriptOption4");
        Assert(body.Text==choices[10].Text,"Script preview: empty slots and paging past the end are inert");
        KeyDown(Key.Up);KeyDown(Key.PageUp);
        Assert(body.Text.StartsWith("🌞"),"Script preview: returning restores the independent body page");
        KeyDown(Key.PageDown,body);KeyDown(Key.Down,body);Wheel(body,-120);
        Assert(body.Text.StartsWith("🌞"),"Script preview: scrolling the code does not switch candidates");
        Wheel(ButtonAt("ScriptOption1"),-60);
        Assert(body.Text.StartsWith("🌞"),"Script preview: partial wheel detents accumulate");
        Wheel(ButtonAt("ScriptOption1"),-60);KeyDown(Key.PageDown);KeyDown(Key.D2);
        Assert(body.Text==choices[11].Text&&runs==2&&stars==1&&confirmations==3,
          "Script preview: wheel, PgDn and number selection reach script twelve without executing");
        body.Select(0,5);Press("CopySelection");
        Assert(copied=="Write","Script preview: selected text is copied from the active script");
        Press("CopyAll");Press("FavoriteScript");Press("RunScript");
        Assert(copied==choices[11].Text&&executed==choices[11]&&star==choices[11]&&
          runs==3&&stars==2&&confirmations==4,"Script preview: last-page actions use the same global script");
        Press("PreviousOptions");Press("ScriptOption2");
        response=new TaskCompletionSource<TerminalOption>();
        Press("RepairScript");
        var seventh=Option(choices[6].Name,"Write-Output 'seventh repaired'");
        response.SetResult(seventh);
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        Assert(requested==choices[6]&&body.Text==seventh.Text&&versions.SelectedIndex==1,
          "Script preview: repair on page two affects only that page's selection");
        Wheel(ButtonAt("ScriptOption2"),120);Press("ScriptOption2");
        Assert(body.Text==repaired.Text&&versions.SelectedIndex==1&&
          !AutomationProperties.GetName(ButtonAt("ScriptOption2")).Contains("待修复"),
          "Script preview: a repaired option clears its own pending label");
        KeyDown(Key.PageDown);Press("ScriptOption2");Press("CopyAll");
        Assert(copied==seventh.Text&&versions.SelectedIndex==1,"Script preview: later-page repair history persists");
        response=new TaskCompletionSource<TerminalOption>();
        Press("RepairScript");window.Close();
        Assert(token.IsCancellationRequested&&runs==3&&stars==2,"Script preview: close cancels the in-flight repair");
      }finally{
        response.TrySetCanceled();
        if(window.IsVisible)window.Close();
      }
    }
  }
}
#endif
