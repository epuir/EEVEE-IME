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
[assembly: AssemblyVersion("2.95.2.0")]
namespace EeveeIme{
  internal static class Program{
    [STAThread]static int Main(string[] args){
      try{
        if(args.Length>0&&args[0]=="--task")return PanelApp.RequestTask(args);
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        if(args.Length==1&&args[0]=="--task-host"){
#if CHECK
          string root=Environment.GetEnvironmentVariable("EEVEE_HOST_CHECK_DIR");
          if(string.IsNullOrEmpty(root)||!Guid.TryParseExact(Environment.GetEnvironmentVariable("EEVEE_TEST_INSTANCE"),"N",out _))return 5;
#else
          string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
#endif
          return TaskHost.Run(app,root);
        }
#if CHECK
        return Checks.Run(app);
#else
        if(args.Length==2&&args[0]=="--resume-chat")return PanelApp.ResumeSavedTurn(args[1]);
        bool login=args.Length==1&&args[0]==TerminalLoginLink.Argument;
        bool terminal=args.Length==1&&args[0]==TerminalLink.Argument;
        bool first,background=login||args.Contains("--ime"),restart=false;
        int code;
        var exe=Assembly.GetExecutingAssembly().Location;
        using(var guard=new Mutex(true,@"Local\EeveeIme_TS_221_B27D",out first))
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\EeveeIme_ShowTS_221_B27D")){
          using var terminalSignal=new EventWaitHandle(false,EventResetMode.AutoReset,TerminalLink.SignalName);
          if(!first){
            if(login)return PanelApp.ForwardTerminalLogin();
            if(terminal)terminalSignal.Set();
            else if(!background)signal.Set();
            return 0;
          }
          var newFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
          var userModel=Path.Combine(newFolder,"llm");
          if(!ModelService.Installed&&File.Exists(Path.Combine(userModel,"llama-server.exe")))ModelService.Folder=userModel;
          // An imported JianYu API profile stays available as an alternative
          // without changing a new EEVEE user's selected provider.
          PanelApp.InitializeDefaults(newFolder);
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
          var terminalHandle=ThreadPool.RegisterWaitForSingleObject(terminalSignal,(o,t)=>app.Dispatcher.BeginInvoke(new Action(root.RevealTerminal)),null,-1,false);
          app.MainWindow=root.Window;
          new WindowInteropHelper(root.Window).EnsureHandle();
          root.StartIme();
          if(login)root.QueueTerminalLogin();
          // The installer leaves a visible settings or input window alone.
          // Finish a deferred update once the panel is hidden and backfill ends.
          var deferred=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
          root.Window.IsVisibleChanged+=(s,e)=>{
            if(root.Window.IsVisible)deferred.Stop();else deferred.Start();
          };
          root.LastDiscussionClosed+=()=>{if(!root.Window.IsVisible)deferred.Start();};
          LongResultWindow.LastClosed+=()=>{if(!root.Window.IsVisible)deferred.Start();};
          deferred.Tick+=(s,e)=>{
            if(root.Window.IsVisible||root.Transferring||root.InDiscussion||LongResultWindow.InUse)return;
            deferred.Stop();
            try{
              if(!File.Exists(Path.Combine(Path.GetDirectoryName(exe),"EeveeLive.v1")))return;
              var disk=AssemblyName.GetAssemblyName(exe);
              var loaded=Assembly.GetExecutingAssembly().GetName();
              if(disk.Name==loaded.Name&&disk.Version>loaded.Version){
                restart=true;root.Window.Close();
              }
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(BadImageFormatException){}
          };
          if(terminal)root.RevealTerminal();
          else if(!background)root.Window.Show();
          code=app.Run();
          deferred.Stop();handle.Unregister(null);terminalHandle.Unregister(null);
        }
        if(restart)System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,"--ime"){
          WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=true
        });
        return code;
#endif
      }catch(Exception e){
#if CHECK
        Console.WriteLine(e.ToString());
#else
        if(!args.Contains("--ime")&&!args.Contains(TerminalLoginLink.Argument))MessageBox.Show("EEVEE输入法启动失败。请将整个文件夹解压后再试。\n"+e.GetBaseException().Message,"EEVEE输入法");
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
    readonly OwnerMemory owner;
    readonly SiteMemory sites;
    readonly HabitStore habits;
    Language engine;
    readonly TextBox keys,context,newKey,newText;
    readonly ListBox choices,entries;
    readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    readonly DispatcherTimer clearNote=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
    CancellationTokenSource pending;
    Forms.NotifyIcon tray;
    Native.Target target;
    IntPtr hwnd;
    bool full=true,ready=false,busy=false,closing=false,transferring=false,fromEdit=false;
    string shortcut;
    string currentPage="Compose";
    readonly bool system;
    readonly PanelMotion buddy;
    public PanelApp(string folder,bool enable){
      system=enable;
#if CHECK
      // Existing isolated panel tests use a local non-rendering fixture.
      effects=new EffectHub(preview:true,folder:folder);
      effects.CreateNamer=()=>{
        var writer=profile;
        return new FavoriteNaming(writer.Name(),(rules,input,ct)=>service.Chat(writer,rules,input,64,ct,
          canSend:()=>!closing&&writer==profile));
      };
#else
      effects=new TaskHostClient();
#endif
      memory=new MemoryBook(folder);
      owner=new OwnerMemory(folder,enable);
      sites=new SiteMemory(folder);
      habits=new HabitStore(folder);
      SkinUI.Apply(0);
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml"))
        Window=(Window)XamlReader.Load(stream);
      Get<Image>("InputBall").Source=EeveeArt.PokeBall;
      keys=Get<TextBox>("Keys");context=Get<TextBox>("Context");newKey=Get<TextBox>("NewKey");newText=Get<TextBox>("NewText");
      new InternalIme(Window);
      // Keep the raw spelling box, shortcut recorder, credentials, endpoints
      // and numeric settings outside of ordinary composition.
      foreach(var name in new[]{"ShortcutSearch","CodexThreadFilter","CodexSendBody","OwnerNickname","HabitSearch",
          "WorkTitle","LibraryName","TaskSiteName","GitFilter","GitName","GitQualifier","TopicTitle",
          "TopicSummary","TopicPreference","NewText"})
        InternalIme.Allow(Get<TextBox>(name));
      choices=Get<ListBox>("Options");entries=Get<ListBox>("Entries");
      InitAI(folder);InitHabits();InitTasks(folder);InitShortcutPage();InitSkins();
      if(system)RecentPages.UseCodex(profile.Codex());
      InitRecentPageSettings();InitSiteMemorySettings();
      InitOwnerPanel();InitWorkingPanel();
      Window.Deactivated+=(s,e)=>commandTarget=null;
      Get<Grid>("TitleArea").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();};
      Window.SourceInitialized+=(s,e)=>{hwnd=new WindowInteropHelper(Window).Handle;if(system)Attach();};
      // The embedded view is only a client. Closing the panel cannot dispose
      // tasks running on the host's dispatcher.
      Window.Closing+=(s,e)=>{
        if(!LongResultWindow.InUse)return;
        e.Cancel=true;
        if(Window.IsVisible)Window.Dispatcher.BeginInvoke(new Action(()=>{
          if(!closing&&Window.IsVisible)Window.Hide();
        }));
      };
      Window.Closed+=(s,e)=>{
        if(system)RecentPages.UseCodex(false);
        closing=true;CloseTerminalPage();effects.Dispose();fieldHints?.Dispose();CloseDiscussions();pending?.Cancel();clearNote.Stop();StopIme();CloseTasks();ShutdownAI();habits.Dispose();
        PauseGlobalShortcuts();
        if(tray!=null){tray.Visible=false;tray.Dispose();}
        if(gate.Wait(0))engine?.Dispose();
      };
      clearNote.Tick+=(s,e)=>{clearNote.Stop();Footer();};
      Window.Loaded+=(s,e)=>{FocusKeys();if(memory.Problem!=null)Note(memory.Problem);};
      InitPanelPictures();
      Window.PreviewKeyDown+=KeyPress;
      On("Quit",Window.Close);On("Hide",Dismiss);On("Help",ToggleHelp);
      On("Book",()=>{if(currentPage=="DictionaryPage")Page("Compose");else OpenBook(false);});
      On("Back",()=>GoHub(dictOrigin));On("HelpBack",ToggleHelp);
      On("Initials",()=>Mode(false));On("Pinyin",()=>Mode(true));
      On("PreviousPage",()=>TurnPage(-1));On("NextPage",()=>TurnPage(1));
      On("ContextButton",()=>ContextVisible(!Visible("ContextPanel")));
      On("BuildPage",()=>RunPanelPage(panelPages?.Build));
      On("StitchPages",()=>RunPanelPage(panelPages?.Stitch));
      On("Follow",()=>ContinuePanel());
      On("RejectOptions",()=>ContinuePanel(true));
      On("UseContext",FocusKeys);On("Clear",()=>{keys.Clear();FocusKeys();});
      On("Confirm",()=>Confirm(false));On("Copy",()=>Copy(Selected()));
      On("Edit",()=>OpenBook(true));On("Save",Save);On("Delete",Delete);On("NewEntry",ClearEntry);
      On("Example1",()=>Example(Label("Key1").Text,""));
      On("Example2",()=>Example(full?"gujia":"gj","这只股票的"));
      On("Example3",()=>Example(Label("Key3").Text,""));
      keys.TextChanged+=(s,e)=>{
        // Keep pasted <...> drafts readable after remapping the opener.
        if(!keys.Text.TrimStart().StartsWith("<",StringComparison.Ordinal))panelCommand=false;
        else if(e.Changes.Any(change=>change.Offset==0&&change.AddedLength>1))panelCommand=true;
        if(!WritingMode&&keys.Text.Length>80){keys.Text=keys.Text.Substring(0,80);keys.CaretIndex=80;return;}
        int end=keys.Text.TrimEnd().Length-1;
        // Never submit pictures merely because pasted text ends in '>'.
        bool submitted=WritingMode&&(panelSubmitting||Shortcuts.Code("Generate")==0x4be&&panelPictures.Count==0)&&end>0&&keys.Text[end]=='>'&&
          e.Changes.Any(change=>change.Offset<=end&&change.Offset+change.AddedLength>end);
        Refresh(true,submitted);
      };
      buddy=new PanelMotion(Window,keys,Get<Image>("EeveeLogo"),Get<Image>("ExampleBuddy"),owner);
      context.TextChanged+=(s,e)=>{Show("ContextHint",string.IsNullOrEmpty(context.Text));if(!WritingMode)Refresh(true);};
      choices.SelectionChanged+=(s,e)=>{
        if(e.AddedItems.Count>0&&e.RemovedItems.Count>0&&choices.Items.Count>1)buddy.Browse();
        if(WritingMode&&choices.SelectedItem is Candidate item)
          B("Confirm").Content=WritingAction(item);
      };
      choices.PreviewMouseDoubleClick+=(s,e)=>{if(choices.SelectedIndex>=0){e.Handled=true;Confirm(false);}};
      choices.PreviewMouseLeftButtonUp+=(s,e)=>Window.Dispatcher.BeginInvoke(new Action(FocusKeys));
      entries.SelectionChanged+=(s,e)=>{
        if(entries.SelectedIndex<0)return;
        var p=(KeyValuePair<string,string>)entries.SelectedItem;
        newKey.Text=p.Key;newText.Text=p.Value;B("Delete").IsEnabled=true;
      };
      Mode(full);RefreshShortcutHints();InitCenter();Window.Dispatcher.BeginInvoke(new Action(InitModel));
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
      if(imeHints)SetFieldHints(true);
      HwndSource.FromHwnd(hwnd).AddHook((IntPtr h,int msg,IntPtr wp,IntPtr lp,ref bool handled)=>{
        if(msg==0x312&&DispatchHotkey(wp.ToInt32()))handled=true;
        return IntPtr.Zero;
      });
      RegisterStartupShortcuts();
      var menu=new Forms.ContextMenuStrip();
      menu.Items.Add("打开伊布小屋",null,(s,e)=>OpenCenter("HomePage"));
      var terminal=menu.Items.Add("终端任务中心",null,(s,e)=>RevealTerminal());
      menu.Opening+=(s,e)=>{
        int count=effects.RunningCount;
        terminal.Text=(count>0?"终端任务中心  ·  "+count+" 项运行中":"终端任务中心")+"    "+GlobalHint("Terminal");
      };
      menu.Items.Add("输入面板",null,(s,e)=>{if(!Window.IsVisible)target=commandTarget=null;compactInput=true;Display();});
      menu.Items.Add("新建 Codex 聊天",null,(s,e)=>NewDiscussion());
      menu.Items.Add("继续最近的任务问答",null,(s,e)=>ResumeLatest());
      taskMenuItem=menu.Items.Add("对话任务",null,(s,e)=>OpenTasks());
      menu.Items.Add("伊布记忆",null,(s,e)=>OpenCenter("MemoryPage"));
      menu.Items.Add("AI 能力",null,(s,e)=>OpenSettings());
      menu.Items.Add("外观",null,(s,e)=>OpenCenter("SkinPage"));
      menu.Items.Add("个人词库",null,(s,e)=>OpenCenter("DictionaryPage"));
      menu.Items.Add("使用帮助",null,(s,e)=>OpenCenter("HelpPage"));
      menu.Items.Add("退出",null,(s,e)=>{
        if(LongResultWindow.InUse){
          tray.ShowBalloonTip(3500,"EEVEE 仍在运行","长结果仅保留在预览窗口中，请先复制所需内容并关闭预览。",Forms.ToolTipIcon.Info);
          return;
        }
        Window.Close();
      });
      tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),Text="EEVEE输入法",ContextMenuStrip=menu,Visible=true};
      tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)Reveal();};
      RefreshShortcutHints();
    }
    public async void ActivateForInput(){
      if(Native.GetForegroundWindow()==hwnd&&Window.IsVisible){Dismiss();return;}
      var original=Native.Capture(hwnd);
      if(original!=null){
        var editor=await EmbeddedEditor.Find(original);
        if(closing||transferring||!CommandField.Current(original))return;
        if(editor?.Detached==true){BeginEmbedded(editor);return;}
        original.Field=await CommandField.Detect(original,FieldKind.Text,CancellationToken.None);
        if(closing||transferring||!CommandField.Current(original))return;
        if(original.Field==FieldKind.Protected)original=null;
      }
      BeginInput(original);
    }
    async void OpenEmbedded(EmbeddedEditor editor){
      if(closing||transferring||!await editor.Current())return;
      BeginEmbedded(editor);
    }
    void BeginEmbedded(EmbeddedEditor editor){
      if(closing||transferring||!CommandField.Current(editor.Target))return;
      // An existing draft belongs to its original destination. Don't retarget it.
      if(currentPage=="Compose"&&(keys.Text.Length>0||context.Text.Length>0||panelPictures.Count>0)){
        ShowInputWindow();Note("已保留原草稿，请先处理原输入再打开兼容输入。");return;
      }
      editor.Target.Embedded=editor;
      panelParent=panelQuestion="";panelParentChoice=0;
      ClearPanelPictures();
      BeginInput(editor.Target);
    }
    void BeginInput(Native.Target original){
      commandTarget=target=original;
      compactInput=true;
      context.Clear();Show("ContextPanel",false);B("ContextButton").Content="＋ 添加上文";
      keys.Clear();
      Display();
      if(target==null)Note("未检测到可用的目标窗口，可以复制所选文字。");
    }
    public void Reveal(){OpenCenter(LandingPage);}
    internal bool Transferring=>transferring;
    internal void OpenSettings(){
      OpenCenter("SettingsPage");
    }
    void Display(){
      if(closing)return;
      Page("Compose");Footer();Refresh();ShowInputWindow();
    }
    void ShowInputWindow(){
      Window.Show();Window.WindowState=WindowState.Normal;
      Window.Activate();Native.SetForegroundWindow(hwnd);FocusKeys();keys.SelectAll();
    }
    void Dismiss(){
      if(!system||!HotRegistered("Panel")&&tray==null)return;
      var t=target;target=null;Window.Hide();
      keys.Clear();context.Clear();ContextVisible(false);compactInput=false;Page("HomePage");
      if(t!=null&&Native.IsWindow(t.Window))Native.SetForegroundWindow(t.Window);
    }
    void FocusKeys(){
      if(!Window.IsVisible||currentPage!="Compose")return;
      keys.Focus();Keyboard.Focus(keys);
    }
    string CurrentApp=>target==null?AppScope.Panel:target.App;
    void Footer(){
      string note=target?.Embedded!=null?"兼容输入  ·  确认后只填入原输入框，不发送":
        target!=null?"回填目标   "+(target.App==null?"当前窗口":AppScope.Name(target.App)):"AI 指令   "+KeyHint("Command")+" 输入要求 "+KeyHint("Generate");
      Label("Shortcut").Text="输入  "+shortcut;
      Label("Note").Text=note;
      B("Confirm").Content=WritingMode&&choices.SelectedItem is Candidate item?WritingAction(item):target!=null?"填入原窗口":"复制所选";
      Show("Copy",target!=null);
    }
    void Note(string message){
      Label("Note").Text=message;clearNote.Stop();clearNote.Start();
    }
    void Page(string name){
      if(currentPage!=name&&buddy!=null){
        buddy.Hush();
        switch(name){
        case "ChatPage":buddy.Say("来聊聊吧","我在听呀");break;
        case "MemoryPage":buddy.Say("来翻翻笔记","一起看看吧");break;
        case "SettingsPage":buddy.Say("调成你喜欢的","轻轻拧一拧");break;
        case "DictionaryPage":buddy.Say("来收集新词","我的小词库");break;
        case "TasksPage":buddy.Say("今天忙什么？","一起理一理");break;
        case "WorkingPage":buddy.Say("来看看我的笔记","我记对了吗？");break;
        case "HelpPage":buddy.Say("一起翻翻看","迷路了吗？");break;
        case "Compose":buddy.Say("回来啦！","开工啦！");break;
        }
      }
      if(name!="Compose"){pending?.Cancel();CancelExpand();ClearPanelPictures();}
      if(currentPage=="ShortcutPage"&&name!="ShortcutPage")StopRecording();
      if(currentPage=="SettingsPage"&&name!=currentPage){
        testRequest?.Cancel();editingSettings=true;
        try{Get<PasswordBox>("ApiKey").Clear();}finally{editingSettings=false;}
        if(!taskBook.Busy&&(profile.Codex()||!profile.Local()&&!imeAuto))service.Release();
      }
      if(currentPage=="MemoryPage"&&name!=currentPage)CloseHabits();
      if(currentPage=="TasksPage"&&name!=currentPage){
        CloseGitNames();
        if(name!="WorkingPage")taskOverlay=false;
      }
      var old=currentPage;currentPage=name;
      UpdateCenter(old,name);
      if(name=="Compose"){TaskBadge();Examples();Refresh();FocusKeys();}
      if(name=="HelpPage")Label("HelpText").Text=ShortcutHelp();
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
      if(full!=p)buddy.Say(p?"长短都能拼！":"少敲几下呀");
      full=p;
      foreach(string id in new[]{"Initials","Pinyin"}){
        bool active=(id=="Pinyin")==p;
        B(id).Background=active?SkinUI.Card:Brushes.Transparent;
        B(id).Foreground=active?SkinUI.Accent:SkinUI.Muted;
        B(id).FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
      }
      Label("Placeholder").Text=full?"全拼、简拼混着打，例如 nihaosj":"输入首字母，例如 jtwsyqcfm";
      Examples();Refresh();FocusKeys();
    }
    async void Refresh(bool edited=false,bool submitted=false){
      if(closing)return;
      CancelExpand();
      pending?.Cancel();
      if(currentPage!="Compose")return;
      ResetPager();
      var source=new CancellationTokenSource();
      pending=source;var token=source.Token;
      string raw=keys.Text.Trim(),ctx=context.Text;
      bool empty=raw.Length==0,isFull=Lexicon.UsesSyllables(raw,full);
      bool embedded=target?.Embedded!=null;
      embeddedDraft=false;
      Show("TaskButton",!embedded);Show("ContextButton",!embedded);
      B("Confirm").IsEnabled=B("Copy").IsEnabled=false;
      // Keep the current visual page until its replacement is ready, without
      // letting the old selection be copied or committed.
      busy=!empty;choices.IsHitTestVisible=!busy;
      if(empty||!ready){choices.SelectedIndex=-1;choices.ItemsSource=null;}
      Show("Placeholder",keys.Text.Length==0);Show("Clear",!empty);
      Show("Examples",empty);Show("Options",!empty);Show("Edit",!empty);Show("Expand",!empty&&!embedded);
      userPicked=false;ModelHint();B("Expand").IsEnabled=ready&&!empty;
      Label("Caption").Text=empty?"点一个例子试试":!ready?"正在加载模型…":
        choices.Items.Count==0?"正在补全…":ctx.Length>0?"结合上文的候选":"候选";
      B("Edit").IsEnabled=!empty;
      B("Copy").Content="复制";
      B("Confirm").Content=target!=null?"填入原窗口":"复制所选";
      if(panelTurn.Length>0)SetPanelTurn();
      UpdateShortcutGuide();
      if(WritingMode){await RefreshWriting(raw,token,submitted);return;}
      ClearPanelPictures();
      panelParent=panelQuestion="";panelParentChoice=0;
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
      var task=!embedded&&profile.Extended()?taskBook.TypingHint(CurrentApp,ctx):null;
      string term=task?.Match(engine,raw,isFull,null);
      if(term!=null){
        int pos=result.TakeWhile(c=>c.Kind=="个人"||c.Kind=="语境").Count();
        result.Insert(ctx.Length>0&&pos==0&&result.Count>0?1:pos,new Candidate{Text=term,Kind="任务"});
        result=result.GroupBy(c=>c.Text).Select(g=>g.First()).Take(Lexicon.PageSize).ToList();
        for(int i=0;i<result.Count;i++)result[i].Number=(i+1).ToString();
      }
      result=habits.Rank(raw,isFull,result,CurrentApp,ctx.Length==0?term:null);
      choices.ItemsSource=result;busy=false;choices.IsHitTestVisible=true;
      choices.SelectedIndex=result.Count==0?-1:0;
      if(result.Count>0)choices.ScrollIntoView(result[0]);
      B("Confirm").IsEnabled=B("Copy").IsEnabled=result.Count>0;
      Label("Caption").Text=ctx.Length>0?"结合上文的候选":"候选";
      UpdatePager();
      if(!embedded&&edited&&aiRequest==null&&profile.Auto&&raw.Length>=(profile.Extended()&&target?.App!=null?2:3)&&result.Count>0&&result[0].Kind!="个人"&&raw.Any(char.IsLetter)&&!raw.All(c=>char.IsUpper(c)||char.IsDigit(c)))Expand(true);
    }
    string Selected(){return busy?null:(choices.SelectedItem as Candidate)?.Text;}
    void Move(int n){
      if(busy||choices.Items.Count<1)return;
      userPicked=true;
      choices.SelectedIndex=(choices.SelectedIndex+n+choices.Items.Count)%choices.Items.Count;
      choices.ScrollIntoView(choices.SelectedItem);FocusKeys();
    }
    bool Copy(string txt){
      if(string.IsNullOrEmpty(txt))return false;
      try{Clipboard.SetText(txt);Note("已复制到剪贴板");FocusKeys();keys.SelectAll();return true;}
      catch{Note("剪贴板正忙，请再试一次。");return false;}
    }
    async void Confirm(bool raw){
      if(transferring||closing||generating)return;
      if(busy&&!raw){
        var generation=pending;
        for(int i=0;i<140&&busy&&generation==pending;i++)await Task.Delay(15);
        if(generation!=pending||busy||closing||transferring||currentPage!="Compose"||!Window.IsActive)return;
      }
      if(embeddedDraft&&!raw){AcceptEmbeddedSpelling();return;}
      if(WritingMode&&panelAsking&&!raw){ContinuePanel();return;}
      var txt=raw?keys.Text:Selected();if(string.IsNullOrWhiteSpace(txt))return;
      string spelling=keys.Text;
      bool writing=WritingMode;
      var candidate=writing&&!raw?choices.SelectedItem as Candidate:null;
      bool learn=!writing&&!raw&&(choices.SelectedItem as Candidate)?.Kind!="原文",wasFull=Lexicon.UsesSyllables(spelling,full);
      CancelExpand();
      var insertion=writing?PanelInsertion(target,raw?new Candidate{Text=txt}:candidate):txt;
      if(writing&&insertion==null){Copy(txt);return;}
      if(target==null){
        if(Copy(txt)){Remember(txt,null);if(learn)RecordConfirmed(spelling,wasFull,txt,AppScope.Panel);}
        ModelHint();return;
      }
      var siteTurn=writing&&!raw&&target.Field==FieldKind.Address?panelTurn:null;
      bool consoleCode=candidate?.ConsoleCode==true;
      int siteIndex=choices.SelectedIndex;
      if(writing)pending?.Cancel();
      transferring=true;
      var anchor=target;target=null;Window.Hide();
      bool ok=false;
      try{ok=await Native.Insert(anchor,insertion,consoleCode);}catch{ok=false;}
      transferring=false;
      if(ok){
        if(!writing&&anchor.Embedded==null)Remember(txt,anchor);
        if(!string.IsNullOrEmpty(siteTurn)&&Native.SiteWindow(anchor))
          sites.Confirm(anchor.DialogueField!=null?anchor.Process.ToString():"panel",siteTurn,siteIndex,txt);
        if(learn)RecordConfirmed(spelling,wasFull,txt,anchor.App);
        keys.Clear();context.Clear();ContextVisible(false);Footer();
      }else if(anchor.Embedded!=null&&!closing&&currentPage=="Compose"){
        target=anchor;
        Footer();ShowInputWindow();
        Label("ModelTip").Text="无法确认原输入框。已保留候选，可复制所选，或回原输入框重新唤起。";
      }else if(candidate?.TaskLaunch!=null&&!closing&&currentPage=="Compose"&&choices.SelectedItem==candidate){
        // Display() refreshes and discards the candidate. Keep its original
        // command available to copy, without redirecting the launch ticket.
        Footer();ShowInputWindow();
        Label("ModelTip").Text="终端焦点已变化。可复制原命令，也可在任务中心的「最近」中运行。";
      }else{
        Display();Note("目标焦点已变化或无法填入，请点「复制所选」。");
      }
    }
    void OpenBook(bool edit){
      fromEdit=edit;
      Page("DictionaryPage");
      Label("DictTitle").Text=edit?"修改并记住":"自定义词条";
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
