#if CHECK
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestVisual(string app,byte[] jpeg,string prompt,string region){
      writingShot=true;
      var frame=WindowShot.ForTest(app,()=>true,()=>jpeg);
      if(region!=null)frame.SetSelection(region);
      return WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,frame,appName:app,owner:"test-vision");
    }
  }
  internal static partial class Checks {
    static void CheckFocus(){
      foreach(var invalid in new[]{"","-1,0,0,20","2,3,1,5","0,10,10,10","0,0,10001,1","0,0,10000,10000","0,1,2,3,4","x,1,2,3"})
        Assert(FocusBox.Parse(invalid)==null,"Focus: ignore malformed or uninformative regions");
      var rect=FocusBox.Parse("7000,1000,8000,1200").Pixels(1600,900);
      Assert(rect.X==1120&&rect.Y==90&&rect.Width==160&&rect.Height==18,"Focus: geometry follows resized image");
      var caret=FocusBox.Parse("10000,9900,10000,10000").Pixels(1280,720);
      Assert(caret.Width==1&&caret.Right==1280&&caret.Bottom==720,"Focus: collapsed edge caret stays inside window");
      string simple="[[EEVEE_FIELD:模块标识]]\n__Counter__";
      Assert(CommandField.ExtractPurpose(ref simple)=="模块标识"&&CommandField.Format(FieldKind.Text,simple,"",null,true)=="__Counter__",
             "Focus: label excluded and identifier punctuation preserved");
      foreach(string sample in new[]{"[[EEVEE_FIELD:字段]]","[[EEVEE_FIELD:字段]]A\n附加文字","额外说明[[EEVEE_FIELD:字段]]B"}){
        string value=sample;bool refused=false;
        try{CommandField.ExtractPurpose(ref value);}catch(InvalidOperationException){refused=true;}
        Assert(refused,"Focus: never insert a broken marker or multiple answers");
      }
    }
    static async Task CheckVisualIntent(ModelService client){
      byte[] frame;
      using(var bmp=new System.Drawing.Bitmap(1500,900)){
        using(var painter=System.Drawing.Graphics.FromImage(bmp)){
          painter.Clear(System.Drawing.Color.White);
          painter.FillRectangle(System.Drawing.Brushes.Blue,1150,85,70,26);
        }
        frame=WindowShot.Encode(bmp);
      }
      var region="7650,950,8130,1240";
      var detail=FocusBox.Parse(region).Detail(frame);
      Assert(detail!=null&&detail.Length+frame.Length<=2*1024*1024,"Focus: derive zoom from the actual frame within the shared limit");
      using(var stream=new System.IO.MemoryStream(detail))
      using(var bmp=new System.Drawing.Bitmap(stream)){
        var blue=bmp.GetPixel((1180-780)*2,190);
        Assert(blue.B>200&&blue.R<45,"Focus: enlargement leaves selected text unobscured");
      }
      client.TestCodex=(role,input,picture,ct,update)=>{
        Assert(picture==frame&&role.Contains("76.5%")&&role.Contains("第二张")&&input.EndsWith("怎么填")&&
          !role.Contains("模块标识")&&!client.TestSearch.Accept("界面里的私有内容"),"Focus: image hints have no predefined purpose and are excluded from public queries");
        return Task.FromResult("[[EEVEE_FIELD:模块标识]]__Counter__");
      };
      var reply=await panel.TestVisual("sampleeditor.exe",frame,"怎么填",region);
      Assert(reply.Contains("模块标识 · ")&&reply.EndsWith("\t__Counter__")&&!reply.Contains("[["),"Focus: purpose is metadata only");
      client.TestCodex=(role,input,picture,ct,update)=>{
        Assert(role.Contains("系统未提供准确位置")&&!role.Contains("76.5%"),"Focus: no stale location reused");
        return Task.FromResult("我会先到。");
      };
      Assert((await panel.TestVisual("another.exe",frame,"告诉他我先到",null)).EndsWith("\t我会先到。"),"Focus: ordinary messages remain ordinary");
    }
    // Use a caller-supplied test image in an isolated profile, never capture the desktop.
    static int FocusDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          byte[] jpeg;
          using(var frame=new System.Drawing.Bitmap(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE")))
            jpeg=WindowShot.Encode(frame);
          var region=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_RECT");
          var box=FocusBox.Parse(region);
          var detail=box?.Detail(jpeg);
          Assert(detail!=null&&jpeg.Length+detail.Length<=2097152,"Images prepared within 2 MiB");
          Console.WriteLine("Full "+jpeg.Length+" detail "+detail.Length+" "+box.Hint);
          foreach(string selection in new[]{region,null}){
            var timer=Stopwatch.StartNew();
            var result=await panel.TestVisual(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_APP"),jpeg,
              Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT"),selection);
            Console.WriteLine((selection==null?"Original":"Focused")+" "+timer.ElapsedMilliseconds+"ms "+result);
            Assert(result.StartsWith("+@\t")&&!result.Contains("[[EEVEE_"),"Clean preview");
          }
          code=0;
        }catch(Exception e){Console.WriteLine(e);}
        finally{panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
