using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Reflection;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

[assembly: AssemblyTitle("EEVEE输入法")]
[assembly: AssemblyDescription("本地拼音与首字母输入助手")]
[assembly: AssemblyVersion("2.2.1.0")]
namespace EeveeIme{
  internal static class Program{
    [STAThread]static int Main(string[] args){
      try{
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
#if CHECK
        return Checks.Run(app);
#else
        bool first,background=args.Contains("--ime");
        using(var guard=new Mutex(true,@"Local\EeveeIme_TS_221_B27D",out first))
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\EeveeIme_ShowTS_221_B27D")){
          if(!first){if(!background)signal.Set();return 0;}
          var newFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
          var userModel=Path.Combine(newFolder,"llm");
          if(!ModelService.Installed&&File.Exists(Path.Combine(userModel,"llama-server.exe")))ModelService.Folder=userModel;
          string previous=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JianYu","AI");
          if(!File.Exists(ModelProfile.SettingsPath(newFolder))&&File.Exists(ModelProfile.SettingsPath(previous))&&!File.Exists(Path.Combine(newFolder,".migrated"))){
            try{
              var p=ModelProfile.Load(previous);
              p.Auto=false;p.Recall=false;
              p.Save(newFolder);File.WriteAllText(Path.Combine(newFolder,".migrated"),"1");
            }catch{}
          }
          var root=new PanelApp(newFolder,true);
          var handle=ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>app.Dispatcher.BeginInvoke(new Action(root.Reveal)),null,-1,false);
          app.MainWindow=root.Window;
          new WindowInteropHelper(root.Window).EnsureHandle();
          root.StartIme();
          if(!background)root.Window.Show();
          int code=app.Run();
          handle.Unregister(null);
          return code;
        }
#endif
      }catch(Exception e){
#if CHECK
        Console.WriteLine(e.ToString());
#else
        if(!args.Contains("--ime"))MessageBox.Show("EEVEE输入法启动失败。请将整个文件夹解压后再试。\n"+e.GetBaseException().Message,"EEVEE输入法");
#endif
        return 1;
      }
    }
  }
  internal partial class PanelApp{
    public readonly Window Window;
    internal T Get<T>(string name) where T:FrameworkElement{return (T)Window.FindName(name);}
    Button B(string id)=>Get<Button>(id);
    TextBlock Label(string id)=>Get<TextBlock>(id);
    bool Visible(string id)=>Get<FrameworkElement>(id).Visibility==Visibility.Visible;
    void Show(string id,bool show)=>Get<FrameworkElement>(id).Visibility=show?Visibility.Visible:Visibility.Collapsed;
    void On(string id,Action action){B(id).Click+=(sender,e)=>action();}
    readonly MemoryBook memory;
    Language engine;
    readonly TextBox keys,context,newKey,newText;
    readonly ListBox choices,entries;
    readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    readonly DispatcherTimer clearNote=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
    CancellationTokenSource pending;
    Forms.NotifyIcon tray;
    Native.Target target;
    IntPtr hwnd;
    bool full=false,ready=false,busy=false,closing=false,registered=false,transferring=false,fromEdit=false;
    string shortcut="Ctrl + Alt + J";
    string currentPage="Compose";
    const int HotId=0x493;
    readonly bool system;
    public PanelApp(string folder,bool enable){
      system=enable;
      memory=new MemoryBook(folder);
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
        Window=(Window)XamlReader.Load(stream);
      keys=Get<TextBox>("Keys");context=Get<TextBox>("Context");newKey=Get<TextBox>("NewKey");newText=Get<TextBox>("NewText");
      choices=Get<ListBox>("Options");entries=Get<ListBox>("Entries");
      InitAI(folder);
      Get<Grid>("TitleArea").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();};
      Window.SourceInitialized+=(s,e)=>{hwnd=new WindowInteropHelper(Window).Handle;if(system)Attach();};
      Window.Closed+=(s,e)=>{
        closing=true;pending?.Cancel();clearNote.Stop();StopIme();ShutdownAI();
        if(registered)Native.UnregisterHotKey(hwnd,HotId);
        if(tray!=null){tray.Visible=false;tray.Dispose();}
        if(gate.Wait(0))engine?.Dispose();
      };
      clearNote.Tick+=(s,e)=>{clearNote.Stop();Footer();};
      Window.Loaded+=(s,e)=>{FocusKeys();if(memory.Problem!=null)Note(memory.Problem);};
      Window.PreviewKeyDown+=KeyPress;
      On("Quit",Window.Close);On("Hide",Dismiss);On("Help",()=>Page(currentPage=="HelpPage"?"Compose":"HelpPage"));
      On("Book",()=>{if(currentPage=="DictionaryPage")Page("Compose");else OpenBook(false);});
      On("Back",()=>Page("Compose"));On("HelpBack",()=>Page("Compose"));
      On("Initials",()=>Mode(false));On("Pinyin",()=>Mode(true));
      On("ContextButton",()=>ContextVisible(!Visible("ContextPanel")));
      On("UseContext",FocusKeys);On("Clear",()=>{keys.Clear();FocusKeys();});
      On("Confirm",()=>Confirm(false));On("Copy",()=>Copy(Selected()));
      On("Edit",()=>OpenBook(true));On("Save",Save);On("Delete",Delete);On("NewEntry",ClearEntry);
      On("Example1",()=>Example(Label("Key1").Text,""));
      On("Example2",()=>Example(full?"gujia":"gj","这只股票的"));
      On("Example3",()=>Example(Label("Key3").Text,""));
      keys.TextChanged+=(s,e)=>Refresh(true);
      context.TextChanged+=(s,e)=>{Show("ContextHint",string.IsNullOrEmpty(context.Text));Refresh(true);};
      choices.PreviewMouseDoubleClick+=(s,e)=>{if(choices.SelectedIndex>=0){e.Handled=true;Confirm(false);}};
      choices.PreviewMouseLeftButtonUp+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(FocusKeys));
      entries.SelectionChanged+=(s,e)=>{
        if(entries.SelectedIndex<0)return;
        var p=(KeyValuePair<string,string>)entries.SelectedItem;
        newKey.Text=p.Key;newText.Text=p.Value;B("Delete").IsEnabled=true;
      };
      Mode(false);Footer();Window.Dispatcher.BeginInvoke(new Action(InitModel));
    }
    async void InitModel(){
      try{
        var model=await Task.Run(()=>new Language());
        if(closing){model.Dispose();return;}
        engine=model;Label("EngineState").Text="本地 AI";
      }catch(Exception ex){
        Label("EngineState").Text="仅词库";
        Get<System.Windows.Shapes.Ellipse>("EngineDot").Fill=Brushes.DarkOrange;
        Label("EngineState").ToolTip=ex.GetBaseException().Message;
        Note("模型加载失败，请检查 runtime 和 model 目录。");
      }
      ready=true;Refresh(true);
    }
    void Attach(){
      HwndSource.FromHwnd(hwnd).AddHook((IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled)=>{
        if(msg==0x312&&wp.ToInt32()==TransHot){
          handled=true;
          if(!transferring)Window.Dispatcher.BeginInvoke(new Action(SelectionTranslation));
          return IntPtr.Zero;
        }
        if(msg==0x312&&wp.ToInt32()==HotId){
          handled=true;
          if(!transferring)Window.Dispatcher.BeginInvoke(new Action(ActivateForInput));
        }
        return IntPtr.Zero;
      });
      registered=Native.RegisterHotKey(hwnd,HotId,0x4003,0x4a);
      if(!registered){registered=Native.RegisterHotKey(hwnd,HotId,0x4003,0x20);shortcut=registered?"Ctrl + Alt + Space":"快捷键被占用";}
      translateHot=Native.RegisterHotKey(hwnd,TransHot,0x4003,0x54);
      if(!translateHot){translateHot=Native.RegisterHotKey(hwnd,TransHot,0x4003,0x59);transKey=translateHot?"Ctrl + Alt + Y":"翻译热键被占用";}
      var menu=new Forms.ContextMenuStrip();
      menu.Items.Add("打开EEVEE输入法",null,(s,e)=>Reveal());
      menu.Items.Add("系统输入法帮助",null,(s,e)=>{Reveal();Page("HelpPage");});
      menu.Items.Add("翻译",null,(s,e)=>{Reveal();OpenTranslation("",false);});
      menu.Items.Add("大模型设置",null,(s,e)=>{Reveal();Settings();});
      menu.Items.Add("个人词库",null,(s,e)=>{Reveal();OpenBook(false);});
      menu.Items.Add("退出",null,(s,e)=>Window.Close());
      tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Text="EEVEE输入法   "+shortcut,ContextMenuStrip=menu,Visible=true};
      tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Reveal();};
      Label("Shortcut").Text=shortcut;
      Footer();
    }
    public void ActivateForInput(){
      if(Native.GetForegroundWindow()==hwnd&&Window.IsVisible){Dismiss();return;}
      externalSelection=false;ResetTranslation();
      target=Native.Capture(hwnd);
      context.Clear();Show("ContextPanel",false);B("ContextButton").Content="＋ 添加上文";
      keys.Clear();
      Display();
      if(target==null)Note("未检测到可用的目标窗口，可以复制所选文字。");
    }
    public void Reveal(){target=null;externalSelection=false;ResetTranslation();Display();}
    void Display(){
      if(closing)return;
      Page("Compose");Footer();Refresh();Window.Show();Window.WindowState=WindowState.Normal;
      Window.Activate();Native.SetForegroundWindow(hwnd);FocusKeys();keys.SelectAll();
    }
    void Dismiss(){
      if(!system||!registered&&tray==null)return;
      externalSelection=false;ResetTranslation();
      var t=target;target=null;Window.Hide();
      keys.Clear();context.Clear();ContextVisible(false);Page("Compose");
      if(t!=null&&Native.IsWindow(t.Window))Native.SetForegroundWindow(t.Window);
    }
    void FocusKeys(){
      if(!Window.IsVisible||currentPage!="Compose")return;
      keys.Focus();Keyboard.Focus(keys);
    }
    void Footer(){
      string note=target!=null?"回填目标   "+target.App:(registered||!system?"划词翻译  "+transKey:"全局快捷键不可用，可以复制所选文字");
      Label("Shortcut").Text="输入  "+shortcut;
      Label("Note").Text=note;
      B("Confirm").Content=target!=null?"填入原窗口":"复制所选";
      Show("Copy",target!=null);
    }
    void Note(string message){
      Label("Note").Text=message;clearNote.Stop();clearNote.Start();
    }
    void Page(string name){
      if(name!="Compose"){pending?.Cancel();CancelExpand();}
      if(name!="TranslationPage")CancelTranslation();
      if(currentPage=="TranslationPage"&&name!="TranslationPage"&&name!="SettingsPage"){ResetTranslation();externalSelection=false;}
      if(name!="SettingsPage"){testRequest?.Cancel();Get<PasswordBox>("ApiKey").Clear();}
      currentPage=name;
      foreach(var id in new[]{"Compose","DictionaryPage","HelpPage","TranslationPage","SettingsPage"})Show(id,id==name);
      if(name=="Compose"){Examples();Refresh();FocusKeys();}
      if(name=="HelpPage")Label("HelpText").Text=
        "系统输入法  ·  Win + 空格切到 EEVEE输入法，直接键入拼音。\n"+
        "空格或数字 1–3 上屏，回车保留字母，Esc 取消，Tab 切换全拼。\n"+
        "默认参考光标前文字和最近上屏，停顿后用本机千问补全。\n"+
        "Ctrl + G 使用所选服务及前文，Ctrl + T 本机翻译，Shift + 空格切换中英文。\n\n"+
        "选中文字后按 "+transKey+" 翻译。若未取得选区，请粘贴原文。\n"+
        "Ctrl + T   翻译候选        Ctrl + G   智能补全整句\n"+
        "先点要输入的文本框，再按 "+shortcut+" 唤出EEVEE输入法。\n"+
        "直接打开EEVEE输入法时，确认会把所选文字复制到剪贴板。\n\n"+
        "↑ ↓ 或 Tab   切换候选        空格或回车   确认\n"+
        "Alt + 1 / 2 / 3   直接选用对应候选\n"+
        "Ctrl + Enter   保留原文        Ctrl + E   修改并记住\n"+
        "Ctrl + M   切换拼音模式        Esc   返回或收起\n\n"+
        "按住 Shift 再按空格可输入分隔空格。全拼可以用单引号分词。\n"+
        "点右上角的减号隐藏到系统托盘，点关闭按钮退出。";
    }
    void ContextVisible(bool visible){
      Show("ContextPanel",visible);B("ContextButton").Content=visible?"移除上文":"＋ 添加上文";
      if(visible)context.Focus();else{context.Clear();FocusKeys();}
    }
    void Example(string key,string hint){
      ContextVisible(!string.IsNullOrEmpty(hint));context.Text=hint;keys.Text=key;FocusKeys();keys.SelectAll();
    }
    void Examples(){
      Label("Key1").Text=full?"nihaoshijie":"jtwsyqcfm";
      Label("Key2").Text=full?"gujia":"gj";
      Label("Word1").Text=full?"你好世界":"今天晚上一起吃饭吗？";
      string mapped;
      bool personal=memory.Snapshot().TryGetValue("shlx",out mapped)&&!full;
      Label("Key3").Text=personal?"shlx":full?"woxiangqulvyou":"jttqzmy";
      Label("ExampleWord").Text=personal?mapped:full?"我想去旅游":"今天天气怎么样";
    }
    void Mode(bool p){
      full=p;
      foreach(string id in new[]{"Initials","Pinyin"}){
        bool active=(id=="Pinyin")==p;
        B(id).Background=active?Brushes.White:Brushes.Transparent;
        B(id).Foreground=active?(Brush)Window.FindResource("Blue"):Brushes.SlateGray;
        B(id).FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
      }
      Label("Placeholder").Text=full?"输入全拼，例如 nihaoshijie":"输入首字母，例如 jtwsyqcfm";
      Examples();Refresh();FocusKeys();
    }
    async void Refresh(bool edited=false){
      if(closing)return;
      CancelExpand();
      pending?.Cancel();
      if(currentPage!="Compose")return;
      var source=new CancellationTokenSource();
      pending=source;var token=source.Token;
      string raw=keys.Text.Trim(),ctx=context.Text;
      bool empty=raw.Length==0,isFull=full;
      B("Confirm").IsEnabled=B("Copy").IsEnabled=false;
      choices.SelectedIndex=-1;choices.ItemsSource=null;busy=!empty;
      Show("Placeholder",keys.Text.Length==0);Show("Clear",!empty);
      Show("Examples",empty);Show("Options",!empty);Show("Edit",!empty);Show("Expand",!empty);
      userPicked=false;ModelHint();B("Expand").IsEnabled=ready&&!empty;
      Label("Caption").Text=empty?"点一个例子试试":ready?"正在补全…":"正在加载模型…";
      B("Edit").IsEnabled=!empty;
      if(empty||!ready)return;
      var snapshot=memory.Snapshot();
      List<Candidate> result;
      try{
        await Task.Delay(48,token);
        await gate.WaitAsync(token);
        try{
          result=await Task.Run(()=>Lexicon.Guess(raw,ctx,isFull,snapshot,engine,token),token);
        }finally{gate.Release();}
      }catch(OperationCanceledException){return;}
       catch(Exception ex){
        if(token.IsCancellationRequested)return;
        result=Lexicon.Guess(raw,ctx,isFull,snapshot,null,token);
        Note("本次未能补全，已保留原文。");Label("EngineState").ToolTip=ex.GetBaseException().Message;
      }
      if(token.IsCancellationRequested||closing)return;
      busy=false;choices.ItemsSource=result;
      choices.SelectedIndex=result.Count==0?-1:0;
      if(result.Count>0)choices.ScrollIntoView(result[0]);
      B("Confirm").IsEnabled=B("Copy").IsEnabled=result.Count>0;
      Label("Caption").Text=ctx.Length>0?"结合上文的候选":"候选";
      if(edited&&aiRequest==null&&profile.Auto&&raw.Length>=3&&result.Count>0&&result[0].Kind!="个人"&&raw.Any(char.IsLetter)&&!raw.All(c=>char.IsUpper(c)||char.IsDigit(c)))Expand(true);
    }
    string Selected(){return (choices.SelectedItem as Candidate)?.Text;}
    void Move(int n){
      if(choices.Items.Count<1)return;
      userPicked=true;
      choices.SelectedIndex=(choices.SelectedIndex+n+choices.Items.Count)%choices.Items.Count;
      choices.ScrollIntoView(choices.SelectedItem);FocusKeys();
    }
    void KeyPress(object s,KeyEventArgs e){
      Key key=e.Key==Key.System?e.SystemKey:e.Key;
      var mods=Keyboard.Modifiers;
      if(key==Key.Escape){
        e.Handled=true;if(currentPage=="TranslationPage"){BackFromTranslation();return;}
        if(currentPage=="SettingsPage"){SettingsBack();return;}
        if(currentPage!="Compose")Page("Compose");
        else if(context.IsKeyboardFocusWithin)FocusKeys();else Dismiss();return;
      }
      if(key==Key.F1){Page(currentPage=="HelpPage"?"Compose":"HelpPage");e.Handled=true;return;}
      if(currentPage=="TranslationPage"&&key==Key.Enter&&mods==ModifierKeys.Control){e.Handled=true;TranslateNow();return;}
      if(currentPage=="Compose"&&key==Key.T&&mods==ModifierKeys.Control){e.Handled=true;TranslateSelected();return;}
      if(currentPage=="Compose"&&key==Key.G&&mods==ModifierKeys.Control){e.Handled=true;Expand(false);return;}
      if(currentPage=="DictionaryPage"){
        if(key==Key.Enter&&mods==ModifierKeys.Control){e.Handled=true;Save();}
        return;
      }
      if(currentPage!="Compose")return;
      if(context.IsKeyboardFocusWithin){
        if(key==Key.Enter&&InputMethod.Current.ImeState!=InputMethodState.On){e.Handled=true;FocusKeys();}
        return;
      }
      if(mods==ModifierKeys.Control&&key==Key.M){e.Handled=true;Mode(!full);return;}
      if(mods==ModifierKeys.Control&&key==Key.E&&keys.Text.Trim().Length>0){e.Handled=true;OpenBook(true);return;}
      if(mods==ModifierKeys.Alt&&key>=Key.D1&&key<=Key.D3){
        e.Handled=true;
        int at=(int)key-(int)Key.D1;
        if(at<choices.Items.Count&&!e.IsRepeat){choices.SelectedIndex=at;Confirm(false);}return;
      }
      if(!keys.IsKeyboardFocusWithin&&!choices.IsKeyboardFocusWithin)return;
      if((key==Key.Down||key==Key.Up||key==Key.Tab)&&choices.Items.Count>0){
        e.Handled=true;Move(key==Key.Up||mods==ModifierKeys.Shift?-1:1);return;
      }
      if((key==Key.Enter||key==Key.Space)&&mods==ModifierKeys.None||key==Key.Enter&&mods==ModifierKeys.Control){
        e.Handled=true;if(!e.IsRepeat)Confirm(mods==ModifierKeys.Control);
      }
    }
    bool Copy(string txt){
      if(string.IsNullOrEmpty(txt))return false;
      try{Clipboard.SetText(txt);Note("已复制到剪贴板");FocusKeys();keys.SelectAll();return true;}
      catch{Note("剪贴板正忙，请再试一次。");return false;}
    }
    async void Confirm(bool raw){
      if(transferring||closing)return;
      if(busy&&!raw){
        var generation=pending;
        for(int i=0;i<140&&busy&&generation==pending;i++)await Task.Delay(15);
        if(generation!=pending||busy||closing||transferring||currentPage!="Compose"||!Window.IsActive)return;
      }
      var txt=raw?keys.Text:Selected();if(string.IsNullOrWhiteSpace(txt))return;
      CancelExpand();
      if(target==null){if(Copy(txt))Remember(txt,null);ModelHint();return;}
      transferring=true;
      var anchor=target;target=null;Window.Hide();
      bool ok=false;
      try{ok=await Native.Insert(anchor,txt);}catch{ok=false;}
      transferring=false;
      if(ok){
        Remember(txt,anchor);
        keys.Clear();context.Clear();ContextVisible(false);Footer();
      }else{
        Display();Note("目标焦点已变化或无法填入，请点「复制所选」。");
      }
    }
    void OpenBook(bool edit){
      fromEdit=edit;
      Page("DictionaryPage");
      Label("DictTitle").Text=edit?"修改并记住":"个人词库";
      Label("BookHint").Text=memory.Problem??"只在本机保存你主动添加的内容。相同缩写会更新已有记录。";
      entries.ItemsSource=memory.Snapshot().OrderBy(p=>p.Key).ToList();
      ClearEntry();
      if(edit){
        newKey.Text=Lexicon.Normalize(keys.Text);newText.Text=Selected()??"";
        newText.Focus();newText.SelectAll();
      }
    }
    void ClearEntry(){entries.SelectedIndex=-1;newKey.Clear();newText.Clear();B("Delete").IsEnabled=false;newKey.Focus();}
    void Save(){
      try{
        memory.Save(Lexicon.Normalize(newKey.Text),newText.Text);
        if(fromEdit)Page("Compose");else OpenBook(false);
        Note("已保存到本机，下次优先使用。");
      }catch(Exception e){Label("BookHint").Text=e.Message;}
    }
    void Delete(){
      if(entries.SelectedIndex<0)return;
      var selected=(KeyValuePair<string,string>)entries.SelectedItem;
      if(MessageBox.Show(Window,"要删除「"+selected.Key+"」这条记录吗？","删除词条",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
      try{memory.Save(selected.Key,null);OpenBook(false);Note("已删除词条");}
      catch(Exception e){Label("BookHint").Text=e.Message;}
    }
  }
}
