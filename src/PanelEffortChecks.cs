#if CHECK
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckPanelEffort(ModelService client){
      var previous=client.TestCodex;
      var defaults=panel.Get<ComboBox>("DefaultCodexEffort");
      var picker=panel.Get<ComboBox>("PanelEffort");
      var status=panel.Get<TextBlock>("PanelEffortStatus");
      var input=Box("Keys");
      int saved=ReasoningPolicy.Default;
      var originalBook=panel.taskBook;
      var isolated=new TaskBook(System.IO.Path.Combine(folder,"panel-effort"),null);
      var manual=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      var auto=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      try{
        panel.taskBook=isolated;
        Assert(PanelApp.ReadDefaultEffort(4)==4&&PanelApp.ReadDefaultEffort(5)==0&&
          PanelApp.ReadDefaultEffort(-1)==0&&PanelApp.ReadDefaultEffort("4")==0,
          "Effort panel: malformed preferences fall back to automatic");
        Click("ModelMenu");panel.Window.UpdateLayout();
        Assert(defaults.IsVisible&&defaults.Items.Count==5&&defaults.SelectedIndex==saved,
          "Effort panel: Codex settings display all five options");
        defaults.SelectedIndex=3;
        Assert(ReasoningPolicy.Default==3&&picker.SelectedIndex==3&&panel.Get<TextBlock>("DefaultCodexEffortHint").Text.Contains("Low"),
          "Effort panel: saved choice applies to commands and ordinary typing stays Low");
        Click("SettingsBack");
        client.TestCodex=(r,t,img,ct,progress)=>manual.Task;
        input.Text="<写一句简短问候";
        Assert(picker.IsVisible&&picker.SelectedIndex==3&&!status.IsVisible,"Effort panel: draft starts with saved choice");
        picker.SelectedIndex=4;
        input.AppendText(">");
        await WaitFor(()=>status.IsVisible&&status.Text.Contains("Ultra"));
        string sample=status.Text;
        await WaitFor(()=>status.Text!=sample);
        Assert(!picker.IsVisible&&status.Text.Contains("秒")&&ReasoningPolicy.Default==3,
          "Effort panel: timed Ultra override does not change the default");
        Snap("command-effort");
        manual.TrySetResult("祝你今天一切顺利。");
        await WaitFor(()=>!status.IsVisible);
        client.TestCodex=(r,t,img,ct,progress)=>auto.Task;
        input.Text="<优化代码";
        Assert(picker.SelectedIndex==3,"Effort panel: next command restores the default");
        picker.SelectedIndex=0;
        input.AppendText(">");
        await WaitFor(()=>status.IsVisible&&status.Text.Contains("自动")&&status.Text.Contains("High"));
        input.Clear();
        Assert(!status.IsVisible&&!picker.IsVisible&&ReasoningPolicy.Default==3,
          "Effort panel: automatic selection reports the resolved level and clears on cancellation");
      }finally{
        input.Clear();
        manual.TrySetResult("结束");auto.TrySetResult("结束");
        client.TestCodex=previous;
        defaults.SelectedIndex=saved;
        panel.taskBook=originalBook;
        isolated.Dispose();
      }
    }
  }
}
#endif
