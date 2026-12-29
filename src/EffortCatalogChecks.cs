#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckEffortCatalog(){
      var levels=new[]{"minimal","low","medium","high","xhigh","custom-7"};
      var model=ModelProfile.Preset(ModelProfile.CodexId);
      model.EffortLevels=levels;
      model.EffortSelection="custom-7";
      int picked=ReasoningPolicy.DefaultCode(model);
      Assert(ReasoningPolicy.ForRole(model,"复核")==picked&&ReasoningPolicy.Wire(model,picked)=="custom-7"&&
        ReasoningPolicy.Display(model,picked)=="custom-7","Effort catalog: role honors its saved desktop level");
      var previous=ReasoningPolicy.Default;
      try{
        ReasoningPolicy.Default=picked;
        var review=ModelProfile.Preset(2);
        review.EffortLevels=new[]{"brief","detailed"};
        review.EffortSelection="brief";
        Assert(ReasoningPolicy.Default==0&&ReasoningPolicy.ForRole(review,"复核")==1&&
          ReasoningPolicy.TextWire(review,review.CommandThinking)=="brief"&&
          ReasoningPolicy.Wire(model,ReasoningPolicy.DefaultLevel(model))=="custom-7",
          "Effort catalog: shared defaults reject profile-bound indices, mixed review models resolve their own values");
      }finally{ReasoningPolicy.Default=previous;}
      string wire="i~RF\ti3\t正文";
      int? choice=null;Thinking? text=null;
      Assert(!ReasoningPolicy.UnwrapCatalog(ref wire,model,false,ref text,ref choice)&&
        ReasoningPolicy.UnwrapCatalog(ref wire,model,true,ref text,ref choice)&&wire=="i3\t正文"&&text==null&&
        ReasoningPolicy.Wire(model,choice.Value)=="xhigh","Effort catalog: model-bound native override decodes to the chosen wire value");
      model.EffortLevels=levels.Reverse().ToArray();
      Assert(ReasoningPolicy.Selected(model)==1&&ReasoningPolicy.Wire(model,ReasoningPolicy.DefaultCode(model))=="custom-7",
        "Effort catalog: directory reordering preserves the exact value");
      model.EffortLevels=Array.Empty<string>();
      Assert(!model.HasCommandPicker&&ReasoningPolicy.Wire(model,1)==null,"Effort catalog: explicit unsupported desktop model sends no effort");
      foreach(int id in new[]{0,1,2,ModelProfile.AioaId}){
        var p=ModelProfile.Preset(id);
        p.Secret="fixture-only";p.EffortLevels=levels;p.EffortSelection="custom-7";p.TypingSelection="low";
        p.Adapter.UseModel(p,"test-next-2026");
        if(id==1)Assert(!p.Has(ModelFeatures.VisionPicker)&&p.Adapter.DefaultReader(p)==null&&p.Adapter.ErrorLabel(p,false).Contains("test-next-2026"),
          "Effort catalog: unfamiliar submodel cannot silently turn into a named reader");
        int? level=null;text=null;wire="i~RH\ti3\t正文";
        Assert(!ReasoningPolicy.UnwrapCatalog(ref wire,p,true,ref text,ref level),"Effort catalog: rejects out-of-range selection for "+p.Name());
        wire="i~RF\ti3\t正文";
        Assert(ReasoningPolicy.UnwrapCatalog(ref wire,p,true,ref text,ref level)&&level==null&&
          ReasoningPolicy.TextWire(p,text.Value)=="xhigh"&&ReasoningPolicy.TextWire(p,p.CommandThinking)=="custom-7"&&
          ReasoningPolicy.TextWire(p,(Thinking)ReasoningPolicy.DefaultCode(p,true))=="low",
          "Effort catalog: temporary, saved and typing choices are independent for "+p.Name());
        var endpoint=new SimulatedAPI{forced="完成"};
        using(var client=new ModelService(endpoint)){
          await client.Chat(p,"仅文字","问候",100,CancellationToken.None,effort:text,canSend:()=>true);
          Assert(endpoint.body.Contains(p.Adapter.ModelId(p))&&endpoint.body.Contains(p.Aioa?"\"effort\":\"xhigh\"":"\"reasoning_effort\":\"xhigh\"")&&
            !endpoint.body.Contains("custom-7"),"Effort catalog: correct model and selected effort sent for "+p.Name());
          await client.Chat(p,"仅文字","继续",100,CancellationToken.None,canSend:()=>true);
          Assert(endpoint.body.Contains("\"custom-7\""),"Effort catalog: next request restores saved level for "+p.Name());
          await client.Chat(p,"仅文字","普通模式",100,CancellationToken.None,effort:Thinking.Off,canSend:()=>true);
          Assert(!endpoint.body.Contains("\"reasoning_effort\"")&&!endpoint.body.Contains("\"reasoning\""),
            "Effort catalog: default/disabled mode does not invent a protocol value for "+p.Name());
        }
      }
    }
  }
}
#endif
