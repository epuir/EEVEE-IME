#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> RouteTest(Discussion attempt,string prompt,FieldKind kind=FieldKind.Text,string fieldKey=null,byte[] image=null){
      WindowShot frame=null;
      if(image!=null){
        writingShot=true;
        frame=WindowShot.ForTest("cocoscreator.exe",()=>true,()=>image);
        var region=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_RECT");
        if(region!=null)frame.SetSelection(region);
      }
      return WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,frame,appName:"cocoscreator.exe",owner:"354",field:kind,fieldKey:fieldKey,chat:attempt);
    }
  }
  internal static partial class Checks {
    static async Task CheckDiscussion(ModelService model){
      var saved=panel.taskBook;
      var fake=model.TestCodex;
      using(var book=new TaskBook(Path.Combine(folder,"dedicated"),null,(r,t,c)=>Task.FromResult("1|演示|检查尺寸"))){
        try{
          panel.taskBook=book;
          string text="",role="",answer=Discussion.Tag+"两侧各留 35，合理。";
          int count=0;
          model.TestCodex=(r,t,img,c,p)=>{count++;role=r;text=t;return Task.FromResult(answer);};
          foreach(string header in new[]{"i3\t","i3+\t","i4+\t"}){
            var legacy=header+"问题";
            bool supported=Discussion.Unwrap(ref legacy,out var oldRequest);
            Assert(!supported&&legacy==header+"问题"&&oldRequest!=null&&!oldRequest.Force&&
              Discussion.Acknowledge(Discussion.Opened,supported).StartsWith("!\t")&&
              Discussion.Acknowledge("!\t失败",supported)=="!\t失败","Chat: scoped legacy "+header.Trim()+" routes discussions without inserting status");
          }
          string manual="ic\ti3\t问题",modern="ia\ti4+\t问题";
          Assert(Discussion.Unwrap(ref manual,out var forced)&&manual=="i3\t问题"&&forced.Force&&
            Discussion.Unwrap(ref modern,out var auto)&&auto!=null&&!auto.Force&&
            Discussion.Acknowledge(Discussion.Opened,true)==Discussion.Opened,"Chat: modern clients retain automatic and explicit chat");
          string legacyWire="i4+\t问题";
          Discussion.Unwrap(ref legacyWire,out var first);
          var result=await panel.RouteTest(first,"650 合理吗",FieldKind.Number,"width");
          Assert(result==Discussion.Opened&&role.Contains(Discussion.Route)&&first.Open&&first.Answer.StartsWith("两侧")&&
            first.Id.Length==32&&count==1&&!result.Contains("35"),"Chat: single model decision never exposes text for insertion");
          var room=panel.Present(first,false);
          var window=room.View;
          var box=(TextBox)window.FindName("Input");
          var send=(Button)window.FindName("Send");
          var history=(StackPanel)window.FindName("Turns");
          void Press(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(window.Topmost&&window.FindName("Confirm")==null&&history.Children.Count==2,"Chat: independent history without a commit action");
          Press((Button)window.FindName("Pin"));
          Assert(!window.Topmost,"Chat: optional always on top");
          var line=(TextBlock)window.FindName("BuddyLine");
          Assert(line.IsVisible&&!line.IsHitTestVisible&&line.Text.Length>0&&
            ((Image)window.FindName("Avatar")).Source!=null&&history.Children.Count==2&&box.Text=="",
            "Buddy: reaction in chat header leaves history and draft alone");
          ChatSnap(window,"-buddy");
          answer="可以改成 640。";
          box.Text="如果用 640\n效果如何？";
          Press(send);
          await WaitFor(()=>!box.IsReadOnly);
          Assert(history.Children.Count==4&&text.Contains("650 合理吗")&&text.Contains("两侧各留")&&text.Contains("效果如何")&&
            role.Contains(Discussion.ChatRules)&&!role.Contains(CommandField.AddressRule),"Chat: Enter path carries the previous answer and multiline user input");
          answer="[[EEVEE_NEW]]648";
          var preview=await panel.RouteTest(new Discussion(),"请计算控件宽度",FieldKind.Number,"width");
          Assert(preview.StartsWith("+@\t")&&preview.EndsWith("\t648")&&text.Contains("可以改成 640"),"Chat: valid scalar still has a preview and the field sees the conversation");
          var id=preview.Split('\t')[1];
          int before=count;
          var transferred=book.Dialogues.Transfer(null,"354","cocoscreator.exe",id);
          Assert(transferred?.Answer=="648"&&transferred.Question=="请计算控件宽度"&&count==before&&
            book.Dialogues.Transfer(null,"355","cocoscreator.exe",id)==null,"Chat: transfer is local and bound to its owner");
          answer="这里需要多留一点空间。";
          Assert(await panel.RouteTest(new Discussion(),"新方案",FieldKind.Number)==Discussion.Opened,"Chat: prose cannot be inserted into a numeric control");
          answer="[[EEVEE_CONTINUE]][[EEVEE_CHAT]]保留原值更稳妥。";
          var continuation=new Discussion();
          Assert(await panel.RouteTest(continuation,"有必要改吗",FieldKind.Text,"width")==Discussion.Opened&&
            continuation.Answer=="保留原值更稳妥。","Chat: routing after a topic decision removes both markers");
          answer="确定收到。";
          Assert(await panel.RouteTest(new Discussion{Force=true},"解释一下",FieldKind.Text)==Discussion.Opened&&
            role.Contains(Discussion.ChatRules),"Chat: manual choice does not depend on a marker");
          answer="周五见。";
          Assert((await panel.RouteTest(new Discussion(),"写一条消息",FieldKind.Chat)).EndsWith("\t周五见。"),"Chat: drafted messages still use the input preview");
          answer=Discussion.Tag;
          Assert((await panel.RouteTest(new Discussion(),"继续说明")).StartsWith("!"),"Chat: missing response fails closed");
          answer=Discussion.Tag+"密码不可分享";
          var privateChat=new Discussion();
          await panel.RouteTest(privateChat,"如何保护密码");
          Assert(privateChat.Open&&privateChat.Id?.Length==32&&book.Dialogues.Transfer(null,"354","cocoscreator.exe",privateChat.Id)?.Answer=="密码不可分享",
            "Chat: ordinary advice about passwords keeps its context");
          before=count;
          Assert((await panel.RouteTest(new Discussion{Force=true},"你好",FieldKind.Protected)).StartsWith("!")&&count==before,"Chat: protected fields stay blocked");
          model.TestCodex=async (r,t,img,c,p)=>{await Task.Delay(9000,c);return "太晚了";};
          box.Text="可以停止吗";Press(send);Press(send);await WaitFor(()=>!box.IsReadOnly);
          Assert(box.Text=="可以停止吗"&&history.Children.Count==4,"Chat: stop restores the draft without adding a partial turn");
          model.TestCodex=(r,t,img,c,p)=>{count++;return Task.FromResult("不应发送");};
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{"cocoscreator.exe"});book.Create("新的工作");
          Press(send);await WaitFor(()=>!box.IsReadOnly);
          Assert(count==before&&box.Text=="可以停止吗"&&history.Children.Count==4,"Chat: task change cannot send a follow-up to a different project");
          book.Apps(new[]{"cocoscreator.exe",AppScope.Panel});
          var task=book.Hint("cocoscreator.exe");
          var stored=book.Dialogues.Complete(task,"cocoscreator.exe","354","","这个数值合适吗","可以保持原值。","",CancellationToken.None);
          var restored=book.Dialogues.ResumeTask(book.Hint(AppScope.Panel),stored);
          Assert(restored!=null&&restored.Answer=="可以保持原值。"&&restored.App=="cocoscreator.exe"&&
            restored.Id==stored&&restored.TaskId==task.Id&&count==before,"Chat: local resume recovers the exact authorized answer without generation");
          book.Apps(new[]{AppScope.Panel});
          Assert(book.Dialogues.ResumeTask(book.Hint(AppScope.Panel),stored)==null&&book.Dialogues.ResumeTask(task,stored)==null,
            "Chat: removed source and stale task grants cannot resume");
          window.Close();Assert(!panel.InDiscussion,"Chat: release the closed room");
        }finally{panel.taskBook=saved;model.TestCodex=fake;}
      }
    }
    static void ChatSnap(Window window,string suffix){
      window.UpdateLayout();
      var bmp=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
      bmp.Render(window);
      var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
      using(var stream=File.Create(Path.Combine(where,"discussion"+suffix+".png")))enc.Save(stream);
    }
    static int DiscussionDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          string source=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE");
          var initial=new Discussion{App="cocoscreator.exe",Owner="354",Question="这个弹窗宽度设成 650 合理吗？",Image=true,Id="example",
            Answer="合理，建议保留 650。\n\n按 720 的设计宽度计算，左右各留 35，弹窗占屏幕宽度约 90.3%。\n\n如果要兼顾窄屏，建议在最窄的设备上再检查一次按钮和文字间距。"};
          byte[] jpg=null;
          if(!string.IsNullOrEmpty(source)){
            using(var pixels=new System.Drawing.Bitmap(source))jpg=WindowShot.Encode(pixels);
            string original=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
            if(!string.IsNullOrEmpty(original)){
              string wire="i4+\t"+original;
              bool supported=Discussion.Unwrap(ref wire,out var attempt);
              var route=await panel.RouteTest(attempt,original,FieldKind.Text,"old-editor",jpg);
              Console.WriteLine("Routed "+route+" "+attempt.Answer);
              Assert(route==Discussion.Opened&&!supported&&Discussion.Acknowledge(route,supported).StartsWith("!\t"),"Chat: legacy control receives no answer to insert");
              var discussion=panel.Present(attempt,false);
              await Task.Delay(200);ChatSnap(discussion.View,"Legacy");
              discussion.View.Close();code=0;return;
            }
            var first=new Discussion();
            var result=await panel.RouteTest(first,initial.Question,FieldKind.Text,"test-pixel",jpg);
            Console.WriteLine("Answer: "+result+" "+first.Answer);
            Assert(result==Discussion.Opened&&first.Answer.Contains("650")&&!first.Answer.Contains("[["),"Discussion: screenshot explanation goes to chat");
            initial=first;
          }
          var room=panel.Present(initial,false);
          var view=room.View;
          await Task.Delay(250);ChatSnap(view,"");
          if(jpg!=null){
            var input=(TextBox)view.FindName("Input");
            var submit=(Button)view.FindName("Send");
            input.Text="那如果改成 640 呢，左右各留多少？";
            submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for(int i=0;i<600&&input.IsReadOnly;i++)await Task.Delay(100);
            var history=(StackPanel)view.FindName("Turns");
            ChatSnap(view,"Follow");
            var last=((StackPanel)((Border)history.Children[history.Children.Count-1]).Child).Children.OfType<TextBox>().Last();
            Console.WriteLine("Follow: "+last.Text);
            Assert(!input.IsReadOnly&&history.Children.Count==4&&last.Text.Contains("40"),"Discussion: follow-up inside the live window");
            var value=await panel.RouteTest(new Discussion(),"请将宽度设为设计稿 720 的九成，只给计算出来的数字",FieldKind.Number,"test-pixel",jpg);
            Console.WriteLine("Preview: "+value);
            Assert(value.StartsWith("+@\t")&&value.EndsWith("\t648"),"Discussion: scalar stays in preview");
          }
          view.Close();code=0;
        }catch(Exception ex){Console.WriteLine(ex);}
        finally{panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
