#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckWorkingPanel(){
      const string summary="正在联调活动入口和奖励表，准备和测试确认验收范围。";
      var prior=panel.taskBook;
      // Use only the off-screen check window and fabricated input. The
      // summary fixture never calls a provider or inspects the foreground.
      using(var book=new TaskBook(Path.Combine(folder,"working-panel"),null,
        (role,input,ct)=>Task.FromResult("1|活动联调|"+summary))){
        try{
          panel.taskBook=book;
          book.UseCodex(true);book.Enable(true);
          book.Create("摄影学习");book.Create("活动联调");
          book.Record("code.exe","检查活动入口的跳转逻辑");
          book.Record("excel.exe","核对奖励表和活动编号");
          book.Record("dingtalk.exe","请测试确认活动验收范围");
          await book.Update(true);
          var original=book.WorkSnapshot();
          Assert(original.Items.Length==3&&original.Enabled&&original.Available,
            "Work panel: isolated cross-app fixture ready");
          var page=panel.Get<ScrollViewer>("WorkingPage");
          var list=panel.Get<StackPanel>("WorkingList");
          var enabled=panel.Get<CheckBox>("WorkingEnabled");
          var picker=panel.Get<ComboBox>("WorkingPicker");
          IEnumerable<DependencyObject> Nodes(DependencyObject parent){
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
              var child=VisualTreeHelper.GetChild(parent,i);
              yield return child;
              foreach(var part in Nodes(child))yield return part;
            }
          }
          void Press(string caption){
            page.UpdateLayout();
            var action=Nodes(list).OfType<Button>().First(x=>x.IsEnabled&&x.IsVisible&&(x.Content as string)==caption);
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            page.UpdateLayout();
          }
          void Toggle(bool value){
            enabled.IsChecked=value;
            enabled.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            page.UpdateLayout();
          }
          Click("NavMemory");Click("WorkingSettings");
          panel.Window.UpdateLayout();
          Assert(page.IsVisible&&enabled.IsChecked==true&&enabled.IsEnabled&&
            (picker.SelectedItem as TaskBook.Entry)?.Id==original.Id&&
            Nodes(list).OfType<Button>().Count(b=>b.IsVisible&&(b.Content as string)=="纠正")==3,
            "Work panel: settings opens the active task with three editable entries");
          if(Environment.GetEnvironmentVariable("EEVEE_WORK_PREVIEW")=="1"){
            page.ScrollToTop();await Task.Delay(100);Snap("working-memory");
          }
          picker.SelectedItem=picker.Items.Cast<TaskBook.Entry>().Single(t=>t.Title=="摄影学习");
          page.UpdateLayout();
          Assert(panel.Get<Border>("WorkingEmpty").IsVisible&&book.Snapshot().Active==original.Id,
            "Work panel: browsing a different task keeps the pin and hides unrelated entries");
          picker.SelectedItem=picker.Items.Cast<TaskBook.Entry>().Single(t=>t.Id==original.Id);
          Press("纠正");
          TextBox Editor()=>Nodes(list).OfType<TextBox>().Single(x=>x.Name=="WorkingText"&&x.IsVisible);
          var initialText=Editor().Text;
          var edited=original.Items.Single(r=>r.Text==initialText);
          Editor().Text="不要保存验证码";Press("保存");
          Assert(Editor().Text=="不要保存验证码"&&book.WorkSnapshot().Items.Any(r=>r.Id==edited.Id&&r.Text==edited.Text),
            "Work panel: a sensitive correction cannot overwrite a screened entry");
          Editor().Text="本次应取消的修改";
          Press("取消");
          Assert(book.WorkSnapshot().Items.Any(r=>r.Id==edited.Id&&r.Text==edited.Text),
            "Work panel: cancelling a correction leaves the original intact");
          const string revised="先确认活动首日的奖励范围";
          Press("纠正");Editor().Text=revised;Press("保存");
          Assert(book.WorkSnapshot().Items.Any(r=>r.Id==edited.Id&&r.Text==revised)&&
            Nodes(list).OfType<TextBlock>().Any(t=>t.Text.Contains(revised)),
            "Work panel: correction reaches the stored entry and the rendered list");
          Press("删除");
          var kept=book.WorkSnapshot().Items;
          Assert(kept.Length==2&&!kept.Any(r=>r.Id==edited.Id),
            "Work panel: delete only the selected entry");
          Toggle(false);
          Assert(!book.WorkSnapshot().Enabled&&book.Snapshot().Enabled,
            "Work panel: pausing recent activity does not disable task memory");
          Toggle(true);
          Assert(book.WorkSnapshot().Enabled&&book.WorkSnapshot().Items.Length==2,
            "Work panel: resume retains unexpired entries");
          Click("WorkingClear");
          Assert(book.WorkSnapshot().Items.Length==2,"Work panel: one click cannot clear the timeline");
          Click("WorkingClear");
          Assert(book.WorkSnapshot().Items.Length==0&&book.Snapshot().Items.Single(t=>t.Id==original.Id).Summary==summary,
            "Work panel: confirmed clear preserves the task summary");
          Click("WorkingBack");
          Assert(panel.Get<ScrollViewer>("MemoryPage").IsVisible&&list.Children.Count==0&&picker.Items.Count==0,
            "Work panel: return to settings clears hidden activity controls");
          Click("QuickCompose");Click("TaskButton");Click("WorkingTasks");
          Assert(page.IsVisible&&panel.Get<Border>("WorkingEmpty").IsVisible&&
            !Nodes(list).OfType<Button>().Any(b=>b.IsVisible&&(b.Content as string)=="纠正"),
            "Work panel: reopen the empty timeline from tasks without stale rows");
          Click("WorkingBack");
          Assert(panel.Get<ScrollViewer>("TasksPage").IsVisible,"Work panel: return to tasks");
          Click("WorkBack");
        }finally{panel.taskBook=prior;}
      }
    }
  }
}
#endif
