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
    ModelProfile previousProfile;
    ModelService service=new ModelService();
    CancellationTokenSource aiRequest,testRequest;
    ComboBox providers;
    bool imeContext=true,codexAuto=true;
    volatile bool imeAuto;
    volatile bool writingShot,deepSeekWritingShot;
    bool ShotEnabled(ModelProfile selected)=>selected.Codex()?writingShot:selected.Provider==1?deepSeekWritingShot:selected.Configured&&selected.WritingScreenshot;
    volatile bool terminalContext=true;
    volatile bool terminalPreview;
    volatile Native.Target commandTarget;
    volatile Thinking imeProThinking=Thinking.Max;
    const string ImeOptions=@"Software\EEVEE-IME";
    // Seed once, before opening the habit DB. Older profiles can legitimately
    // have no owner file (Clear) or no screenshot flag (previously opt-in).
    internal static void InitializeDefaults(string folder,Func<string,object> read,Action<string,int> write){
      if(read("UseCodex")!=null||read("CodexWritingShot")!=null||File.Exists(ModelProfile.SettingsPath(folder))||
        new[]{HabitStore.FileName,OwnerMemory.FileName,TaskBook.FileName,"sites.v1","phrases.json",".migrated"}
          .Any(name=>File.Exists(Path.Combine(folder,name))))return;
      new OwnerMemory(folder).Configure(true,true,"",0,0);
      // Both TSF architectures and the panel read the same values. Select
      // the provider last, after the per-user profile is ready.
      write("CodexWritingShot",1);
      write("UseCodex",1);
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
      commandLimit=ReadCommandLimit(read("CommandLimit",DefaultCommandLimit));
      terminalTeams=read("TerminalTeams",0) is int enabled&&enabled==1;
      int mode=ReadTerminalMode(read("TerminalContext",1),read("TerminalPreview",0));
      terminalContext=mode!=2;
      terminalPreview=mode==1;
      CodexEffort.Default=ReadDefaultEffort(read("CodexEffort",0));
      PanelMotion.Talk=(int)read("BuddySpeech",1)!=0;
      imeHints=(int)read("FieldHints",1)!=0;
      imeContext=(int)read("ContextEpoch",1)!=0;
      codexAuto=(int)read("CodexSystemAuto",read("AutoLocal",1))!=0;
      writingShot=(int)read("CodexWritingShot",0)==1;
      // Codex screenshot consent must never implicitly enable another recipient.
      deepSeekWritingShot=read("DeepSeekWritingShot",0) is int deepShot&&deepShot==1;
      if((int)read("UseCodex",0)==1){
        profile=ModelProfile.Preset(4);
        profile.Auto=(int)read("CodexPanelAuto",1)!=0;
        profile.Recall=(int)read("CodexRecall",1)!=0;
      }
      imeAuto=profile.Codex()?codexAuto:profile.SystemAuto;
      imeProThinking=read("DeepSeekProThinking",(int)Thinking.Max) is int effort&&Enum.IsDefined(typeof(Thinking),effort)
        ?(Thinking)effort:Thinking.Off;
    }
    void LoadImeOptions(){
#if CHECK
      if(TestOptions!=null)ReadImeOptions(TestOptions);
#else
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ImeOptions)){
          if(options!=null)ReadImeOptions(options.GetValue);
        }
      }catch{imeContext=imeAuto=terminalContext=terminalPreview=false;}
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
      var shotOption=Get<CheckBox>("WritingShot");
      shotOption.IsChecked=writingShot;
      shotOption.Click+=(s,e)=>{
        bool enable=shotOption.IsChecked==true;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("CodexWritingShot",enable?1:0);
#endif
          writingShot=enable;
          Label("ProfileStatus").Text=enable?"已开启整窗截图。发送终端文本时不附截图。":"已关闭整窗截图。终端文本仍按单独设置处理。";
        }catch{
          shotOption.IsChecked=writingShot;
          Label("ProfileStatus").Text="无法保存自动截图设置。";
        }
      };
      var deepShotOption=Get<CheckBox>("DeepSeekWritingShot");
      deepShotOption.IsChecked=deepSeekWritingShot;
      deepShotOption.Click+=(s,e)=>{
        bool enable=deepShotOption.IsChecked==true;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("DeepSeekWritingShot",enable?1:0);
#endif
          deepSeekWritingShot=enable;
          Label("ProfileStatus").Text=enable?"已开启 DeepSeek 整窗截图，Flash 识图后由 Pro 回答。":"已关闭 DeepSeek 整窗截图，使用所选文字模型。";
          ProviderUseHint(1);
        }catch{
          deepShotOption.IsChecked=deepSeekWritingShot;
          Label("ProfileStatus").Text="无法保存 DeepSeek 自动截图设置。";
        }
      };
      var contextOption=Get<CheckBox>("ImeContext");
      var autoOption=Get<CheckBox>("ImeAuto");
      contextOption.IsChecked=imeContext;
      autoOption.IsChecked=imeAuto;
      var thinkOption=Get<ComboBox>("ImeProThinking");
      thinkOption.ItemsSource=new[]{"关闭思考","轻量思考","深度思考","最高思考 · Max"};
      thinkOption.SelectedIndex=(int)imeProThinking;
      Get<ComboBox>("ProCommandThinking").ItemsSource=thinkOption.ItemsSource;
      thinkOption.SelectionChanged+=(s,e)=>{
        int next=thinkOption.SelectedIndex;
        if(next<0||next==(int)imeProThinking)return;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("DeepSeekProThinking",next);
#endif
          imeProThinking=(Thinking)next;
          Label("ProfileStatus").Text=next!=0?"已保存 "+KeyHint("Complete")+" 的思考强度。思考会增加用时和费用。":"已恢复 "+KeyHint("Complete")+" 的普通补全。";
        }catch{
          thinkOption.SelectedIndex=(int)imeProThinking;Label("ProfileStatus").Text="未能保存深度思考设置。";
        }
      };
      contextOption.Click+=(s,e)=>SaveImeOptions(contextOption.IsChecked==true,imeAuto,true);
      autoOption.Click+=(s,e)=>{
        if(providers.SelectedIndex==profile.Index()&&profile.Configured&&Get<TextBox>("ApiBase").Text.Trim()==profile.Base)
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
    // TSF sees only a display name and availability, never API credentials.
    static void PublishProvider(Microsoft.Win32.RegistryKey options,ModelProfile p,bool auto){
      options.SetValue("ModelSession",p.Session);
      options.SetValue("ModelConfigured",p.Configured?1:0);
      options.SetValue("ModelContext",!p.Codex()&&p.ContextEnabled?1:0);
      options.SetValue("ModelWritingShot",!p.Codex()&&p.Provider!=1&&p.Configured&&p.WritingScreenshot?1:0);
      options.SetValue("ModelLabel",p.Name());
      options.SetValue("AutoSelected",auto&&p.Configured?1:0);
      options.SetValue("UseCodex",p.Codex()?1:0);
    }
    void SaveImeOptions(bool useContext,bool auto,bool reset){
      bool prior=profile.SystemAuto;
      try{
        if(!reset&&!profile.Codex()){
          profile.SystemAuto=auto;
          profile.Save(settingsFolder);
        }
#if !CHECK
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
          if(reset)options.SetValue("ContextEpoch",useContext?Guid.NewGuid().GetHashCode()|1:0);
          else{
            if(profile.Codex())options.SetValue("CodexSystemAuto",auto?1:0);
            PublishProvider(options,profile,auto);
          }
        }
#endif
        if(profile.Codex())codexAuto=auto;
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
      try{profile=ModelProfile.Load(folder);}catch{profile=ModelProfile.Preset(0);}
      previousProfile=profile;
      imeAuto=profile.SystemAuto;
      providers=Get<ComboBox>("Provider");providers.ItemsSource=ModelProfile.Titles;
      On("ModelMenu",()=>GoHub("SettingsPage"));On("Configure",Settings);On("SettingsBack",SettingsBack);
      On("TestModel",TestConnection);On("SaveModel",ApplyProfile);
      InitCodexLinks();
      LoadImeOptions();
#if !CHECK
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
          PublishProvider(options,profile,imeAuto);
      }catch{imeAuto=false;}
#endif
      service.UseCodex(profile.Codex());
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
        Get<PasswordBox>("ApiKey").Clear();
        ResetSharing();
        Get<CheckBox>("ImeAuto").IsChecked=Get<CheckBox>("Automatic").IsChecked=false;
        SettingsEdited();Label("ProfileStatus").Text="地址已更改，请重新填写密钥并确认自动补全选项。";
      };
      Get<PasswordBox>("ApiKey").PasswordChanged+=(s,e)=>{if(!editingSettings&&currentPage=="SettingsPage")SettingsEdited();};
      Get<TextBox>("ModelId").TextChanged+=(s,e)=>{if(!editingSettings){ResetSharing();SettingsEdited();}};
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
    }
    bool openedFirst;
    void SettingsEdited(){
      testRequest?.Cancel();B("TestModel").IsEnabled=true;Label("ProfileStatus").Text="可点击测试连接，确认新设置。";
    }
    void ShutdownAI(){
      idle.Stop();CancelExpand();testRequest?.Cancel();
      service.Dispose();
    }
    void ModelHint(){
      if(!profile.Codex()||!WritingMode){
        Show("PanelEffortPicker",false);
        Show("PanelEffortRun",false);
        panelEffort.SelectedIndex=CodexEffort.Default;
      }
      B("Configure").Content="AI 能力";
      Label("ActiveName").Text=profile.Name();
      Label("HubModelDetail").Text=HasKey?profile.Model:"配置模型";
      B("ModelMenu").ToolTip=profile.Model+"  ·  更换模型与接口";
      if(target?.Embedded!=null){
        Label("ModelTip").Text="兼容输入 · 拼音在本机处理。输入 "+KeyHint("Command")+" 指令 "+KeyHint("Generate")+" 只发送指令正文。";
        return;
      }
      Label("ModelTip").Text=!HasKey?"连接 OpenAI、DeepSeek 或其他兼容服务，开启智能补全。":
        profile.Codex()&&!CodexText.Installed?"本地快选可用。请安装并登录 Windows 版 Codex 以使用 AI。":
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
    void PresetChanged(){
      testRequest?.Cancel();B("TestModel").IsEnabled=true;
      if(providers.SelectedIndex<0)return;
      int i=ModelProfile.Providers[providers.SelectedIndex];
      var p=profile.Provider==i?profile:previousProfile?.Provider==i?previousProfile:ModelProfile.Preset(i);
      editingSettings=true;
      Get<TextBox>("ApiBase").IsReadOnly=i!=2;Get<TextBox>("ApiBase").Text=p.Base;
      Get<TextBox>("ModelId").Text=p.Model;Get<TextBox>("ModelId").IsReadOnly=p.Codex();
      Get<PasswordBox>("ApiKey").Password=p.Secret??"";
      Get<CheckBox>("Automatic").IsChecked=p.Auto;Get<CheckBox>("Remember").IsChecked=p.Recall;
      editingSettings=false;
      Show("DeepSeekShotOptions",i==1);
      Get<ComboBox>("ProCommandThinking").SelectedIndex=Enum.IsDefined(typeof(Thinking),p.ProCommandThinking)?p.ProCommandThinking:0;
      Show("ModelContextOptions",!p.Codex());
      Get<CheckBox>("ModelContext").IsChecked=p.ShareContext;
      Show("ModelWritingShot",i==0||i==2);
      Get<CheckBox>("ModelWritingShot").IsChecked=p.WritingScreenshot;
      Show("WritingShot",p.Codex());
      Show("TerminalContextOptions",true);
      Show("CodexEffortOptions",p.Codex());
      Show("CodexLinksOptions",p.Codex());
      B("OpenCodexLinks").IsEnabled=profile.Codex();
      Label("CodexLinksHint").Text=profile.Codex()?"手动关联本机对话。引用需开启任务记忆，项目任务还需允许项目查询。":"请先保存并启用 Codex，再关联工作空间任务。";
      Show("ApiFields",!p.Codex());Show("LocalInfo",p.Codex());Show("ThinkingOptions",i==1);
      var automatic=Get<CheckBox>("ImeAuto");
      automatic.IsChecked=i==profile.Provider?imeAuto:p.Codex()?codexAuto:p.SystemAuto;
      automatic.Content="普通打字和指令草稿停顿后用 "+p.Name()+" 补全，"+(p.Codex()?"消耗账号额度":"可能产生 API 费用");
      Label("LocalInfo").Text=!CodexText.Installed?"请先安装并登录 Windows 版 Codex。仍可用本地快选。":
        "使用 ChatGPT 额度。发送拼音、锁定字及已开启的前文、任务和项目背景。";
      ProviderUseHint(i);
      Label("ProfileStatus").Text=i==2?"兼容 Chat Completions，可填写 /v1 或完整请求地址。":i==0?"使用 OpenAI API 密钥。保存后才会启用。":"";
    }
    void ProviderUseHint(int i){
      DescribeTerminalContext();
      Label("DataUse").Text=i==ModelProfile.CodexId?
        "指令补全只发文字，含拼音、已开启的草稿前文和可用的任务摘要。提交时按设置附窗口截图或终端文本，可能含聊天和账号。":
        (i==1&&deepSeekWritingShot?"指令自动截图已开启，Flash 识图，Pro 回答。":"指令可带手动附件，截图和额外上下文按授权发送。")+
        KeyHint("Complete")+" 或自动补全会发送拼音、参考候选和启用的前文。"+
        (i==1?KeyHint("Shot")+" 可预览截图并选择 Flash 或 Flash + Pro，图片只发给 Flash，双模型分两次计费。":KeyHint("Shot")+" 可预览后发送给当前模型，需接口支持识图。");
    }
    ModelProfile ReadSettings(){
      int i=ModelProfile.Providers[providers.SelectedIndex];
      var p=ModelProfile.Preset(i);
      p.Base=Get<TextBox>("ApiBase").Text.Trim();p.Model=Get<TextBox>("ModelId").Text.Trim();
      p.Secret=Get<PasswordBox>("ApiKey").Password.Trim();
      p.Auto=Get<CheckBox>("Automatic").IsChecked==true;
      p.Recall=Get<CheckBox>("Remember").IsChecked==true;
      p.SystemAuto=Get<CheckBox>("ImeAuto").IsChecked==true;
      if(i==1&&Get<ComboBox>("ProCommandThinking").SelectedIndex>=0)
        p.ProCommandThinking=Get<ComboBox>("ProCommandThinking").SelectedIndex;
      p.ShareContext=!p.Codex()&&Get<CheckBox>("ModelContext").IsChecked==true;
      p.WritingScreenshot=(i==0||i==2)&&Get<CheckBox>("ModelWritingShot").IsChecked==true;
      p.Validate();
#if !CHECK
      if(p.Codex()&&CodexText.Executable()==null)throw new InvalidOperationException("请先安装并登录 Windows 版 Codex。");
#endif
      return p;
    }
    async void TestConnection(){
      testRequest?.Cancel();var request=testRequest=new CancellationTokenSource();
      B("TestModel").IsEnabled=false;Label("ProfileStatus").Text="正在用测试短句检查模型…";
      try{
        var p=ReadSettings();
        var value=await service.Chat(p,"只输出 OK。","测试连接",50,request.Token);
        if(!request.IsCancellationRequested)Label("ProfileStatus").Text="已连接 "+p.Model+"，收到了模型回复。点击保存并启用。";
      }catch(Exception ex){if(!request.IsCancellationRequested)Label("ProfileStatus").Text=ModelService.Error(ex);}
      finally{if(request==testRequest&&!closing)B("TestModel").IsEnabled=true;}
    }
    void ApplyProfile(){
      try{
        var next=ReadSettings();
        // Switching to Codex must leave the previous encrypted API profile intact.
        if(!next.Codex()){next.Save(settingsFolder);previousProfile=next;}
#if !CHECK
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
          if(next.Codex()){
            options.SetValue("CodexSystemAuto",next.SystemAuto?1:0);
            options.SetValue("CodexPanelAuto",next.Auto?1:0);
            options.SetValue("CodexRecall",next.Recall?1:0);
          }
          PublishProvider(options,next,next.SystemAuto);
        }
#endif
        profile=next;
        taskBook.SetModel(next);
        panelParent=panelQuestion="";SetPanelTurn();ClearPanelPictures();
        imeAuto=next.SystemAuto;
        if(next.Codex())codexAuto=imeAuto;
        if(system)RecentPages.SetContextAllowed(next.ContextEnabled);
        service.UseCodex(profile.Codex());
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
      if(auto&&profile.Codex()&&!CodexText.Installed)return;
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
          Label("ModelTip").Text=interim?p.Name()+" 首条已到，可直接选词。":"已用 "+p.Model+" 补全"+(ctx.Length>0?"，参考了上文。":"。");
          if(!interim&&!auto)FocusKeys();
        }
        Action<ModelReadings> first=null;
        first=early=>{
          if(!ct.IsCancellationRequested)
            Window.Dispatcher.BeginInvoke(new Action(()=>{if(!shown)Present(early,early.Best,true);}));
        };
        var effort=!auto&&p.DeepSeekPro?imeProThinking:Thinking.Off;
        var readings=await service.ExtendedReadings(p,original,ctx,useFull,ct,false,hidden,null,grammatical,null,engine,first,task,
          effort:effort,current:()=>profile==p);
        Present(readings,readings.Best,false);
      }catch(Exception ex){if(!ct.IsCancellationRequested&&!closing)Label("ModelTip").Text=ModelService.Error(ex);}
      finally{if(aiRequest==request){aiRequest=null;B("Expand").Content="智能补全";}}
    }
  }
}
