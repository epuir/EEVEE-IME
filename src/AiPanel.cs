using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme{
  internal partial class PanelApp{
    bool userPicked,editingSettings;
    string settingsFolder,remembered="",rememberTarget="";
    DateTime lastEntry;
    DispatcherTimer idle;
    volatile ModelProfile profile;
    int? missingProvider;
    ModelService service=new ModelService();
    CancellationTokenSource aiRequest,testRequest;
    ComboBox providers;
    volatile bool imeContext=true;
    bool legacyDesktopSelected,legacyAuto,legacyPanelAuto,legacyRecall,legacyAccountShot,legacyApiShot;
    int legacyEffort,legacyTyping=(int)Thinking.Max;
    volatile bool imeAuto;
    bool ShotEnabled(ModelProfile selected)=>selected==profile&&selected.SupportsPictures&&selected.WritingScreenshot;
    // Before the per-profile settings format, two providers kept parts of
    // their preferences in the registry. Import only into that same provider.
    void ImportPreferences(ModelProfile p){
      if(!p.CaptureConsent.HasValue){
        if(p.Provider==ModelProfile.CodexId){
          p.SystemAuto=legacyAuto;p.Auto=legacyPanelAuto;p.Recall=legacyRecall;
          // Earlier desktop profiles serialized false even though they always
          // used the workspace. Preserve the legacy active login only.
          p.ShareContext=legacyDesktopSelected;
          p.WritingScreenshot=legacyAccountShot;
        }else if(p.Provider==1)p.WritingScreenshot=legacyApiShot;
        p.CaptureConsent=p.WritingScreenshot;
      }
      if(p.Provider==ModelProfile.CodexId&&!p.DefaultEffort.HasValue)p.DefaultEffort=legacyEffort;
      if(p.Provider==1&&!p.TypingThinking.HasValue)p.TypingThinking=legacyTyping;
    }
    static int TypingLevel(ModelProfile p)=>p.Has(ModelFeatures.TextThinking)&&!p.SupportsEffortPicker?ReasoningPolicy.DefaultCode(p,true):(int)Thinking.Off;
    void SelectPreferences(ModelProfile p){
      imeAuto=p.SystemAuto;
      ReasoningPolicy.Default=p.SupportsEffortPicker&&!ReasoningPolicy.Dynamic(p)?ReadDefaultEffort(p.DefaultEffort):0;
    }
    volatile bool terminalContext=true;
    volatile bool terminalPreview;
    volatile Native.Target commandTarget;
    const string ImeOptions=@"Software\EEVEE-IME";
    // Seed once, before opening the habit DB. Older profiles can legitimately
    // have no owner file (Clear) or no screenshot flag (previously opt-in).
    internal static void InitializeDefaults(string folder,Func<string,object> read,Action<string,int> write){
      if(read("UseCodex")!=null||read("UseAioa")!=null||read("CodexWritingShot")!=null||File.Exists(ModelProfile.SettingsPath(folder))||
        File.Exists(ModelProfile.SettingsPath(ModelProfile.AioaFolder(folder)))||Directory.Exists(Path.Combine(folder,"ai-providers"))||
        new[]{HabitStore.FileName,OwnerMemory.FileName,TaskBook.FileName,"sites.v1","phrases.json",".migrated"}
          .Any(name=>File.Exists(Path.Combine(folder,name))))return;
      new OwnerMemory(folder).Configure(true,true,"",0,0);
      // A desktop login alone does not grant consent to upload typing or pixels.
      write("CodexWritingShot",0);
      write("UseCodex",0);
      write("GuidePending",1);
    }
    internal static void InitializeDefaults(string folder){
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
          InitializeDefaults(folder,options.GetValue,(key,value)=>options.SetValue(key,value));
      }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException||
        ex is System.Security.SecurityException||ex is InvalidOperationException){
        // Leave local typing available when the profile cannot be initialized.
      }
    }
    bool imeHints=true;
    FieldHintMonitor fieldHints;
    bool SetFieldHints(bool enabled){
      if(system&&hwnd!=IntPtr.Zero){
        if(enabled&&fieldHints==null){
          fieldHints=new FieldHintMonitor(hwnd,OpenEmbedded,()=>GlobalHint("Panel"));
          if(!fieldHints.Listening){
            fieldHints.Dispose();fieldHints=null;
            Get<CheckBox>("ImeHints").IsChecked=imeHints=false;
            Label("ProfileStatus").Text="暂时无法启用输入框提示，请重新勾选后再试。";
            return false;
          }
        }else if(!enabled){
          fieldHints?.Dispose();fieldHints=null;
        }
      }
      imeHints=enabled;return true;
    }
    void ReadImeOptions(Func<string,object,object> read){
      SkinUI.Apply(read("SkinId",0) is int id?id:0,read("SkinDark",0) is int dark&&dark==1);
      landing=read("LandingPage",0) is int page&&page>=0&&page<landingPages.Length?page:0;
      CommandFocus=read("CommandFocus",0) is int focus&&focus==1;
      commandLimit=ReadCommandLimit(read("CommandLimit",DefaultCommandLimit));
      terminalTeams=read("TerminalTeams",0) is int enabled&&enabled==1;
      int mode=ReadTerminalMode(read("TerminalContext",1),read("TerminalPreview",0));
      terminalContext=mode!=2;
      terminalPreview=mode==1;
      legacyEffort=ReadDefaultEffort(read("CodexEffort",0));
      PanelMotion.Talk=(int)read("BuddySpeech",1)!=0;
      imeHints=(int)read("FieldHints",1)!=0;
      nextWords=read("NextWords",1) is int predictions&&predictions==1;
      imeContext=(int)read("ContextEpoch",1)!=0;
      bool legacyAccount=read("UseCodex",0) is int use&&use==1;
      legacyDesktopSelected=legacyAccount;
      int prior=legacyAccount?1:0;
      legacyAuto=(int)read("CodexSystemAuto",read("AutoLocal",prior))==1;
      legacyPanelAuto=(int)read("CodexPanelAuto",prior)==1;
      legacyRecall=(int)read("CodexRecall",prior)==1;
      legacyAccountShot=read("CodexWritingShot",0) is int shot&&shot==1;
      legacyApiShot=read("DeepSeekWritingShot",0) is int deepShot&&deepShot==1;
      legacyTyping=read("DeepSeekProThinking",(int)Thinking.Max) is int effort&&Enum.IsDefined(typeof(Thinking),effort)?effort:0;
      int selected=read("ModelProtocol",0) is int revision&&revision==2&&read("ModelProviderId",null) is int id2?id2:
        legacyAccount?ModelProfile.CodexId:
        read("UseAioa",0) is int ga&&ga==1?ModelProfile.AioaId:
        read("ModelProviderId",null) is int saved?saved:profile.Provider;
      var storedSlot=read("ModelSlot",null);
      var slot=storedSlot as string;
      // Never replace a broken or missing account selection with the default connection.
      var chosen=storedSlot==null||slot!=null?ProviderSettings.Active(settingsFolder,selected,slot):null;
      missingProvider=chosen==null?selected:(int?)null;
      profile=chosen??new ModelProfile{Provider=-1,Model="",Base="",Secret=""};
      if(profile.Slot==null)ImportPreferences(profile);
      SelectPreferences(profile);
    }
    bool EditingCurrent()=>currentPage!="SettingsPage"||providers.SelectedIndex==profile.Index()&&profile.Configured&&
      separateSpace?.IsChecked!=true&&ReaderSelection?.Route==profile.VisionRoute&&
      (visionVariant?.Text.Trim()??"")== (profile.VisionModel??"")&&
      Get<TextBox>("ApiBase").Text.Trim()==profile.Base&&DirectorySelection==profile.Adapter.ModelId(profile)&&directoryProfile?.Slot==profile.Slot&&
      Get<PasswordBox>("ApiKey").Password.Trim()==(profile.Secret??"");
    void LoadImeOptions(){
#if CHECK
      if(TestOptions!=null)ReadImeOptions(TestOptions);
#else
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ImeOptions)){
          if(options!=null)ReadImeOptions(options.GetValue);
        }
      }catch{
        imeContext=imeAuto=terminalContext=terminalPreview=false;
        profile=new ModelProfile{Provider=-1,Model="",Base="",Secret=""};
        missingProvider=-1;
      }
