#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static void ProviderSettingsTests(){
      var root=Path.Combine(folder,"provider-settings");
      var flags=new Dictionary<string,int>();
      var installed=CodexText.Installed;
      try{
        CodexText.Installed=false;
        PanelApp.InitializeDefaults(Path.Combine(root,"no-desktop"),n=>null,(n,v)=>flags[n]=v);
        Assert(flags["UseCodex"]==0&&flags["CodexWritingShot"]==0,"Providers: initial setup without Codex keeps AI and capture opt-in");
      }finally{CodexText.Installed=installed;}
      var open=ModelProfile.Preset(0);
      open.Secret="private-settings-openai-fixture";
      open.WritingScreenshot=open.ShareContext=open.SystemAuto=true;
      open.Save(root);
      var legacy=File.ReadAllBytes(ModelProfile.SettingsPath(root));
      var aioa=ModelProfile.Preset(ModelProfile.AioaId);
      aioa.Secret="private-settings-aioa-fixture";
      aioa.AioaModelId="vision-fixture";aioa.AioaConnectorIds=new[]{"ga"};aioa.AioaExpertId="expert_fixture";
      aioa.ShareContext=aioa.Auto=aioa.SystemAuto=aioa.Recall=true;
      ProviderSettings.Save(root,aioa);
      var stored=ProviderSettings.Load(root,aioa.Provider);
      Assert(stored.ContextEnabled&&stored.Auto&&stored.SystemAuto&&stored.Recall&&stored.SupportsPictureCompletion&&
        legacy.SequenceEqual(File.ReadAllBytes(ModelProfile.SettingsPath(root))),
        "Providers: AIOA remembers its own opt-ins and does not touch the legacy active API");
      var deep=ProviderSettings.Load(root,1);
      Assert(!deep.Configured&&!deep.ShareContext&&!deep.WritingScreenshot&&!deep.SystemAuto,
        "Providers: new service starts without prior credentials or grants");
      deep.Model="deepseek-v4-pro";deep.Secret="private-settings-deep-fixture";deep.VisionRoute="self";
      ProviderSettings.Save(root,deep);
      open=ProviderSettings.Load(root,open.Provider);
      Assert(open.Secret=="private-settings-openai-fixture"&&open.ShareContext&&open.SystemAuto&&open.WritingScreenshot&&
        ModelProfile.Load(root).Secret==deep.Secret,"Providers: pre-upgrade API restored after saving a different service");
      var choices=ProviderSettings.Choices(open).ToArray();
      var visual=choices.Single(x=>x.Id==deep.Provider);
      open.VisionRoute=visual.Route;
      ProviderSettings.Save(root,open);
      open=ProviderSettings.Load(root,open.Provider);
      var reader=ProviderSettings.ResolveVision(open);
      Assert(reader.Provider==deep.Provider&&reader.Model=="deepseek-flash"&&reader.Secret==deep.Secret&&
        !reader.ContextEnabled&&!reader.UsesReader&&open.Model=="gpt-4.1-mini"&&ProviderSettings.VisionLabel(open).Contains("deepseek-flash"),
        "Providers: selected helper uses its own Flash credentials without changing the primary");
      open.VisionRoute=choices.Single(x=>x.Id==aioa.Provider).Route;
      reader=ProviderSettings.ResolveVision(open);
      Assert(reader.Aioa&&reader.AioaModelId==aioa.AioaModelId&&reader.AioaSelection.Length==0&&reader.AioaExpertId==null&&
        !reader.ContextEnabled&&!reader.Recall&&!reader.Auto,"Providers: helper excludes connectors, experts and context");
      bool Refuses(){
        try{ProviderSettings.ResolveVision(open);return false;}catch(InvalidOperationException){return true;}
      }
      aioa.AioaModelId="other-model";ProviderSettings.Save(root,aioa);
      Assert(Refuses()&&ProviderSettings.VisionLabel(open)=="辅助模型未就绪","Providers: changing helper model invalidates consent");
      open.VisionRoute=visual.Route;deep.Secret="replacement-fixture-key";ProviderSettings.Save(root,deep);
      Assert(Refuses(),"Providers: changing helper account invalidates consent");
      var custom=ModelProfile.Preset(2);
      custom.Base="http://127.0.0.1:17123/v1";custom.Model="fixture";
      ProviderSettings.Save(root,custom);
      open.VisionRoute=ProviderSettings.Choices(open).Single(x=>x.Id==2).Route;
      custom.Base="http://127.0.0.1:18123/v1";ProviderSettings.Save(root,custom);
      Assert(Refuses(),"Providers: helper endpoint changes require a new grant");
      open.VisionRoute="self";
      Assert(ProviderSettings.ResolveVision(open)==null&&Directory.GetFiles(root,"ai-v2.json",SearchOption.AllDirectories)
        .All(f=>!File.ReadAllText(f).Contains("private-settings-")),"Providers: direct mode and encrypted API profiles");

      // Exercise the actual settings controls with an isolated local folder.
      var view=new PanelApp(root,false);
      try{
        void Press(string name)=>view.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Press("NavAI");
        var picker=view.Get<ComboBox>("VisionRoute");
        var consent=view.Get<CheckBox>("VisionConsent");
        picker.SelectedItem=picker.Items.Cast<ProviderSettings.VisionChoice>().Single(c=>c.Id==1);
        Press("SaveModel");
        Assert(consent.IsChecked==false&&view.Get<TextBlock>("ProfileStatus").Text.Contains("授权")&&
          ProviderSettings.Load(root,2).VisionRoute==null,"Providers: explicit grant required before saving a helper");
        consent.IsChecked=true;Press("SaveModel");Press("NavAI");
        Assert(consent.IsChecked==true&&ProviderSettings.ResolveVision(ProviderSettings.Load(root,2)).Model=="deepseek-flash",
          "Providers: image collaboration and consent survive reopening settings");
        var authorized=ProviderSettings.Load(root,2);
        var same=authorized.ConnectionId;
        authorized.Secret="new-primary-key";
        ProviderSettings.Save(root,authorized);
        open=authorized;
        Assert(open.ConnectionId!=same&&Refuses(),"Providers: a new primary account cannot reuse the former image grant");
        view.Get<TextBox>("ApiBase").Text="http://127.0.0.1:12345/v1";
        Assert(consent.IsChecked==false&&picker.SelectedIndex==0,"Providers: changing primary destination clears image collaboration");
      }finally{view.Window.Close();}
      var prior=PanelApp.TestOptions;
      try{
        PanelApp.TestOptions=(name,fallback)=>name=="ModelProviderId"?3:fallback;
        var missing=new PanelApp(root,false);
        try{
          missing.Get<Button>("NavAI").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(missing.Get<ComboBox>("Provider").SelectedIndex==-1&&missing.Get<PasswordBox>("ApiKey").Password==""&&
            !missing.Get<Button>("SaveModel").IsEnabled,"Providers: missing adapter never selects the previous configured account");
        }finally{missing.Window.Close();}
      }finally{PanelApp.TestOptions=prior;}
      ProviderRecoveryTests(Path.Combine(root,"recovery"));
    }
    static void ProviderRecoveryTests(string root){
      var oldOptions=PanelApp.TestOptions;
      var oldInstall=CodexText.Installed;
      try{
        CodexText.Installed=true;
        foreach(int id in ModelProfile.Providers){
          string home=Path.Combine(root,"service-"+id);
          var saved=ModelProfile.Preset(id);
          if(!saved.Codex())saved.Secret="mock-account-fixture";
          if(saved.Aioa)saved.AioaModelId="mock-selected";
          if(saved.Model=="")saved.Model="mock-selected";
          saved.SystemAuto=saved.Auto=saved.WritingScreenshot=saved.ShareContext=saved.Recall=true;
          saved.CaptureConsent=true;
          ProviderSettings.Save(home,saved);
          var file=ModelProfile.SettingsPath(saved.Adapter.LegacyFolder==null?
            Path.Combine(home,"ai-providers",id.ToString(System.Globalization.CultureInfo.InvariantCulture)):
            Path.Combine(home,saved.Adapter.LegacyFolder));
          Assert(ProviderSettings.Active(home,id,null)?.Configured==true,"Recovery: saved connection available "+id);
          using(var hold=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.None))
            Assert(ProviderSettings.Active(home,id,null)==null,"Recovery: unreadable default does not use a preset or compatibility copy "+id);
          Assert(ProviderSettings.Active(home,id,null)?.Configured==true,"Recovery: original profile returns when readable "+id);
          var writer=ModelProfile.Preset(id==2?0:2);
          writer.SettingsRoot=home;writer.Model="writer-fixture";writer.Secret="writer-credential";
          var role=ProviderSettings.Choices(writer,ModelRole.Team).Single(c=>c.Id==id);
          writer.TeamRoute=role.Route;
          Assert(ProviderSettings.Resolve(writer,ModelRole.Team)?.Provider==id,"Recovery: saved collaboration grant works "+id);
          SettingsFiles.Retry(()=>File.WriteAllText(file,"{broken"));
          var blank=ProviderSettings.Load(home,id,null,out bool repair);
          Assert(ProviderSettings.Active(home,id,null)==null&&!ProviderSettings.Initial(home).Configured&&repair&&
            !blank.Configured&&blank.Model==""&&blank.Secret==""&&blank.CaptureConsent==false&&!blank.ShareContext&&
            !blank.WritingScreenshot&&!blank.SystemAuto&&!blank.Auto&&!blank.Recall&&!string.IsNullOrEmpty(blank.ConnectionId),
            "Recovery: damaged defaults start disabled without credentials, history or grants "+id);
          bool rejected=false;
          try{ProviderSettings.Resolve(writer,ModelRole.Team);}catch(InvalidOperationException){rejected=true;}
          Assert(rejected&&Enum.GetValues(typeof(ModelRole)).Cast<ModelRole>().All(kind=>
            !ProviderSettings.Choices(writer,kind).Any(c=>c.Id==id)),"Recovery: invalid account cannot reappear as a collaboration target "+id);
        }

        string desktop=Path.Combine(root,"service-"+ModelProfile.CodexId);
        PanelApp.TestOptions=(name,fallback)=>name=="ModelProviderId"?ModelProfile.CodexId:name=="ModelProtocol"?2:
          name=="UseCodex"||name=="CodexWritingShot"||name=="CodexRecall"||name=="CodexPanelAuto"||name=="CodexSystemAuto"?1:fallback;
        void Press(PanelApp view,string name)=>view.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for(int attempt=0;attempt<2;attempt++){
          var view=new PanelApp(desktop,false);
          try{
            Press(view,"NavAI");
            var picker=view.Get<ComboBox>("Provider");
            Assert(!view.ExternalModel.Configured&&!view.ExternalModel.ContextEnabled&&picker.SelectedIndex==-1,
              "Recovery: desktop stays inactive across startup "+attempt);
            if(attempt==0)continue;
            var preset=ModelProfile.Preset(ModelProfile.CodexId);
            picker.SelectedIndex=preset.Index();
            var box=view.Get<TextBox>("ModelId");
            Assert(box.Text==""&&view.Get<CheckBox>("ModelContext").IsChecked==false&&
              view.Get<CheckBox>("ModelWritingShot").IsChecked==false&&view.Get<CheckBox>("ImeAuto").IsChecked==false&&
              view.Get<CheckBox>("Remember").IsChecked==false&&view.Get<CheckBox>("Automatic").IsChecked==false,
              "Recovery: manually choosing desktop does not import legacy permission bits");
            Press(view,"SaveModel");
            Assert(!view.ExternalModel.Configured,"Recovery: saving an empty selection cannot activate a built-in model");
            box.Text=preset.Model;Press(view,"SaveModel");
            Assert(view.ExternalModel.Configured&&view.ExternalModel.Model==preset.Model&&
              !string.IsNullOrEmpty(view.ExternalModel.ConnectionId)&&!view.ExternalModel.ContextEnabled&&
              ModelScope.Workspace(desktop,view.ExternalModel)!=desktop,"Recovery: explicit re-selection starts a new desktop workspace");
          }finally{view.Window.Close();}
        }
        var recovered=new PanelApp(desktop,false);
        try{
          var p=recovered.ExternalModel;
          Assert(p.Codex()&&p.Configured&&!p.ContextEnabled&&!p.SystemAuto&&!p.Recall&&!p.Auto&&!p.WritingScreenshot,
            "Recovery: stale desktop flags do not come back on restart");
        }finally{recovered.Window.Close();}
        string first=Path.Combine(root,"first-desktop");
        var initial=ProviderSettings.Load(first,ModelProfile.CodexId,null,out bool needsRepair);
        Assert(!needsRepair&&initial.Configured&&ProviderSettings.Active(first,ModelProfile.CodexId,null)?.Configured==true,
          "Recovery: legacy desktop without a per-service file remains available");

        string Hash(string value){
          using(var sha=System.Security.Cryptography.SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(value)),0,16).Replace("-","");
        }
        var api=ModelProfile.Preset(2);api.Model="local-text";
        var stem="2-"+Hash(api.Endpoint());
        string legacy=Path.Combine(root,"old-api");
        string data=Path.Combine(legacy,"providers",stem);
        Directory.CreateDirectory(data);api.Save(legacy);
        var migrated=ProviderSettings.Active(legacy,2,null);
        ModelScope.Select(migrated);
        Assert(ModelScope.Workspace(legacy,migrated)==data,"Recovery: an original API connection can claim its pre-upgrade library");
        string other=Path.Combine(root,"fresh-api");
        string unrelated=Path.Combine(other,"providers",stem);
        Directory.CreateDirectory(unrelated);
        ProviderSettings.Save(other,api);ModelScope.Select(api);
        Assert(!string.IsNullOrEmpty(api.ConnectionId)&&ModelScope.Workspace(other,api)!=unrelated,
          "Recovery: a fresh connection at the same endpoint cannot claim unowned legacy data");
        var claims=Directory.CreateDirectory(Path.Combine(other,"providers","claims"));
        File.WriteAllText(Path.Combine(claims.FullName,stem+".scope"),Hash(ModelScope.Identity(api)));
        Assert(ModelScope.Workspace(other,api)==unrelated,"Recovery: honor an existing 2.99.20 ownership marker");
      }finally{PanelApp.TestOptions=oldOptions;CodexText.Installed=oldInstall;}
    }
  }
}
#endif
