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
    static async Task CheckAioaChatSummary(){
      string path=Path.Combine(folder,"aioa-chat-summary");
      Directory.CreateDirectory(path);
      var writer=ModelProfile.Preset(ModelProfile.AioaId);
      writer.AioaShowSummary=true;
      writer.Secret="synthetic-aioa-chat-test";
      Discussion Turn(string id)=>new Discussion{Recipient=writer,App="test.exe",Owner="panel",FieldKey="field",
        Id=id,Question="问题 "+id,Answer="回答 "+id,Summary="摘要 "+id};
      var gate=new TaskCompletionSource<bool>();
      Discussion request=null;
      async Task<Discussion> Send(Discussion previous,string question,CancellationToken ct){
        request=previous;
        previous.StreamSummary?.Invoke("正在核对统计口径");
        if(question=="取消")await Task.Delay(20000,ct);
        if(question=="失败")throw new InvalidOperationException("模拟失败");
        await gate.Task;
        return Turn("third");
      }
      var preview=Turn("preview");
      preview.Question="帮我按渠道对比昨天的新增用户";
      preview.Answer="示例数据中，自然渠道新增 120 人，活动渠道新增 80 人。自然渠道占总新增人数的 60%。";
      preview.Summary="按相同日期范围和用户口径汇总两个渠道，再计算各自占比。";
      var sample=new DiscussionWindow(preview,Send,false,0,new OwnerMemory(path));
      try{
        sample.View.WindowStartupLocation=WindowStartupLocation.Manual;sample.View.Left=-5000;sample.View.Top=-2500;
        sample.View.ShowInTaskbar=false;sample.View.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;sample.View.Show();
        var history=(StackPanel)sample.View.FindName("Turns");
        var card=(StackPanel)history.Children.OfType<Border>().Last().Child;
        card.Children.OfType<Expander>().Single().IsExpanded=true;
        ChatSnap(sample.View,"-aioa-summary");
      }finally{sample.View.Close();}
      var first=Turn("first");
      var room=new DiscussionWindow(first,Send,false,0,new OwnerMemory(path));
      var view=room.View;
      var turns=(StackPanel)view.FindName("Turns");
      var input=(TextBox)view.FindName("Input");
      var send=(Button)view.FindName("Send");
      void Press()=>send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      StackPanel LastAnswer()=>(StackPanel)turns.Children.OfType<Border>().Last().Child;
      Expander Panel(StackPanel box)=>box.Children.OfType<Expander>().SingleOrDefault();
      string Summary(Expander box)=>((TextBlock)((ScrollViewer)((Border)box.Content).Child).Content).Text;
      Expander Live()=>turns.Children.OfType<StackPanel>().Select(Panel).FirstOrDefault(x=>x!=null);
      try{
        view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-5000;view.Top=-2500;
        view.ShowInTaskbar=false;view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;view.Show();
        Assert(Summary(Panel(LastAnswer()))=="摘要 first"&&!Panel(LastAnswer()).IsExpanded&&
          LastAnswer().Children.OfType<TextBox>().Single().Text=="回答 first","AIOA initial summary is collapsed and separate from the answer");
        room.Receive(Turn("second"),false);
        Assert(Summary(Panel(LastAnswer()))=="摘要 second"&&turns.Children.Count==4,
          "AIOA received replies have their own summary");
        input.Text="继续";Press();
        await WaitFor(()=>Live()!=null);
        Assert(Live().IsExpanded&&Summary(Live())=="正在核对统计口径"&&request.Summary==null&&request.Next().Summary==null,
          "AIOA live summary does not enter the next request or its text");
        gate.SetResult(true);
        await WaitFor(()=>!input.IsReadOnly);
        Assert(Live()==null&&Summary(Panel(LastAnswer()))=="摘要 third"&&turns.Children.Count==6&&request.StreamSummary==null,
          "AIOA final answer replaces live summary without leaving a callback");
        input.Text="取消";Press();await WaitFor(()=>Live()!=null);Press();await WaitFor(()=>!input.IsReadOnly);
        Assert(Live()==null&&turns.Children.Count==6&&input.Text=="取消"&&request.StreamSummary==null,
          "AIOA cancellation removes partial summary and restores draft");
        input.Text="失败";Press();await WaitFor(()=>!input.IsReadOnly);
        Assert(Live()==null&&turns.Children.Count==6&&input.Text=="失败"&&request.StreamSummary==null,
          "AIOA failure discards incomplete reply and callback");
        writer.AioaShowSummary=false;
        room.Receive(Turn("hidden"),false);
        Assert(Panel(LastAnswer())==null,"AIOA summary opt-out applies even if a reply carries summary text");
      }finally{gate.TrySetResult(true);view.Close();}
    }
  }
}
#endif
