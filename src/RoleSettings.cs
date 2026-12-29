using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal enum ModelRole { Vision, Review, Team }
  internal static partial class ProviderSettings {
    static string Selected(ModelProfile p,ModelRole role)=>role==ModelRole.Vision?p.VisionRoute:role==ModelRole.Review?p.ReviewRoute:p.TeamRoute;
    static string Variant(ModelProfile p,ModelRole role)=>role==ModelRole.Vision?p.VisionModel:role==ModelRole.Review?p.ReviewModel:p.TeamModel;
    internal static void SetRole(ModelProfile p,ModelRole role,string route,string variant){
      if(role==ModelRole.Vision){p.VisionRoute=route;p.VisionModel=variant;}
      if(role==ModelRole.Review){p.ReviewRoute=route;p.ReviewModel=variant;}
      if(role==ModelRole.Team){p.TeamRoute=route;p.TeamModel=variant;}
    }
    // A role references a saved connection. The optional submodel is never an endpoint or a secret.
    static ModelProfile Source(ModelProfile primary,int id,string slot=null){
      var adapter=ModelProviders.Get(id);
      if(primary.SettingsRoot==null||adapter==null)return null;
      bool failed=false;
      var source=id==primary.Provider&&slot==primary.Slot?primary.Copy():Saved(primary.SettingsRoot,id,slot,out failed);
      if(failed)return null;
      if(source==null&&slot==null&&adapter.Installed&&ModelProfile.Preset(id).Has(ModelFeatures.DesktopAccount))source=ModelProfile.Preset(id);
      if(source==null||!source.Configured||!adapter.Installed)return null;
      source.SettingsRoot=primary.SettingsRoot;
      return source;
    }
    static ModelProfile Partner(ModelProfile source,ModelRole role,string variant){
      if(source==null)return null;
      var helper=source.Copy();
      var adapter=helper.Adapter;
      if(!string.IsNullOrEmpty(variant)){
        if(!adapter.SelectableModel||!ModelEntry.ValidId(variant)||ModelEntry.Private(variant,source.Secret))
          throw new InvalidOperationException("请填写正确的协作模型 ID。");
        if(adapter.ModelId(helper)!=variant){
          helper.SelectVariant(variant);
        }
      }
      if(string.IsNullOrWhiteSpace(adapter.ModelId(helper)))return null;
      if(role==ModelRole.Vision&&!helper.Has(ModelFeatures.DirectPictures)){
        if(!string.IsNullOrEmpty(variant))return null;
        var reader=adapter.DefaultReader(helper);
        if(reader==null||reader.Provider!=helper.Provider||reader.Endpoint()!=helper.Endpoint()||reader.Secret!=helper.Secret||
          !reader.Has(ModelFeatures.DirectPictures))return null;
        reader.ConnectionId=helper.ConnectionId;
        reader.SettingsRoot=source.SettingsRoot;
        helper=reader;
      }
      helper.ShareContext=helper.WritingScreenshot=helper.SystemAuto=helper.Auto=helper.Recall=false;
      helper.CaptureConsent=false;
      helper.ReviewImageDrafts=false;
      foreach(ModelRole kind in Enum.GetValues(typeof(ModelRole)))SetRole(helper,kind,null,null);
      adapter.ClearExtras(helper);
      helper.Validate();
      return helper;
    }
    static string Grant(ModelProfile p,ModelProfile source,ModelProfile helper,ModelRole role,string variant){
      if(role==ModelRole.Vision&&string.IsNullOrEmpty(variant))return Route(p,helper);
      using(var sha=SHA256.Create()){
        string mapped=string.Join("\n","v2",role.ToString(),Identity(p),Identity(source),Identity(helper),variant??"");
        if(role==ModelRole.Review&&p.ReviewImageDrafts)mapped+="\nimage-draft";
        return "v2/"+source.Provider.ToString(CultureInfo.InvariantCulture)+"/"+Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(mapped)));
      }
    }
    internal static IEnumerable<VisionChoice> Choices(ModelProfile primary,ModelRole role=ModelRole.Vision,string variant=null){
      foreach(int id in ModelProfile.Providers)foreach(var slot in Slots(primary.SettingsRoot,id)){
        var source=Source(primary,id,slot);
        if(source==null)continue;
        var helper=Partner(source,role,variant);
        if(helper==null&&!source.Adapter.SelectableModel)continue;
        yield return new VisionChoice{Id=id,Slot=slot,Models=source.CatalogEntries,
          Route=helper==null?null:Grant(primary,source,helper,role,variant),
          Title=(helper==null?source.Name()+" · 指定其他模型":Title(helper))+(slot==null&&string.IsNullOrWhiteSpace(source.ConnectionName)?"":" · "+Alias(source)),
          Destination=source.Endpoint()??source.Name()+" 登录账号",ReaderIdentity=Identity(source)};
      }
    }
    internal static string Authorize(ModelProfile primary,VisionChoice choice,ModelRole role=ModelRole.Vision,string variant=null){
      Identify(primary);
      var source=Source(primary,choice.Id,choice.Slot);
      bool self=choice.Id==primary.Provider&&choice.Slot==primary.Slot;
      if(source==null||choice.ReaderIdentity!=Identity(source)||(self&&
         Saved(primary.SettingsRoot,source.Provider,source.Slot) is ModelProfile previous&&(previous.Secret??"")!=(source.Secret??"")))
        throw new InvalidOperationException("辅助模型配置已变化，请先保存主模型，再重新授权。");
      if(self)source=primary.Copy();
      var helper=Partner(source,role,variant);
      if(helper==null)throw new InvalidOperationException("请指定可以承担所选角色的具体模型 ID。");
      return Grant(primary,source,helper,role,variant);
    }
    internal static ModelProfile ResolveVision(ModelProfile primary)=>Resolve(primary,ModelRole.Vision);
    internal static ModelProfile Resolve(ModelProfile primary,ModelRole role){
      var route=Selected(primary,role);
      if(string.IsNullOrEmpty(route)||route=="self")return null;
      var variant=Variant(primary,role);
      foreach(int id in ModelProfile.Providers){
        string segment="/"+id.ToString(CultureInfo.InvariantCulture)+"/";
        if(!route.StartsWith("v1"+segment,StringComparison.Ordinal)&&!route.StartsWith("v2"+segment,StringComparison.Ordinal))continue;
        foreach(var slot in Slots(primary.SettingsRoot,id)){
          var source=Source(primary,id,slot);
          var helper=Partner(source,role,variant);
          if(helper!=null&&Grant(primary,source,helper,role,variant)==route)return helper;
        }
        break;
      }
      throw new InvalidOperationException((role==ModelRole.Vision?"辅助识图":"协作")+"的模型、账户或接口已变更，请在「AI 能力」重新选择并授权。");
    }
  }
}
