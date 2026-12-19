using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Automation;
using System.Windows.Input;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme{
  internal partial class PanelApp{
    const int TransHot=0x494;
    bool translateHot,userPicked,externalSelection,editingSettings,selecting,translating;
    string transKey="Ctrl + Alt + T",settingsFolder,returnPage,remembered="",rememberTarget="";
    DateTime lastEntry;
    DispatcherTimer idle;
    ModelProfile profile;
    ModelService service=new ModelService();
    CancellationTokenSource aiRequest,translationRequest,testRequest;
    TextBox sourceText,outputText;
    ComboBox providers,language;
    bool imeContext=true,imeAuto=true;
    const string ImeOptions=@"Software\EEVEE-IME";
    void LoadImeOptions(){
#if !CHECK
      try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ImeOptions)){
          if(options!=null){
            imeContext=(int)options.GetValue("ContextEpoch",1)!=0;
            imeAuto=(int)options.GetValue("AutoLocal",1)!=0;
          }
        }
      }catch{imeContext=imeAuto=false;}
#endif
      var contextOption=Get<CheckBox>("ImeContext");
      var autoOption=Get<CheckBox>("ImeAuto");
      contextOption.IsChecked=imeContext;
      autoOption.IsChecked=imeAuto;
      contextOption.Click+=(s,e)=>SaveImeOptions(contextOption.IsChecked==true,imeAuto,true);
      autoOption.Click+=(s,e)=>SaveImeOptions(imeContext,autoOption.IsChecked==true,false);
    }
    void SaveImeOptions(bool useContext,bool auto,bool reset){
      try{
#if !CHECK
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions)){
          if(reset)options.SetValue("ContextEpoch",useContext?Guid.NewGuid().GetHashCode()|1:0);
          options.SetValue("AutoLocal",auto?1:0);
        }
