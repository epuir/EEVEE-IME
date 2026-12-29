#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal static class ExternalProfilesChecks {
    const string Name="Test board",Endpoint="https://tasks.example.invalid/mcp",Secret="fake-token-only-for-local-tests";
    static void Check(bool ok,string message){
      if(!ok)throw new Exception("External profiles: "+message);
    }
    static void Reject(Action change,string root){
      try{change();}
      catch(InvalidOperationException e){
        Check(e.InnerException==null&&!new[]{Name,Endpoint,Secret,root}.Any(e.Message.Contains),"private error details");
        return;
      }
      throw new Exception("External profiles: unexpected success");
    }
    static void CheckAi(ExternalProfiles db,string folder,string file){
      var codex=ModelProfile.Preset(ModelProfile.CodexId);
      var api=ModelProfile.Preset(2);
      api.Base="https://models.example.invalid/first";api.Model="demo";api.Secret="fake-model-credential";
      string codexKey=ExternalProfiles.Recipient(codex);
      Check(codexKey!=""&&ExternalProfiles.Recipient(null)==""&&ExternalProfiles.Recipient(ModelProfile.Preset(0))==""&&
        ExternalProfiles.Recipient(api)=="","unconfigured or unapproved services cannot receive task data");
      api.ShareContext=true;
      string apiKey=ExternalProfiles.Recipient(api);
      api.Base+="/";
      Check(apiKey!=""&&apiKey!=codexKey&&ExternalProfiles.Recipient(api)==apiKey,"canonical endpoints retain their scope");
      var otherScope=api.Copy();otherScope.ConnectionId=Guid.NewGuid().ToString("N");
      Check(ExternalProfiles.Recipient(otherScope)!=apiKey,"new account cannot use previous grants");
      otherScope=api.Copy();otherScope.Model="otherScope";
      Check(ExternalProfiles.Recipient(otherScope)!=apiKey,"new submodel cannot use previous grants");
      var profile=db.Save(new ExternalProfile{Name=Name,Endpoint=Endpoint,Secret=Secret,ListTool="requirement_list",
        AutoLists=new[]{"requirement_list","defect_list","iteration_list"},AiRecipient=codexKey});
      var next=db.Save(new ExternalProfile{Name="Another board",Endpoint=Endpoint,Secret=Secret,ListTool="defect_list",
        AutoLists=new[]{"defect_list"}});
      Check(profile.AiRecipient==""&&db.ForAi(codex)==null,"ordinary settings cannot create grants");
      // Simulate an encrypted pre-grant catalog, including automatic list discovery.
      var scope=Encoding.UTF8.GetBytes("EEVEE.ExternalProfiles.v1");
      string Read()=>Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(file),scope,DataProtectionScope.CurrentUser));
      string old=Read().Replace(",\"AiRecipient\":\"\"","");
      Check(!old.Contains("AiRecipient"),"legacy fixture");
      File.WriteAllBytes(file,ProtectedData.Protect(Encoding.UTF8.GetBytes(old),scope,DataProtectionScope.CurrentUser));
      Check(db.All().All(p=>p.AiRecipient=="")&&db.ForAi(codex)==null,"no inherited grants after upgrade");
      profile=db.SetAi(profile,codex,true);
      Reject(()=>db.SetAi(next,codex,true),folder);
      Check(new ExternalProfiles(folder).ForAi(codex)?.Id==profile.Id&&db.ForAi(api)==null,"one connection per model service");
      next=db.SetAi(next,api,true);
      Check(db.ForAi(api)?.Id==next.Id&&!Read().Contains(api.Secret)&&!Read().Contains(api.Base),"model credentials stay out of profiles");
      api.Base="https://models.example.invalid/second";
      Check(db.ForAi(api)==null,"different compatible endpoint does not inherit access");
      api.Base="https://models.example.invalid/first";api.ShareContext=false;
      Check(db.ForAi(api)==null,"global context switch gates existing access");
      Reject(()=>db.SetAi(profile,api,true),folder);
      api.ShareContext=true;
      next=db.SetAi(next,api,false);
      var stale=profile.Copy();
      profile=db.SetAi(profile,api,true);
      Check(db.ForAi(codex)==null&&db.ForAi(api)?.Id==profile.Id,"explicit reassignment replaces the previous grant");
      Reject(()=>db.SetAi(stale,codex,true),folder);
      profile.Name="Renamed";
      profile=db.Save(profile);
      Check(profile.AiRecipient==apiKey,"renaming alone keeps the source");
      foreach(Action<ExternalProfile> edit in new Action<ExternalProfile>[]{
        p=>p.Endpoint+="/other",p=>p.Secret+="2",p=>p.DetailTool="requirement_get",p=>p.UserArgs="{}",
        p=>p.AutoLists=new[]{"requirement_list"},p=>p.ManualTools=true}){
        var before=db.ForAi(api);
        var changed=before.Copy();
        edit(changed);
        Check(db.Save(changed).AiRecipient==""&&db.ForAi(api)==null,"source changes clear access");
        Reject(()=>db.SetAi(before,api,true),folder);
        profile=db.SetAi(db.Save(before),api,true);
      }
      profile=db.SetAi(profile,api,false);
      foreach(string unsupported in new[]{"iteration_list","list_requirements","search_defects","list_tasks"}){
        profile.AutoLists=new[]{unsupported};
        profile=db.Save(profile);
        Reject(()=>db.SetAi(profile,codex,true),folder);
      }
      profile.AutoLists=new[]{"requirement_list"};profile.ManualTools=true;
      profile=db.Save(profile);
      Reject(()=>db.SetAi(profile,codex,true),folder);
      next=db.SetAi(next,codex,true);
      db.Remove(next.Id);db.Remove(profile.Id);
      Check(db.ForAi(codex)==null&&db.ForAi(api)==null,"removal clears grants");
    }
    internal static void Run(string root){
      var folder=Path.Combine(root,"external-profiles-"+Guid.NewGuid().ToString("N"));
      var dir=Path.Combine(folder,"connections");
      var file=Path.Combine(dir,"profiles.dat");
      var db=new ExternalProfiles(folder);
      Check(db.All().Count==0&&!Directory.Exists(dir),"never create on read");
      var source=new ExternalProfile{Name="  "+Name+"  ",Endpoint=Endpoint,Secret=Secret,UserTool="read_identity",
        ListTool="list_cases",DetailTool="get_case",UserArgs="{}",ListArgs="{\"group\":\"示例\"}",
        DetailArgs="{\"number\":3}",Mapping="{\"title\":\"private_field\"}"};
      var created=db.Save(source);
      Check(Guid.TryParseExact(created.Id,"N",out _)&&source.Id==""&&created.Name==Name,"new ID and trimmed name");
      var raw=File.ReadAllBytes(file);
      var decoded=Encoding.UTF8.GetString(ProtectedData.Unprotect(raw,
        Encoding.UTF8.GetBytes("EEVEE.ExternalProfiles.v1"),DataProtectionScope.CurrentUser));
      var strings=new[]{Name,Endpoint,Secret,"private_field",created.ListTool};
      Check(strings.All(decoded.Contains)&&!strings.Any(Encoding.UTF8.GetString(raw).Contains)&&
        Directory.GetFiles(dir).Single()==file,"only one encrypted file");
      created.Secret="changed";
      var other=new ExternalProfiles(folder);
      var copy=other.All().Single();
      Check(copy.Secret==Secret&&copy.Endpoint==Endpoint&&copy.Mapping==source.Mapping&&copy.UserTool==source.UserTool&&
        copy.DetailTool==source.DetailTool&&copy.UserArgs==source.UserArgs&&copy.DetailArgs==source.DetailArgs&&
        copy.ListArgs==source.ListArgs,"round trip and detached result");
      copy.Name="Uncommitted";
      Check(other.All().Single().Name==Name,"detached list");
      source.Name=Name.ToUpperInvariant();
      Reject(()=>db.Save(source),folder);
      source.Name=new string('x',65);
      Reject(()=>db.Save(source),folder);
      source.Name="Second";
      source.Mapping=new string('x',32769);
      Reject(()=>db.Save(source),folder);
      source.Mapping="{}";
      copy.Id="../invalid";
      Reject(()=>other.Save(copy),folder);
      Reject(()=>db.Remove(copy.Id),folder);
      copy.Id=Guid.NewGuid().ToString("N");
      Reject(()=>other.Save(copy),folder);
      Check(File.ReadAllBytes(file).SequenceEqual(raw),"invalid edits cannot overwrite settings");
      var second=db.Save(source);
      other.Save(created);
      Check(db.All().Select(p=>p.Secret).SequenceEqual(new[]{"changed",Secret}),"edit one across instances");
      raw=File.ReadAllBytes(file);
      using(var held=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){
        Reject(()=>db.Remove(second.Id),folder);
      }
      Check(File.ReadAllBytes(file).SequenceEqual(raw)&&Directory.GetFiles(dir).Single()==file,"failed replace preserves file");
      other.Remove(created.Id);
      Check(db.All().Single().Id==second.Id,"remove only requested connection");
      other.Remove(second.Id);
      Check(db.All().Count==0,"remove last connection");
      CheckAi(db,folder,file);
      var damaged=new byte[]{1,2,3,4};
      File.WriteAllBytes(file,damaged);
      Reject(()=>db.All(),folder);
      Reject(()=>db.Save(source),folder);
      Reject(()=>db.Remove(second.Id),folder);
      Check(File.ReadAllBytes(file).SequenceEqual(damaged),"preserve unreadable settings");
      Console.WriteLine("OK External profiles: encrypted local storage, isolated edits, rollback and corruption handling");
    }
  }
}
#endif
