using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
namespace EeveeIme{
  internal sealed class ModelProfile{
    internal string SettingsRoot;
    internal bool NewAccount;
    public string ConnectionId {get;set;}
    public string Slot {get;set;}
    public string ConnectionName {get;set;}
    public string[] EffortLevels {get;set;}
    public string SuggestedEffort {get;set;}
    public string EffortSelection {get;set;}
    public string TypingSelection {get;set;}
    public bool ManualEffort {get;set;}
    public bool ManualModel {get;set;}
    [ScriptIgnore] public ModelEntry[] CatalogEntries {get;set;}
    public string DirectoryCache {get;set;}
    // An omitted model ID is a distinct selection, never an ID to send or
    // offer as a collaboration target. Keep it separate from discovered IDs.
    internal ModelEntry StoredDefault;
    internal ModelEntry ServiceDefault=>Adapter.DefaultChoice==null?null:
      Adapter.ModelId(this)==null?ModelEntry.Selection(this):StoredDefault;
    internal void SelectVariant(string id){
      if(Adapter.ModelId(this)==id)return;
      StoredDefault=ServiceDefault;
      Adapter.UseModel(this,id);
      var entry=id==null?StoredDefault:CatalogEntries?.FirstOrDefault(e=>e.Id==id);
      ReportedPictures=entry?.Pictures;PictureInput=entry?.OverridePictures;
      EffortLevels=entry?.OverrideEfforts??entry?.EffortLevels;SuggestedEffort=entry?.SuggestedEffort;
      ManualEffort=entry?.OverrideEfforts!=null;
      EffortSelection=entry?.EffortSelection;TypingSelection=entry?.TypingSelection;
      proCommandThinking=entry?.LegacyThinking;TypingThinking=entry?.LegacyTyping;DefaultEffort=entry?.LegacyLevel;
    }
    public string VisionRoute {get;set;}
    internal bool ExplicitReader=>!string.IsNullOrEmpty(VisionRoute)&&VisionRoute!="self";
    internal ModelProvider Adapter=>ModelProviders.Get(Provider)??throw new InvalidOperationException("所选模型服务未安装，请重新选择。");
    internal bool Has(ModelFeatures capability)=>(ModelProviders.Get(Provider)?.Features(this)&capability)==capability;
    internal bool HasCommandPicker=>SupportsEffortPicker||Has(ModelFeatures.TextThinking);
    internal bool SupportsEffortPicker=>EffortLevels?.Length!=0&&Has(ModelFeatures.EffortPicker);
    internal bool ShowSummary=>ModelProviders.Get(Provider)?.ShowSummary(this)==true;
    internal static bool ProviderAvailable(int id)=>ModelProviders.Get(id)!=null;
    internal readonly string Session=Guid.NewGuid().ToString("N");
    public int Provider {get;set;}
    public string Base {get;set;}
    public string Model {get;set;}
    public string Secret {get;set;}
    public bool Auto {get;set;}
    public bool Recall {get;set;}
    bool? shareContext;
    public bool ShareContext {get=>shareContext??(ModelProviders.Get(Provider)?.DefaultContext==true);set=>shareContext=value;}
    public int? TypingThinking {get;set;}
    public int? DefaultEffort {get;set;}
    public bool? CaptureConsent {get;set;}
    public bool? PictureInput {get;set;}
    public bool? ReportedPictures {get;set;}
    public bool ReviewImageDrafts {get;set;}
    public string ReviewRoute {get;set;}
    public string TeamRoute {get;set;}
    public string VisionModel {get;set;}
    public string ReviewModel {get;set;}
    public string TeamModel {get;set;}
    // Missing preference means the new Pro default. A saved zero is an
    // explicit choice and must survive reloads and Flash/Pro handoffs.
    int? proCommandThinking;
    public int ProCommandThinking {
      get=>proCommandThinking??(Has(ModelFeatures.TextThinking)?(int)Thinking.Max:0);
      set=>proCommandThinking=value;
    }
    internal bool DeepSeekPro=>Has(ModelFeatures.TextThinking);
    internal Thinking CommandThinking=>!Has(ModelFeatures.TextThinking)||SupportsEffortPicker?Thinking.Off:
      ReasoningPolicy.Dynamic(this)?(Thinking)ReasoningPolicy.DefaultCode(this):ProCommandThinking>=1&&ProCommandThinking<=(int)Thinking.Max
      ?(Thinking)ProCommandThinking:Thinking.Off;
    public bool WritingScreenshot {get;set;}
    internal bool ContextEnabled=>Configured&&ShareContext;
    internal bool SupportsPictures=>Configured&&(Has(ModelFeatures.DirectPictures)||ExplicitReader||UsesDefaultReader);
    internal bool PrivatePictures=>Configured&&(Has(ModelFeatures.DirectPictures)||VisionRoute!="self"&&Adapter.DefaultReader(this)!=null);
    internal bool SupportsPictureCompletion=>SupportsPictures;
    // Provider IDs are persisted. ID 3 is retired and must never select a cloud service.
    public const int CodexId=4;
    public const int AioaId=5;
    internal const string AioaUrl="https://api-aioa.tuyoo.com/v1/responses";
    internal bool Aioa=>Provider==AioaId;
    // Only an explicit selection enables business tools. An empty list is
    // intentional and must never fall back to account defaults.
    public string AioaModelId {get;set;}
    public string AioaExpertId {get;set;}
    public string[] AioaConnectorIds {get;set;}
    public bool AioaStreaming {get;set;}=true;
    public bool AioaShowSummary {get;set;}
    internal string[] AioaSelection=>AioaConnectorIds??Array.Empty<string>();
    internal string DisplayModel=>ModelProviders.Get(Provider)?.DisplayModel(this)??"未选择模型";
    public static readonly int[] Providers=ModelProviders.All.Select(s=>s.Id).ToArray();
    public static readonly string[] Titles=ModelProviders.All.Select(s=>s.Title).ToArray();
    internal bool UsesApiScreenshot=>!Has(ModelFeatures.DesktopAccount)&&!Has(ModelFeatures.VisionPicker);
    internal bool UsesDefaultReader=>Configured&&!Has(ModelFeatures.DirectPictures)&&string.IsNullOrEmpty(VisionRoute)&&Adapter.DefaultReader(this)!=null;
    internal string ReaderTitle=>ExplicitReader?ProviderSettings.VisionLabel(this):
      Configured&&!Has(ModelFeatures.DirectPictures)&&string.IsNullOrEmpty(VisionRoute)&&Adapter.DefaultReader(this) is ModelProfile reader?
        Adapter.ReaderName+"（"+reader.DisplayModel+"）":null;
    internal bool UsesReader=>ExplicitReader||!Has(ModelFeatures.DirectPictures);
    internal ModelProfile Copy()=>(ModelProfile)MemberwiseClone();
    internal ModelProfile DirectOnly(){
      var copy=(ModelProfile)MemberwiseClone();
      copy.VisionRoute="self";
      return copy;
    }
    bool RequiresKey=>!Has(ModelFeatures.DesktopAccount)&&!Has(ModelFeatures.CustomUrl);
    public bool SystemAuto {get;set;}
    public int Index()=>Array.IndexOf(Providers,Provider);
    public static ModelProfile Unconfigured(){
      var first=ModelProviders.All.FirstOrDefault(p=>!p.SeparateSettings);
      return first==null?new ModelProfile{Provider=-1,Model="",Base="",Secret=""}:Preset(first.Id);
    }
    public static ModelProfile Preset(int id){
      var provider=ModelProviders.Get(id)??throw new ArgumentOutOfRangeException(nameof(id));
      return new ModelProfile {Provider=id,Base=provider.Host,Model=provider.DefaultModel,Secret="",Auto=false,Recall=false,SystemAuto=false};
    }
    public string Name()=>ModelProviders.Get(Provider)?.Label??"未选择模型";
    public bool Codex()=>Has(ModelFeatures.DesktopAccount);
    internal ModelProfile DeepSeekVisionStage(bool vision)=>Adapter.VisionStage(this,vision);
    public bool Configured=>Index()>=0&&!string.IsNullOrWhiteSpace(Model)&&(!RequiresKey||!string.IsNullOrWhiteSpace(Secret));
    public string Endpoint()=>Index()<0?null:Adapter.Endpoint(this);
    internal string ChatEndpoint(ModelProvider provider){
      Uri u;
      if(!Uri.TryCreate(Base,UriKind.Absolute,out u)||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||(!u.IsLoopback&&u.Scheme!="https")||(u.Scheme!="https"&&u.Scheme!="http"))
        throw new ArgumentException("请输入 HTTPS 接口地址。本机服务可用 http://127.0.0.1。");
      if(!Has(ModelFeatures.CustomUrl)&&(Index()<0||!string.Equals(Base.TrimEnd('/'),provider.Host,StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("地址与所选服务不匹配。");
      string value=u.AbsoluteUri.TrimEnd('/');
      return value.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase)?value:value+"/chat/completions";
    }
    public void Validate(){
      ReasoningPolicy.Validate(this);
      if(!ProviderSettings.ValidSlot(Slot)||ConnectionName!=null&&(ConnectionName.Length>48||ConnectionName.Any(char.IsControl)))throw new ArgumentException("连接名称或编号无效。");
      if(Index()<0||string.IsNullOrWhiteSpace(Model)||Model.Length>128||Model.Any(char.IsControl))throw new ArgumentException("请填写正确的模型名称。");
      Endpoint();
      if(RequiresKey&&string.IsNullOrWhiteSpace(Secret))throw new ArgumentException("请在模型设置中填写 API 密钥。");
      Adapter.Validate(this);
      if(Secret!=null&&Secret.Any(char.IsWhiteSpace))throw new ArgumentException("密钥不能含空白字符。");
    }
    public static string SettingsPath(string folder){return Path.Combine(folder,"ai-v2.json");}
    internal static string AioaFolder(string folder)=>Path.Combine(folder,"aioa");
    internal static ModelProfile LoadAioa(string folder){
      try{
        var p=Load(AioaFolder(folder));
        if(p.Aioa){p.SettingsRoot=folder;return p;}
      }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||ex is CryptographicException||
        ex is ArgumentException||ex is FormatException||ex is InvalidOperationException){}
      return Preset(AioaId);
    }
    public static ModelProfile Load(string folder){
      string f=SettingsPath(folder);
      if(!File.Exists(f))return Unconfigured();
      var conf=new JavaScriptSerializer{MaxJsonLength=16777216}.Deserialize<ModelProfile>(File.ReadAllText(f));
      if(conf==null||conf.Index()<0)return Unconfigured();
      if(!string.IsNullOrEmpty(conf.Secret))conf.Secret=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(conf.Secret),null,DataProtectionScope.CurrentUser));
      if(!string.IsNullOrEmpty(conf.DirectoryCache)){
        try{
          var data=ProtectedData.Unprotect(Convert.FromBase64String(conf.DirectoryCache),null,DataProtectionScope.CurrentUser);
          var cache=new JavaScriptSerializer{MaxJsonLength=8388608}.Deserialize<ModelEntry[]>(Encoding.UTF8.GetString(data));
          conf.CatalogEntries=cache?.Where(row=>row?.Id!=null).ToArray();
          if(conf.Adapter.DefaultChoice!=null)
            conf.StoredDefault=cache?.FirstOrDefault(row=>row!=null&&row.Id==null);
        }catch(Exception e)when(e is ArgumentException||e is InvalidOperationException||e is CryptographicException||e is FormatException){
          conf.CatalogEntries=null;
        }
        conf.DirectoryCache=null;
      }
      conf.SettingsRoot=folder;conf.Validate();return conf;
    }
    public void Save(string folder){
      Validate();
      var c=(ModelProfile)MemberwiseClone();
      if(!string.IsNullOrEmpty(Secret))c.Secret=Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Secret),null,DataProtectionScope.CurrentUser));
      Directory.CreateDirectory(folder);
      string p=SettingsPath(folder);
      var cache=CatalogEntries??Array.Empty<ModelEntry>();
      var savedDefault=ServiceDefault;
      if(savedDefault!=null)cache=cache.Concat(new[]{savedDefault}).ToArray();
      c.DirectoryCache=null;
      if(cache.Length>0){
        var data=Encoding.UTF8.GetBytes(new JavaScriptSerializer{MaxJsonLength=8388608}.Serialize(cache));
        c.DirectoryCache=Convert.ToBase64String(ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser));
      }
      var temporary=p+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        File.WriteAllText(temporary,new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(c),new UTF8Encoding(false));
        SettingsFiles.Publish(temporary,p);
      }finally{try{SettingsFiles.Retry(()=>File.Delete(temporary));}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
  }
}
