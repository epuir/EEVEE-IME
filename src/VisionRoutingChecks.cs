#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckVisionPairs(){
      var flash=ModelProfile.Preset(1);flash.Secret="pair-fixture";
      var pro=flash.Copy();pro.Model="deepseek-v4-pro";
      var shown=VisionPair.For(flash);
      var token=CancellationToken.None;
      byte[] frame=SnapshotTestJpeg(60);
      var api=new SimulatedAPI();
      using var service=new ModelService(api);
      service.TestCodex=(role,text,image,ct,stream)=>throw new Exception("Unexpected desktop call");
      Assert(shown?.ReaderId==flash.Model&&shown.WriterId==pro.Model&&shown.Matches(VisionPair.For(pro))&&
        pro.ReaderTitle.Contains(flash.Model),"Vision: preview names both actual stage IDs");
      async Task Reject(ModelProfile p,VisionMode mode){
        bool rejected=false;
        try{await service.VisionExpand(mode,p,frame,"nh","",false,null,()=>true,token,shown:shown);}
        catch(InvalidOperationException){rejected=true;}
        Assert(rejected&&api.calls==0,"Vision: reject obsolete "+mode+" before sending pixels to "+p.DisplayModel);
      }
      foreach(var primary in new[]{flash,pro}){
        var counterpart=primary==flash?pro:flash;
        foreach(var entry in new[]{
          new ModelEntry{Pictures=true},new ModelEntry{Pictures=false},
          new ModelEntry{OverridePictures=true},new ModelEntry{OverridePictures=false},
          new ModelEntry{EffortLevels=new[]{"light","boost"}},new ModelEntry{OverrideEfforts=new[]{"custom"}},
          new ModelEntry{OverrideEfforts=Array.Empty<string>()}}){
          entry.Id=counterpart.Model;
          var changed=primary.Copy();changed.CatalogEntries=new[]{entry};
          Assert(!PanelApp.OffersVisionStages(changed),"Vision: legacy chooser hidden after partner capability change "+entry.Id);
          await Reject(changed,VisionMode.Pair);
          await Reject(changed,VisionMode.Max);
        }
      }
      var swapped=flash.Copy();swapped.Secret="other-fixture";
      await Reject(swapped,VisionMode.Pair);
      swapped=flash.Copy();swapped.Slot=Guid.NewGuid().ToString("N");
      await Reject(swapped,VisionMode.ReaderOnly);
      foreach(int id in new[]{0,2,4,5}){
        var p=ModelProfile.Preset(id);
        if(!p.Codex())p.Secret="pair-fixture";
        if(id==2)p.Model="compatible";
        await Reject(p,VisionMode.Pair);
      }
      // Reopening the ordinary confirmation still permits sending to Flash
      // itself, even when a different model now accepts images.
      var current=flash.Copy();
      current.CatalogEntries=new[]{new ModelEntry{Id=pro.Model,Pictures=true}};
      api.forced="你好";
      await service.VisionExpand(VisionMode.Selected,current,frame,"nh","",false,null,()=>true,token);
      Assert(api.calls==1&&api.body.Contains(flash.Model)&&!api.body.Contains(pro.Model)&&api.body.Contains("image_url"),
        "Vision: a direct confirmation sends only to the selected image model");
    }

    static async Task CheckOptionalReaderFailures(){
      var jpeg=SnapshotTestJpeg(68);
      var photo=AttachedPicture.FromBitmap(BitmapSource.Create(20,20,96,96,PixelFormats.Bgr32,null,new byte[1600],80));
      foreach(int id in new[]{0,1,2,5,4}){
        string root=Path.Combine(folder,"reader-fault-"+id);
        var reader=ModelProfile.Preset(id);
        if(!reader.Codex())reader.Secret="fixture-reader";
        if(id==2)reader.Model="compatible-eye";
        if(id==5)reader.AioaModelId="response-eye";
        ProviderSettings.Save(root,reader);
        var writer=ModelProfile.Preset(id==2?0:2);
        writer.Model="chosen-writer";writer.Secret="fixture-writer";
        writer.EffortLevels=new[]{"regular","intense"};writer.EffortSelection="intense";
        ProviderSettings.Save(root,writer);
        writer.VisionRoute=ProviderSettings.Authorize(writer,ProviderSettings.Choices(writer).Single(c=>c.Id==id));
        writer.ReviewImageDrafts=true;
        writer.ReviewRoute=ProviderSettings.Authorize(writer,
          ProviderSettings.Choices(writer,ModelRole.Review).Single(c=>c.Id==id),ModelRole.Review);
        var api=new SimulatedAPI{forced="text-answer"};
        using var service=new ModelService(api);
        int failure=503,seen=0,answered=0;
        bool allowed=true;
        Action duringRead=null;
        service.TestCodex=(rule,text,frame,ct,stream)=>{
          Assert(id==4&&frame==jpeg,"Vision: only the authorized desktop reader receives the image");
          seen++;duringRead?.Invoke();
          throw new ModelFailure("fake desktop reader timeout",timedOut:true);
        };
        api.onBody=body=>{
          if(api.key==writer.Secret){
            answered++;
            Assert(api.url==writer.Endpoint()&&body.Contains(writer.Model)&&body.Contains("intense")&&body.Contains("question")&&
              !body.Contains("image_url")&&!body.Contains("base64")&&body.Contains("没有可用的图片"),
              "Vision: preserve writer, key, effort and question, discard both frames");
            api.code=HttpStatusCode.OK;
            return;
          }
          seen++;
          Assert(api.key==reader.Secret&&api.url==reader.Endpoint()&&body.Contains(reader.DisplayModel)&&body.Contains("image_url"),
            "Vision: only the approved reader gets the automatic frame "+reader.Name());
          duringRead?.Invoke();
          if(failure==0)throw new HttpRequestException("simulated offline transport");
          api.code=(HttpStatusCode)failure;
        };
        Task<string> Ask(bool optional=true,bool attach=false,CancellationToken ct=default)=>
          service.Chat(writer,"only rules","question",128,ct,preview:jpeg,detail:jpeg,canSend:()=>allowed,
            automaticScreenshot:optional,pictures:attach?new[]{photo}:null,review:true,reviewPrompt:"question");
        async Task Stop(bool optional=true,bool attach=false,CancellationToken ct=default){
          seen=answered=0;bool denied=false;
          try{await Ask(optional,attach,ct);}
          catch(InvalidOperationException){denied=!ct.IsCancellationRequested;}
          catch(OperationCanceledException){denied=ct.IsCancellationRequested;}
          Assert(denied&&seen==1&&answered==0,"Vision: no writer after required image failure, denial, cancellation or revocation "+reader.Name());
        }
        foreach(int code in reader.Codex()?new[]{0}:new[]{408,429,500,503,599,0}){
          failure=code;seen=answered=0;
          var result=await Ask();
          Assert(seen==1&&answered==1&&result=="text-answer","Vision: one original writer after temporary helper failure "+reader.Name()+" "+code);
        }
        if(!reader.Codex())foreach(int code in new[]{401,403,404}){
          failure=code;
          await Stop();
        }
        failure=503;
        await Stop(optional:false);
        await Stop(attach:true);
        duringRead=()=>allowed=false;
        await Stop();
        allowed=true;
        using(var abort=new CancellationTokenSource()){
          duringRead=abort.Cancel;
          await Stop(ct:abort.Token);
        }
        if(!reader.Codex()){
          duringRead=()=>{reader.Secret="replaced-reader-key";ProviderSettings.Save(root,reader);};
          await Stop();
        }
      }
    }
  }
}
#endif
