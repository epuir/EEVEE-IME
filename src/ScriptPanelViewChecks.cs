#if CHECK
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckScriptPanelView(){
      // Fixed, isolated test jobs. No model, desktop capture or saved library.
      const string source="<#EeveePanel:range|边缘灵敏度|0|255|1|100;range|描边强度|0|100|1|41;"+
        "range|线条宽度|0.5|5|0.5|1;color|描边颜色|#00CCFF;choice|描边模式|0|柔和|清晰;"+
        "toggle|动态彩虹|1;toggle|启用描边|1#> $null=$env:EEVEE_PANEL;Start-Sleep -Seconds 30";
      using(var hub=new EffectHub(true)){
        var win=OffscreenTasks(hub);
        try{
          void Start(string title,string code){
            var row=EffectRecord.Program("Windows PowerShell",code,title);
            Assert(hub.RecordPrograms(new[]{row})==null&&hub.LaunchReceipt(row,System.IO.Path.GetTempPath())==null,
              "Script controls: isolated start "+title);
          }
          Start("实时桌面描边",source);
          win.Show();win.UpdateLayout();
          var rows=(Grid)win.FindName("ScriptRows");
          var list=(ListBox)win.FindName("Tasks");
          var command=(TextBox)win.FindName("CurrentCommand");
          var job=hub.Snapshot().Single();
          var live=hub.PanelFor(job);
          var width=rows.Children.OfType<Slider>().Last();
          var picker=rows.Children.OfType<ComboBox>().Single();
          var tint=rows.Children.OfType<Button>().Single();
          var toggle=rows.Children.OfType<UniformGrid>().Single().Children.OfType<CheckBox>().First();
          Assert(rows.IsVisible&&width.Value==1&&width.SmallChange==.5&&width.ActualWidth>60&&
            AutomationProperties.GetName(tint).Contains("#00CCFF")&&picker.SelectedIndex==0&&toggle.IsChecked==true&&
            !command.IsVisible,"Script controls: slider, choice, tint and toggle precede the collapsed command");
          DrawTaskCenter(win,"script-panel");
          TapTaskButton(win,"ToggleCommand");
          Assert(command.IsVisible&&command.Text==source,"Script controls: expand for the exact full source");
          width.Value=2.5;picker.SelectedIndex=1;toggle.IsChecked=false;
          toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
          Assert(live.Value(2)==2.5&&live.Value(4)==1&&live.Value(5)==0,
            "Script controls: fractional values and choices update the job");
          var snapshot=CaptureTaskExport(win,()=>TapTaskButton(win,"ExportCurrent"));
          Assert(snapshot.Record!=job.Program&&snapshot.Record.Same(job.Program)&&
            snapshot.Values.SequenceEqual(new double[]{100,41,2.5,0x00CCFF,1,0,1})&&hub.Snapshot().Length==1,
            "Script controls: current export captures the exact script and all live control types without restarting");
          Start("第二个效果",source);
          Assert(rows.Children.Contains(width)&&command.IsVisible,
            "Script controls: background changes preserve the active editor");
          list.SelectedIndex=1;win.UpdateLayout();
          var second=hub.PanelFor(hub.Snapshot().Last());
          width.Value=3;
          Assert(live.Value(2)==2.5&&second.Value(2)==1&&!command.IsVisible,
            "Script controls: detached edits cannot cross between jobs");
          list.SelectedIndex=0;win.UpdateLayout();
          Assert(rows.Children.OfType<Slider>().Last().Value==2.5,
            "Script controls: switching back restores the live values");
          win.Close();
          win=OffscreenTasks(hub);
          win.Show();win.UpdateLayout();
          rows=(Grid)win.FindName("ScriptRows");
          list=(ListBox)win.FindName("Tasks");
          command=(TextBox)win.FindName("CurrentCommand");
          Assert(rows.IsVisible&&hub.PanelFor(job)==live&&!live.Closed&&!second.Closed&&
            rows.Children.OfType<Slider>().Last().Value==2.5&&rows.Children.OfType<ComboBox>().Single().SelectedIndex==1&&
            rows.Children.OfType<UniformGrid>().Single().Children.OfType<CheckBox>().First().IsChecked==false,
            "Script controls: reopening the task center reconnects to the same jobs and their live values");
          TapTaskButton(win,"ResetParameters");
          Assert(live.Value(2)==1&&live.Value(4)==0&&live.Value(5)==1&&rows.Children.OfType<ComboBox>().Single().SelectedIndex==0,
            "Script controls: reset restores this task's defaults");
          Start("普通脚本","Start-Sleep -Seconds 30");
          list.SelectedIndex=2;win.UpdateLayout();
          Assert(!rows.IsVisible&&!command.IsVisible&&!((Button)win.FindName("CopyCurrent")).IsVisible&&
            !((TextBlock)win.FindName("CurrentDirectory")).IsVisible&&((Button)win.FindName("ExportCurrent")).IsVisible,
            "Script controls: ordinary scripts start collapsed with export outside the command");
          TapTaskButton(win,"ToggleCommand");
          Assert(command.IsVisible&&command.Text=="Start-Sleep -Seconds 30"&&((Button)win.FindName("CopyCurrent")).IsVisible,
            "Script controls: reveal an ordinary script on demand");
          var plain=CaptureTaskExport(win,()=>TapTaskButton(win,"ExportCurrent"));
          Assert(plain.Record.Command==command.Text&&plain.Values==null&&snapshot.Values[2]==2.5,
            "Script controls: switching to a plain script never carries settings or changes the prior snapshot");
          list.SelectedIndex=0;hub.CloseAllTasks();win.UpdateLayout();
          Assert(live.Closed&&second.Closed&&!rows.IsVisible&&rows.Children.Count==0,
            "Script controls: closing a job removes its controls");
          CheckTaskCards(win,hub);
        }finally{win.Close();}
      }
    }
    static void CheckTaskCards(TerminalCenter win,EffectHub hub){
      const string snow="<#EeveePanel:range|飘雪速度|0|300|5|65;range|雪花密度|10|2000|10|400#>Start-Sleep -Seconds 30";
      var row=EffectRecord.Program("Windows PowerShell",snow,"轻柔飘雪·自然随风");
      Assert(hub.RecordPrograms(new[]{row})==null,"Task cards: register a harmless local panel");
      T Find<T>(string name) where T:FrameworkElement=>(T)win.FindName(name);
      void Tap(string name)=>TapTaskButton(win,name);
      void CheckPosition(string key,bool header){
        var button=Find<Button>(key);
        var scroll=Find<ScrollViewer>("RecordDetail");
        var place=button.TranslatePoint(new Point(),scroll);
        Assert(button.IsVisible&&button.ActualWidth>=60&&place.X>=0&&place.X+button.ActualWidth<=scroll.ActualWidth+1&&
          (header?place.Y+button.ActualHeight<=0:place.Y>=scroll.ActualHeight),"Task cards: fixed action "+key);
      }
      var skin=SkinUI.Current;
      try{
        Tap("RecentTab");
        var records=Find<ListBox>("Records");
        var code=Find<TextBox>("RecordCommand");
        var controls=Find<Grid>("RecordRows");
        Assert(!code.IsVisible&&!Find<Button>("CopyRecord").IsVisible&&!Find<TextBlock>("RecordDirectory").IsVisible&&
          Find<Grid>("RecordArtwork").IsVisible&&controls.IsVisible&&!hub.HasTasks,"Task cards: illustration without execution or source");
        SkinUI.Apply(5,true);win.UpdateLayout();
        DrawTaskCenter(win,"recent-night");
        foreach(var key in new[]{"RecordStar","ExportRecord"})CheckPosition(key,true);
        foreach(var key in new[]{"DiscussRecord","Replay"})CheckPosition(key,false);
        var speed=controls.Children.OfType<Slider>().First();
        speed.Value=90;
        Tap("RecordStar");
        Assert(hub.Favorites().Single().Command==snow&&controls.Children.Contains(speed)&&speed.Value==90&&
          !code.IsVisible&&hub.Snapshot().Length==0,"Task cards: saving retains the draft without changing the original");
        var tuned=CaptureTaskExport(win,()=>Tap("ExportRecord"));
        Assert(tuned.Record.Command==snow&&tuned.Values.SequenceEqual(new double[]{90,400})&&!hub.HasTasks,
          "Task cards: export respects prepared parameters without launch");
        Tap("ToggleRecordCommand");
        Assert(code.IsVisible&&code.Text==snow&&Find<Button>("CopyRecord").IsVisible&&Find<TextBlock>("RecordDirectory").IsVisible,
          "Task cards: source, copy and working directory open together");
        Find<ScrollViewer>("RecordDetail").ScrollToEnd();win.UpdateLayout();
        CheckPosition("ExportRecord",true);CheckPosition("Replay",false);
        Tap("Replay");
        Assert(code.IsVisible&&!Find<TextBlock>("ReviewLocation").IsVisible&&Find<Button>("ConfirmReplay").IsVisible,
          "Task cards: review keeps the open source with a single directory");
        records.SelectedIndex=1;win.UpdateLayout();
        Assert(!code.IsVisible&&!controls.IsVisible&&!Find<Grid>("RecordArtwork").IsVisible&&
          !Find<Button>("ConfirmReplay").IsVisible&&Find<Button>("Replay").IsVisible&&!hub.HasTasks,
          "Task cards: new selection collapses old code and discards the draft and pending confirmation");
        Tap("FavoritesTab");
        SkinUI.Apply(0,false);win.Width=win.MinWidth;win.Height=win.MinHeight;win.UpdateLayout();
        CheckPosition("RecordStar",true);CheckPosition("ExportRecord",true);CheckPosition("DiscussRecord",false);
        Assert(!code.IsVisible&&Find<CheckBox>("LoginRecord").IsVisible&&Find<Button>("RenameRecord").IsVisible&&
          ((System.Windows.Media.SolidColorBrush)Find<Button>("RecordStar").Background).Color==SkinUI.Current.Soft,
          "Task cards: live skin change, rename and autostart survive a compact window");
        DrawTaskCenter(win,"favorites-small");
        var fresh=controls.Children.OfType<Slider>().First();
        speed.Value=105;
        Assert(fresh.Value==65,"Task cards: detached sliders cannot change a different record");
        fresh.Value=110;Tap("ResetRecordParameters");
        Assert(fresh.Value==65&&CaptureTaskExport(win,()=>Tap("ExportRecord")).Values==null,
          "Task cards: resetting recovers the original export");
        fresh.Value=115;
        Tap("Replay");
        Assert(!hub.HasTasks&&!code.IsVisible&&Find<TextBlock>("ReviewLocation").Text.Contains("工作目录")&&
          Find<Button>("ConfirmReplay").IsVisible,"Task cards: review does not launch or expose code");
        Tap("CancelReplay");
        Assert(!hub.HasTasks&&fresh.Value==115,"Task cards: cancel keeps prepared settings");
        Tap("Replay");Tap("ConfirmReplay");
        var running=hub.Snapshot().Single();
        Assert(hub.PanelFor(running).Value(0)==115&&hub.Favorites().Single().Command==snow&&
          !Find<TextBox>("CurrentCommand").IsVisible,"Task cards: run an independent copy with the prepared values");
        Tap("Stop");
      }finally{SkinUI.Apply(skin.Id,skin.Dark);}
    }
  }
}
#endif
