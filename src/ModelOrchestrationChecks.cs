#if CHECK
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
#if PROVIDER_PROBE
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.ProbeProvider))]
#endif
namespace EeveeIme {
#if PROVIDER_PROBE
  // No UI, broker, parser or HTTP code specific to this service.
  internal sealed class ProbeProvider:ModelProvider {
    internal ProbeProvider():base(91,"Probe","https://model.invalid/v1","probe-example"){}
  }
#endif
  internal static partial class Checks {
    static async Task CheckOrchestration(){
      await CheckModelDirectory();
      await CheckVisionPairs();
      await CheckOptionalReaderFailures();
      string root=Path.Combine(folder,"cooperation");
      var helper=ModelProfile.Preset(1);
      helper.Model="deepseek-v4-pro";helper.Secret="only-reader";
      ProviderSettings.Save(root,helper);
      var main=ModelProfile.Preset(0);
      main.Secret="only-primary";main.SettingsRoot=root;
      main.VisionRoute=ProviderSettings.Choices(main).Single(x=>x.Id==1).Route;
      var api=new SimulatedAPI();
      var bodies=new List<string>();var keys=new List<string>();
      var image=SnapshotTestJpeg(62);
      bool valid=true,abort=false;
      using(var service=new ModelService(api)){
        service.TestCodex=(rule,text,jpeg,token,stream)=>throw new Exception("Unexpected fallback");
        api.onBody=body=>{
          bodies.Add(body);keys.Add(api.key);
          api.forced=api.key==helper.Secret?"fixture-vision-observation":"fixture-final";
          if(abort)valid=false;
        };
        var ct=CancellationToken.None;
        Task<string> Ask()=>service.Chat(main,"private-rules","prior-dialogue, task-context",512,ct,image,
          canSend:()=>valid,visionPrompt:"current-question");
        var answer=await Ask();
        Assert(answer=="fixture-final"&&keys.SequenceEqual(new[]{"only-reader","only-primary"})&&
          bodies[0].Contains("deepseek-flash")&&bodies[0].Contains("current-question")&&bodies[0].Contains("image_url")&&
          !bodies[0].Contains("private-rules")&&!bodies[0].Contains("prior-dialogue")&&!bodies[0].Contains("task-context")&&
          bodies[1].Contains(main.Model)&&bodies[1].Contains("fixture-vision-observation")&&bodies[1].Contains("task-context")&&
          !bodies[1].Contains("image_url")&&!bodies[1].Contains("base64"),
          "Orchestration: isolated helper receives only visible image and question, final answer from primary");
        bodies.Clear();keys.Clear();
        await service.Chat(ModelService.PrivateReader(main),"contact","local-only",100,ct,image,canSend:()=>true,confirmedVision:true);
        Assert(keys.SequenceEqual(new[]{"only-primary"})&&main.ExplicitReader&&bodies[0].Contains("image_url"),
          "Orchestration: a contact header stays with primary even when a cross-service assistant was saved");
        bodies.Clear();keys.Clear();
        await service.Chat(main,"private-rules","no image",512,ct);
        Assert(keys.SequenceEqual(new[]{"only-primary"}),"Orchestration: no image never invokes an assistant");
        keys.Clear();bodies.Clear();
        abort=true;
        bool stopped=false;
        try{await Ask();}catch(InvalidOperationException){stopped=true;}
        Assert(stopped&&keys.SequenceEqual(new[]{"only-reader"}),"Orchestration: revocation between stages prevents a text request");
        valid=true;abort=false;keys.Clear();
        var desktop=ProviderSettings.Load(root,ModelProfile.CodexId);
        desktop.VisionRoute=ProviderSettings.Authorize(desktop,ProviderSettings.Choices(desktop).Single(x=>x.Id==1));
        ProviderSettings.Save(root,desktop);
        desktop=ProviderSettings.Load(root,ModelProfile.CodexId);
        string observation=null;
        service.TestCodex=(rule,text,jpeg,token,stream)=>{
          observation=jpeg==null?text:"";return Task.FromResult("desktop-answer");
        };
        valid=true;abort=false;
        answer=await service.Chat(desktop,"private-rules","current task",200,ct,image,canSend:()=>valid);
        Assert(answer=="desktop-answer"&&observation.Contains("fixture-vision-observation")&&
          keys.SequenceEqual(new[]{"only-reader"})&&ModelProfile.Load(root).Provider==1,
          "Orchestration: desktop login can opt into a reader without overwriting API credentials");
        keys.Clear();
        helper.Secret="different-account";ProviderSettings.Save(root,helper);
        stopped=false;
        try{await Ask();}catch(InvalidOperationException){stopped=true;}
        Assert(stopped&&keys.Count==0,"Orchestration: changed destination never inherits image permission");
        helper.VisionRoute="self";
        await service.Chat(helper,"role","task",200,ct,image,canSend:()=>true,automaticScreenshot:true);
        Assert(keys.SequenceEqual(new[]{"different-account"})&&!api.body.Contains("image_url")&&
          api.body.Contains("reasoning_effort")&&api.body.Contains("max"),"Orchestration: self-only text model uses own reasoning for optional screenshots");
        stopped=false;
        try{await service.Chat(helper,"role","task",200,ct,image,canSend:()=>true);}catch(InvalidOperationException){stopped=true;}
        Assert(stopped&&keys.Count==1,"Orchestration: required image cannot be silently dropped");
#if PROVIDER_PROBE
        var probe=ModelProfile.Preset(91);
        probe.Secret="mock-probe";
        using(var book=new TaskBook(root,probe)){
          await panel.WithWritingModel(probe,service,book,async ()=>{
            api.onBody=null;
            api.forced=CommandChoice.Tag+"\n112233\n334455\n556677";
            var card=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,InteractiveApi=true};
            var wire=await panel.TestCard(card,"三个蓝色值");
            Assert(probe.Name()=="Probe"&&ModelProfile.Titles.Contains("Probe")&&api.url==probe.Endpoint()&&api.key==probe.Secret&&
              api.body.Contains(probe.Model)&&CommandChoice.IsPacket(wire)&&card.Options?.Length==3&&
              card.Options[1].Value=="334455","Orchestration: newly registered provider inherits standard command and choices");
            Assert(await panel.TestChoiceResults("三个蓝色值","334455","Probe"),"Orchestration: new adapter inherits click to insert");
          });
        }
#endif
      }
    }
  }
}
#endif
