#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckCodexLinksPanel(){
      var old=panel.taskBook;
      var prior=panel.HubTestProvider(ModelProfile.Preset(0));
      var oldList=CodexLinkIO.TestList;
      var oldRead=CodexLinkIO.TestRead;
      var oldSend=CodexLinkIO.TestSend;
      int lists=0,reads=0,sends=0;
      string sentId=null,sentText=null;
      LinkedThreadItem Thread(string title,string dir)=>new LinkedThreadItem{
        Id=Guid.NewGuid().ToString("D"),Title=title,Folder=dir,Updated=DateTimeOffset.UtcNow.ToUnixTimeSeconds()};
      var first=Thread("每日奖励与积分核对","client");
      var second=Thread(first.Title,"server");
      var page=new LinkedThreadPage{Items=new[]{first,Thread("活动页的弹窗样式","client"),Thread("动画资源整理","art")},Next="older"};
      CodexLinkIO.TestList=(cursor,ct)=>{
        lists++;
        return Task.FromResult(cursor==null?page:new LinkedThreadPage{Items=new[]{first,second}});
      };
      CodexLinkIO.TestRead=(id,ct)=>{reads++;return Task.FromResult("unexpected");};
      CodexLinkIO.TestSend=(id,body,ct)=>{sends++;sentId=id;sentText=body;return Task.CompletedTask;};
      bool Shown(string name)=>panel.Get<FrameworkElement>(name).IsVisible;
      bool Enabled(string name)=>panel.Get<Button>(name).IsEnabled;
      void Go(string name){
        if(name=="NavAI"&&!Shown(name)){Click("HubSettings");panel.Window.UpdateLayout();}
        Assert(Shown(name)&&Enabled(name),"Codex links: available "+name);
        Click(name);panel.Window.UpdateLayout();
      }
      Button Card(string name,int index=0){
        panel.Window.UpdateLayout();
        var cards=panel.Get<ItemsControl>("CodexLinkCards");
        var holder=(ContentPresenter)cards.ItemContainerGenerator.ContainerFromIndex(index);
        return (Button)cards.ItemTemplate.FindName(name,holder);
      }
      void Press(string name,int index=0){
        var button=Card(name,index);
        Assert(button.IsVisible&&button.IsEnabled,"Codex links: available "+name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        panel.Window.UpdateLayout();
      }
      using(var book=new TaskBook(Path.Combine(folder,"codex-threads-panel"),null)){
        try{
          panel.taskBook=book;
          Click("NavHome");Go("NavAI");
          Assert(!Shown("OpenCodexLinks"),"Codex links: other providers have their own settings");
          panel.Get<ComboBox>("Provider").SelectedIndex=3;
          Assert(Shown("OpenCodexLinks")&&!Enabled("OpenCodexLinks"),"Codex links: unsaved selection cannot open conversation list");
          Click("NavHome");panel.HubTestProvider(ModelProfile.Preset(4));
          Go("NavAI");Snap("codex-links-settings");Go("OpenCodexLinks");
          Assert(Shown("CodexGoTasks")&&!Enabled("AddCodexLink")&&lists==0,"Codex links: no discovery on open or without tasks");
          Go("CodexLinksBack");
          var project=book.CreateProject("游园会");
          Assert(book.Enable(true)&&book.Create("整理活动资料")&&book.CreateProjectTask(project,"核对积分与每日奖励"),"Codex links: demo tasks");
          var task=book.CodexTargets().Single(t=>t.ProjectId==project);
          Assert(book.OpenProjectTask(project,task.TaskId),"Codex links: select project and task");
          Go("OpenCodexLinks");Snap("codex-links-empty");
          var threads=panel.Get<ListBox>("CodexThreadList");
          var target=panel.Get<ComboBox>("CodexLinkTask");
          Go("AddCodexLink");
          Assert(lists==1&&threads.Items.Count==3&&!Enabled("ConfirmCodexLink")&&
            ((CodexTarget)target.SelectedItem).ProjectId==project,"Codex links: manual listing and current project with no implicit thread");
          Go("MoreCodexThreads");
          Assert(lists==2&&threads.Items.Count==4&&!Enabled("MoreCodexThreads"),"Codex links: paginate and deduplicate by id");
          threads.SelectedIndex=1;Snap("codex-links-picker");
          Box("CodexThreadFilter").Text="server";
          Assert(threads.Items.Count==1&&!Enabled("ConfirmCodexLink"),"Codex links: filter clears obsolete selection");
          threads.SelectedIndex=0;Go("ConfirmCodexLink");
          var bound=book.CodexBindings().Single();
          Assert(bound.ThreadId==second.Id&&bound.ProjectId==project&&bound.TaskId==task.TaskId&&reads==0&&sends==0,
            "Codex links: selected exact thread ID and project pair, no content transfer");
          Go("AddCodexLink");
          var standalone=target.Items.Cast<CodexTarget>().Single(t=>t.ProjectId==null);
          target.SelectedItem=standalone;threads.SelectedIndex=0;Go("ConfirmCodexLink");
          Assert(book.CodexBindings().Length==2&&book.CodexBindings().Any(b=>b.ThreadId==first.Id&&
            b.ProjectId==null&&b.TaskId==standalone.TaskId),"Codex links: second thread on manually selected standalone task");
          Press("PauseCodexLink",1);Snap("codex-links");
          Assert(!Card("PreviewCodexLink",1).IsEnabled&&Card("PreviewCodexLink").IsEnabled,"Codex links: pause only one binding");
          Press("PreviewCodexLink");
          var editor=Box("CodexSendBody");
          Assert(!Enabled("ConfirmCodexSend")&&panel.Get<TextBlock>("CodexSendId").Text.Contains(second.Id),
            "Codex links: exact destination visible, no empty sends");
          editor.Text="取消发送";Go("CancelCodexSend");
          Press("PreviewCodexLink");
          Assert(sends==0&&editor.Text==""&&!editor.CanUndo,"Codex links: cancel discards the preview");
          string edited="  已核对每日积分，奖励上限为 100。\r\n请保留周末双倍积分的规则。";
          editor.Text=edited;Snap("codex-links-send");Go("ConfirmCodexSend");
          Assert(sentId==second.Id&&sentText==edited&&sends==1&&reads==0,"Codex links: send only the exact edited preview once");
          Press("PauseCodexLink",1);Press("RemoveCodexLink",1);
          Assert(book.CodexBindings().Single().Id==bound.Id,"Codex links: remove one binding only");
          var waiting=new TaskCompletionSource<LinkedThreadPage>();
          CancellationToken token=default;
          CodexLinkIO.TestList=(cursor,ct)=>{token=ct;return waiting.Task;};
          Go("AddCodexLink");Go("CancelCodexLink");
          waiting.SetResult(page);await Task.Yield();
          Assert(token.IsCancellationRequested&&threads.Items.Count==0&&Shown("CodexLinksHome")&&reads==0&&sends==1,
            "Codex links: late result ignored after cancel");
          Go("CodexLinksBack");
          Assert(Shown("SettingsPage"),"Codex links: back to AI settings");
        }finally{
          CodexLinkIO.TestList=oldList;CodexLinkIO.TestRead=oldRead;CodexLinkIO.TestSend=oldSend;
          panel.taskBook=old;panel.HubTestProvider(prior);Click("NavHome");
        }
      }
    }
  }
}
#endif
