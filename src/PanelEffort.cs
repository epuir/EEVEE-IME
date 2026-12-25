using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    ComboBox panelEffort;

    internal static int ReadDefaultEffort(object value)=>
      value is int n&&n>=0&&n<CodexEffort.Labels.Length?n:0;

    void InitCodexEffort(){
      panelEffort=Get<ComboBox>("PanelEffort");
      var defaults=Get<ComboBox>("DefaultCodexEffort");
      var hint=Label("DefaultCodexEffortHint");
      void Describe(){
        hint.Text=CodexEffort.Default==0?"自动根据任务选择档位。普通打字始终使用 Low。":
          "普通打字始终使用 Low。较高档位可能增加耗时和额度消耗。";
      }
      defaults.IsSynchronizedWithCurrentItem=panelEffort.IsSynchronizedWithCurrentItem=false;
      defaults.ItemsSource=panelEffort.ItemsSource=CodexEffort.Labels;
      defaults.SelectedIndex=panelEffort.SelectedIndex=CodexEffort.Default;
      panelEffort.DropDownClosed+=(s,e)=>FocusKeys();
      Describe();
      defaults.SelectionChanged+=(s,e)=>{
        int next=defaults.SelectedIndex;
        if(next<0||next==CodexEffort.Default)return;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("CodexEffort",next,Microsoft.Win32.RegistryValueKind.DWord);
#endif
          CodexEffort.Default=next;
          panelEffort.SelectedIndex=next;
          Describe();
        }catch(Exception ex)when(ex is UnauthorizedAccessException||ex is System.IO.IOException||
                                 ex is System.Security.SecurityException||ex is InvalidOperationException){
          defaults.SelectedIndex=CodexEffort.Default;
          hint.Text="保存失败，仍使用 "+CodexEffort.Labels[CodexEffort.Default]+"。";
        }
      };
    }

    DispatcherTimer StartPanelEffort(Discussion chat,CancellationToken ct){
      int choice=panelEffort.SelectedIndex<0?CodexEffort.Default:panelEffort.SelectedIndex;
      chat.EffortChoice=choice;
      int current=0;
      chat.EffortStatus=level=>Volatile.Write(ref current,level);
      // This override belongs only to the submitted command. Editing the
      // next draft cancels this token before drawing a new status.
      panelEffort.SelectedIndex=CodexEffort.Default;
      Show("PanelEffortPicker",false);
      Show("PanelEffortRun",true);
      var status=Label("PanelEffortStatus");
      var elapsed=Stopwatch.StartNew();
      var timer=new DispatcherTimer(DispatcherPriority.Background,Window.Dispatcher){Interval=TimeSpan.FromMilliseconds(200)};
      void Render(){
        if(ct.IsCancellationRequested||closing||currentPage!="Compose"){timer.Stop();return;}
        int actual=Volatile.Read(ref current);
        string level=actual>0&&actual<CodexEffort.Labels.Length?
          (choice==0?"自动 · ":"")+CodexEffort.Labels[actual]:choice==0?"判断中":CodexEffort.Labels[choice];
        status.Text=level+"  ·  "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
      }
      timer.Tick+=(s,e)=>Render();
      Render();timer.Start();
      return timer;
    }
  }
}
