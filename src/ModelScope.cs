using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Globalization;
namespace EeveeIme {
  // Private context includes the opaque connection identity and the submodel.
  // The project library and query grants live at the common TaskBook root.
  // Neither account IDs nor keys belong in paths, logs or external profiles.
  internal static class ModelScope {
    static readonly object sync=new object();
    internal static string Identity(ModelProfile p)=>string.Join("\n","profile-v2",
      p.Provider.ToString(CultureInfo.InvariantCulture),p.Endpoint()??"",p.ConnectionId??"",
      p.Adapter.ModelId(p)??"",p.Adapter.WorkspaceVariant(p)??"");
    static string Digest(string value){
      using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value)),0,16).Replace("-","");
    }
    static string Legacy(string root,ModelProfile p)=>p.Adapter.LegacyDesktopRoot?root:
      Path.Combine(root,"providers",p.Provider+"-"+Digest(p.Endpoint()??"desktop"));
    static string Marker(string root,ModelProfile p)=>Path.Combine(root,"providers","claims",p.Provider+"-"+Digest(p.Endpoint()??"desktop")+".scope");
    internal static void ReserveLegacy(string root,ModelProfile p){
      // Only pre-connection profiles can claim unowned legacy files. A new
      // login at the same API address must start with separate private records.
      // Existing ownership markers are still honored by Workspace below.
      if(p==null||!p.Configured||!string.IsNullOrEmpty(p.Slot)||!string.IsNullOrEmpty(p.ConnectionId)||string.IsNullOrEmpty(root))return;
      lock(sync){
        string marker=Marker(root,p);
        if(File.Exists(marker))return;
        var old=Legacy(root,p);
        if(p.Adapter.LegacyDesktopRoot){
          if(p.Adapter.ModelId(p)!=p.Adapter.DefaultModel)return;
        }else if(!Directory.Exists(old))return;
        Directory.CreateDirectory(Path.GetDirectoryName(marker));
        // Never overwrite a claim made in another process.
        try{
          using(var output=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){
            var bytes=Encoding.ASCII.GetBytes(Digest(Identity(p)));
            output.Write(bytes,0,bytes.Length);output.Flush(true);
          }
        }catch(IOException)when(File.Exists(marker)){}
      }
    }
    internal static string Workspace(string root,ModelProfile p){
      if(p==null||p.Index()<0)return Path.Combine(root,"providers","unconfigured");
      var scope=Digest(Identity(p));
      if(p.Configured){
        if(p.Adapter.LegacyDesktopRoot&&string.IsNullOrEmpty(p.ConnectionId))ReserveLegacy(root,p);
        string marker=Marker(root,p);
        if(File.Exists(marker)&&File.ReadAllText(marker)==scope)return Legacy(root,p);
      }
      return Path.Combine(root,"providers","scope-"+scope);
    }
    internal static void Select(ModelProfile current){
      if(current?.SettingsRoot!=null&&current.Configured)ReserveLegacy(current.SettingsRoot,current);
    }
    // The desktop login belongs to the connection, not to the currently selected
    // submodel. Retain the original 2.99.20 binding name even after a model switch.
    static string AccountSlot(ModelProfile p){
      var connection=p.Copy();
      connection.Adapter.UseModel(connection,connection.Adapter.DefaultModel);
      return Identity(connection);
    }
    static bool Matches(string root,string slot,string id){
      string file=Path.Combine(root,"account-"+Digest(slot)+".bin");
      // Older clients may omit stable user/workspace IDs. Once a field has
      // been bound, an incomplete login response must not downgrade that proof.
      if(string.IsNullOrWhiteSpace(id))return !File.Exists(file);
      var key=Encoding.UTF8.GetBytes(slot);
      var value=Encoding.UTF8.GetBytes(id);
      if(!File.Exists(file)){
        Directory.CreateDirectory(root);
        var data=ProtectedData.Protect(value,key,DataProtectionScope.CurrentUser);
        try{using(var f=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None))f.Write(data,0,data.Length);}
        catch(IOException)when(File.Exists(file)){}
      }
      return ProtectedData.Unprotect(File.ReadAllBytes(file),key,DataProtectionScope.CurrentUser).SequenceEqual(value);
    }
    internal static bool BindAccount(ModelProfile p,string id,string userId=null,string workspaceId=null){
      if(string.IsNullOrEmpty(p?.SettingsRoot)||!p.Has(ModelFeatures.DesktopAccount))return false;
      if(string.IsNullOrWhiteSpace(id)){
        if(string.IsNullOrWhiteSpace(userId))return false;
        id="uid:"+userId;
      }
      lock(sync){
        try{
          string slot=AccountSlot(p);
          return Matches(p.SettingsRoot,slot,id)&&Matches(p.SettingsRoot,slot+"\nuser",userId)&&
            Matches(p.SettingsRoot,slot+"\nworkspace",workspaceId);
        }catch(Exception e)when(e is IOException||e is UnauthorizedAccessException||e is CryptographicException){return false;}
      }
    }
  }
  internal partial class PanelApp {
    void CommitModelIdentity(ModelProfile next)=>ModelScope.Select(next);
  }
}
