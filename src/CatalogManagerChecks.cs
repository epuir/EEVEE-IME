#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal ComboBox TestVisionOverride=>imageMode;
  }
  internal static partial class Checks {
    static async Task CheckCatalogManager(){
      var mock=new DirectoryFixture{Page=n=>"{\"data\":[{\"id\":\"plain\",\"input_modalities\":[\"text\"],\"effort\":{\"supported_levels\":"+
        (n==1?"[\"light\",\"turbo\"]":"[\"turbo\",\"light\"]")+",\"default_level\":\"light\"}},{\"id\":\"eyes\",\"input_modalities\":[\"text\",\"image\"]}]}"};
      var api=new ModelService(mock){TestDirectoryEnabled=true};
      panel.TestService(api);
      Click("ModelMenu");
      panel.Get<ComboBox>("Provider").SelectedIndex=ModelProfile.Preset(2).Index();
      var key=panel.Get<PasswordBox>("ApiKey");
      var menu=panel.Get<ComboBox>("DirectoryModels");
      var effort=panel.Get<ComboBox>("ProCommandThinking");
      const string endpoint="https://catalog.invalid/gateway/v1/chat/completions";
      Box("ApiBase").Text=endpoint;key.Password=DirectoryFixture.Key;
      Task Ready()=>WaitFor(()=>panel.Get<Button>("DirectoryRefresh").IsEnabled);
      await Ready();
      Assert(mock.Requests.Count==1&&menu.Items.OfType<ModelEntry>().Any(x=>x.Id=="plain"),
        "Manager: auto load and coalesce endpoint and credential edits");
      menu.SelectedItem=menu.Items.OfType<ModelEntry>().Single(x=>x.Id=="plain");
      Assert((string)effort.SelectedItem=="light"&&effort.Items.Count==3,"Manager: read per-model default and actual levels");
      effort.SelectedIndex=2;
      Click("DirectoryRefresh");await Ready();
      Assert((string)effort.SelectedItem=="turbo"&&effort.SelectedIndex==1,"Manager: reordered refresh preserves the unsaved level by ID");
      Snap("manager-loaded");
      Click("SaveModel");
      var first=ProviderSettings.Load(folder,2);
      Assert(first.Model=="plain"&&first.ReportedPictures==false&&!first.SupportsPictures&&first.EffortSelection=="turbo"&&
        first.CatalogEntries?.Length==2&&!File.ReadAllText(ModelProfile.SettingsPath(folder)).Contains(DirectoryFixture.Key),
        "Manager: selected ID, capabilities, level, encrypted directory and key round-trip");
      var alternate=first.Copy();alternate.SelectVariant("eyes");
      Assert(alternate.SupportsPictures&&alternate.ReportedPictures==true&&alternate.EffortLevels==null&&alternate.EffortSelection==null,
        "Manager: roles inherit the actual selected variant capabilities only");
      mock.Status=HttpStatusCode.ServiceUnavailable;
      Click("ModelMenu");await Ready();
      Assert(mock.Requests.Count==3&&panel.Get<TextBlock>("DirectoryStatus").Text.Contains("失败")&&
        (string)effort.SelectedItem=="turbo","Manager: failed refresh keeps cached model and selected level");
      Click("SaveModel");
      first=ProviderSettings.Load(folder,2);
      Assert(first.ReportedPictures==false&&first.Model=="plain"&&first.EffortSelection=="turbo","Manager: failed refresh cannot turn a text model into a vision model");
      api.TestDirectoryEnabled=false;
      Click("ModelMenu");Click("AddConnection");
      const string next="https://secondary.invalid/v1/chat/completions";
      const string secondKey="second-credential";
      Box("ConnectionName").Text="验收乙";Box("ApiBase").Text=next;
      key.Password=secondKey;Box("ModelId").Text="custom";
      panel.Get<CheckBox>("OverrideEffort").IsChecked=true;Box("EffortNames").Text="minimal, advanced";
      effort.SelectedIndex=2;Click("SaveModel");
      var slot=ProviderSettings.Slots(folder,2).Single(x=>x!=null);
      var second=ProviderSettings.Load(folder,2,slot);
      Assert(second.Model=="custom"&&second.ConnectionName=="验收乙"&&second.ManualEffort&&second.ManualModel&&second.EffortSelection=="advanced"&&
        second.ConnectionId!=first.ConnectionId&&second.Secret==secondKey&&second.Endpoint()==next&&panel.ExternalModel.Slot==slot&&
        ProviderSettings.Load(folder,2).Secret==DirectoryFixture.Key,"Manager: manual fields, credentials and active choice isolated per connection");
      Assert(ProviderSettings.Active(folder,2,slot)?.Secret==secondKey&&ProviderSettings.Active(folder,2,"broken")==null&&
        ProviderSettings.Active(folder,2,Guid.NewGuid().ToString("N"))==null,
        "Manager: lost and invalid connection slots never fall through to the default account");
      var review=ProviderSettings.Choices(first,ModelRole.Review).Single(c=>c.Id==2&&c.Slot==slot);
      ProviderSettings.SetRole(first,ModelRole.Review,ProviderSettings.Authorize(first,review,ModelRole.Review,null),null);
      var transport=new SimulatedAPI{forced="完整草稿"};
      using var sender=new ModelService(transport);
      bool original=false,reviewed=false;
      transport.onBody=body=>{
        if(transport.calls==1)original=transport.key==DirectoryFixture.Key&&transport.url==endpoint&&body.Contains("plain")&&body.Contains("turbo");
        else{
          reviewed=transport.key==secondKey&&transport.url==next&&body.Contains("custom")&&body.Contains("advanced")&&!body.Contains("history-private");
          transport.code=HttpStatusCode.ServiceUnavailable;
        }
      };
      var token=CancellationToken.None;
      var result=await sender.Chat(first,"rule","history-private",100,token,canSend:()=>true,review:true,reviewPrompt:"问题");
      Assert(transport.calls==2&&result=="完整草稿"&&original&&reviewed,
        "Manager: exact writer and reviewer credentials and effort, no history shared, keep original when optional review fails");
      byte[] jpeg={255,216,255,217};
      foreach(int status in new[]{400,413,415,422}){
        transport.calls=0;
        transport.onBody=body=>transport.code=transport.calls==1?(HttpStatusCode)status:HttpStatusCode.OK;
        result=await sender.Chat(alternate,"rule","question",100,token,canSend:()=>true,preview:jpeg,automaticScreenshot:true);
        Assert(transport.calls==2&&result=="完整草稿"&&transport.url==endpoint&&transport.body.Contains("eyes")&&!transport.body.Contains("image_url"),
          "Manager: auto capture rejected, one text retry at the same destination "+status);
        transport.calls=0;
        bool denied=false;
        try{await sender.Chat(alternate,"rule","question",100,token,canSend:()=>true,preview:jpeg);}
        catch(ModelImageRejected){denied=true;}
        Assert(denied&&transport.calls==1,"Manager: no silent drop of required images "+status);
      }
      transport.calls=0;
      bool blocked=false;
      try{await sender.Chat(alternate,"rule","question",100,token,canSend:()=>true,preview:jpeg,pictures:new[]{AttachedPicture.ForSnapshot(jpeg)});}
      catch(InvalidOperationException e){blocked=e.Message.Contains("项目快照");}
      Assert(blocked&&transport.calls==0,"Manager: project snapshots and external images rejected before transmission");
      var old=ModelProfile.Preset(ModelProfile.AioaId);
      old.AioaModelId="model-demo-B";old.Secret=AioaMock.Secret;old.ReportedPictures=false;
      ProviderSettings.Save(folder,old);
      var aioa=new AioaMock{modelListFailed=true};
      panel.TestService(new ModelService(aioa){TestDirectoryEnabled=true});
      Click("ModelMenu");
      panel.Get<ComboBox>("Provider").SelectedIndex=old.Index();
      await Ready();
      Assert(aioa.valid&&aioa.gets==3&&panel.Get<TextBlock>("DirectoryStatus").Text.Contains("模型读取失败"),
        "Manager: partial AIOA directory failure isolated from connectors and experts");
      Click("SaveModel");
      Assert(panel.ExternalModel.AioaModelId==old.AioaModelId&&panel.ExternalModel.ReportedPictures==false&&!panel.ExternalModel.SupportsPictures,
        "Manager: an unavailable AIOA directory preserves saved text-only metadata");
      // Defaults have no model ID on the wire. They still own independent
      // preferences within this connection, even when the directory is down.
      var manual=panel.Get<CheckBox>("OverrideEffort");
      var typing=panel.Get<ComboBox>("ImeProThinking");
      var features=panel.Get<TextBlock>("ModelFeaturesLabel");
      aioa.modelListFailed=false;
      Click("ModelMenu");await Ready();
      menu.SelectedIndex=0;manual.IsChecked=true;
      manual.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
      Box("EffortNames").Text="minimal,advanced";
      effort.SelectedIndex=2;typing.SelectedIndex=1;
      panel.TestVisionOverride.SelectedIndex=1;
      Assert(features.Text.Contains("仅文字")&&features.Text.Contains("手动"),"Manager: the displayed capability follows manual picture selection");
      Click("SaveModel");
      void DefaultSaved(string step){
        var saved=ProviderSettings.Load(folder,ModelProfile.AioaId);
        Assert(saved.AioaModelId==null&&saved.ManualEffort&&saved.EffortSelection=="advanced"&&saved.TypingSelection=="minimal"&&
          saved.PictureInput==false&&saved.CatalogEntries.All(x=>x.Id!=null),
          "Manager: service default and saved choices survive "+step);
      }
      DefaultSaved("initial save");
      Click("ModelMenu");await Ready();
      Assert(menu.Items.Count==3&&manual.IsChecked==true&&Box("EffortNames").Text.Contains("advanced")&&
        (string)effort.SelectedItem=="advanced"&&(string)typing.SelectedItem=="minimal"&&panel.TestVisionOverride.SelectedIndex==1,
        "Manager: service default round-trips without inserting a fake model into the directory");
      Click("SaveModel");DefaultSaved("reopening and saving again");
      Click("ModelMenu");await Ready();
      menu.SelectedIndex=1;
      Assert(manual.IsChecked==false&&panel.TestVisionOverride.SelectedIndex==0,"Manager: default settings do not leak to a specific model");
      Click("SaveModel");
      var named=ProviderSettings.Load(folder,ModelProfile.AioaId);
      Assert(named.AioaModelId=="model-demo-A"&&named.EffortLevels==null&&named.PictureInput==null,
        "Manager: explicit choice independent of the default");
      named.SelectVariant(null);
      Assert(named.AioaModelId==null&&named.PictureInput==false&&named.ManualEffort&&named.EffortSelection=="advanced",
        "Manager: a saved connection can restore its default from the encrypted cache after changing model");
      Click("ModelMenu");await Ready();
      menu.SelectedIndex=0;
      Assert(manual.IsChecked==true&&(string)effort.SelectedItem=="advanced"&&(string)typing.SelectedItem=="minimal"&&
        panel.TestVisionOverride.SelectedIndex==1,"Manager: returning from a named model restores the default controls");
      aioa.modelListFailed=true;Click("DirectoryRefresh");await Ready();
      Click("SaveModel");DefaultSaved("refresh failure");
      var wire=new SimulatedAPI{forced="ok"};
      using(var test=new ModelService(wire)){
        await test.Chat(panel.ExternalModel,"规则","测试",100,token);
        Assert(wire.calls==1&&wire.url==ModelProfile.AioaUrl&&wire.body.Contains("\"effort\":\"advanced\"")&&
          !wire.body.Contains("\"model\":"),"Manager: default uses the chosen effort without inventing a model ID");
      }
      Click("ModelMenu");await Ready();
      key.Password="replacement-fixture";
      Assert(manual.IsChecked==false&&panel.TestVisionOverride.SelectedIndex==0&&Box("EffortNames").Text=="",
        "Manager: new credentials do not inherit a previous account's default settings");
      panel.Get<ComboBox>("Provider").SelectedIndex=first.Index();
      Box("ApiBase").Text="https://edited.invalid/v1";
      Assert(key.Password==""&&panel.Get<CheckBox>("ModelWritingShot").IsChecked==false&&menu.Items.OfType<ModelEntry>().All(x=>x.Id!="eyes"),
        "Manager: editing a custom endpoint clears its old credential, catalog and sharing permissions");
    }
  }
}
#endif
