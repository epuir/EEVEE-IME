using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Globalization;

namespace EeveeIme {
  // The profile file at the root remains the last normal API selection for
  // older installations. A service may never borrow another service's key.
  internal static partial class ProviderSettings {
    internal static bool ValidSlot(string slot)=>string.IsNullOrEmpty(slot)||Guid.TryParseExact(slot,"N",out _);
    static string Store(string folder,int id,string slot=null){
      if(!ValidSlot(slot))throw new ArgumentException("无效的连接。");
      var root=ModelProviders.Get(id)?.LegacyFolder is string name?Path.Combine(folder,name):
        Path.Combine(folder,"ai-providers",id.ToString(CultureInfo.InvariantCulture));
      return string.IsNullOrEmpty(slot)?root:Path.Combine(root,"connections",slot);
    }
    internal static IEnumerable<string> Slots(string folder,int id){
      yield return null;
      if(string.IsNullOrEmpty(folder))yield break;
      string path=Path.Combine(Store(folder,id),"connections");
      if(!Directory.Exists(path))yield break;
      foreach(var sub in Directory.GetDirectories(path).OrderBy(x=>x,StringComparer.Ordinal)){
        string slot=Path.GetFileName(sub);
        if(ValidSlot(slot)&&File.Exists(ModelProfile.SettingsPath(sub)))yield return slot;
      }
    }
    internal static string Alias(ModelProfile p)=>!string.IsNullOrWhiteSpace(p.ConnectionName)?p.ConnectionName:
      string.IsNullOrEmpty(p.Slot)?"默认连接":"连接 "+p.Slot.Substring(0,6);

    // A legacy installation can legitimately have no per-service settings.
    // An existing but unreadable record must never receive that migration path.
    static ModelProfile Read(string folder,out bool failed){
      failed=false;
      try{
        // File.Exists also returns false for access errors. Only an explicitly
        // missing path is eligible for a preset or the old shared API file.
        File.GetAttributes(ModelProfile.SettingsPath(folder));
        var saved=ModelProfile.Load(folder);
        if(saved.Configured)return saved;
      }catch(FileNotFoundException){return null;}
       catch(DirectoryNotFoundException){return null;}
       catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||ex is CryptographicException||
        ex is ArgumentException||ex is FormatException||ex is InvalidOperationException||ex is OverflowException||
        ex is System.Security.SecurityException){}
      failed=true;
      return null;
    }

    static ModelProfile Saved(string folder,int id,string slot,out bool failed){
      var saved=Read(Store(folder,id,slot),out failed);
      if(saved!=null){
        if(saved.Provider==id&&(saved.Slot??"")== (slot??""))return saved;
        failed=true;
        return null;
      }
      if(failed||!string.IsNullOrEmpty(slot)||ModelProviders.Get(id)?.SeparateSettings!=false)return null;
      // The shared file may contain a *different* valid service.
      saved=Read(folder,out failed);
      return saved?.Provider==id&&string.IsNullOrEmpty(saved.Slot)?saved:null;
    }
    static ModelProfile Saved(string folder,int id,string slot=null)=>Saved(folder,id,slot,out _);

    internal static ModelProfile Initial(string folder){
      var legacy=Read(folder,out _);
      // If the registry is unavailable, don't revive an obsolete compatibility
      // copy when the dedicated account file is damaged.
      return (legacy==null?null:Active(folder,legacy.Provider,legacy.Slot))??ModelProfile.Unconfigured();
    }
    internal static ModelProfile Active(string folder,int id,string slot){
      if(!ModelProfile.ProviderAvailable(id)||!ValidSlot(slot))return null;
      var saved=Saved(folder,id,slot,out bool failed);
      if(failed)return null;
      if(!string.IsNullOrEmpty(slot)){
        if(saved==null||saved.Codex())return null;
      }else if(saved==null)saved=ModelProfile.Preset(id);
      saved.SettingsRoot=folder;
      return saved;
    }
    internal static ModelProfile Load(string folder,int id,string slot=null)=>Load(folder,id,slot,out _);
    internal static ModelProfile Load(string folder,int id,string slot,out bool repair){
      if(!ModelProfile.ProviderAvailable(id))throw new InvalidOperationException("此模型服务当前不可用，请重新选择。");
      var choice=Saved(folder,id,slot,out repair)??ModelProfile.Preset(id);
      if(repair){
        // An explicit reconfiguration starts with an empty model and a new
        // identity. Do not import the old login's permissions or workspace.
        choice.Model="";
        choice.ConnectionId=Guid.NewGuid().ToString("N");
        choice.ShareContext=choice.WritingScreenshot=choice.SystemAuto=choice.Auto=choice.Recall=false;
        choice.CaptureConsent=false;
      }
      choice.Slot=string.IsNullOrEmpty(slot)?null:slot;
      choice.SettingsRoot=folder;
      return choice;
    }

