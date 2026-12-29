#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal partial class PanelApp {
    internal DiscussionWindow TestAioaRoom(string path)=>new DiscussionWindow(
      new Discussion{Recipient=profile,App=AppScope.Panel,Owner="panel",Id=""},Discuss,false,0,new OwnerMemory(path));
  }

  internal static partial class Checks {
    sealed class AioaChatTransport:HttpMessageHandler {
      internal int calls;
      internal string json;
      internal bool readAttachment;
      internal HttpStatusCode code=HttpStatusCode.OK;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token){
        ++calls;
        json=await req.Content.ReadAsStringAsync();
        if(readAttachment){
          readAttachment=false;
          var evt=new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",
            delta="[[EEVEE_TOOL]]{\"name\":\"eevee_read_text\",\"arguments\":{\"document\":1,\"offset\":100000}}"});
          return new HttpResponseMessage(code){Content=new StringContent("data: "+evt+"\n\ndata: [DONE]\n\n",Encoding.UTF8,"text/event-stream")};
        }
        const string reply="data: {\"type\":\"response.reasoning_summary_text.delta\",\"output_index\":0,\"summary_index\":0,\"delta\":\"比对颜色\"}\n\n"+
          "data: {\"type\":\"response.output_text.delta\",\"delta\":\"三张图片的颜色略有不同。\"}\n\n"+
          "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";
        return new HttpResponseMessage(code){Content=new StringContent(reply,Encoding.UTF8,"text/event-stream")};
      }
    }
    static async Task CheckAioaChatPictures(){
      string dir=Path.Combine(folder,"aioa-chat-pictures");
      Directory.CreateDirectory(dir);
      string first=Path.Combine(dir,"first-private.jpg"),second=Path.Combine(dir,"second-private.jpg");
      File.WriteAllBytes(first,SnapshotTestJpeg(34));File.WriteAllBytes(second,SnapshotTestJpeg(207));
      var writer=ModelProfile.Preset(ModelProfile.AioaId);
      writer.Secret="test-only";writer.AioaModelId="vision-test";writer.WritingScreenshot=true;writer.AioaShowSummary=true;
      var mock=new AioaChatTransport();
      using(var client=new ModelService(mock))
      using(var book=new TaskBook(dir,writer)){
        await panel.WithWritingModel(writer,client,book,async ()=>{
          var room=panel.TestAioaRoom(dir);
          var view=room.View;
          T Get<T>(string name)where T:FrameworkElement=>(T)view.FindName(name);
          var files=Get<WrapPanel>("Files");
          var input=Get<TextBox>("Input");
          var attach=Get<Button>("Attach");
          var send=Get<Button>("Send");
          var turns=Get<StackPanel>("Turns");
          void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          async Task Send(){Press(send);await WaitFor(()=>!input.IsReadOnly);}
          int ImageCount()=>mock.json.Split(new[]{"input_image"},StringSplitOptions.None).Length-1;
          try{
            view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-5000;view.Top=-2500;
            view.ShowInTaskbar=false;view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;view.Show();
            Assert(attach.IsVisible&&attach.IsEnabled&&view.AllowDrop&&Get<TextBlock>("Hint").Text.Contains("图片")&&
              Get<TextBlock>("Hint").Text.Contains("代码")&&!room.HandlePaste("短文"),"AIOA shares the attachment picker and short text paste");
            await room.AddFiles(new[]{first});
            Assert(files.Children.Count==1&&send.IsEnabled,"AIOA photo picker accepts an image without text");
            var bitmap=BitmapFrame.Create(new MemoryStream(SnapshotTestJpeg(134)),BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            var paste=new DataObjectPastingEventArgs(new DataObject(DataFormats.Bitmap,bitmap),false,DataFormats.Bitmap);
            input.RaiseEvent(paste);
            Assert(paste.CommandCancelled&&files.Children.Count==2,"AIOA image paste creates a local draft");
            // WPF creates this event internally. Exercise the same routed drop as Explorer.
            var drop=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),BindingFlags.Instance|BindingFlags.NonPublic,null,
              new object[]{new DataObject(DataFormats.FileDrop,new[]{second}),DragDropKeyStates.None,DragDropEffects.Copy,view,new Point(10,10)},null);
            drop.RoutedEvent=DragDrop.PreviewDropEvent;view.RaiseEvent(drop);
            await WaitFor(()=>attach.IsEnabled);
            Assert(drop.Handled&&drop.Effects==DragDropEffects.Copy&&files.Children.Count==3&&mock.calls==0,
              "AIOA drag and drop adds a third thumbnail without sending");
            await room.AddFiles(new[]{first,Path.Combine(dir,"missing.txt")});
            Assert(files.Children.Count==3&&mock.calls==0,"AIOA leaves the existing draft intact if a mixed batch cannot be read");
            input.Text="对比这三张图的颜色";mock.code=HttpStatusCode.BadRequest;
            await Send();
            Assert(mock.calls==1&&files.Children.Count==3&&input.Text.Length>0&&send.IsEnabled,
              "AIOA image failure keeps the draft and never retries with a substitute model");
            mock.code=HttpStatusCode.OK;await Send();
            var body=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(mock.json);
            Assert(mock.calls==2&&ImageCount()==3&&(string)body["model"]==writer.AioaModelId&&!mock.json.Contains("private.jpg")&&
              !send.IsEnabled&&files.Children.Count==0&&turns.Children.Count==2,"AIOA sends only approved chat images to the selected model");
            var card=(StackPanel)((Border)turns.Children[1]).Child;
            var reuse=card.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.Name=="ReusePictures");
            Assert(card.Children.OfType<Expander>().Any(),"AIOA chat pictures keep the streamed summary separate");
            ChatSnap(view,"-aioa-pictures");
            input.Text="再总结一句";await Send();
            Assert(mock.calls==3&&ImageCount()==0&&!mock.json.Contains("比对颜色")&&!mock.json.Contains("base64")&&
              mock.json.Contains("再总结一句"),"AIOA text follow-up never resends pictures, summaries or screenshots");
            Press(reuse);
            Assert(files.Children.Count==3&&send.IsEnabled&&mock.calls==3,"AIOA explicit reuse restores only a draft");
            var chip=(StackPanel)((Border)files.Children[0]).Child;
            Press((Button)chip.Children[1]);await Send();
            Assert(mock.calls==4&&ImageCount()==2&&files.Children.Count==0&&!send.IsEnabled,"AIOA image-only message respects removed thumbnails");
            string script=Path.Combine(dir,"example.cs");
            File.WriteAllText(script,"int sampleColor = 221;",Encoding.UTF8);
            await room.AddFiles(new[]{first,script});
            Assert(files.Children.Count==2&&mock.calls==4,"AIOA stages mixed code and picture copies locally");
            input.Text="解释附件中的颜色";await Send();
            Assert(mock.calls==5&&ImageCount()==1&&mock.json.Contains("example.cs")&&mock.json.Contains("sampleColor")&&
              !mock.json.Contains("aioa-chat-pictures")&&files.Children.Count==0,"AIOA submits mixed attachments without local paths");
            const string marker="CENTER_297731";
            input.Text="正文中间的编号是什么";
            Assert(room.HandlePaste(new string('a',100000)+marker+new string('b',100000))&&files.Children.Count==1&&send.IsEnabled,
              "AIOA long paste beyond the old 200,000 limit becomes a document, leaving the question in the composer");
            mock.readAttachment=true;await Send();
            var context=Get<TextBlock>("ContextInfo");
            Assert(mock.calls==7&&ImageCount()==0&&mock.json.Contains(marker)&&mock.json.Contains("eevee_read_text")&&
              mock.json.Contains("vision-test")&&mock.json.Length<100000&&context.Visibility==Visibility.Visible&&context.Text.Contains("调阅")&&
              files.Children.Count==0,"AIOA shares bounded long-document tools, context usage and model selection");
          }finally{view.Close();}
        });
        var snapshot=SnapshotTestJpeg(28);
        var saved=Enumerable.Repeat(AttachedPicture.ForSnapshot(snapshot),TaskMaterial.MaxPictures).ToArray();
        int before=mock.calls;
        var ct=CancellationToken.None;
        bool denied=false;
        try{await client.AioaQuery(writer,"概括快照",ct,()=>true,pictures:saved,confirmedVision:true);}
        catch(InvalidOperationException){denied=true;}
        Assert(denied&&mock.calls==before,"AIOA cannot send ungranted task snapshots even with automatic screenshots enabled");
        writer.ShareContext=true;
        await client.AioaQuery(writer,"概括快照",ct,()=>true,pictures:saved);
        Assert(mock.calls==before+1&&mock.json.Split(new[]{"input_image"},StringSplitOptions.None).Length-1==TaskMaterial.MaxPictures,
          "AIOA accepts an authorized task snapshot using the common snapshot budget");
        await client.AioaQuery(writer,"查看工具图片",ct,()=>true,toolImages:new[]{snapshot});
        Assert(mock.calls==before+2&&mock.json.Contains(Convert.ToBase64String(snapshot)),"AIOA sends authorized read-only tool images");
        writer.ShareContext=writer.WritingScreenshot=false;
        denied=false;
        try{await client.AioaQuery(writer,"补全",ct,()=>true,preview:snapshot);}
        catch(InvalidOperationException){denied=true;}
        Assert(denied&&mock.calls==before+2,"AIOA refuses a preview without screenshot authorization");
        await client.AioaQuery(writer,"补全",ct,()=>true,preview:snapshot,confirmedVision:true);
        Assert(mock.calls==before+3&&!writer.WritingScreenshot,"AIOA explicit vision confirmation does not persist a screenshot grant");
      }
    }
  }
}
#endif
