#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
namespace EeveeIme {
  internal partial class PanelApp {
    internal ModelProfile SwapTestProfile(ModelProfile other){
      var old=profile;profile=other;return old;
    }
  }
  internal static partial class Checks {
    sealed class SyntheticDocument:Forms.Form {
      protected override bool ShowWithoutActivation=>true;
      public SyntheticDocument(){
        Text="EEVEE Test";Width=760;Height=440;ShowInTaskbar=false;
        BackColor=Drawing.Color.White;
        Controls.Add(new Forms.Label{AutoSize=false,Dock=Forms.DockStyle.Fill,Padding=new Forms.Padding(30),
          Font=new Drawing.Font("Microsoft YaHei UI",17),Text="运动社团  /  周末活动\r\n\r\n周六上午有足球赛，下午有排球体验课。\r\n你最喜欢哪两项运动？"});
      }
    }
    static Button ButtonIn(DependencyObject node,string name){
      if(node is Button b&&b.Name==name)return b;
      for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
        var found=ButtonIn(VisualTreeHelper.GetChild(node,i),name);
        if(found!=null)return found;
      }
      return null;
    }
    static async Task CheckVision(SimulatedAPI endpoint){
      var pro=ModelProfile.Preset(1);pro.Secret="mock-only";pro.Model="deepseek-v4-pro";
      Assert(PanelApp.OffersVisionStages(pro),"Default DeepSeek route retains the per-request Flash/Pro choice");
      pro.VisionRoute="self";
      Assert(!PanelApp.OffersVisionStages(pro),"An explicit direct route never forces Flash");
      pro.VisionRoute="explicit";
      Assert(!PanelApp.OffersVisionStages(pro),"A configured helper keeps the selected primary");
      pro.VisionRoute=null;
      var model=pro.Adapter.VisionStage(pro,true);
      Assert(pro.Model=="deepseek-v4-pro"&&model.Model=="deepseek-flash"&&model!=pro,"Vision is a one-shot override");
      Assert(WindowShot.Bind(0,"1")==null&&WindowShot.Bind(1,"0")==null,"No capture from unvalidated handles");
      using(var blank=new Drawing.Bitmap(100,80))Assert(WindowShot.Encode(blank)==null,"Reject blank frames");
      byte[] jpeg;
      Drawing.Size expected;
      using(var doc=new SyntheticDocument()){
        doc.Show();doc.Refresh();await Task.Delay(120);
        expected=doc.Size;
        var handle=doc.Handle;
        jpeg=await Task.Run(()=>WindowShot.Render(handle));
      }
      Assert(jpeg!=null&&jpeg[0]==255&&jpeg[1]==216,"Capture a synthetic application as JPEG");
      using(var bytes=new MemoryStream(jpeg))
      using(var actual=new Drawing.Bitmap(bytes))
        Assert(actual.Size==expected,"PrintWindow includes the title, borders and entire original window");
      using(var wide=new Drawing.Bitmap(3000,900)){
        using(var g=Drawing.Graphics.FromImage(wide)){
          g.Clear(Drawing.Color.White);g.FillRectangle(Drawing.Brushes.Red,0,0,70,70);
          g.FillRectangle(Drawing.Brushes.Blue,2930,830,70,70);
        }
        using(var bytes=new MemoryStream(WindowShot.Encode(wide)))
        using(var actual=new Drawing.Bitmap(bytes))
          Assert(actual.Width==3000&&actual.Height==900&&actual.GetPixel(20,20).G<80&&actual.GetPixel(2980,880).R<80,
            "Keep both corners and native text resolution for wide applications");
      }
      int start=endpoint.calls;
      const string mask="........排球",code="clzqwhxhpq",before="周末去运动，";
      Func<bool> current=()=>true;
      Task<VisionMode> show(CancellationToken token)=>WindowShot.Review(jpeg,code,before,mask,current,token,
        model.Name(),reader:model.DisplayModel,writer:pro.DisplayModel);
      Window dialog()=>Application.Current.Windows.OfType<Window>().Single(w=>w.Title=="EEVEE · 截图预览");
      var pending=show(CancellationToken.None);
      await Task.Delay(160);
      var d=dialog();d.UpdateLayout();
      Assert(!pending.IsCompleted&&Native.GetForegroundWindow()!=new WindowInteropHelper(d).Handle&&endpoint.calls==start,
        "Preview never grabs input focus or sends on open");
      var bmp=new RenderTargetBitmap((int)d.ActualWidth,(int)d.ActualHeight,96,96,PixelFormats.Pbgra32);
      bmp.Render(d);
      var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
      using(var stream=File.Create(Path.Combine(where,"synthetic-preview.png")))enc.Save(stream);
      ButtonIn(d,"CancelShot").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(await pending==VisionMode.Cancel&&endpoint.calls==start,"Cancel button never approves");
      pending=WindowShot.Review(jpeg,code,before,mask,current,CancellationToken.None,selected:"AIOA",assistant:"OpenAI");
      await Task.Delay(100);
      Assert(ButtonIn(dialog(),"SendShot")==null&&ButtonIn(dialog(),"SendPro")==null&&
        (string)ButtonIn(dialog(),"SendSelected").Content=="确认双模型补全",
        "Assistant confirmation only offers the current pair of models");
      ButtonIn(dialog(),"SendSelected").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(await pending==VisionMode.Selected&&endpoint.calls==start,"Preview only authorizes the selected vision route");
      using(var abort=new CancellationTokenSource()){
        pending=show(abort.Token);abort.Cancel();
        Assert(await pending==VisionMode.Cancel&&endpoint.calls==start,"Closing TSF pipe discards preview");
      }
      bool active=true;current=()=>active;
      pending=show(CancellationToken.None);active=false;
      Assert(await pending==VisionMode.Cancel&&endpoint.calls==start,"Changing the source window discards preview");
      active=true;pending=show(CancellationToken.None);await Task.Delay(120);
      ButtonIn(dialog(),"SendShot").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(await pending==VisionMode.ReaderOnly,"Explicit preview confirmation");
      foreach(var mode in new[]{VisionMode.Pair,VisionMode.Light,VisionMode.Deep,VisionMode.Max}){
        pending=show(CancellationToken.None);await Task.Delay(100);
        ButtonIn(dialog(),mode==VisionMode.Pair?"SendPro":mode==VisionMode.Light?"SendLight":mode==VisionMode.Deep?"SendDeep":"SendMax").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(await pending==mode&&endpoint.calls==start,"Review preserves the selected route "+mode);
      }
      var original=panel.SwapTestProfile(pro);
      var level=panel.Get<ComboBox>("ImeProThinking");
      int oldLevel=level.SelectedIndex;
      try{
        endpoint.forced="除了足球我还喜欢排球";
        foreach(int value in new[]{3,2,1,0}){
          level.SelectedIndex=value;
          var txt=await panel.TestIme('g',code,before:before,pins:mask);
          Assert(txt.Contains("除了足球")&&!endpoint.body.Contains("image_url")&&
            (value==0?endpoint.body.Contains("disabled")&&!endpoint.body.Contains("reasoning_effort"):
             endpoint.body.Contains("enabled")&&endpoint.body.Contains("\"reasoning_effort\":\""+(value==1?"low":value==2?"high":"max")+"\"")),
             "TSF text route follows settings "+value);
        }
      }finally{panel.SwapTestProfile(original);level.SelectedIndex=oldLevel;endpoint.forced=null;}
      int beforeFlash=endpoint.calls;
      using(var svc=new ModelService(endpoint)){
        try{
          endpoint.forced="除了足球我还喜欢排球";
          var choices=await svc.Expand(model,code,before,new[]{"私有初稿"},false,CancellationToken.None,
            inline:true,segments:"私人分词",pins:mask,preview:jpeg);
          Assert(choices.First()==endpoint.forced&&endpoint.calls==beforeFlash+1&&endpoint.url=="https://api.deepseek.com/chat/completions"
            &&endpoint.body.Contains("deepseek-flash")&&endpoint.body.Contains("image_url")
            &&endpoint.body.Contains("data:image/jpeg;base64,"+Convert.ToBase64String(jpeg))
            &&endpoint.body.Contains(mask)&&endpoint.body.Contains(before)&&endpoint.body.Contains(code),
            "Exactly the previewed image, spelling, context and pins go to simulated Flash");
          Assert(!endpoint.body.Contains("私")&&!endpoint.body.Contains("private.exe"),"Image prompt excludes history and drafts");
          bool blocked=false;
          try{await svc.Chat(pro,"a","b",10,CancellationToken.None,jpeg);}catch(InvalidOperationException){blocked=true;}
          Assert(blocked&&endpoint.calls==beforeFlash+1,"Pro cannot receive screenshots");
          await svc.Chat(pro,"a","b",10,CancellationToken.None);
          Assert(endpoint.body.Contains("deepseek-v4-pro")&&!endpoint.body.Contains("image_url")&&!endpoint.body.Contains("base64"),
            "Next Pro request remains text only");
          var bodies=new System.Collections.Generic.List<string>();
          endpoint.onBody=b=>{
            bodies.Add(b);
            endpoint.forced=b.Contains("image_url")?"对方在问运动偏好":"除了足球我还喜欢排球";
          };
          foreach(var mode in new[]{VisionMode.Pair,VisionMode.Light,VisionMode.Deep,VisionMode.Max}){
            bodies.Clear();
            var result=await svc.VisionExpand(mode,model,jpeg,code,before,false,mask,()=>true,CancellationToken.None);
            Assert(result.First()=="除了足球我还喜欢排球"&&bodies.Count==2,"Visual two-step returns only final candidates "+mode);
            Assert(bodies[0].Contains("deepseek-flash")&&bodies[0].Contains("image_url")&&!bodies[0].Contains(code)&&
              !bodies[0].Contains(before)&&!bodies[0].Contains(mask)&&bodies[0].Contains("disabled"),"Flash sees only the screenshot and description task");
            Assert(bodies[1].Contains("deepseek-v4-pro")&&!bodies[1].Contains("image_url")&&!bodies[1].Contains("base64")&&
              bodies[1].Contains("对方在问运动偏好")&&bodies[1].Contains(before)&&bodies[1].Contains(code)&&bodies[1].Contains(mask),
              "Only text, context and pin positions reach Pro");
            Assert(mode==VisionMode.Pair?bodies[1].Contains("disabled")&&!bodies[1].Contains("reasoning_effort"):
              bodies[1].Contains("enabled")&&bodies[1].Contains("\"reasoning_effort\":\""+(mode==VisionMode.Max?"max":mode==VisionMode.Deep?"high":"low")+"\"")&&
              bodies[1].Contains("\"max_tokens\":"+(mode==VisionMode.Max?16384:3072)),"Per-request reasoning setting "+mode);
          }
          bodies.Clear();
          bool refused=false;
          try{await svc.VisionExpand(VisionMode.Cancel,model,jpeg,code,before,false,mask,()=>true,CancellationToken.None);}
          catch(InvalidOperationException){refused=true;}
          Assert(refused&&bodies.Count==0,"No submission after preview cancellation");
          refused=false;
          try{await svc.VisionExpand(VisionMode.Deep,model,jpeg,code,before,false,mask,()=>bodies.Count==0,CancellationToken.None);}
          catch(InvalidOperationException){refused=true;}
          Assert(refused&&bodies.Count==1,"Loss of focus after Flash prevents Pro call");
          bodies.Clear();
          using(var abort=new CancellationTokenSource()){
            endpoint.onBody=b=>{bodies.Add(b);abort.Cancel();};
            bool stopped=false;
            try{await svc.VisionExpand(VisionMode.Deep,model,jpeg,code,before,false,mask,()=>true,abort.Token);}
            catch(OperationCanceledException){stopped=true;}
            Assert(stopped&&bodies.Count==1,"Cancelled composition cannot start second API call");
          }
          endpoint.onBody=null;
          var countBefore=endpoint.calls;
          endpoint.forced="无可用语境";
          refused=false;
          try{await svc.VisionExpand(VisionMode.Deep,model,jpeg,code,before,false,mask,()=>true,CancellationToken.None);}
          catch(InvalidOperationException){refused=true;}
          Assert(refused&&endpoint.calls==countBefore+1,"Empty scene does not incur another API call");
          endpoint.forced="除了足球我还喜欢排球";
          await svc.Expand(pro,code,before,Array.Empty<string>(),false,CancellationToken.None,inline:true,effort:Thinking.High);
          Assert(endpoint.body.Contains("enabled")&&endpoint.body.Contains("reasoning_effort")&&!endpoint.body.Contains("image_url"),"Text-only Pro may opt into high reasoning");
        }finally{endpoint.forced=null;endpoint.onBody=null;}
      }
    }
  }
}
#endif
