using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed class SavedChoice {
      internal string Title,Slot;
      public override string ToString()=>Title;
    }
    ModelProfile directoryProfile;
    ModelEntry[] directoryRows=Array.Empty<ModelEntry>();
    CancellationTokenSource directoryLoad;
    bool refreshing,manualTouched,credentialsChanged;
    ComboBox DirectoryModels=>Get<ComboBox>("DirectoryModels");
    CheckBox ManualId=>Get<CheckBox>("ManualModel");
    TextBox IdBox=>Get<TextBox>("ModelId");
    TextBox EffortBox=>Get<TextBox>("EffortNames");
    CheckBox ManualEffort=>Get<CheckBox>("OverrideEffort");
    string DirectorySelection=>ManualId.IsChecked==true?IdBox.Text.Trim():SelectedId(DirectoryModels);
    bool EditingDirectory=>!editingSettings&&!refreshing&&directoryProfile!=null&&currentPage=="SettingsPage";
    void InternalUpdate(Action work){
      var old=refreshing;
      refreshing=true;
      try{work();}finally{refreshing=old;}
    }
    void InitDirectory(){
      On("DirectoryRefresh",()=>RefreshDirectory(true));
      On("AddConnection",()=>PresetChanged(Guid.NewGuid().ToString("N"),true));
      var slots=Get<ComboBox>("ConnectionList");
      slots.SelectionChanged+=(s,e)=>{
        if(EditingDirectory&&slots.SelectedItem is SavedChoice selected&&directoryProfile.Slot!=selected.Slot)
          PresetChanged(selected.Slot,true);
      };
      DirectoryModels.SelectionChanged+=(s,e)=>{
        if(!EditingDirectory||ManualId.IsChecked==true)return;
        var id=SelectedId(DirectoryModels);
        DirectoryModels.ToolTip=id;
        InternalUpdate(()=>IdBox.Text=id??"");
        ResetSharing();SettingsEdited();RefreshCapabilities(true);
      };
      ManualId.Click+=(s,e)=>{
        if(!EditingDirectory)return;
        manualTouched=true;
        var id=DirectorySelection;
        if(ManualId.IsChecked!=true)InternalUpdate(()=>IdBox.Text=id??"");
        DisplayId();
        ResetSharing();SettingsEdited();RefreshCapabilities(true);
        if(ManualId.IsChecked==true){IdBox.Focus();IdBox.SelectAll();}
      };
      IdBox.TextChanged+=(s,e)=>{
        if(!EditingDirectory)return;
        manualTouched=true;
        ManualId.IsChecked=true;DisplayId();
        ResetSharing();SettingsEdited();RefreshCapabilities(true);
      };
      ManualEffort.Click+=(s,e)=>{
        if(!EditingDirectory)return;
        SettingsEdited();RefreshCapabilities(false);
      };
      EffortBox.TextChanged+=(s,e)=>{
        if(!EditingDirectory)return;
        SettingsEdited();RefreshCapabilities(false);
      };
      DirectoryExperts.SelectionChanged+=(s,e)=>{
        if(!EditingDirectory)return;
        DirectoryExperts.ToolTip=SelectedId(DirectoryExperts);SettingsEdited();
      };
      foreach(string name in new[]{"DirectoryStream","DirectorySummary"})
        Get<CheckBox>(name).Click+=(s,e)=>SettingsEdited();
    }
    void DisplayId(){
      bool manual=ManualId.IsChecked==true;
      Show("ModelId",manual);IdBox.IsReadOnly=!manual;
      Show("DirectoryModels",!manual);
    }
    void LoadDirectoryControls(ModelProfile p){
      var entries=new List<SavedChoice>();
      foreach(var slot in ProviderSettings.Slots(settingsFolder,p.Provider)){
        var stored=slot==p.Slot?p:ProviderSettings.Load(settingsFolder,p.Provider,slot);
        string label=ProviderSettings.Alias(stored);
        if(stored.Configured)label+="  ·  "+stored.DisplayModel;
        entries.Add(new SavedChoice{Title=label,Slot=slot});
      }
      bool creating=!entries.Any(x=>x.Slot==p.Slot);
      if(creating)entries.Add(new SavedChoice{Title="新连接 · 尚未保存",Slot=p.Slot});
      var chooser=Get<ComboBox>("ConnectionList");
      chooser.ItemsSource=entries;chooser.SelectedItem=entries.First(x=>x.Slot==p.Slot);
      chooser.IsEnabled=entries.Count>1;
      Show("AddConnection",!p.Codex());Show("ConnectionOptions",!p.Codex()&&(creating||entries.Count>1));
      Get<TextBox>("ConnectionName").Text=creating?"":p.ConnectionName??"";
      manualTouched=credentialsChanged=false;
      unavailableModel=null;
      directoryRows=p.CatalogEntries??Array.Empty<ModelEntry>();
      if(p.Configured)directoryRows=ModelEntry.WithSelection(directoryRows,p);
      var id=p.Adapter.ModelId(p);
      Populate(DirectoryModels,p.Adapter.DefaultChoice,id,directoryRows,false);
      DirectoryModels.ToolTip=id;
      ManualId.IsChecked=p.ManualModel||p.Adapter.DefaultChoice==null&&directoryRows.Length==0;
      IdBox.Text=id??"";
      DisplayId();
      ShowDirectoryTools(p);
      RefreshCapabilities(true);
    }
    void CredentialChanged(){
      if(!EditingDirectory)return;
      credentialsChanged=true;
      var current=DirectorySelection;
      directoryRows=Array.Empty<ModelEntry>();unavailableModel=null;
      InternalUpdate(()=>{
        if(directoryProfile.Adapter.DefaultChoice!=null){
          current=null;ManualId.IsChecked=false;IdBox.Text="";
        }
        Populate(DirectoryModels,directoryProfile.Adapter.DefaultChoice,current,null,false);
        ShowDirectoryTools(ModelProfile.Preset(directoryProfile.Provider));
        DisplayId();
      });
      RefreshCapabilities(true);
      RefreshDirectory(false);
    }
    void StopDirectoryLoad(){
      var old=directoryLoad;directoryLoad=null;
      old?.Cancel();
      B("DirectoryRefresh").IsEnabled=true;
      Get<StackPanel>("DirectoryExtras").IsEnabled=true;
      if(old!=null)B("TestModel").IsEnabled=B("SaveModel").IsEnabled=true;
    }
    void StopProviderCatalog(){
      StopDirectoryLoad();directoryProfile=null;
      Show("DirectoryExtras",false);
    }
    static string[] ParseEfforts(string text){
      var levels=text.Split(new[]{',','，',' ','\t','、'},StringSplitOptions.RemoveEmptyEntries);
      if(!ModelEntry.ValidLevels(levels))throw new ArgumentException("最多 20 个不同档位，每个最多 32 个英文字符、数字、点、下划线或短横线。");
      return levels;
    }
    ModelEntry LookupEntry(string id)=>id!=null?directoryRows.FirstOrDefault(x=>x.Id==id):
      credentialsChanged?null:directoryProfile?.ServiceDefault;
    void ReadFeatures(ModelProfile p,ModelEntry row){
      p.ReportedPictures=row?.Pictures;
      p.PictureInput=p.Adapter.SelectableImages&&imageMode?.SelectedIndex>0?(bool?)(imageMode.SelectedIndex==2):null;
      p.ManualEffort=ManualEffort.IsChecked==true;
      p.EffortLevels=p.ManualEffort?ParseEfforts(EffortBox.Text):row?.EffortLevels;
      p.SuggestedEffort=p.EffortLevels?.Contains(row?.SuggestedEffort)==true?row.SuggestedEffort:null;
    }
    void RefreshCapabilities(bool reset,bool updatePicker=true){
      if(directoryProfile==null)return;
      var id=DirectorySelection;
      var row=LookupEntry(id);
      bool prior=editingSettings;
      editingSettings=true;
      try{
        var preview=credentialsChanged?ModelProfile.Preset(directoryProfile.Provider):directoryProfile.Copy();
        preview.CatalogEntries=directoryRows;
        preview.SelectVariant(id);
        if(reset){
          ManualEffort.IsChecked=row?.OverrideEfforts!=null;
          EffortBox.Text=string.Join(", ",row?.OverrideEfforts??row?.EffortLevels??Array.Empty<string>());
          if(imageMode!=null)imageMode.SelectedIndex=row?.OverridePictures==false?1:row?.OverridePictures==true?2:0;
        }else if(ManualEffort.IsChecked!=true)EffortBox.Text=string.Join(", ",row?.EffortLevels??Array.Empty<string>());
        Show("EffortEditor",ManualEffort.IsChecked==true);
        ReadFeatures(preview,row);
        var effort=preview.EffortLevels;
        string vision=preview.PictureInput.HasValue?(preview.PictureInput.Value?"支持识图":"仅文字")+"（手动）":
          preview.ReportedPictures==true?"支持识图":preview.ReportedPictures==false?"仅文字":"识图能力未声明";
        string levels=effort==null?"思考档位未声明":effort.Length==0?"无可调档位":string.Join(" / ",effort);
        Label("ModelFeaturesLabel").Text=vision+"   ·   "+(preview.ManualEffort?"手填档位  ":"")+levels+
          (string.IsNullOrEmpty(id)?"":"\n"+id);
        if(updatePicker)ShowThinking(preview,!reset);
      }catch(ArgumentException e){Label("ModelFeaturesLabel").Text=e.Message;}
      finally{editingSettings=prior;}
    }
    void ReadCatalog(ModelProfile p){
      if(directoryProfile==null||directoryProfile.Provider!=p.Provider)throw new InvalidOperationException("请重新选择连接。");
      if(directoryLoad!=null&&p.Adapter.DirectoryTools)throw new InvalidOperationException("正在读取列表，请稍候再试。");
      p.Slot=directoryProfile.Slot;p.ConnectionName=Get<TextBox>("ConnectionName").Text.Trim();
      if(!credentialsChanged)p.ConnectionId=directoryProfile.ConnectionId;
      p.ManualModel=ManualId.IsChecked==true;
      var id=DirectorySelection;
      if(!p.ManualModel&&unavailableModel!=null&&id==unavailableModel)throw new InvalidOperationException("模型已不可用，请重新选择或手动填写。");
      if(string.IsNullOrEmpty(id)){
        if(p.ManualModel||p.Adapter.DefaultChoice==null)throw new InvalidOperationException("请先选择模型或手动填写模型 ID。");
        p.Model=p.Adapter.DefaultModel;
      }else if(!ModelEntry.ValidId(id)||ModelEntry.Private(id,p.Secret))throw new InvalidOperationException("请填写有效的模型 ID。");
      p.Adapter.UseModel(p,id);
      ReadDirectoryTools(p);
      ReadFeatures(p,LookupEntry(id));
      p.CatalogEntries=directoryRows;
      p.StoredDefault=LookupEntry(null);
    }
    async void RefreshDirectory(bool force){
      if(directoryProfile==null||currentPage!="SettingsPage")return;
      StopDirectoryLoad();
      var p=directoryProfile.Copy();
      p.Base=Get<TextBox>("ApiBase").Text.Trim();
      p.Secret=Get<PasswordBox>("ApiKey").Password.Trim();
      var status=Label("DirectoryStatus");
      if(!p.Codex()&&p.Secret==""&&(!p.Has(ModelFeatures.CustomUrl)||(!force&&credentialsChanged))){
        status.Text=p.Has(ModelFeatures.CustomUrl)?"填好接口后可刷新或直接填写模型 ID。":"填入 API Key 后自动获取模型。";
        return;
      }
      if(p.Secret.Any(char.IsWhiteSpace)){status.Text="请核对密钥格式。";return;}
#if CHECK
      if(!service.TestDirectoryEnabled)return;
#endif
      bool extras=p.Adapter.DirectoryTools;
      var source=directoryLoad=new CancellationTokenSource();
      var ct=source.Token;
      bool Live()=>!closing&&currentPage=="SettingsPage"&&directoryLoad==source&&!ct.IsCancellationRequested;
      B("DirectoryRefresh").IsEnabled=false;
      if(extras)Get<StackPanel>("DirectoryExtras").IsEnabled=B("SaveModel").IsEnabled=B("TestModel").IsEnabled=false;
      status.Text="正在获取可用模型和能力…";
      async Task<(ModelEntry[] Records,string Error)> Fetch(string kind,string label){
        try{
          var rows=kind=="models"?await p.Adapter.Catalog(service,p,ct):await p.Adapter.DirectoryList(service,p,kind,ct);
          return (rows,null);
        }catch(Exception)when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
         catch(Exception){return (null,label+"读取失败");}
      }
      try{
        if(!force)await Task.Delay(700,ct);
        if(!Live())return;
        var calls=new List<Task<(ModelEntry[] Records,string Error)>>{Fetch("models","模型")};
        if(extras){calls.Add(Fetch("connectors","连接器"));calls.Add(Fetch("experts","专家"));}
        var lists=await Task.WhenAll(calls);
        if(!Live())return;
        var errors=lists.Where(r=>r.Error!=null).Select(r=>r.Error).ToList();
        var models=lists[0].Records;
        if(models!=null){
          var id=DirectorySelection;
          var old=LookupEntry(id);
          var valid=models.Length==0?Array.Empty<ModelEntry>():ModelEntry.Merge(models,directoryRows,p.Secret);
          unavailableModel=!string.IsNullOrEmpty(id)&&!valid.Any(x=>x.Id==id)?id:null;
          if(valid.Length>0)directoryRows=valid;
          if(unavailableModel!=null&&old!=null&&!directoryRows.Any(x=>x.Id==id))
            directoryRows=directoryRows.Concat(new[]{old}).ToArray();
          InternalUpdate(()=>{
            Populate(DirectoryModels,p.Adapter.DefaultChoice,id,valid,unavailableModel!=null);
            if(!manualTouched&&!p.ManualModel&&valid.Length>0)ManualId.IsChecked=false;
            DisplayId();
          });
          if(valid.Length==0)errors.Add("没有可选模型");
          RefreshCapabilities(false);
          UpdateRoleCatalog(p,directoryRows);
        }
        if(extras)InternalUpdate(()=>{
          if(lists[1].Records!=null)ConnectorChoices(lists[1].Records,CheckedConnectors());
          if(lists[2].Records!=null){
            string id=SelectedId(DirectoryExperts);
            var list=lists[2].Records;
            unavailableExpert=id!=null&&!list.Any(x=>x.Id==id)?id:null;
            Populate(DirectoryExperts,"不使用专家",id,list,unavailableExpert!=null);
          }
        });
        if(unavailableModel!=null&&ManualId.IsChecked!=true||unavailableExpert!=null||unavailableConnectors.Count>0)errors.Add("原选项已不可用，请核对");
        status.Text=errors.Count>0?string.Join(" · ",errors)+"。保留上次选择，可刷新或手填。":
          "已获取 "+models.Length+" 个模型"+(extras?" · "+(lists[1].Records?.Length??0)+" 个连接器 · "+(lists[2].Records?.Length??0)+" 位专家":"");
      }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
       catch(Exception){if(Live())status.Text="无法读取完整列表，已保留原选择。可刷新或手动填写。";}
      finally{
        if(directoryLoad==source){
          directoryLoad=null;B("DirectoryRefresh").IsEnabled=true;
          Get<StackPanel>("DirectoryExtras").IsEnabled=true;
          if(extras)B("SaveModel").IsEnabled=B("TestModel").IsEnabled=true;
        }
        source.Dispose();
      }
    }
  }
}
