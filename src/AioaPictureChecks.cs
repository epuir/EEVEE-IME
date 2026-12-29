#if CHECK
using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckAioaPictures(){
      var writer=ModelProfile.Preset(ModelProfile.AioaId);
      writer.Secret=AioaMock.Secret;writer.AioaModelId="model-demo-B";writer.AioaExpertId=AioaMock.Expert;
      writer.AioaShowSummary=true;writer.AioaConnectorIds=new[]{"td",AioaMock.Team};
      var api=new AioaMock{chosen=true,expected=writer.AioaConnectorIds};
      string wire=Writing.ApiEnvelope+"AIOA\t"+writer.Session+"\t"+Writing.ApiShotHeader+"图\t\ts\t\td\t1\t2";
      var stale=wire;
      var other=ModelProfile.Preset(ModelProfile.AioaId);other.Secret=writer.Secret;
      Assert(Writing.UnwrapProvider(ref wire,writer,out bool tagged)&&tagged&&Writing.ScopedCommand(wire)&&
        !Writing.UnwrapProvider(ref stale,other,out _)&&Writing.ShotRecipient(writer,false,true)&&
        !Writing.ShotRecipient(writer,true)&&!Writing.ShotRecipient(writer,false)&&writer.SupportsPictureCompletion,
        "AIOA native images require the exact configured session and API shot route");
      var spelling=AioaChoiceProfile();
      byte[] preview=SnapshotTestJpeg(21);
      var typing=new AioaChoiceEndpoint{forced="你好",Frame=preview};
      using(var selected=new ModelService(typing)){
        selected.TestCodex=(rule,text,image,token,callback)=>throw new Exception("Wrong spelling recipient");
        bool blocked=false;
        try{await selected.VisionExpand(VisionMode.Selected,spelling,preview,"nh","",false,null,()=>false,CancellationToken.None);}
        catch(InvalidOperationException){blocked=true;}
        Assert(blocked&&typing.calls==0,"A stale screenshot confirmation never sends");
        var rows=await selected.VisionExpand(VisionMode.Selected,spelling,preview,"nh","",false,null,()=>true,CancellationToken.None);
        Assert(typing.valid&&typing.calls==1&&rows.FirstOrDefault()=="你好"&&!spelling.WritingScreenshot,
          "AIOA uses a confirmed one-shot spelling image without enabling automatic screenshots");
        typing.Frame=null;
        rows=await selected.Expand(spelling,"nh","",Array.Empty<string>(),false,CancellationToken.None,inline:true);
        Assert(typing.valid&&typing.calls==2&&rows.FirstOrDefault()=="你好"&&!typing.body.Contains("input_image"),
          "AIOA text spelling uses the same recipient without a previous screenshot");
      }
      using(var client=new ModelService(api))
      using(var book=new TaskBook(Path.Combine(folder,"aioa-pictures"),writer)){
        client.TestCodex=(rule,text,image,token,callback)=>throw new Exception("Wrong provider");
        await panel.WithWritingModel(writer,client,book,async ()=>{
          const string question="图里是什么";
          Discussion Card()=>new Discussion{InteractiveApi=true};
          var frame=SnapshotTestJpeg(15);
          var crop=SnapshotTestJpeg(190);
          bool focused=true;
          int captures=0;
          var shot=WindowShot.ForTest("code.exe",()=>focused,()=>{captures++;return frame;});
          Assert((await panel.TestCard(Card(),question,shot:shot)).EndsWith(AioaMock.Answer)&&api.valid&&api.calls==1&&captures==0,
            "AIOA disabled screenshot cannot be forced by a request");
          var pixels=new byte[1200*900*4];new Random(19).NextBytes(pixels);
          var photo=AttachedPicture.FromBitmap(BitmapSource.Create(1200,900,96,96,PixelFormats.Bgr32,null,pixels,4800));
          var manual=Card();manual.Pictures=new[]{photo};api.images=new[]{photo.Jpeg};
          var result=await panel.TestCard(manual,question);
          Assert(result.EndsWith(AioaMock.Answer)&&manual.Summary==AioaMock.Summary&&api.valid&&api.calls==2&&api.input.Contains(question)&&api.input.Contains(CommandField.Planner),
            "AIOA manual images use the selected model, streaming and summary without granting business access");
          writer.WritingScreenshot=true;
          api.images=new[]{frame};
          shot.TestAfterPixels=()=>focused=false;
          var chat=Card();chat.Force=true;
          result=await panel.TestCard(chat,question,shot:shot);
          Assert(result==Discussion.Opened&&chat.Image&&chat.Answer==AioaMock.Answer&&api.calls==3&&api.valid&&captures==1&&!focused,
            "AIOA takes one window frame and finishes in the background after focus moves");
          focused=true;
          shot.TestAfterPixels=()=>writer.WritingScreenshot=false;
          api.images=null;
          Assert((await panel.TestCard(Card(),question,shot:shot)).EndsWith(AioaMock.Answer)&&api.valid&&api.calls==4&&captures==2,
            "AIOA permission revoked during capture drops pixels, still sends the text");
          writer.WritingScreenshot=true;
          shot.TestAfterPixels=null;
          const string dinner="想吃饭了",food="https://food.example.org/menu",recipes="https://cook.example.org/list";
          int searches=0;
          client.TestAddressIndex=(q,token)=>{
            searches++;
            return Task.FromResult("<rss><channel><item><title>点餐</title><link>"+food+"</link></item>"+
              "<item><title>菜谱</title><link>"+recipes+"</link></item></channel></rss>");
          };
          api.navigation=true;
          var bar=Card();bar.CanChoose=bar.CanDescribe=true;
          result=await panel.TestAddress(dinner,shot,bar);
          Assert(bar.Options?.Select(x=>x.Value).SequenceEqual(new[]{food,recipes})==true&&bar.ChoosingLink&&
            api.input.Contains(dinner)&&searches==1&&api.calls==6&&api.valid&&captures==2,
            "AIOA address uses public results only, no screenshot and no model substitution: "+result);
          api.navigation=false;
          Assert((await panel.TestCard(manual,question,FieldKind.Protected,shot)).StartsWith("!\t")&&
            (await panel.TestCard(manual,question,FieldKind.Address,shot)).StartsWith("!\t")&&api.calls==6&&captures==2,
            "AIOA no attachment in address and protected fields");
          var changed=WindowShot.ForTest("code.exe",()=>focused,()=>{focused=false;return frame;});
          Assert((await panel.TestCard(Card(),question,shot:changed)).StartsWith("!\t")&&api.calls==6,
            "AIOA refuses changed window before capture completes");
          var blank=WindowShot.ForTest("code.exe",()=>true,()=>null);
          Assert((await panel.TestCard(Card(),dinner,shot:blank)).EndsWith(AioaMock.Answer)&&api.valid&&api.input.Contains(dinner)&&api.input.Contains(CommandField.Planner)&&api.calls==7,
            "AIOA unavailable screenshot uses the selected text model once");
          focused=true;shot.TestCaptureBlocked=true;
          Assert((await panel.TestCard(Card(),dinner,shot:shot)).EndsWith(AioaMock.Answer)&&api.calls==8&&captures==2&&api.valid,
            "AIOA OS display affinity does not block text");
          api.images=new[]{photo.Jpeg};
          Assert((await panel.TestCard(manual,dinner,shot:blank)).EndsWith(AioaMock.Answer)&&api.valid&&api.calls==9,
            "AIOA keeps explicitly attached photos after capture failure");
          int sent=api.calls;
          var photos=Enumerable.Repeat(photo,AttachedPicture.MaxCount).ToArray();
          var ct=CancellationToken.None;
          api.images=new[]{frame,crop}.Concat(photos.Select(p=>p.Jpeg)).ToArray();
          writer.AioaStreaming=false;api.nonstream=true;
          result=await client.AioaQuery(writer,question,ct,()=>true,preview:frame,detail:crop,pictures:photos);
          Assert(api.valid&&api.calls==sent+1&&result=="完整回答"&&photo.Jpeg.Length*photos.Length>1572864,
            "AIOA large nonstream request preserves window, focus and four manual images in order");
          api.images=new[]{photo.Jpeg};api.code=HttpStatusCode.BadRequest;
          bool rejected=false;
          try{await client.AioaQuery(writer,question,ct,pictures:manual.Pictures);}
          catch(InvalidOperationException e){rejected=e.Message.Contains("400")&&e.Message.Contains("识图")&&!e.Message.Contains("private-error");}
          Assert(rejected&&api.calls==sent+2&&api.valid,"AIOA rejected image gives a safe error without a text or provider fallback");
          int checks=0;
          try{await client.AioaQuery(writer,question,ct,()=>++checks<3,pictures:manual.Pictures);}
          catch(InvalidOperationException){}
          Assert(checks==3&&api.calls==sent+2,"AIOA recipient rechecked after image encoding and before POST");
          api.code=HttpStatusCode.OK;api.nonstream=false;writer.AioaStreaming=true;
          string header=Writing.ApiEnvelope+"AIOA\t"+writer.Session+"\ti~P\ti~k\t";
          string field=question+"\t\ts\t\td\t0\t0";
          panel.TestPipeOrigin=WindowShot.ForTest("code.exe",()=>true,()=>frame);
          try{
            api.images=new[]{frame};
            var reply=await panel.CheckPipe(header+"iA4+\t"+field+"\t1,2,3,4");
            Assert(api.valid&&api.calls==sent+3&&reply.StartsWith("+@\t")&&reply.EndsWith(AioaMock.Answer),
              "AIOA positioned screenshot through Windows broker "+reply);
            writer.WritingScreenshot=false;
            string id=Guid.NewGuid().ToString("N");
            var bytes=new byte[40*30*4];new Random(3).NextBytes(bytes);
            api.images=new[]{AttachedPicture.FromBitmap(BitmapSource.Create(40,30,96,96,PixelFormats.Bgr32,null,bytes,160)).Jpeg};
            using(var map=MemoryMappedFile.CreateNew(@"Local\EEVEE.Draft."+System.Diagnostics.Process.GetCurrentProcess().Id+"."+id,8+bytes.Length))
            using(var pixelData=map.CreateViewAccessor()){
              pixelData.Write(0,40);pixelData.Write(4,30);pixelData.WriteArray(8,bytes,0,bytes.Length);
              reply=await panel.CheckPipe(header+"i3\t"+field+"\t@pics:"+id);
            }
            Assert(api.valid&&api.calls==sent+4&&reply.StartsWith("+@\t")&&reply.EndsWith(AioaMock.Answer),
              "AIOA manual attachment through native shared memory with screenshot off "+reply);
            writer.WritingScreenshot=true;api.images=null;
            int attempts=0;
            panel.TestPipeOrigin=WindowShot.ForTest("msedge.exe",()=>true,()=>{attempts++;return frame;});
            api.navigation=true;
            reply=await panel.CheckPipe(header+"iA4+\t"+dinner+"\t\ts\t\tu\t0\t0\t1,2,3,4");
            Assert(api.valid&&api.calls==sent+6&&attempts==0&&searches==2&&api.input.Contains(dinner)&&reply.Contains(food)&&reply.Contains(recipes),
              "AIOA broker skips an obsolete capture request after address detection: "+reply);
          }finally{panel.TestPipeOrigin=null;}
        });
      }
    }
  }
}
#endif
