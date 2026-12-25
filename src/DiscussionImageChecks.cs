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
  internal static partial class Checks {
    static async Task CheckDiscussionImages(){
      string dir=Path.Combine(folder,"image-chat");
      Directory.CreateDirectory(dir);
      string png=Path.Combine(dir,"layout.png"),txt=Path.Combine(dir,"note.txt"),bad=Path.Combine(dir,"error.jpg");
      var drawing=new DrawingVisual();
      using(var dc=drawing.RenderOpen()){
        dc.DrawRectangle(Brushes.LightBlue,null,new Rect(0,0,80,60));
        dc.DrawRectangle(Brushes.Teal,null,new Rect(8,8,64,12));
        dc.DrawEllipse(Brushes.White,null,new Point(40,38),12,12);
      }
      var bmp=new RenderTargetBitmap(80,60,96,96,PixelFormats.Pbgra32);
      bmp.Render(drawing);bmp.Freeze();
      var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
      using(var file=File.Create(png))encoder.Save(file);
      File.WriteAllText(txt,"配色参考");File.WriteAllText(bad,"invalid");
      var first=new Discussion{App="test.exe",Id="one",Question="上个页面是什么颜色？",Answer="浅蓝色。"};
      int calls=0;
      Discussion request=null;
      string sent=null;
      async Task<Discussion> Mock(Discussion source,string text,CancellationToken ct){
        calls++;request=source;sent=text;
        if(calls==1)await Task.Delay(10000,ct);
        if(calls==2)throw new InvalidOperationException("模拟失败");
        return new Discussion{App=source.App,Id="result"+calls,Question=text,Answer="两张都以蓝色为主。",Pictures=source.Pictures};
      }
      var room=new DiscussionWindow(first,Mock,false,0,new OwnerMemory(dir));
      var view=room.View;
      T Get<T>(string name)where T:FrameworkElement=>(T)view.FindName(name);
      void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var input=Get<TextBox>("Input");
      var files=Get<WrapPanel>("Files");
      var turns=Get<StackPanel>("Turns");
      var send=Get<Button>("Send");
      var notice=Get<TextBlock>("Notice");
      StackPanel Chip(int i)=>(StackPanel)((Border)files.Children[i]).Child;
      void Paste(){
        var data=new DataObject(DataFormats.Bitmap,bmp);
        var e=new DataObjectPastingEventArgs(data,false,DataFormats.Bitmap);
        input.RaiseEvent(e);
        Assert(e.CommandCancelled,"Image chat: bitmap paste handled without editing text");
      }
      try{
        view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-5000;view.Top=-2500;
        view.ShowInTaskbar=false;view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;view.Show();
        await room.AddFiles(new[]{txt,bad});
        Assert(!send.IsEnabled&&files.Children.Count==0,"Image chat: reject invalid mixed batches atomically");
        Paste();
        Assert(send.IsEnabled&&files.Children.Count==1&&calls==0,"Image chat: image alone enables explicit send");
        Press((Button)Chip(0).Children[0]);
        Assert(Get<Image>("FullPicture").Source!=null&&!send.IsEnabled,"Image chat: preview blocks accidental submission");
        Press(Get<Button>("ClosePicture"));
        Assert(Get<Image>("FullPicture").Source==null&&send.IsEnabled,"Image chat: closing preview releases full image");
        input.Text="对比两张配色";
        await room.AddFiles(new[]{png,txt});
        ChatSnap(view,"-image-draft");
        await room.AddFiles(Enumerable.Repeat(png,AttachedPicture.MaxCount).ToArray());
        Assert(files.Children.Count==3&&calls==0&&notice.Text.Contains("最多")&&input.Text=="对比两张配色",
          "Image chat: adding too many files leaves original text and images");
        Press(send);
        Assert(request.Id==first.Id&&request.Pictures.Length==2&&request.Documents.Single().Text=="配色参考"&&
          first.Pictures==null&&sent=="对比两张配色"&&input.Text=="","Image chat: submit isolated snapshot of mixed message");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(files.Children.Count==3&&input.Text=="对比两张配色","Image chat: stop restores pictures and text");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(files.Children.Count==3&&notice.Text=="模拟失败","Image chat: failure restores all attachments");
        room.Receive(new Discussion{Id="other",App="other.exe",Question="新问题",Answer="新回答"},false);
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(request.Id==first.Id&&files.Children.Count==0&&input.Text.Length==0&&turns.Children.Count==6,
          "Image chat: incoming turn never changes a prepared image draft's target");
        var question=(StackPanel)((Border)turns.Children[4]).Child;
        var answer=(StackPanel)((Border)turns.Children[5]).Child;
        var reuse=answer.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.Name=="ReusePictures");
        Assert(question.Children.OfType<WrapPanel>().Single().Children.Count==2&&!send.IsEnabled,
          "Image chat: sent thumbnails remain in the room without automatically reattaching");
        Press(reuse);
        Assert(files.Children.Count==2&&send.IsEnabled&&calls==3,"Image chat: deliberate follow-up is still a local draft");
        ChatSnap(view,"-image-reuse");
        Press((Button)Chip(0).Children[1]);
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(request.Pictures.Length==1&&request.Id=="result3"&&sent=="","Image chat: image-only follow-up sends only visible picture");
        input.Text="换个话题";Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(request.Pictures==null&&calls==5,"Image chat: next text-only request never resends unseen pictures");
      }finally{view.Close();}
      var nav=new DiscussionWindow(new Discussion{App="test.exe",Id="url",Navigation=true},Mock,false,0,new OwnerMemory(dir));
      try{
        await nav.AddFiles(new[]{png});
        Assert(!((Button)nav.View.FindName("Attach")).IsEnabled&&((WrapPanel)nav.View.FindName("Files")).Children.Count==0,
          "Image chat: URL navigation cannot add pictures");
      }finally{nav.View.Close();}
    }
  }
}
#endif
