#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal DiscussionWindow[] TestRooms()=>discussions.ToArray();
  }

  internal static partial class Checks {
    static async Task CheckDiscussionReuse(ModelService model){
      var saved=panel.taskBook;
      var fake=model.TestCodex;
      var sent=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      var reply=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      using(var book=new TaskBook(Path.Combine(folder,"shared-chat"),null)){
        Discussion Turn(string app,string question,string answer,string owner="101",string field="field-a"){
          var task=book.Hint(app);
          var id=book.Dialogues.Complete(task,app,owner,"",question,answer,null,CancellationToken.None);
          return new Discussion{App=app,Owner=owner,FieldKey=field,Id=id,TaskId=task?.Id,Title=task?.Title,
            Question=question,Answer=answer,Open=true};
        }
        StackPanel Turns(DiscussionWindow window)=>(StackPanel)window.View.FindName("Turns");
        string[] Texts(DiscussionWindow window)=>Turns(window).Children.OfType<Border>()
          .SelectMany(b=>((StackPanel)b.Child).Children.OfType<TextBox>()).Select(t=>t.Text).ToArray();
        void Press(DiscussionWindow window,string name)=>((Button)window.View.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try{
          panel.taskBook=book;
          model.TestCodex=(r,t,img,c,p)=>{sent.TrySetResult(t);return reply.Task;};
          Assert(!panel.InDiscussion&&book.Enable(true)&&book.UseCodex(true)&&book.Create("界面布局"),"Chat reuse: isolated task fixture");
          var first=Turn("code.exe","按钮位置合适吗","按钮位置合适。");
          var room=panel.Present(first,false);
          var view=room.View;
          var draft=(TextBox)view.FindName("Input");
          var effort=(Button)view.FindName("ChatEffort");
          var meter=(TextBlock)view.FindName("ChatEffortTimer");
          var label=(TextBlock)view.FindName("ChatEffortLabel");
          void Choose(int? index)=>effort.ContextMenu.Items.OfType<MenuItem>().Single(i=>Equals(i.Tag,index))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
          Assert(effort.ContextMenu.Items.OfType<MenuItem>().Count()==6&&label.Text.Contains(ReasoningPolicy.Labels[ReasoningPolicy.Default])&&
            meter.Visibility==Visibility.Collapsed,"Chat effort: default and all five overrides are available");
          Choose(4);
          var manual=panel.Present(new Discussion{App=AppScope.Panel,Owner="panel",Id="",TaskId=first.TaskId,Title=first.Title},false);
          Assert(manual!=room&&panel.TestRooms().Length==2,"Chat reuse: explicit blank chat is independent");
          Assert(label.Text.Contains("Ultra")&&((TextBlock)manual.View.FindName("ChatEffortLabel")).Text.Contains(ReasoningPolicy.Labels[ReasoningPolicy.Default]),
            "Chat effort: an Ultra override applies only to this window");
          draft.Text="要再往上移吗";
          draft.Select(2,2);
          string selected=draft.SelectedText;
          Press(room,"Minimize");
          await WaitFor(()=>view.WindowState==WindowState.Minimized);
          var note=Turn("excel.exe","表格有几行","表格共十二行。","202","field-b");
          note.Alongside=true;
          string wire="+@\t"+note.Id+"\t行数\t12";
          var delivered=await panel.DeliverChat(new Discussion{Explanation=note},wire,CancellationToken.None);
          Assert(delivered==wire&&panel.TestRooms().Length==2&&Texts(room).SequenceEqual(new[]{first.Question,first.Answer,note.Question,note.Answer})&&
            Texts(manual).Length==0,"Chat reuse: a cross-app explanation appends to the task and preserves the native preview");
          Assert(view.WindowState==WindowState.Minimized&&!view.IsActive&&room.Unread==1&&view.TaskbarItemInfo?.Overlay!=null&&
            view.Title=="EEVEE · 聊天","Chat reuse: minimized notification keeps the original window title and never activates");
          var restored=book.Dialogues.ResumeTask(book.Hint(AppScope.Panel),note.Id);
          Assert(restored!=null&&panel.Present(restored,false)==room&&room.Unread==1&&Texts(room).Length==4,
            "Chat reuse: presenting the same saved ID twice cannot append or notify twice");
          var extra=Turn("code.exe","标题位置呢","标题保持居中。");
          Assert(await panel.DeliverChat(extra,Discussion.Opened,CancellationToken.None)==Discussion.Opened&&room.Unread==2&&
            view.WindowState==WindowState.Minimized&&Texts(room).Last()==extra.Answer,"Chat reuse: chat-only answers accumulate in the minimized task");
          view.WindowState=WindowState.Normal;
          await WaitFor(()=>room.Unread==0);
          Assert(view.TaskbarItemInfo?.Overlay==null&&draft.Text=="要再往上移吗"&&draft.SelectedText==selected,
            "Chat reuse: restoring clears the badge but keeps the draft and selection");
          manual.View.Close();

          // An incoming command must never reparent a draft or become the
          // transient streaming bubble that Send removes on completion.
          Press(room,"Send");
          await WaitFor(()=>sent.Task.IsCompleted);
          var start=meter.Text;
          await WaitFor(()=>meter.Text!=start);
          Assert(first.EffortChoice==4&&meter.Visibility==Visibility.Visible&&meter.Text.Contains("Ultra")&&
            meter.Text.Contains("秒")&&effort.Visibility==Visibility.Collapsed,"Chat effort: the current mode and elapsed time remain visible while waiting");
          var prompt=await sent.Task;
          int direct=prompt.IndexOf(first.Answer,StringComparison.Ordinal);
          Assert(prompt.Contains("直接上文")&&direct>=0&&direct<prompt.IndexOf(extra.Answer,StringComparison.Ordinal),
            "Chat reuse: the prepared follow-up still references the original question");
          var incoming=Turn("excel.exe","当前列号","第三列。","202","field-b");
          Assert(panel.Present(incoming,false)==room&&panel.TestRooms().Length==1,"Chat reuse: incoming answer during a pending follow-up stays in the same room");
          reply.SetResult("可以上移两像素。");
          await WaitFor(()=>!draft.IsReadOnly&&Texts(room).Contains(incoming.Answer));
          var text=Texts(room);
          Assert(text.Length==10&&text.Contains("可以上移两像素。")&&text.Contains(incoming.Question)&&text.Contains("要再往上移吗"),
            "Chat reuse: concurrent command and follow-up both survive");
          Assert(first.EffortStatus==null&&meter.Visibility==Visibility.Collapsed&&effort.Visibility==Visibility.Visible&&
            label.Text.Contains("Ultra")&&Texts(room).Last()=="可以上移两像素。","Chat effort: presentation details never enter the answer body");
          Choose(0);

          Assert(book.Create("天气面板"),"Chat reuse: second task fixture");
          var other=panel.Present(Turn("code.exe","配色如何","建议使用暖色。"),false);
          Assert(other!=room&&Texts(other).Length==2&&Texts(room).Length==10,"Chat reuse: distinct tasks never share a room even in the same field");
          bool rejected=false;
          try{panel.Present(first,false);}catch(InvalidOperationException ex)when(ex.Message==CodexText.Changed){rejected=true;}
          Assert(rejected&&Texts(room).Length==10,"Chat reuse: a stale turn cannot bypass authorization through an open room");
          book.Select(first.TaskId);
          Assert(panel.Present(Turn("code.exe","留白呢","保留两侧留白。"),false)==room,"Chat reuse: switching back finds the original task window");
          var files=(WrapPanel)view.FindName("Files");
          Assert(room.HandlePaste(new string('字',LongText.InlineChars+8))&&files.Children.Count==1,
            "Chat reuse: attach a document to the original turn");
          draft.Text="结合附件再看看";
          var beforeCancel=Turn("excel.exe","小计呢","保留小计。","202");
          panel.Present(beforeCancel,false);
          Assert(draft.Text=="结合附件再看看"&&files.Children.Count==1&&
            ((TextBlock)view.FindName("Notice")).Text.Contains("留白呢"),
            "Chat reuse: attachments and their reply target survive an incoming command");
          var waiting=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
          model.TestCodex=async (r,t,img,c,p)=>{
            waiting.TrySetResult(true);
            await Task.Delay(10000,c);
            return "不应显示";
          };
          Press(room,"Send");
          await WaitFor(()=>waiting.Task.IsCompleted);
          await WaitFor(()=>meter.Text.StartsWith("自动 · ")&&meter.Text.Count(c=>c=='·')==2);
          Assert(ReasoningPolicy.Labels.Skip(1).Any(mode=>meter.Text.Contains(mode)),
            "Chat effort: auto shows the actual backend level during generation");
          var duringCancel=Turn("code.exe","行高呢","建议二十四像素。");
          panel.Present(duringCancel,false);
          Press(room,"Send");
          await WaitFor(()=>!draft.IsReadOnly);
          Assert(draft.Text=="结合附件再看看"&&files.Children.Count==1&&Texts(room).Last()==duringCancel.Answer&&
            Texts(room).Contains(beforeCancel.Answer)&&!Texts(room).Contains("结合附件再看看"),
            "Chat reuse: cancel restores the draft without dropping either incoming answer");
          Choose(null);
          Assert(meter.Visibility==Visibility.Collapsed&&effort.Visibility==Visibility.Visible&&
            label.Text.Contains(ReasoningPolicy.Labels[ReasoningPolicy.Default]),"Chat effort: cancel stops the timer and following settings can be restored");
          string retry="";
          model.TestCodex=(r,t,img,c,p)=>{retry=t;return Task.FromResult("已考虑附件。");};
          Press(room,"Minimize");Press(room,"Send");
          await WaitFor(()=>!draft.IsReadOnly);
          Assert(view.WindowState==WindowState.Minimized&&room.Unread==1&&files.Children.Count==0&&
            retry.Contains("保留两侧留白。")&&retry.IndexOf("保留两侧留白。",StringComparison.Ordinal)<retry.IndexOf(duringCancel.Answer,StringComparison.Ordinal)&&
            Texts(room).Last()=="已考虑附件。","Chat reuse: a minimized retry replies to the original turn and only notifies");
          room.View.Close();
          var reopened=panel.Present(book.Dialogues.ResumeTask(book.Hint(AppScope.Panel),note.Id),false);
          Assert(reopened!=room&&reopened.View.IsVisible&&Texts(reopened).Contains(note.Answer)&&panel.TestRooms().Length==2,
            "Chat reuse: closing releases the window and the saved turn can be reopened");
          other.View.Close();reopened.View.Close();

          Discussion Independent(string app="sample.exe",string owner="301",string field="private-a")=>
            Turn(app,"独立问题","只在此处回答。",owner,field);
          var local=panel.Present(Independent(),false);
          Assert(panel.Present(Independent(),false)==local&&Texts(local).Length==4,"Chat reuse: unbound commands in a known field can continue locally");
          var nav=Independent();nav.Navigation=true;
          var privateTurn=Independent();privateTurn.Id="";
          var profile=Independent();profile.LocalProfile=true;
          foreach(var isolated in new[]{Independent("other.exe"),Independent(owner:"302"),Independent(field:"private-b"),
            Independent(field:null),nav,privateTurn,profile}){
            var separate=panel.Present(isolated,false);
            Assert(separate!=local&&Texts(local).Length==4&&Texts(separate).Length==2,"Chat reuse: isolate different scopes, navigation and unsaved answers");
            separate.View.Close();
          }
          local.View.Close();
          Assert(!panel.InDiscussion,"Chat reuse: closing all rooms releases the update lock");
        }finally{
          reply.TrySetCanceled();
          foreach(var room in panel.TestRooms())room.View.Close();
          panel.taskBook=saved;model.TestCodex=fake;
        }
      }
    }
  }
}
#endif
