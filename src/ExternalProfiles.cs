using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed class ExternalProfile {
    public string Id="",Name="",Endpoint="",Secret="";
    public string UserTool="",ListTool="",DetailTool="",UserArgs="",ListArgs="",DetailArgs="",Mapping="";
    // Only store discovered read-only list names. Argument types and detail
    // tools are resolved again from the current server before each query.
    public string[] AutoLists=Array.Empty<string>();
    public bool ManualTools;
    public string AiRecipient="";
    // In-memory only. Even revoke + regrant of an otherwise identical
    // connection invalidates pending requests and chat contact references.
    internal string Revision;
    internal ExternalProfile Copy(){
      var p=(ExternalProfile)MemberwiseClone();
      p.AutoLists=AutoLists?.ToArray();
      return p;
    }
  }

  // This store belongs to the signed-in Windows user, outside model workspaces.
  // Keep even the display names, internal URLs and field names inside DPAPI.
  internal sealed class ExternalProfiles {
    const int MaxBytes=2*1024*1024,MaxProfiles=32;
    static readonly byte[] Scope=Encoding.UTF8.GetBytes("EEVEE.ExternalProfiles.v1");
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    readonly string directory,path;

    internal ExternalProfiles(string root){
      if(string.IsNullOrWhiteSpace(root)||!Path.IsPathRooted(root))throw new InvalidOperationException("请指定本机配置目录。");
      directory=Path.Combine(root,"connections");
      path=Path.Combine(directory,"profiles.dat");
    }

    // Match the exact workspace scope, including the connection and submodel.
    // Older endpoint-only approvals cannot cross this boundary.
    internal static string Recipient(ModelProfile model){
      if(model?.Configured!=true||!model.ContextEnabled)return "";
      try{
        model.Validate();
        var key=ModelScope.Identity(model);
        using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Utf8.GetBytes(key)));
      }catch(ArgumentException){return "";}
    }
    internal static bool CanAsk(ExternalProfile p)=>p!=null&&!p.ManualTools&&p.AutoLists!=null&&
      p.AutoLists.Any(tool=>tool=="requirement_list"||tool=="defect_list");
    internal ExternalProfile ForAi(ModelProfile model){
      string recipient=Recipient(model);
      return recipient==""?null:All().Find(p=>p.AiRecipient==recipient&&CanAsk(p));
    }
    static bool SameSource(ExternalProfile a,ExternalProfile b)=>
      a.Endpoint==b.Endpoint&&a.Secret==b.Secret&&a.ManualTools==b.ManualTools&&a.AutoLists.SequenceEqual(b.AutoLists)&&
      a.UserTool==b.UserTool&&a.ListTool==b.ListTool&&a.DetailTool==b.DetailTool&&a.Mapping==b.Mapping&&
      a.UserArgs==b.UserArgs&&a.ListArgs==b.ListArgs&&a.DetailArgs==b.DetailArgs;

    // Only a user action on an already-saved connection can grant access.
    // Reject a stale view rather than attaching its consent to a new source.
    internal ExternalProfile SetAi(ExternalProfile item,ModelProfile model,bool allow){
      string recipient=Recipient(model);
      using(BeginEdit()){
        var items=All();
        var saved=items[Find(items,item?.Id)];
        if(saved.AiRecipient!=item.AiRecipient||saved.Name!=item.Name||!SameSource(saved,item))
          throw new InvalidOperationException("连接已变化，请重新打开外部连接后再试。");
        if(allow){
          if(recipient=="")throw new InvalidOperationException("请先在「AI 能力」配置模型并允许使用任务上下文。");
          if(!CanAsk(saved))throw new InvalidOperationException("请在设置中重新测试连接，并用自动识别的需求或 Bug 列表保存。");
          if(items.Any(p=>p.Id!=saved.Id&&p.AiRecipient==recipient))
            throw new InvalidOperationException("当前模型服务已获准查询其他连接，请先在原连接取消授权。");
        }
        saved.AiRecipient=allow?recipient:"";
        Write(items);
        return saved;
      }
    }

    static bool Text(string s,int length)=>s!=null&&s.Length<=length&&!s.Any(char.IsControl);
    static bool ValidId(string id)=>id?.Length==32&&Guid.TryParseExact(id,"N",out _);
    static void Validate(ExternalProfile p){
      if(p==null||!ValidId(p.Id))throw new InvalidOperationException("连接编号无效。");
      if(!Text(p.Name,64)||p.Name.Length==0||p.Name!=p.Name.Trim())
        throw new InvalidOperationException("请输入 1 至 64 个字符的连接名称。");
      if(!Text(p.Endpoint,4096)||string.IsNullOrWhiteSpace(p.Endpoint)||!Text(p.Secret,16384))
        throw new InvalidOperationException("请检查服务地址和令牌的格式或长度。");
      if(!Text(p.UserTool,256)||!Text(p.ListTool,256)||!Text(p.DetailTool,256))
        throw new InvalidOperationException("工具名称无效或超出 256 个字符。");
      if(p.AutoLists==null||p.AutoLists.Length>3||p.AutoLists.Any(t=>!Text(t,128)||t.Length==0)||
        p.AutoLists.Distinct().Count()!=p.AutoLists.Length)
        throw new InvalidOperationException("自动查询类型无效，请重新测试连接。");
      if(new[]{p.UserArgs,p.ListArgs,p.DetailArgs,p.Mapping}.Any(s=>s==null||s.Length>32768))
        throw new InvalidOperationException("每项查询参数和字段映射最多可用 32768 个字符。");
    }

    // Return a fresh list on every read. A damaged index must never act as an
    // empty one, including when it changes while a settings pane is open.
    internal List<ExternalProfile> All(){
      try{
        byte[] encrypted;
        try{
          if(Linked(directory)||Linked(path))throw new InvalidDataException();
          using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
          using(var reader=new BinaryReader(input)){
            if(input.Length<1||input.Length>MaxBytes)throw new InvalidDataException();
            encrypted=reader.ReadBytes((int)input.Length);
          }
        }catch(FileNotFoundException){return new List<ExternalProfile>();}
        catch(DirectoryNotFoundException){return new List<ExternalProfile>();}
        var raw=ProtectedData.Unprotect(encrypted,Scope,DataProtectionScope.CurrentUser);
        try{
          var items=Json().Deserialize<List<ExternalProfile>>(Utf8.GetString(raw));
          if(items==null||items.Count>MaxProfiles)throw new InvalidDataException();
          string revision;
          using(var hash=SHA256.Create())revision=Convert.ToBase64String(hash.ComputeHash(encrypted));
          var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
          var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
          var recipients=new HashSet<string>(StringComparer.Ordinal);
          foreach(var item in items){
            Validate(item);
            item.Revision=revision;
            if(!ids.Add(item.Id)||!names.Add(item.Name))throw new InvalidDataException();
            if(!string.IsNullOrEmpty(item.AiRecipient)&&CanAsk(item)){
              if(!Text(item.AiRecipient,64)||!recipients.Add(item.AiRecipient))throw new InvalidDataException();
            }else item.AiRecipient="";
          }
          return items;
        }finally{Array.Clear(raw,0,raw.Length);}
      }catch{throw new InvalidOperationException("无法读取本机外部连接配置，已保留原文件。");}
    }

    internal ExternalProfile Save(ExternalProfile item){
      if(item==null)throw new InvalidOperationException("请填写连接信息。");
      var next=item.Copy();
      next.AiRecipient="";
      bool create=string.IsNullOrEmpty(next.Id);
      if(create)next.Id=Guid.NewGuid().ToString("N");
      next.Name=next.Name?.Trim();
      Validate(next);
      using(BeginEdit()){
        var items=All();
        if(items.Any(p=>p.Id!=next.Id&&string.Equals(p.Name,next.Name,StringComparison.OrdinalIgnoreCase)))
          throw new InvalidOperationException("已有同名连接，请修改名称。");
        if(create){
          if(items.Count>=MaxProfiles)throw new InvalidOperationException("最多可保存 32 个连接。");
          items.Add(next);
        }else{
          int index=Find(items,next.Id);
          if(SameSource(items[index],next))next.AiRecipient=items[index].AiRecipient;
          items[index]=next;
        }
        Write(items);
      }
      return next;
    }
    internal void Remove(string id){
      using(BeginEdit()){
        var items=All();
        items.RemoveAt(Find(items,id));
        Write(items);
      }
    }
    static int Find(List<ExternalProfile> items,string id){
      int index=items.FindIndex(p=>p.Id==id);
      if(index<0)throw new InvalidOperationException("未找到此连接，请刷新后重试。");
      return index;
    }

    static JavaScriptSerializer Json()=>new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=6};
    static bool Linked(string file)=>(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0;
    // Serialize read-modify-replace across instances. No plaintext touches disk.
    FileStream BeginEdit(){
      try{
        Directory.CreateDirectory(directory);
        if(Linked(directory))throw new IOException();
        return new FileStream(Path.Combine(directory,"profiles.lock"),FileMode.CreateNew,FileAccess.Write,
          FileShare.None,1,FileOptions.DeleteOnClose);
      }catch{throw new InvalidOperationException("无法写入本机外部连接配置，请检查目录权限或稍后重试。");}
    }
    void Write(List<ExternalProfile> items){
      string temp=Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
      try{
        byte[] encrypted;
        var raw=Utf8.GetBytes(Json().Serialize(items));
        try{encrypted=ProtectedData.Protect(raw,Scope,DataProtectionScope.CurrentUser);}
        finally{Array.Clear(raw,0,raw.Length);}
        if(encrypted.Length>MaxBytes)throw new InvalidDataException();
        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          output.Write(encrypted,0,encrypted.Length);
          output.Flush(true);
        }
        bool replace=File.Exists(path);
        SettingsFiles.Retry(()=>{
          if(Linked(directory)||replace&&Linked(path))throw new InvalidDataException();
          if(replace)File.Replace(temp,path,null);
          else File.Move(temp,path);
        });
      }catch{throw new InvalidOperationException("保存失败，请检查本机配置目录或缩减连接配置。");}
      finally{try{SettingsFiles.Retry(()=>File.Delete(temp));}catch{}}
    }
  }
}