#endif
        imeContext=useContext;imeAuto=auto;
        Label("ProfileStatus").Text=auto&&!ModelService.Installed?"需要安装本机千问才能自动补全。":"系统输入法设置已保存，下一次输入时生效。";
      }catch{
        Get<CheckBox>("ImeContext").IsChecked=imeContext;
        Get<CheckBox>("ImeAuto").IsChecked=imeAuto;
        Label("ProfileStatus").Text="无法保存系统输入法选项。";
      }
    }

    bool HasKey=>profile.Provider>1||!string.IsNullOrWhiteSpace(profile.Secret);
    void InitAI(string folder){
      settingsFolder=folder;
      try{profile=ModelProfile.Load(folder);}catch{profile=ModelProfile.Preset(0);}
      providers=Get<ComboBox>("Provider");providers.ItemsSource=ModelProfile.Titles;
      language=Get<ComboBox>("Language");
      language.ItemsSource=new[]{"中英互译","简体中文","英语","日语","韩语","法语","德语","西班牙语","俄语","葡萄牙语","意大利语","繁体中文"};language.SelectedIndex=0;
      sourceText=Get<TextBox>("SourceText");outputText=Get<TextBox>("TranslationText");
      On("ModelMenu",Settings);On("Configure",()=>{Settings();if(profile.Local())providers.SelectedIndex=0;});On("SettingsBack",SettingsBack);
      On("TestModel",TestConnection);On("SaveModel",ApplyProfile);
      LoadImeOptions();
      On("ClearRecall",()=>{ClearMemory();SaveImeOptions(imeContext,imeAuto,true);Label("ProfileStatus").Text="已清除上屏记忆，输入框中的文字仍会作为前文。";});
      On("Expand",()=>Expand(false));
      On("Translate",TranslateSelected);On("TranslationBack",BackFromTranslation);
      On("TransClear",()=>{ResetTranslation();sourceText.Focus();});
      On("DoTranslate",()=>{if(translating)CancelTranslation();else TranslateNow();});
      On("Reverse",()=>{string t=outputText.Text;if(t.Length>2000){Label("TranslationStatus").Text="请分段翻译，单次限 2000 字符。";return;}sourceText.Text=t;language.SelectedIndex=0;sourceText.Focus();});
      On("CopyTranslation",()=>{try{Clipboard.SetText(outputText.Text);Note("译文已复制");}catch{Note("剪贴板正忙，请重试。");}});
      On("PasteBack",InsertTranslation);
      choices.PreviewMouseDown+=(s,e)=>userPicked=true;
      providers.SelectionChanged+=(s,e)=>{if(!editingSettings)PresetChanged();};
      Get<TextBox>("ApiBase").TextChanged+=(s,e)=>{if(!editingSettings){Get<PasswordBox>("ApiKey").Clear();SettingsEdited();Label("ProfileStatus").Text="地址已更改，请重新填写对应密钥。";}};
      Get<PasswordBox>("ApiKey").PasswordChanged+=(s,e)=>{if(!editingSettings&&currentPage=="SettingsPage")SettingsEdited();};
      Get<TextBox>("ModelId").TextChanged+=(s,e)=>{if(!editingSettings)SettingsEdited();};
      sourceText.TextChanged+=(s,e)=>SourceChanged();
      outputText.PreviewKeyDown+=(s,e)=>{if(translating)CancelTranslation();};
      outputText.TextChanged+=(s,e)=>UpdateTranslationButtons();
      language.SelectionChanged+=(s,e)=>SourceChanged();
      idle=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
      idle.Tick+=(s,e)=>{
        if((DateTime.UtcNow-lastEntry).TotalMinutes>=10)ClearMemory();
        if(service.Running&&(DateTime.UtcNow-service.LastUse).TotalMinutes>5)service.Release();
      };idle.Start();
      Window.ContentRendered+=(s,e)=>{
        if(system&&currentPage=="Compose"&&!HasKey&&!openedFirst){openedFirst=true;Settings();}
      };
      ModelHint();
    }
    bool openedFirst;
    void SettingsEdited(){
      testRequest?.Cancel();B("TestModel").IsEnabled=true;Label("ProfileStatus").Text="可点击测试连接，确认新设置。";
    }
    void ShutdownAI(){
      idle.Stop();CancelExpand();CancelTranslation();testRequest?.Cancel();
      if(translateHot)Native.UnregisterHotKey(hwnd,TransHot);
      service.Dispose();
    }
    void ModelHint(){
      B("Configure").Content=profile.Local()?"连接 OpenAI":"模型设置";
      Label("ActiveName").Text=HasKey?profile.Name()+"  ·  模型":"连接 OpenAI";
      B("ModelMenu").ToolTip=profile.Model+"  ·  更换模型与接口";
      Label("ModelTip").Text=!HasKey?"连接 OpenAI、DeepSeek 或其他兼容服务，开启智能补全和翻译。":
        profile.Auto?profile.Name()+" 会在停笔后补全。按 Ctrl + T 翻译所选候选。":
        "按 Ctrl + G 用 "+profile.Name()+" 补全整句，Ctrl + T 翻译。";
    }
    void Settings(){
      if(currentPage=="SettingsPage"){SettingsBack();return;}
      returnPage=currentPage=="TranslationPage"?"TranslationPage":"Compose";
      Page("SettingsPage");
      editingSettings=true;providers.SelectedIndex=profile.Provider;editingSettings=false;PresetChanged();
    }
    void SettingsBack(){
      Page(returnPage=="TranslationPage"?"TranslationPage":"Compose");
      if(currentPage=="TranslationPage"){TranslationHint();UpdateTranslationButtons();}
      if(!profile.Local()&&!imeAuto)service.Release();
    }
    void PresetChanged(){
      testRequest?.Cancel();B("TestModel").IsEnabled=true;
      int i=providers.SelectedIndex;if(i<0)return;
      var p=profile.Provider==i?profile:ModelProfile.Preset(i);
      editingSettings=true;
      Get<TextBox>("ApiBase").IsReadOnly=i!=2;Get<TextBox>("ApiBase").Text=p.Base;
      Get<TextBox>("ModelId").Text=p.Model;Get<TextBox>("ModelId").IsReadOnly=p.Local();
      Get<PasswordBox>("ApiKey").Password=p.Secret??"";
      Get<CheckBox>("Automatic").IsChecked=p.Auto;Get<CheckBox>("Remember").IsChecked=p.Recall;
      editingSettings=false;
      Show("ApiFields",!p.Local());Show("LocalInfo",p.Local());
      Label("LocalInfo").Text=ModelService.Installed?"已找到 Qwen3-8B。首次使用会加载约 5 GB 权重，空闲 5 分钟释放显存。":"当前文件夹未安装本机千问。可切换至 OpenAI 或 DeepSeek。";
      Label("DataUse").Text=p.Local()?"补全和翻译均在本机运行。切换输入框会清除系统输入法的上屏记忆。":
        "系统候选条仅在按 Ctrl + G 时向此服务发送拼音、参考候选和启用的前文。面板补全和翻译也使用此服务，可能产生费用。";
      Label("ProfileStatus").Text=i==2?"兼容 Chat Completions，可填写 /v1 或完整请求地址。":i==0?"使用 OpenAI API 密钥。保存后才会启用。":"";

    }
    ModelProfile ReadSettings(){
      int i=providers.SelectedIndex;
      var p=ModelProfile.Preset(i);
      p.Base=Get<TextBox>("ApiBase").Text.Trim();p.Model=Get<TextBox>("ModelId").Text.Trim();
      p.Secret=Get<PasswordBox>("ApiKey").Password.Trim();
      p.Auto=Get<CheckBox>("Automatic").IsChecked==true;
      p.Recall=Get<CheckBox>("Remember").IsChecked==true;
      p.Validate();
      if(p.Local()&&!ModelService.Installed)throw new InvalidOperationException("请先准备本地模型文件，或选择 API 服务。");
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
        var next=ReadSettings();next.Save(settingsFolder);profile=next;
        testRequest?.Cancel();ClearMemory();if(!profile.Local()&&!imeAuto)service.Release();
        SettingsBack();ModelHint();Note("已启用 "+profile.Name());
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
      if(remembered.Length>180)remembered=remembered.Substring(remembered.Length-180);
      lastEntry=DateTime.UtcNow;rememberTarget=TargetName(t);
    }
    void CancelExpand(){
      aiRequest?.Cancel();aiRequest=null;
      B("Expand").Content="智能补全";
    }
    async void Expand(bool auto){
      if(currentPage!="Compose"||keys.Text.Trim().Length==0)return;
      if(!HasKey){if(!auto)Settings();return;}
      if(!auto&&aiRequest!=null&&B("Expand").Content.ToString()=="停止"){CancelExpand();ModelHint();return;}
      CancelExpand();var request=aiRequest=new CancellationTokenSource();var ct=request.Token;
      try{
        if(auto)await Task.Delay(profile.Local()?370:720,ct);
        while(busy)await Task.Delay(20,ct);
        if(ct.IsCancellationRequested||closing||auto&&userPicked)return;
        B("Expand").Content="停止";
        var p=profile;var original=keys.Text.Trim();
        var ctx=(Memory(target)+"\n"+context.Text.Trim()).Trim();
        string note=p.Local()&&!service.Running?"正在加载本机 Qwen3-8B，首次需要几秒…":"正在用 "+p.Name()+" 补全整句…";
        Label("ModelTip").Text=note;
        var candidates=choices.Items.Cast<Candidate>().ToList();
        var hints=candidates.Where(c=>c.Kind!="个人"&&c.Kind!="原文").Select(c=>c.Text).Take(3).ToArray();
        var guesses=await service.Expand(p,original,ctx,hints,full,ct);
        if(ct.IsCancellationRequested||closing||currentPage!="Compose"||keys.Text.Trim()!=original)return;
        if(auto&&userPicked){ModelHint();return;}
        var merged=new List<Candidate>();
        Action<string,string> add=(str,kind)=>{
          if(merged.Count==3||merged.Any(c=>c.Text==str))return;
          merged.Add(new Candidate{Text=str,Kind=kind,Number=(merged.Count+1).ToString()});
        };
        foreach(var c in candidates.Where(c=>c.Kind=="个人"))add(c.Text,c.Kind);
        foreach(var g in guesses)add(g,p.Name());
        foreach(var c in candidates)add(c.Text,c.Kind);
        choices.ItemsSource=merged;choices.SelectedIndex=0;choices.ScrollIntoView(merged[0]);
        B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
        Label("Caption").Text="整句候选";
        Label("ModelTip").Text="已用 "+p.Model+" 补全"+(ctx.Length>0?"，参考了上文。":"。");
        if(!auto)FocusKeys();
      }catch(Exception ex){if(!ct.IsCancellationRequested&&!closing)Label("ModelTip").Text=ModelService.Error(ex);}
      finally{if(aiRequest==request){aiRequest=null;B("Expand").Content="智能补全";}}
    }
    void TranslateSelected(){
      if(currentPage=="TranslationPage"){BackFromTranslation();return;}
      if(currentPage=="SettingsPage"&&returnPage=="TranslationPage"){SettingsBack();return;}
      if(currentPage!="Compose"){externalSelection=false;OpenTranslation("",false);return;}
      string txt=Selected()??keys.Text.Trim();
      if(keys.Text.Any(c=>c>=0x4e00&&c<=0x9fff)||keys.Text.Contains(" ")&&keys.Text.Any(c=>c>='A'&&c<='Z'))txt=keys.Text.Trim();
      externalSelection=false;OpenTranslation(txt,txt.Length>0);
    }
    static string Selection(Native.Target t){
      try{
        if(t==null||Native.GetForegroundWindow()!=t.Window)return "";
        var el=AutomationElement.FocusedElement;
        if(el==null||el.Current.IsPassword||el.Current.ProcessId!=t.Process)return "";
        for(int depth=0;depth<5&&el!=null;depth++){
          if(el.Current.IsPassword||el.Current.ProcessId!=t.Process)return "";
          object pattern;
          if(el.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
            var ranges=((TextPattern)pattern).GetSelection();
            if(ranges!=null&&ranges.Length==1){
              var text=ranges[0].GetText(2001);
              if(!string.IsNullOrWhiteSpace(text))return text;
            }
            if(el.Current.ControlType==ControlType.Edit)return "";
          }
          if(el.Current.ControlType==ControlType.Window)break;
          el=TreeWalker.ControlViewWalker.GetParent(el);
        }
        return "";
      }catch{return "";}
    }
    async void SelectionTranslation(){
      if(selecting||transferring||closing)return;
      if(Native.GetForegroundWindow()==hwnd){
        if(currentPage=="TranslationPage")TranslateNow();else TranslateSelected();
        return;
      }
      selecting=true;
      try{
        var t=Native.Capture(hwnd);var active=Native.GetForegroundWindow();
        var read=Task.Run(()=>Selection(t));
        string txt=await Task.WhenAny(read,Task.Delay(750))==read?await read:"";
        if(closing||Native.GetForegroundWindow()!=active)return;
        var again=Native.Capture(hwnd);
        if(t!=null&&(again==null||t.Window!=again.Window||t.Process!=again.Process||t.Focus!=again.Focus))return;
        target=t;externalSelection=true;
        keys.Clear();context.Clear();ContextVisible(false);Page("TranslationPage");
        Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();Native.SetForegroundWindow(hwnd);
        OpenTranslation(txt,txt.Trim().Length>0);
        if(txt.Trim().Length==0)Label("TranslationStatus").Text="未获取到选中文字，请粘贴原文后点击翻译。";
      }finally{selecting=false;}
    }
    void ResetTranslation(){CancelTranslation();sourceText.Clear();outputText.Clear();}
    void BackFromTranslation(){
      bool hide=externalSelection;
      externalSelection=false;ResetTranslation();
      if(hide){Dismiss();return;}
      if(keys.Text.Length>0&&choices.Items.Count>0&&!busy){
        currentPage="Compose";Show("TranslationPage",false);Show("Compose",true);
        if(Label("Caption").Text!="整句候选")ModelHint();FocusKeys();
      }else Page("Compose");
    }
    void TranslationHint(){Label("TranslationStatus").Text=HasKey?profile.Model+"  ·  "+(profile.Local()?"仅本机处理":"仅向所选服务发送原文"):"请先在模型设置中连接 API。";}
    void CancelTranslation(){
      translationRequest?.Cancel();translationRequest=null;
      translating=false;B("DoTranslate").Content="翻译";
      if(sourceText!=null)UpdateTranslationButtons();
    }
    void UpdateTranslationButtons(){
      bool valid=!string.IsNullOrWhiteSpace(outputText.Text)&&!translating;
      B("CopyTranslation").IsEnabled=B("Reverse").IsEnabled=valid;
      Show("OutputTip",outputText.Text.Length==0);
      Show("PasteBack",target!=null);
      bool single=outputText.Text.Length<=300&&!outputText.Text.Any(char.IsControl);
      B("PasteBack").IsEnabled=valid&&single;
      B("PasteBack").ToolTip=single?"核对原窗口后填入，可能替换原有选区":"多行或长译文请复制粘贴";
      B("DoTranslate").IsEnabled=translating||!string.IsNullOrWhiteSpace(sourceText.Text);
    }
    void SourceChanged(){
      CancelTranslation();outputText.Clear();TranslationHint();
      Show("SourceTip",sourceText.Text.Length==0);UpdateTranslationButtons();
    }
    void OpenTranslation(string text,bool run){
      Page("TranslationPage");ResetTranslation();
      sourceText.Text=text.Length<=2000?text:"";Footer();SourceChanged();
      sourceText.Focus();sourceText.CaretIndex=sourceText.Text.Length;
      if(text.Length>2000){Label("TranslationStatus").Text="选区超过 2000 个字符，请分段翻译。";return;}
      if(run&&HasKey)TranslateNow();
      else if(!HasKey)Label("TranslationStatus").Text="点左上角设置模型，原文会保留在这里。";
    }
    async void TranslateNow(){
      if(currentPage!="TranslationPage"||sourceText.Text.Trim().Length==0)return;
      if(!HasKey){Settings();return;}
      CancelTranslation();var req=translationRequest=new CancellationTokenSource();
      outputText.Clear();translating=true;B("DoTranslate").Content="停止";UpdateTranslationButtons();
      Label("TranslationStatus").Text=profile.Local()&&!service.Running?"正在加载本机千问，首次需要几秒…":"正在用 "+profile.Name()+" 翻译…";
      try{
        var result=await service.Translate(profile,sourceText.Text.Trim(),language.SelectedItem.ToString(),req.Token);
        if(req.IsCancellationRequested||closing)return;
        outputText.Text=result;
        Label("TranslationStatus").Text=profile.Model+"  ·  "+(result.Length>300||result.Any(char.IsControl)?"长译文请复制使用":"翻译完成，可编辑译文");
      }catch(Exception ex){if(!req.IsCancellationRequested&&!closing)Label("TranslationStatus").Text=ModelService.Error(ex);}
      finally{if(translationRequest==req)CancelTranslation();}
    }
    async void InsertTranslation(){
      if(transferring||target==null||translating||!B("PasteBack").IsEnabled)return;
      transferring=true;var t=target;var text=outputText.Text;
      target=null;Window.Hide();bool ok=false;
      try{ok=await Native.Insert(t,text);}catch{}finally{transferring=false;}
      if(ok){ResetTranslation();keys.Clear();context.Clear();externalSelection=false;Page("Compose");Footer();}
      else{Window.Show();Window.Activate();Footer();UpdateTranslationButtons();Label("TranslationStatus").Text="未能回填，请复制译文。";}
    }
  }
}
