using System;
using System.Collections.Generic;
using System.Threading.Tasks;
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.DeepSeekProvider))]
namespace EeveeIme {
  internal sealed class DeepSeekProvider:ModelProvider {
    internal DeepSeekProvider():base(1,"DeepSeek","https://api.deepseek.com","deepseek-flash"){}
    const string LegacyPro="deepseek-v4-pro";
    internal override bool LegacyTextScale(ModelProfile p)=>p.Model==LegacyPro;
    internal override string EffortZero=>"关闭思考";
    bool LegacyPair(ModelProfile p){
      if((p.Model!=DefaultModel&&p.Model!=LegacyPro)||p.PictureInput.HasValue||p.ReportedPictures.HasValue||
         p.ManualEffort||p.EffortLevels!=null)return false;
      // The old chooser promises Flash-only pixels and four fixed Pro settings.
      // A cached override on the other model is as important as the active one.
      string partner=p.Model==DefaultModel?LegacyPro:DefaultModel;
      var other=Array.Find(p.CatalogEntries??Array.Empty<ModelEntry>(),entry=>entry?.Id==partner);
      return other==null||(!other.Pictures.HasValue&&!other.OverridePictures.HasValue&&
        other.EffortLevels==null&&other.OverrideEfforts==null);
    }
    public override ModelFeatures Features(ModelProfile p){
      var features=ModelFeatures.None;
      bool images=p.PictureInput??p.ReportedPictures??(p.Model==DefaultModel);
      if(images)features|=ModelFeatures.DirectPictures;
      if(p.EffortLevels==null?LegacyTextScale(p):p.EffortLevels.Length>0)
        features|=ModelFeatures.TextThinking;
      if(LegacyPair(p))features|=ModelFeatures.VisionPicker;
      return features;
    }
    internal override ModelProfile DefaultReader(ModelProfile p){
      if(p.Model!=LegacyPro||p.PictureInput==false||p.Has(ModelFeatures.DirectPictures))return null;
      var reader=VisionStage(p,true);
      return reader.Has(ModelFeatures.DirectPictures)?reader:null;
    }
    internal override string VisionHint=>"按所选子模型的识图能力处理。旧版 Pro 可由 Flash 识图后回答，两次调用分别计费。";
    internal override string ReaderName=>"Flash";
    internal override ModelProfile VisionStage(ModelProfile p,bool vision){
      p.Validate();
      var stage=p.Copy();
      stage.SelectVariant(vision?DefaultModel:LegacyPro);
      stage.ShareContext=!vision&&p.ShareContext;
      stage.VisionRoute=null;
      stage.VisionModel=null;
      if(!vision&&stage.EffortLevels==null)stage.ProCommandThinking=p.ProCommandThinking;
      return stage;
    }
    internal override string ErrorLabel(ModelProfile p,bool images)=>p.Model==DefaultModel?(images?"Flash 识图":"DeepSeek Flash"):
      p.Model==LegacyPro?"DeepSeek Pro":"DeepSeek · "+p.Model;
    internal override void Parameters(Dictionary<string,object> body,int tokens,Thinking effort){
      base.Parameters(body,tokens,effort);
      body["thinking"]=new{type=effort!=Thinking.Off?"enabled":"disabled"};
      if(effort==Thinking.Off)return;
      body["max_tokens"]=Math.Max(tokens,effort==Thinking.Max?(tokens>=4096?32768:16384):3072);
    }
  }
}
