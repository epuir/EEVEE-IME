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
          Assert(!rows.IsVisible&&command.IsVisible&&command.Text=="Start-Sleep -Seconds 30",
            "Script controls: ordinary scripts retain the expanded command");
          var plain=CaptureTaskExport(win,()=>TapTaskButton(win,"ExportCurrent"));
          Assert(plain.Record.Command==command.Text&&plain.Values==null&&snapshot.Values[2]==2.5,
            "Script controls: switching to a plain script never carries settings or changes the prior snapshot");
          list.SelectedIndex=0;hub.CloseAllTasks();win.UpdateLayout();
          Assert(live.Closed&&second.Closed&&!rows.IsVisible&&rows.Children.Count==0,
            "Script controls: closing a job removes its controls");
        }finally{win.Close();}
      }
    }
  }
}
#endif
