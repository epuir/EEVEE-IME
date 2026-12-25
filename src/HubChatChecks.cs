#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal string TestHubChatPage(string name){
      string previous=currentPage;
      Page(name);
      return previous;
    }
  }

  internal static partial class Checks {
    static async Task CheckHubChat(){
      var previous=panel.taskBook;
      using(var book=new TaskBook(Path.Combine(folder,"hub-chat"),null)){
        string page=null;
        try{
          panel.taskBook=book;
          book.Enable(true);book.Create("活动联调");
          var log=book.Dialogues;
          var hint=book.Hint(AppScope.Panel);
          string Add(string source,string question,string reply,bool contact=false)=>
            log.Complete(hint,source,"panel","",question,reply,null,CancellationToken.None,contact:contact);
          Add("code.exe","活动入口在哪个脚本？","从入口组件的点击事件开始查找。");
          Add("dingtalk.exe","联系人专用记录","这条内容不显示在共享列表。",true);
          Add("excel.exe","帮我核对奖励表的字段","先对照活动编号和每日积分，再检查奖励分组。");
          Add("cocoscreator.exe","弹窗的宽度合适吗？","两侧边距相同，宽度可以暂时保留。");
          var last=Add("dingtalk.exe","帮我跟测试说一下","请重点验证活动入口、奖励配置和领取流程。");
          log.Complete(null,AppScope.Panel,"panel","","只在本框","独立对话内容",null,CancellationToken.None);
          var history=log.PanelHistory(hint);
          Assert(history.Length==4&&history[0].Id==last&&history[0].App=="钉钉"&&
            log.ResumeTask(hint,history[0].Id)?.Question==history[0].Question,
            "Chat hub: reverse order and restorable local task index without isolated or contact turns");
          var root=panel.Get<StackPanel>("ChatHub");
          IEnumerable<FrameworkElement> Nodes(DependencyObject host){
            foreach(var child in LogicalTreeHelper.GetChildren(host).OfType<FrameworkElement>()){
              yield return child;
              foreach(var nested in Nodes(child))yield return nested;
            }
          }
          int Entries()=>Nodes(root).OfType<Button>().Count(b=>b.Name=="HubChatEntry");
          page=panel.TestHubChatPage("ChatPage");
          await WaitFor(()=>Entries()==4);
          Assert(Nodes(root).Any(e=>e.Name=="StartHubChat")&&
            Nodes(root).OfType<TextBlock>().Any(t=>t.Text=="帮我跟测试说一下"),
            "Chat hub: authorized questions and new conversation action displayed");
          if(Environment.GetEnvironmentVariable("EEVEE_WORK_PREVIEW")=="1")Snap("hub-chat");
          book.Exclude("code.exe",true);
          Assert(log.PanelHistory(hint).Length==0&&log.PanelHistory(book.Hint(AppScope.Panel)).Length==3,
            "Chat hub: an excluded source disappears and stale scopes cannot be reused");
          var reload=Nodes(root).OfType<Button>().Single(b=>b.Name=="ReloadHubChat");
          reload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          await WaitFor(()=>Entries()==3);
          book.Exclude(AppScope.Panel,true);
          Nodes(root).OfType<Button>().Single(b=>b.Name=="ReloadHubChat").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(Entries()==0&&log.PanelHistory(book.Hint(AppScope.Panel)).Length==0,
            "Chat hub: disabling panel access clears the list");
          panel.TestHubChatPage(page);page=null;
          Assert(root.Children.Count==0,"Chat hub: hidden page holds no prior task previews");
        }finally{
          panel.taskBook=previous;
          if(page!=null)panel.TestHubChatPage(page);
        }
      }
    }
  }
}
#endif
