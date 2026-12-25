#if CHECK
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal partial class PanelApp {
    internal ModelService TestPictureService(){
      profile=ModelProfile.Preset(4);
      return service;
    }
    internal async Task CheckImageRoute(Discussion turn,ModelService client){
      bool previous=writingShot;
      byte[] snapshot={1,2,3};
      byte[] window=null;
      int requests=0;
      client.TestCodex=(r,t,img,ct,progress)=>{
        ++requests;window=img;
        return Task.FromResult("图中的背景是蓝色。");
      };
      try{
        var blocked=await RouteTest(turn,"请描述图片",FieldKind.Address);
        if(!blocked.StartsWith("!\t")||requests!=0)throw new Exception("Pictures: address bar must not upload");
        var result=await RouteTest(turn,"请描述图片",image:snapshot);
        if(result!=Discussion.Opened||!turn.Image||window!=snapshot||client.TestPictures?.Length!=2)
          throw new Exception("Pictures: cannot combine original window and attachments: "+result);
        var follow=turn.ForSubmit();
        follow.Pictures=new[]{turn.Pictures[1]};
        var second=await Discuss(follow,"第二张呢",System.Threading.CancellationToken.None);
        if(window!=null||second.Pictures?.Length!=1||client.TestPictures?.Length!=1||turn.Pictures.Length!=2)
          throw new Exception("Pictures: follow-up must reuse only requested attachments");
        var plain=second.ForSubmit();
        plain.Pictures=null;
        var third=await Discuss(plain,"再简短一点",System.Threading.CancellationToken.None);
        if(window!=null||third.Pictures!=null||client.TestPictures!=null||requests!=3)
          throw new Exception("Pictures: text-only follow-up must not re-upload");
      }finally{writingShot=previous;}
    }
    internal bool TestPastePanelPicture(IDataObject data)=>PastePanelPictures(data);
    internal void TestPictureField(FieldKind? field){
      target=field.HasValue?new Native.Target{Field=field.Value}:null;
      Refresh();
    }
  }
  internal static partial class Checks {
    static async Task CheckPanelPictures(ModelService client){
      var previous=client.TestCodex;
      var oldBook=panel.taskBook;
      var isolated=new TaskBook(System.IO.Path.Combine(folder,"panel-pictures"),null);
      var input=Box("Keys");
      var list=panel.Get<StackPanel>("PanelPictures");
      var add=panel.Get<Button>("PanelAddPicture");
      var send=panel.Get<Button>("PanelPictureSend");
      var photo=new DataObject();
      var graphic=new DrawingVisual();
      using(var dc=graphic.RenderOpen())dc.DrawImage(EeveeArt.Buddy,new Rect(0,0,120,120));
      var bitmap=new RenderTargetBitmap(120,120,96,96,PixelFormats.Pbgra32);
      bitmap.Render(graphic);bitmap.Freeze();
      photo.SetData(DataFormats.Bitmap,bitmap);
      var text=new DataObject(DataFormats.UnicodeText,"普通文字");
      int calls=0;
      AttachedPicture[] seen=null;
      try{
        panel.taskBook=isolated;
        client.TestCodex=(r,t,img,ct,progress)=>{
          ++calls;seen=client.TestPictures;
          return Task.FromResult("两张图片里的图案相同。");
        };
        input.Clear();
        Assert(!add.IsVisible&&!panel.TestPastePanelPicture(photo),"Panel images: plain typing does not consume pictures");
        input.Text="<比较这两张图片";
        panel.TestPictureField(FieldKind.Address);
        Assert(!add.IsVisible&&!panel.TestPastePanelPicture(photo),"Panel images: no images in an address bar");
        panel.TestPictureField(null);
        Assert(add.IsVisible&&!panel.TestPastePanelPicture(text),"Panel images: preserves normal text paste");
        Assert(panel.TestPastePanelPicture(photo)&&panel.TestPastePanelPicture(photo)&&list.Children.Count==2&&
          send.IsVisible&&calls==0,"Panel images: two visible pictures and no request before generate");
        Snap("panel-pictures");
        Click("PanelPictureSend");
        await WaitFor(()=>send.IsEnabled&&calls>0);
        Assert(calls==1&&seen?.Length==2&&panel.Get<Button>("Follow").IsVisible,
          "Panel images: both pictures sent together, no text-only refill");
        var originals=seen;
        Click("Follow");
        Assert(list.Children.Count==2&&input.Text=="<","Panel images: visible attachments persist for explicit follow-up");
        var tile=(StackPanel)list.Children[0];
        ((Button)tile.Children[1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(list.Children.Count==1,"Panel images: remove a single thumbnail");
        int prior=calls;
        client.TestCodex=(r,t,img,ct,progress)=>{
          ++calls;seen=client.TestPictures;
          throw new InvalidOperationException("模拟图片请求失败");
        };
        Click("PanelPictureSend");
        await WaitFor(()=>send.IsEnabled&&calls>prior);
        Assert(seen?.Length==1&&list.Children.Count==1&&send.IsVisible,"Panel images: image-only request preserves draft after failure");
        Click("Clear");
        Assert(list.Children.Count==0&&!send.IsVisible&&!add.IsVisible,"Panel images: cancellation clears retained thumbnails");
        input.Text="<新要求";
        panel.TestPastePanelPicture(photo);
        panel.TestPictureField(FieldKind.Text);
        Assert(list.Children.Count==0,"Panel images: switching targets clears the draft pictures");
        await panel.CheckImageRoute(new Discussion{Force=true,Pictures=originals},client);
        Console.WriteLine("OK Pictures: block address, combine screenshot with images, reuse only requested images and return to plain text");
      }finally{
        input.Clear();panel.TestPictureField(null);
        client.TestCodex=previous;
        panel.taskBook=oldBook;
        isolated.Dispose();
      }
    }
  }
}
#endif