#endif
      InitCommandLength();
      InitTerminalContext();
      var teams=Get<CheckBox>("TerminalTeams");
      teams.IsChecked=terminalTeams;
      teams.Click+=(s,e)=>{
        bool next=teams.IsChecked==true;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("TerminalTeams",next?1:0);
#endif
          terminalTeams=next;
        }catch{
          teams.IsChecked=terminalTeams;
          Label("ProfileStatus").Text="无法保存终端协作设置。";
        }
      };
      InitCodexEffort();
      var speech=Get<CheckBox>("BuddySpeech");
      speech.IsChecked=PanelMotion.Talk;
      speech.Click+=(s,e)=>{
        bool on=speech.IsChecked==true;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("BuddySpeech",on?1:0);
#endif
          PanelMotion.Talk=on;
          if(!on)buddy.Hush();else buddy.Say("我又能说啦！");
          Label("ProfileStatus").Text=on?"伊布会偶尔说话，新开的候选框生效。":"伊布安静陪伴，选项简介保留。";
        }catch{
          speech.IsChecked=PanelMotion.Talk;
          Label("ProfileStatus").Text="无法保存伊布说话设置。";
        }
      };
      var hintsOption=Get<CheckBox>("ImeHints");
      hintsOption.IsChecked=imeHints;
      hintsOption.Click+=(s,e)=>{
        bool previous=imeHints;
        try{
          if(!SetFieldHints(hintsOption.IsChecked==true))return;
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("FieldHints",imeHints?1:0);
#endif
          Label("ProfileStatus").Text=imeHints?"已开启本机用途提示，不截图或上传。":"已关闭输入框用途提示。";
        }catch{
          SetFieldHints(previous);hintsOption.IsChecked=imeHints;
          Label("ProfileStatus").Text="无法保存输入框用途提示设置。";
        }
      };
      var shotOption=Get<CheckBox>("ModelWritingShot");
      shotOption.IsChecked=profile.WritingScreenshot;
      shotOption.Click+=(s,e)=>{
        if(!EditingCurrent()){
          Label("ProfileStatus").Text="自动截图授权将在「保存并启用」后生效。";
          return;
        }
        bool enable=shotOption.IsChecked==true;
        bool old=profile.WritingScreenshot;
        bool? oldConsent=profile.CaptureConsent;
        try{
          profile.WritingScreenshot=enable;
          profile.CaptureConsent=enable;
#if !CHECK
          ProviderSettings.Save(settingsFolder,profile);
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            PublishProvider(options,profile,imeAuto);
#endif
          Label("ProfileStatus").Text=enable?"已开启整窗截图。发送终端文本时不附截图。":"已关闭整窗截图。终端文本仍按单独设置处理。";
        }catch{
          profile.WritingScreenshot=old&&enable;
          profile.CaptureConsent=enable?oldConsent:false;
          shotOption.IsChecked=profile.WritingScreenshot;
          Label("ProfileStatus").Text="无法保存自动截图设置。";
        }
      };
      var contextOption=Get<CheckBox>("ImeContext");
      var autoOption=Get<CheckBox>("ImeAuto");
      contextOption.IsChecked=imeContext;
      autoOption.IsChecked=imeAuto;
      var thinkOption=Get<ComboBox>("ImeProThinking");
      thinkOption.ItemsSource=new[]{"关闭思考","轻量思考","深度思考","最高思考 · Max"};
      thinkOption.SelectedIndex=ReasoningPolicy.Dynamic(profile)?0:TypingLevel(profile);
      Get<ComboBox>("ProCommandThinking").ItemsSource=thinkOption.ItemsSource;
      thinkOption.SelectionChanged+=(s,e)=>{
        int next=thinkOption.SelectedIndex;
        if(next<0||editingSettings||dynamicEditor||ReasoningPolicy.Dynamic(profile)||!EditingCurrent()||!TextScale(profile)||next==TypingLevel(profile))return;
        var old=profile.TypingThinking;
        try{
          profile.TypingThinking=next;
#if !CHECK
          ProviderSettings.Save(settingsFolder,profile);
          if(profile.Provider==1)using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("DeepSeekProThinking",next);
#endif
          Label("ProfileStatus").Text=next!=0?"已保存 "+KeyHint("Complete")+" 的思考强度。思考会增加用时和费用。":"已恢复 "+KeyHint("Complete")+" 的普通补全。";
        }catch{
          profile.TypingThinking=old;
          thinkOption.SelectedIndex=TypingLevel(profile);Label("ProfileStatus").Text="未能保存深度思考设置。";
        }
      };
      contextOption.Click+=(s,e)=>SaveImeOptions(contextOption.IsChecked==true,imeAuto,true);
      autoOption.Click+=(s,e)=>{
        if(EditingCurrent())
          SaveImeOptions(imeContext,autoOption.IsChecked==true,false);
        else Label("ProfileStatus").Text="请点击「保存并启用」，自动补全会随新配置一起保存。";
      };
    }
    internal static int ReadTerminalMode(object context,object preview)=>
      context is int enabled&&enabled==1&&preview is int mode&&(mode==0||mode==1)?mode:2;
    void DescribeTerminalContext(){
      Label("TerminalContextHint").Text=!terminalContext?"不读取终端文本。开启整窗截图时，截图仍可能包含终端内容。":
        terminalPreview?"在系统指令框点「预览文本」或按 "+KeyHint("Generate")+" 在本机查看，再点「生成」发送给当前模型。独立面板不读取。":
        "询问报错或输出时，从终端最近 100 行中提取相关片段发给当前模型。读不到时按截图设置处理。";
    }
    void InitTerminalContext(){
      var picker=Get<ComboBox>("TerminalContext");
      int Current()=>!terminalContext?2:terminalPreview?1:0;
      picker.ItemsSource=new[]{"自动判断","先预览","不读取"};
      picker.SelectedIndex=Current();
      DescribeTerminalContext();
      picker.SelectionChanged+=(s,e)=>{
        int next=picker.SelectedIndex;
        if(next<0||next==Current())return;
        bool enabled=next!=2,preview=next==1;
        void Save(Action<string,int> write){
          // Never expose automatic reading while moving between off and preview.
          if(!enabled){
            write("TerminalContext",0);
            terminalContext=false;
          }
          write("TerminalPreview",preview?1:0);
          terminalPreview=preview;
          if(enabled){
            write("TerminalContext",1);
            terminalContext=true;
          }
        }
        try{
#if CHECK
          Save((name,value)=>TestWriteTerminalOption?.Invoke(name,value));
#else
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            Save((name,value)=>options.SetValue(name,value,Microsoft.Win32.RegistryValueKind.DWord));
#endif
          DescribeTerminalContext();
        }catch(Exception ex)when(ex is UnauthorizedAccessException||ex is IOException||
                                 ex is System.Security.SecurityException||ex is InvalidOperationException){
          if(!terminalContext)terminalPreview=false;
          picker.SelectedIndex=Current();
          Label("TerminalContextHint").Text="设置未能完整保存。当前使用「"+picker.SelectedItem+"」。";
        }
      };
    }
    // Invalidate the previous snapshot before publishing capabilities. The
    // session is committed last, so a half-written record cannot issue requests.
    static void PublishProvider(Microsoft.Win32.RegistryKey options,ModelProfile p,bool auto,int? unavailable=null){
      options.SetValue("ModelSession","");
      options.SetValue("ModelProtocol",2);
      options.SetValue("ModelConfigured",0);
      // Preserve an absent selection across restarts. The last API credentials
      // on disk must not become active simply because one adapter was removed.
      options.SetValue("ModelProviderId",unavailable??p.Provider);
      if(!unavailable.HasValue)options.SetValue("ModelSlot",p.Slot??"");
      options.SetValue("ModelVisionLabel",OffersVisionStages(p)?"":p.ReaderTitle??"");
      options.SetValue("ModelVisionSelf",p.VisionRoute=="self"?1:0);
      options.SetValue("ModelVisionStages",OffersVisionStages(p)?1:0);
      options.SetValue("ModelReasoning",p.SupportsEffortPicker?1:TextScale(p)?2:0);
      options.SetValue("ModelEffort",ReasoningPolicy.Selected(p));
      options.SetValue("ModelEffortLevels",ReasoningPolicy.Dynamic(p)&&p.HasCommandPicker?string.Join("\t",ReasoningPolicy.Scale(p)):"");
      options.SetValue("ModelContext",p.ContextEnabled?1:0);
      options.SetValue("ModelWritingShot",p.SupportsPictures&&p.WritingScreenshot?1:0);
      options.SetValue("ModelLabel",p.Name());
      options.SetValue("AutoSelected",auto&&p.Configured?1:0);
      // Mirror legacy values while an older core may still be loaded in an application.
      if(p.Provider==ModelProfile.CodexId){
        options.SetValue("CodexSystemAuto",auto?1:0);
        options.SetValue("CodexPanelAuto",p.Auto?1:0);
        options.SetValue("CodexRecall",p.Recall?1:0);
        options.SetValue("CodexWritingShot",p.WritingScreenshot?1:0);
        options.SetValue("CodexEffort",ReadDefaultEffort(p.DefaultEffort));
      }else if(p.Provider==1){
        options.SetValue("DeepSeekWritingShot",p.WritingScreenshot?1:0);
        options.SetValue("DeepSeekProThinking",ReasoningPolicy.Dynamic(p)?0:TypingLevel(p));
      }
      options.SetValue("UseCodex",p.Provider==ModelProfile.CodexId?1:0);
      options.SetValue("UseAioa",p.Aioa?1:0);
      options.SetValue("ModelConfigured",p.Configured?1:0);
      options.SetValue("ModelSession",p.Session);
    }
    void SaveImeOptions(bool useContext,bool auto,bool reset){
      bool prior=profile.SystemAuto;
      try{
        if(!reset){
          profile.SystemAuto=auto;
          ProviderSettings.Save(settingsFolder,profile);
        }
#if !CHECK
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
          if(reset)options.SetValue("ContextEpoch",useContext?Guid.NewGuid().GetHashCode()|1:0);
          else{
            PublishProvider(options,profile,auto);
          }
        }
#endif
        imeContext=useContext;imeAuto=auto;
        Label("ProfileStatus").Text="系统输入法设置已保存，下一次输入时生效。";
      }catch{
        profile.SystemAuto=prior;
        Get<CheckBox>("ImeContext").IsChecked=imeContext;
        Get<CheckBox>("ImeAuto").IsChecked=imeAuto;
        Label("ProfileStatus").Text="无法保存系统输入法选项。";
      }
    }

    bool HasKey=>profile.Configured;
    void InitAI(string folder){
      settingsFolder=folder;
      try{profile=ProviderSettings.Initial(folder);}catch{profile=ModelProfile.Unconfigured();}
      imeAuto=profile.SystemAuto;
      providers=Get<ComboBox>("Provider");providers.ItemsSource=ModelProfile.Titles;
      On("ModelMenu",()=>GoHub("SettingsPage"));On("Configure",Settings);On("SettingsBack",SettingsBack);
      On("TestModel",TestConnection);On("SaveModel",ApplyProfile);
      InitCodexLinks();
      LoadImeOptions();
      profile.SettingsRoot=folder;
      CommitModelIdentity(profile);
#if !CHECK
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
          PublishProvider(options,profile,imeAuto,missingProvider);
      }catch{imeAuto=false;}
