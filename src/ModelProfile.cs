using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
namespace EeveeIme{
  internal sealed class ModelProfile{
    public int Provider {get;set;}
    public string Base {get;set;}
    public string Model {get;set;}
    public string Secret {get;set;}
    public bool Auto {get;set;}
    public bool Recall {get;set;}
    public static string[] Titles={"OpenAI","DeepSeek","兼容 API","本机千问","Codex · ChatGPT"};
    public static string[] Hosts={"https://api.openai.com/v1","https://api.deepseek.com","http://127.0.0.1:11434/v1","",""};
    public static string[] Models={"gpt-4.1-mini","deepseek-flash","qwen3:8b",ModelService.LocalName,CodexText.Model};
    public static ModelProfile Preset(int i){
      return new ModelProfile {Provider=i,Base=Hosts[i],Model=Models[i],Secret="",Auto=i==3||i==4,Recall=i==3||i==4};
    }
    public string Name(){return Codex()?"Codex":Provider==3?ModelService.LocalName:Titles[Provider];}
    public bool Codex(){return Provider==4;}
    public bool Extended(){return Local()||Codex();}
    public bool Local(){return Provider==3;}
    public string Endpoint(){
      if(Extended())return null;
      Uri u;
      if(!Uri.TryCreate(Base,UriKind.Absolute,out u)||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||(!u.IsLoopback&&u.Scheme!="https")||(u.Scheme!="https"&&u.Scheme!="http"))
        throw new ArgumentException("请输入 HTTPS 接口地址。本机服务可用 http://127.0.0.1。");
      if(Provider<2&&!string.Equals(Base.TrimEnd('/'),Hosts[Provider],StringComparison.OrdinalIgnoreCase))throw new ArgumentException("地址与所选服务不匹配。");
      string value=u.AbsoluteUri.TrimEnd('/');
      return value.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase)?value:value+"/chat/completions";
    }
    public void Validate(){
      if(Provider<0||Provider>4||string.IsNullOrWhiteSpace(Model)||Model.Length>128||Model.Any(char.IsControl))throw new ArgumentException("请填写正确的模型名称。");
      if(Codex()&&(Model!=CodexText.Model||!string.IsNullOrEmpty(Secret)||!string.IsNullOrEmpty(Base)))throw new ArgumentException("Codex 使用 ChatGPT 登录，无需配置 API。");
      Endpoint();
      if(Provider<=1&&string.IsNullOrWhiteSpace(Secret))throw new ArgumentException("请在模型设置中填写 API 密钥。");
      if(Secret!=null&&Secret.Any(char.IsWhiteSpace))throw new ArgumentException("密钥不能含空白字符。");
    }
    public static string SettingsPath(string folder){return Path.Combine(folder,"ai-v2.json");}
    public static ModelProfile Load(string folder){
      string f=SettingsPath(folder);
      if(!File.Exists(f))return Preset(ModelService.Installed?3:0);
      var conf=new JavaScriptSerializer().Deserialize<ModelProfile>(File.ReadAllText(f));
      if(conf.Local()&&!ModelService.Installed)return Preset(0);
      if(conf.Local())conf.Model=ModelService.LocalName;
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
