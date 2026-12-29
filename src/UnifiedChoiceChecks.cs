#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static ModelProfile AioaChoiceProfile(){
      var writer=ModelProfile.Preset(ModelProfile.AioaId);
      writer.Secret=AioaMock.Secret;writer.AioaModelId="model-demo-B";writer.AioaExpertId=AioaMock.Expert;
      writer.AioaConnectorIds=new[]{"ga",AioaMock.Team};writer.AioaShowSummary=true;
      return writer;
    }
    // Keep AioaMock's strict checks for the URL, credentials, selected model,
    // expert, connectors and image bytes. Only change the answer it returns.
    sealed class AioaChoiceEndpoint:DelegatingHandler {
      internal AioaChoiceEndpoint():base(new AioaMock{chosen=true,expected=new[]{"ga",AioaMock.Team}}){}
      AioaMock api=>(AioaMock)InnerHandler;
      internal string body,forced,firstPrompt;
      internal int calls=>api.calls;
      internal bool valid=>api.valid;
      internal byte[] Frame {set=>api.images=value==null?null:new[]{value};}
      internal bool HasRules(string question)=>valid&&api.input.Contains(question)&&
        api.input.Contains(CommandChoice.DirectValues)&&api.input.Contains(CommandChoice.InfoRules);
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        body=await req.Content.ReadAsStringAsync();
        var response=await base.SendAsync(req,ct);
        if(!api.input.Contains(ChoiceRefill.Instructions))firstPrompt=api.input;
        string delta=new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=forced});
        response.Content.Dispose();
        response.Content=new StringContent("data: "+delta+"\n\n"+
          "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n",
          Encoding.UTF8,"text/event-stream");
        return response;
      }
    }
    const string PlumRequest="把当前颜色改成梅花色，给我几种配色";
    static readonly string[] PlumValues={"F5B7C78B","D94F708B","C832468B","FFF5F08B","DCA0AE8B"};
    static bool PlumPacket(string reply){
      var rows=reply.Split('\t');
      return rows.Length==3+3*PlumValues.Length&&rows[0]=="~#"&&
        PlumValues.Select((value,i)=>rows[4+i*3]==value).All(ok=>ok)&&rows[6]=="胭脂梅"&&rows[8]=="古典、有韵味";
    }
    static async Task CheckUnifiedChoices(){
      Discussion Card()=>new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,InteractiveApi=true};
      var writer=AioaChoiceProfile();
      var endpoint=new AioaChoiceEndpoint{forced=PlumColourTable};
      using(var client=new ModelService(endpoint))
      using(var book=new TaskBook(Path.Combine(folder,"unified-choices"),writer)){
        client.TestCodex=(rules,text,image,ct,stream)=>throw new Exception("Unexpected Codex call");
        await panel.WithWritingModel(writer,client,book,async ()=>{
          writer.WritingScreenshot=true;
          var frame=SnapshotTestJpeg(89);
          endpoint.Frame=frame;
          int captures=0;
          var shot=WindowShot.ForTest("CocosCreator.exe",()=>true,()=>{captures++;return frame;});
          var card=Card();
          var result=await panel.TestCard(card,PlumRequest,shot:shot);
          Assert(endpoint.calls==1&&captures==1&&endpoint.HasRules(PlumRequest)&&PlumPacket(result)&&!card.Open&&
            card.Options?.Select(x=>x.Value).SequenceEqual(PlumValues)==true&&
            card.Options[1].Label=="胭脂梅"&&card.Options[1].Intro=="古典、有韵味",
            "Unified choices: AIOA image, field rules and five RGBA values with separate captions");
          string header=Writing.ApiEnvelope+"AIOA\t"+writer.Session+"\ti~P\ti~k\t";
          var prior=panel.TestPipeOrigin;
          try{
            panel.TestPipeOrigin=shot;
            var reply=await panel.CheckPipe(header+"iA4+\t"+PlumRequest+"\t\ts\t\td\t0\t0\t1,2,3,4");
            Assert(endpoint.calls==2&&captures==2&&endpoint.HasRules(PlumRequest)&&PlumPacket(reply),
              "Unified choices: native AIOA card keeps the exact five 8-digit insertion values");
          }finally{panel.TestPipeOrigin=prior;}
          writer.WritingScreenshot=false;
          endpoint.Frame=null;
          const string width="给几个宽度";
          endpoint.forced=CommandChoice.Tag+"\n12"+CommandChoice.InfoTag+"窄边框\n不应写入\n12\n24"+CommandChoice.InfoTag+"宽边框";
          var number=Card();
          result=await panel.TestCard(number,width,FieldKind.Number);
          Assert(endpoint.calls==4&&endpoint.firstPrompt.Contains(width)&&endpoint.firstPrompt.Contains(CommandChoice.DirectValues)&&
            endpoint.body.Contains("复核当前候选")&&!endpoint.body.Contains("CocosCreator.exe")&&result.StartsWith("~#\t")&&
            number.Options?.Select(x=>x.Value).SequenceEqual(new[]{"12","24"})==true&&number.Options[1].Intro=="宽边框",
            "Unified choices: AIOA text input preserves tagged options, filters duplicates and invalid numeric values");
          endpoint.forced=CommandChoice.Tag+"\n无法填写\n仍然无效";
          var invalid=Card();
          Assert((await panel.TestCard(invalid,width,FieldKind.Number)).StartsWith("!\t")&&invalid.Options==null,
            "Unified choices: no insertable AIOA option if every value is invalid");
          endpoint.forced=AioaMock.Answer;
          var plain=Card();
          result=await panel.TestCard(plain,AioaMock.Question);
          Assert(endpoint.HasRules(AioaMock.Question)&&plain.Options==null&&!plain.Open&&result.EndsWith(AioaMock.Answer),
            "Unified choices: one GA answer stays intact instead of being split into options");
        });
      }
    }
  }
}
#endif