#endif
      service.Select(profile);
      On("ClearRecall",()=>{
        ClearMemory();taskBook.ClearAllWork();taskBook.Dialogues.ClearFields();panelParent=panelQuestion="";SetPanelTurn();
        SaveImeOptions(imeContext,imeAuto,true);
        Label("ProfileStatus").Text="已清除上屏记忆和输入框临时对话，保留任务记录。";
      });
      On("Expand",()=>Expand(false));
      choices.PreviewMouseDown+=(s,e)=>userPicked=true;
      providers.SelectionChanged+=(s,e)=>{if(!editingSettings)PresetChanged();};
      Get<TextBox>("ApiBase").TextChanged+=(s,e)=>{
        if(editingSettings)return;
        var credential=Get<PasswordBox>("ApiKey");
        if(credential.Password.Length>0)credential.Clear();else CredentialChanged();
        ResetSharing();
        SettingsEdited();Label("ProfileStatus").Text="地址已更改，请重新填写密钥并确认自动补全选项。";
      };
      InitVisionSettings();
      InitDirectory();
      Get<PasswordBox>("ApiKey").PasswordChanged+=(s,e)=>{
        if(editingSettings||currentPage!="SettingsPage")return;
        ResetSharing();
        SettingsEdited();
        CredentialChanged();
      };
      idle=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
      idle.Tick+=(s,e)=>{
        if((DateTime.UtcNow-lastEntry).TotalMinutes>=10)ClearMemory();
      };idle.Start();
      Window.ContentRendered+=(s,e)=>{
        if(system&&currentPage=="Compose"&&!HasKey&&!openedFirst){openedFirst=true;Settings();}
      };
      ModelHint();
    }
    void ResetSharing(){
      Get<CheckBox>("ModelContext").IsChecked=Get<CheckBox>("ModelWritingShot").IsChecked=false;
      Get<CheckBox>("Automatic").IsChecked=Get<CheckBox>("ImeAuto").IsChecked=Get<CheckBox>("Remember").IsChecked=false;
      ResetVision();
    }
    bool openedFirst;
    void SettingsEdited(){
      testRequest?.Cancel();B("TestModel").IsEnabled=directoryLoad==null||!directoryProfile.Adapter.DirectoryTools;Label("ProfileStatus").Text="可点击测试连接，确认新设置。";
    }
    void ShutdownAI(){
      StopProviderCatalog();
      idle.Stop();CancelExpand();testRequest?.Cancel();
      service.Dispose();
    }
    void ModelHint(){
      if(!profile.HasCommandPicker||!WritingMode){
        Show("PanelEffortPicker",false);
        Show("PanelEffortRun",false);
        ResetCommandPicker();
      }
      B("Configure").Content="AI 能力";
      Label("ActiveName").Text=profile.Name();
      Label("HubModelDetail").Text=HasKey?profile.DisplayModel:"配置模型";
      B("ModelMenu").ToolTip=profile.DisplayModel+"  ·  更换模型与接口";
      if(missingProvider.HasValue){
        Label("ModelTip").Text="原服务或连接不可用。可继续本地输入，使用 AI 前请重新选择连接。";
        return;
      }
      if(target?.Embedded!=null){
        Label("ModelTip").Text="兼容输入 · 拼音在本机处理。输入 "+KeyHint("Command")+" 指令 "+KeyHint("Generate")+" 只发送指令正文。";
        return;
      }
      Label("ModelTip").Text=!HasKey?"可使用本地快选，在「AI 能力」连接服务后开启智能补全。":
        !profile.Adapter.Installed?"本地快选可用。请先安装并登录 "+profile.Name()+"，或选择其他服务。":
        profile.Auto?profile.Name()+" 会在停笔后补全，也可按 "+KeyHint("PanelComplete")+" 手动补全。":
        "按 "+KeyHint("PanelComplete")+" 用 "+profile.Name()+" 补全整句。";
    }
    void Settings(){
      if(currentPage=="SettingsPage")return;
      Page("SettingsPage");
      UpdateHabitStatus();
      editingSettings=true;providers.SelectedIndex=profile.Index();editingSettings=false;PresetChanged();
    }
    void SettingsBack(){
      GoHub(settingsOrigin);
    }
    void PresetChanged(string slot=null,bool explicitSlot=false){
      StopProviderCatalog();
      testRequest?.Cancel();B("TestModel").IsEnabled=true;
      Show("ModelDirectory",providers.SelectedIndex>=0);
      Show("ConnectionOptions",false);Show("AddConnection",false);
      if(providers.SelectedIndex<0){
        Get<ComboBox>("ConnectionList").ItemsSource=null;
        Show("VisionSettings",false);Show("ModelRoles",false);Show("ApiFields",false);Show("ModelId",false);Show("CompletionOptions",false);Show("ImeAuto",false);
        Show("TerminalContextOptions",false);Show("ModelIdLabel",false);
        Label("DataUse").Text=providers.Items.Count==0?"当前版本未安装 AI 服务，可继续使用本地输入。":"";
        B("SaveModel").IsEnabled=B("TestModel").IsEnabled=false;
        Label("ProfileStatus").Text=providers.Items.Count==0?"":"原服务不可用，请重新选择服务。";
        return;
      }
      B("SaveModel").IsEnabled=true;
      int i=ModelProfile.Providers[providers.SelectedIndex];
      if(!explicitSlot&&profile.Provider==i)slot=profile.Slot;
      bool repair=false;
      var p=profile.Provider==i&&profile.Slot==slot?profile:ProviderSettings.Load(settingsFolder,i,slot,out repair);
      if(!repair&&profile!=p&&p.Slot==null)ImportPreferences(p);
      directoryProfile=p;
      editingSettings=true;
      Get<TextBox>("ApiBase").IsReadOnly=!p.Has(ModelFeatures.CustomUrl);Get<TextBox>("ApiBase").Text=p.Base;
      Show("ModelIdLabel",true);Show("CompletionOptions",true);Show("ImeAuto",true);
      Show("ApiBaseLabel",p.Has(ModelFeatures.CustomUrl));Show("ApiBase",p.Has(ModelFeatures.CustomUrl));
      LoadDirectoryControls(p);
      LoadVisionSettings(p);
      Get<PasswordBox>("ApiKey").Password=p.Secret??"";
      Get<CheckBox>("Automatic").IsChecked=p.Auto;Get<CheckBox>("Remember").IsChecked=p.Recall;
      Show("ModelContextOptions",true);
      Get<CheckBox>("ModelContext").IsChecked=p.ShareContext;
      Get<CheckBox>("ModelWritingShot").IsChecked=p.WritingScreenshot;
      Show("TerminalContextOptions",true);
      ShowThinking(p);
      editingSettings=false;
      Show("CodexLinksOptions",ConversationLinks.For(p)!=null);
      B("OpenCodexLinks").IsEnabled=p==profile&&ConversationLinks.For(profile)!=null;
      B("OpenCodexLinks").Content=p.Name()+" 联通  ›";
      Label("CodexLinksHint").Text=B("OpenCodexLinks").IsEnabled?"手动关联对话。引用需开启任务记忆，项目任务还需允许项目查询。":"请先保存并启用 "+p.Name()+"，再关联工作空间任务。";
      Show("ApiFields",!p.Codex());Show("LocalInfo",p.Codex());
      var automatic=Get<CheckBox>("ImeAuto");
      automatic.IsChecked=p==profile?imeAuto:p.SystemAuto;
      automatic.Content="普通打字和指令草稿停顿后用 "+p.Name()+" 补全，"+(p.Codex()?"消耗账号额度":"可能产生 API 费用");
      Label("LocalInfo").Text=!p.Adapter.Installed?"请先安装并登录 "+p.Name()+"。仍可用本地快选。":
        "使用已登录账号的额度。发送拼音、锁定字及已开启的前文、任务和项目背景。";
      ProviderUseHint(i);
      if(repair){
        Label("ProfileStatus").Text="原连接配置无法读取。请重新选择模型并确认授权，保存后将使用新的工作空间。";
        Label("DirectoryStatus").Text="可点击「刷新列表」或手动填写模型 ID。";
        return;
      }
      Label("ProfileStatus").Text=p.Codex()?"":p.Has(ModelFeatures.CustomUrl)?"兼容 Chat Completions，可填写 /v1 或完整请求地址。":"只填 API Key，无需加 Bearer。保存后才会启用。";
      RefreshDirectory(false);
    }
    void ProviderUseHint(int i){
      DescribeTerminalContext();
      Label("DataUse").Text=(ModelProviders.Get(i)?.DirectoryTools==true?"独立聊天可使用所选连接器和专家。":"")+
        KeyHint("Complete")+" 或自动补全会发送拼音。「输入辅助」中的前文开关独立控制短前文，开启模型上下文后可附更长前文。"+
        KeyHint("Shot")+" 可预览截图后确认发送。";
    }
    ModelProfile ReadSettings(){
      if(providers.SelectedIndex<0)throw new InvalidOperationException("请先选择可用的模型服务。");
      int i=ModelProfile.Providers[providers.SelectedIndex];
      var p=ModelProfile.Preset(i);
      p.SettingsRoot=settingsFolder;
      p.Base=Get<TextBox>("ApiBase").Text.Trim();p.Model=Get<TextBox>("ModelId").Text.Trim();
      p.Secret=Get<PasswordBox>("ApiKey").Password.Trim();
      p.Auto=Get<CheckBox>("Automatic").IsChecked==true;
      p.Recall=Get<CheckBox>("Remember").IsChecked==true;
      p.SystemAuto=Get<CheckBox>("ImeAuto").IsChecked==true;
      p.ShareContext=Get<CheckBox>("ModelContext").IsChecked==true;
      p.WritingScreenshot=Get<CheckBox>("ModelWritingShot").IsChecked==true;
      p.CaptureConsent=p.WritingScreenshot;
      ReadCatalog(p);
      ReadThinking(p);
      p.Validate();
      ReadVisionSettings(p);
      p.CatalogEntries=ModelEntry.WithSelection(p.CatalogEntries,p);
#if !CHECK
      if(!p.Adapter.Installed)throw new InvalidOperationException("请先安装并登录 "+p.Name()+"。");
#endif
      return p;
    }
    async void TestConnection(){
      testRequest?.Cancel();var request=testRequest=new CancellationTokenSource();
      B("TestModel").IsEnabled=false;Label("ProfileStatus").Text="正在用测试短句检查模型…";
      try{
        var p=ReadSettings();
        await service.Chat(p,"只输出 OK，不查询业务数据。","测试连接",50,request.Token);
        if(!request.IsCancellationRequested)Label("ProfileStatus").Text=p.DisplayModel+" 已返回文字。请保存并启用。";
      }catch(Exception ex){if(!request.IsCancellationRequested)Label("ProfileStatus").Text=ModelService.Error(ex);}
      finally{if(request==testRequest&&!closing)B("TestModel").IsEnabled=true;}
    }
    void ApplyProfile(){
      try{
        var next=ReadSettings();
        // Switching to Codex must leave the previous encrypted API profile intact.
        ProviderSettings.Save(settingsFolder,next);
        CommitModelIdentity(next);
#if !CHECK
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
          PublishProvider(options,next,next.SystemAuto);
        }
#endif
        profile=next;missingProvider=null;
        lock(turnSummaries)turnSummaries.Clear();
        taskBook.SetModel(next);
        panelParent=panelQuestion="";SetPanelTurn();ClearPanelPictures();
        SelectPreferences(next);
        ResetCommandPicker();
        if(system)RecentPages.SetContextAllowed(next.ContextEnabled);
        service.Select(profile);
        testRequest?.Cancel();ClearMemory();taskBook.Dialogues.ClearFields();
        ModelHint();SettingsBack();Note("已启用 "+profile.Name());
      }catch(Exception ex){Label("ProfileStatus").Text=ModelService.Error(ex);}
    }
    static string TargetName(Native.Target t){return t==null?"compose":t.Process+"_"+t.Window;}
    void ClearMemory(){remembered="";rememberTarget="";}
    string Memory(Native.Target t){
      if(!profile.Recall||rememberTarget!=TargetName(t)||(DateTime.UtcNow-lastEntry).TotalMinutes>=10)return "";
      return remembered;
    }
    void Remember(string txt,Native.Target t){
      if(!profile.Recall)return;
      remembered=(Memory(t)+"\n"+txt).Trim();
      remembered=Tail(remembered,3000);
      lastEntry=DateTime.UtcNow;rememberTarget=TargetName(t);
    }
    void CancelExpand(){
      aiRequest?.Cancel();aiRequest=null;
      B("Expand").Content="智能补全";
    }
    async void Expand(bool auto){
      if(currentPage!="Compose"||WritingMode||keys.Text.Trim().Length==0||generating||target?.Embedded!=null)return;
      if(auto&&profile.Configured&&!profile.Adapter.Installed)return;
      if(!HasKey){if(!auto)Settings();return;}
      if(!auto&&aiRequest!=null&&B("Expand").Content.ToString()=="停止"){CancelExpand();ModelHint();return;}
      if(!auto)userPicked=false;
      CancelExpand();var request=aiRequest=new CancellationTokenSource();var ct=request.Token;
      try{
        if(auto)await Task.Delay(720,ct);
        while(busy)await Task.Delay(20,ct);
        if(ct.IsCancellationRequested||closing||auto&&userPicked)return;
        B("Expand").Content="停止";
        var p=profile;var original=keys.Text.Trim();var app=CurrentApp;
        bool useFull=Lexicon.UsesSyllables(original,full);
        var ctx=(Tail(Memory(target),p.ContextEnabled?(auto?512:3000):180)+"\n"+context.Text.Trim()).Trim();
        var task=p.ContextEnabled?taskBook.TypingHint(app,ctx):null;
        Label("ModelTip").Text="正在用 "+p.Name()+" 补全整句…";
        var candidates=choices.Items.Cast<Candidate>().Where(c=>!ModelReadings.IsExtra(c)).ToList();
        var skip=pageIndex==0?Array.Empty<string>():previousChoices.ToArray();
        if(ct.IsCancellationRequested||closing||CurrentApp!=app)return;
        var grammatical=pageIndex==0?candidates.FirstOrDefault(c=>c.Segments!=null):null;
        var hidden=skip.Concat(pageCache.Where((items,index)=>index!=pageIndex).SelectMany(items=>items.Select(c=>c.Text))).Distinct().ToArray();
        var excluded=new HashSet<string>(hidden.Select(Lexicon.Identity));
        bool shown=false;
        void Present(ModelReadings batch,List<string> items,bool interim){
          if(p!=profile||task!=null&&!task.Current()||aiRequest!=request||ct.IsCancellationRequested||closing||currentPage!="Compose"||keys.Text.Trim()!=original||CurrentApp!=app)return;
          if(userPicked){if(!interim)ModelHint();return;}
          if(useFull&&engine!=null&&batch==null)items=items.Where(s=>engine.FitsSpelling(original,s)).ToList();
          if(skip.Length>0||pageCache.Count>1){
            items=items.Where(s=>!excluded.Contains(Lexicon.Identity(s))&&(!auto||useFull||engine==null||engine.Fits(original,s))).ToList();
            if(items.Count==0&&batch==null){ModelHint();return;}
          }
          var merged=new List<Candidate>();
          Action<string,string> add=(str,kind)=>{
            if(merged.Count==Lexicon.PageSize||merged.Any(c=>Lexicon.Identity(c.Text)==Lexicon.Identity(str)))return;
            merged.Add(new Candidate{Text=str,Kind=kind,Number=(merged.Count+1).ToString()});
          };
          foreach(var c in candidates.Where(c=>c.Kind=="个人"||auto&&c.Kind=="语境"))add(c.Text,c.Kind);
          if(grammatical!=null){
            if(engine!=null)items=items.Where(g=>useFull?engine.FitsSpelling(original,g):engine.Fits(original,g,true)).ToList();
          }
          foreach(var g in items)add(g,p.Name());
          foreach(var c in candidates)add(c.Text,c.Kind);
          if(auto&&pageIndex==0)merged=habits.Rank(original,useFull,merged,app,(ctx.Length>0||task!=null)?items.FirstOrDefault():null);
          if(batch!=null){
            if(merged.Count==0) add(original,"原文");
            batch.AppendTo(merged);
          }
          if(merged.Count==0){ModelHint();return;}
          if(!shown)TrackPage();
          shown=true;
          choices.ItemsSource=merged;choices.SelectedIndex=0;choices.ScrollIntoView(merged[0]);UpdatePager();
          B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
          Label("Caption").Text="整句候选";
          Label("ModelTip").Text=interim?p.Name()+" 首条已到，可直接选词。":"已用 "+p.DisplayModel+" 补全"+(ctx.Length>0?"，参考了上文。":"。");
          if(!interim&&!auto)FocusKeys();
        }
        Action<ModelReadings> first=null;
        first=early=>{
          if(!ct.IsCancellationRequested)
            Window.Dispatcher.BeginInvoke(new Action(()=>{if(!shown)Present(early,early.Best,true);}));
        };
        var effort=!auto?(Thinking)TypingLevel(p):Thinking.Off;
        var readings=await service.ExtendedReadings(p,original,ctx,useFull,ct,false,hidden,null,grammatical,null,engine,first,task,
          effort:effort,current:()=>profile==p);
        Present(readings,readings.Best,false);
      }catch(Exception ex){if(!ct.IsCancellationRequested&&!closing)Label("ModelTip").Text=ModelService.Error(ex);}
      finally{if(aiRequest==request){aiRequest=null;B("Expand").Content="智能补全";}}
    }
  }
}
