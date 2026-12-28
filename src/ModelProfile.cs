using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
namespace EeveeIme{
  internal sealed class ModelProfile{
    internal readonly string Session=Guid.NewGuid().ToString("N");
    public int Provider {get;set;}
    public string Base {get;set;}
    public string Model {get;set;}
    public string Secret {get;set;}
    public bool Auto {get;set;}
    public bool Recall {get;set;}
    public bool ShareContext {get;set;}
    // Missing preference means the new Pro default. A saved zero is an
    // explicit choice and must survive reloads and Flash/Pro handoffs.
    int? proCommandThinking;
    public int ProCommandThinking {
      get=>proCommandThinking??(Provider==1?(int)Thinking.Max:0);
      set=>proCommandThinking=value;
    }
    internal bool DeepSeekPro=>Provider==1&&Model=="deepseek-v4-pro";
    internal Thinking CommandThinking=>DeepSeekPro&&ProCommandThinking>=1&&ProCommandThinking<=(int)Thinking.Max
      ?(Thinking)ProCommandThinking:Thinking.Off;
    public bool WritingScreenshot {get;set;}
    internal bool ContextEnabled=>Codex()||Configured&&ShareContext;
    internal bool SupportsPictures=>Configured;
    // Provider IDs are persisted. ID 3 is retired and must never select a cloud service.
    public const int CodexId=4;
    public static readonly int[] Providers={0,1,2,CodexId};
    public static readonly string[] Titles={"OpenAI","DeepSeek","兼容 API","Codex · ChatGPT"};
    static readonly string[] Hosts={"https://api.openai.com/v1","https://api.deepseek.com","http://127.0.0.1:11434/v1",""};
    static readonly string[] Models={"gpt-4.1-mini","deepseek-flash","",CodexText.Model};
    public bool SystemAuto {get;set;}
    public int Index()=>Array.IndexOf(Providers,Provider);
    public static ModelProfile Preset(int id){
      int i=Array.IndexOf(Providers,id);
      if(i<0)throw new ArgumentOutOfRangeException(nameof(id));
      return new ModelProfile {Provider=id,Base=Hosts[i],Model=Models[i],Secret="",Auto=id==CodexId,Recall=id==CodexId,SystemAuto=id==CodexId};
    }
    public string Name()=>Codex()?"Codex":Titles[Index()];
    public bool Codex()=>Provider==CodexId;
    // Do not mutate the saved text model or copy credentials to another provider.
    internal ModelProfile DeepSeekVisionStage(bool vision){
      if(Provider!=1)throw new ArgumentException("请先连接 DeepSeek");
      Validate();
      var stage=Preset(1);
      stage.Model=vision?"deepseek-flash":"deepseek-v4-pro";
      stage.Secret=Secret;
      stage.ShareContext=!vision&&ShareContext;
      if(!vision)stage.ProCommandThinking=ProCommandThinking;
      return stage;
    }
    public bool Configured=>Codex()||!string.IsNullOrWhiteSpace(Model)&&(Provider==2||Provider>=0&&Provider<=1&&!string.IsNullOrWhiteSpace(Secret));
    public string Endpoint(){
      if(Codex())return null;
      Uri u;
      if(!Uri.TryCreate(Base,UriKind.Absolute,out u)||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||(!u.IsLoopback&&u.Scheme!="https")||(u.Scheme!="https"&&u.Scheme!="http"))
        throw new ArgumentException("请输入 HTTPS 接口地址。本机服务可用 http://127.0.0.1。");
      if(Provider<2&&!string.Equals(Base.TrimEnd('/'),Hosts[Provider],StringComparison.OrdinalIgnoreCase))throw new ArgumentException("地址与所选服务不匹配。");
      string value=u.AbsoluteUri.TrimEnd('/');
      return value.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase)?value:value+"/chat/completions";
    }
    public void Validate(){
      if(Index()<0||string.IsNullOrWhiteSpace(Model)||Model.Length>128||Model.Any(char.IsControl))throw new ArgumentException("请填写正确的模型名称。");
      if(Codex()&&(Model!=CodexText.Model||!string.IsNullOrEmpty(Secret)||!string.IsNullOrEmpty(Base)))throw new ArgumentException("Codex 使用 ChatGPT 登录，无需配置 API。");
      Endpoint();
      if(Provider<=1&&string.IsNullOrWhiteSpace(Secret))throw new ArgumentException("请在模型设置中填写 API 密钥。");
      if(Secret!=null&&Secret.Any(char.IsWhiteSpace))throw new ArgumentException("密钥不能含空白字符。");
    }
    public static string SettingsPath(string folder){return Path.Combine(folder,"ai-v2.json");}
    public static ModelProfile Load(string folder){
      string f=SettingsPath(folder);
      if(!File.Exists(f))return Preset(0);
      var conf=new JavaScriptSerializer().Deserialize<ModelProfile>(File.ReadAllText(f));
      if(conf==null||conf.Index()<0)return Preset(0);
      if(!string.IsNullOrEmpty(conf.Secret))conf.Secret=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(conf.Secret),null,DataProtectionScope.CurrentUser));
      conf.Validate();return conf;
    }
    public void Save(string folder){
      Validate();
      var c=(ModelProfile)MemberwiseClone();
      if(!string.IsNullOrEmpty(Secret))c.Secret=Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Secret),null,DataProtectionScope.CurrentUser));
      Directory.CreateDirectory(folder);
      string p=SettingsPath(folder);
      File.WriteAllText(p+".tmp",new JavaScriptSerializer().Serialize(c),new UTF8Encoding(false));
      if(File.Exists(p))File.Replace(p+".tmp",p,null);else File.Move(p+".tmp",p);
    }
  }
}