    static void Identify(ModelProfile p){
      if(string.IsNullOrEmpty(p.SettingsRoot))return;
      if(p.NewAccount){
        p.ConnectionId=Guid.NewGuid().ToString("N");
        p.NewAccount=false;
        return;
      }
      // No API key (or digest of one) goes in the grant. A different account
      // gets a new random identifier. Legacy grants keep their empty ID.
      var previous=Saved(p.SettingsRoot,p.Provider,p.Slot,out bool failed);
      if(p.Codex()&&!failed&&previous==null&&string.IsNullOrEmpty(p.ConnectionId))return;
      if(previous?.Configured==true&&previous.Endpoint()==p.Endpoint()&&(previous.Secret??"")== (p.Secret??"")&&
          (!p.Codex()||string.IsNullOrEmpty(p.ConnectionId)||p.ConnectionId==previous.ConnectionId))
        p.ConnectionId=previous.ConnectionId;
      else if(string.IsNullOrEmpty(p.ConnectionId)||p.ConnectionId==previous?.ConnectionId)
        p.ConnectionId=Guid.NewGuid().ToString("N");
    }
    internal static void Save(string folder,ModelProfile p){
      p.SettingsRoot=folder;
      p.Validate();
      var previous=Saved(folder,p.Provider,p.Slot);
      // Claim a pre-upgrade library only for the previously saved account, before overwriting its slot.
      if(previous?.Configured==true)ModelScope.ReserveLegacy(folder,previous);
      Identify(p);
      if(!string.IsNullOrEmpty(p.Slot)){
        p.Save(Store(folder,p.Provider,p.Slot));
        return;
      }
      if(p.Has(ModelFeatures.DesktopAccount)){
        // Save the reader preference in its own slot. Login stays with the
        // desktop application and the prior HTTP API remains selectable.
        p.Save(Store(folder,p.Provider));
        return;
      }
      if(!p.Adapter.SeparateSettings){
        // Archive the last pre-upgrade API before replacing the compatibility file.
        var old=Read(folder,out _);
        if(old?.Configured==true&&old.Provider!=p.Provider&&!old.Adapter.SeparateSettings){
          string prior=Store(folder,old.Provider);
          if(!File.Exists(ModelProfile.SettingsPath(prior)))old.Save(prior);
        }
      }
      p.Save(Store(folder,p.Provider));
      if(!p.Adapter.SeparateSettings)p.Save(folder);
    }

    internal sealed class VisionChoice {
      internal int Id;
      internal string Route,Title,Destination,ReaderIdentity,Slot;
      internal ModelEntry[] Models;
      public override string ToString()=>Title;
    }

    // Routes contain no credentials and pin both ends of an explicit grant.
    // A changed model or endpoint cannot silently inherit image permission.
    static string Identity(ModelProfile p)=>p.Provider.ToString(CultureInfo.InvariantCulture)+"\n"+p.Endpoint()+"\n"+p.DisplayModel+"\n"+p.ConnectionId;
    static string Route(ModelProfile primary,ModelProfile reader){
      using(var sha=SHA256.Create()){
        var identity=Encoding.UTF8.GetBytes(Identity(primary)+"\n"+Identity(reader));
        return "v1/"+reader.Provider.ToString(CultureInfo.InvariantCulture)+"/"+Convert.ToBase64String(sha.ComputeHash(identity));
      }
    }
    static string Title(ModelProfile reader)=>reader.Name()+" · "+reader.DisplayModel;
    internal static string VisionLabel(ModelProfile primary){
      try{
        var reader=ResolveVision(primary);
        return reader==null?null:Title(reader)+(reader.Slot==null?"":" · "+Alias(reader));
      }catch(Exception){return "辅助模型未就绪";}
    }
  }
}
