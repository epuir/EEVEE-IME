#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
namespace EeveeIme{
  internal partial class PanelApp{
    internal static Func<string,object,object> TestOptions;
    // The isolated library suite skips CheckCodex's simulated opt-in step.
    // Match its in-memory profile without saving settings to the user account.
    internal void TestLibraryTyping(){
      imeAuto=profile.SystemAuto=profile.Auto=true;
      imeContext=profile.ShareContext=profile.Recall=true;
    }
    internal Action<string,int> TestWriteTerminalOption;
    internal bool TestTerminalReading(bool enabled,bool preview)=>terminalContext==enabled&&terminalPreview==preview;
  }
  internal static partial class Checks{
    static PanelApp panel;
    static string where=Environment.GetEnvironmentVariable("EEVEE_CHECK_DIR")??Path.GetTempPath();
    static string folder=Path.Combine(where,Guid.NewGuid().ToString("N"));
    static TextBox Box(string name)=>panel.Get<TextBox>(name);
    static ListBox List=>panel.Get<ListBox>("Options");
    static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("OK "+msg);}
    static void Click(string name){panel.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void Snap(string name){
      var w=panel.Window;w.UpdateLayout();
      int width=(int)Math.Ceiling(w.ActualWidth),height=(int)Math.Ceiling(w.ActualHeight);
      var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
      bmp.Render(w);
      var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
      using(var stream=File.Create(Path.Combine(where,name+".png")))enc.Save(stream);
    }
    static void CheckSkins(){
      Assert(SkinCatalog.Count==9&&SkinCatalog.Get(-1)==SkinCatalog.Get(0)&&
        SkinCatalog.Get(9).Buddy==EeveeArt.Buddy,"Skins: invalid ids use the original artwork");
      PanelApp.TestOptions=(name,fallback)=>name=="SkinId"?7:name=="SkinDark"?1:fallback;
      try{
        var reopened=new PanelApp(Path.Combine(folder,"skin-startup"),false);
        try{
          Assert(SkinUI.Current==SkinCatalog.Get(7,true)&&reopened.Get<Image>("EeveeLogo").Source==SkinCatalog.Get(7).Buddy,
            "Skins: saved skin and night setting restored together on startup");
        }finally{reopened.Window.Close();}
      }finally{PanelApp.TestOptions=null;SkinUI.Apply(0);}
      Click("NavSkin");
      panel.Window.UpdateLayout();
      Assert(panel.Get<ScrollViewer>("SkinPage").IsVisible&&
        panel.Get<System.Windows.Controls.Primitives.UniformGrid>("SkinCards").Children.Count==9,
        "Skins: nine choices in the settings gallery");
      var logo=panel.Get<Image>("EeveeLogo");
      var originalBuddy=panel.Get<Image>("ExampleBuddy").Source;
      var originalSpeech=PanelMotion.Talk;
      for(int i=1;i<9;i++){
        Click("Skin"+i);
        var skin=SkinCatalog.Get(i);
        Assert(skin.Id==i&&SkinUI.Current==skin&&skin.Buddy.IsFrozen&&
          skin.Buddy.Width==256&&skin.Buddy.Height==256&&logo.Source==skin.Buddy&&
          panel.Get<Image>("ExampleBuddy").Source==skin.Buddy&&
          SkinUI.Ink.Color==skin.Ink&&SkinUI.Accent.Color==skin.Accent&&
          panel.Get<TextBlock>("SkinStatus").Text.Contains(skin.Name)&&
          (string)panel.Get<Button>("Skin"+i).Tag=="Current"&&panel.Get<Button>("Skin"+(i-1)).Tag==null,
          "Skins: illustration, palette and selection "+skin.Name);
      }
      Snap("skins");
      CheckNightSkins();
      Click("NavHome");Click("QuickCompose");
      Box("Keys").Text="wo";
      Assert(logo.Source==SkinCatalog.Get(8).Buddy,"Skins: typing keeps selected still illustration");
      Click("Clear");Click("NavSkin");Click("Skin0");
      Click("QuickCompose");
      Assert(SkinUI.Current.Id==0&&PanelMotion.Talk==originalSpeech&&
        originalBuddy!=null&&panel.Get<Image>("ExampleBuddy").Source==originalBuddy,
        "Skins: back to original without changing speech settings");
    }
    static void CheckFirstUse(){
      var home=Path.Combine(folder,"first-use");
      var values=new Dictionary<string,object>();
      object Read(string name)=>values.TryGetValue(name,out var value)?value:null;
      void Start(string dir)=>PanelApp.InitializeDefaults(dir,Read,(name,value)=>values[name]=value);
      Start(home);
      Assert((int)Read("GuidePending")==1,"Fresh profile: welcome reserved for first interactive startup");
      Assert((int)Read("UseCodex")==0&&(int)Read("CodexWritingShot")==0,
        "Fresh profile: no cloud service or automatic capture by default");
      PanelApp.TestOptions=(name,fallback)=>Read(name)??fallback;
      try{
        var first=new PanelApp(home,false);
        try{
          // The site card refreshes on IsVisibleChanged. Show it offscreen
          // without activating it or stealing the user's input focus.
          var w=first.Window;
          w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-2500;
          w.ShowActivated=false;w.ShowInTaskbar=false;w.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
          w.Show();
          first.Get<Button>("ModelMenu").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          w.UpdateLayout();
          Assert(first.Get<ComboBox>("Provider").SelectedIndex!=Array.IndexOf(ModelProfile.Providers,ModelProfile.CodexId)&&
            first.Get<CheckBox>("Automatic").IsChecked!=true&&first.Get<CheckBox>("Remember").IsChecked!=true&&first.Get<CheckBox>("ImeAuto").IsChecked!=true&&first.Get<CheckBox>("ModelWritingShot").IsChecked!=true,
            "Fresh profile: panel completion, context recall and capture are opt-in");
          var terminal=first.Get<ComboBox>("TerminalContext");
          Assert(terminal.IsVisible&&terminal.SelectedIndex==0&&first.Get<CheckBox>("ModelWritingShot").IsVisible&&
            first.TestTerminalReading(true,false),"Fresh profile: screenshot and automatic terminal reading share AI settings");
          first.Get<Button>("NavMemory").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          w.UpdateLayout();
          Assert(first.Get<Border>("SiteMemoryCard").IsVisible,"Fresh profile: site settings card loaded");
          foreach(var name in new[]{"BuddySpeech","ImeHints","ImeContext",
            "OwnerEnabled","OwnerLearn","LearnHabits","RememberSites"})
            Assert(first.Get<CheckBox>(name).IsChecked==true,"Fresh profile: "+name+" on");
          first.OwnerForTest.Clear();
        }finally{first.Window.Close();}
      }finally{PanelApp.TestOptions=null;}
      values["UseCodex"]=values["CodexWritingShot"]=0;
      values["GuidePending"]=0;
      Start(home);
      Assert((int)Read("GuidePending")==0,"Restart: never repeat a dismissed welcome");
      Assert((int)Read("UseCodex")==0&&(int)Read("CodexWritingShot")==0&&!new OwnerMemory(home).View().Enabled,
        "Restart: keep manual opt-outs and cleared owner memory");
      values.Clear();
      Start(home);
      Assert(values.Count==0&&!new OwnerMemory(home).View().Enabled,"Upgrade: legacy habit database prevents reseeding");
      var old=Path.Combine(folder,"existing-profile");
      var compatible=ModelProfile.Preset(2);compatible.Model="test-model";compatible.Save(old);
      Start(old);
      Assert(values.Count==0&&!new OwnerMemory(old).View().Enabled,"Upgrade: retain saved provider without registry settings");
      values["UseCodex"]=1;
      Start(Path.Combine(folder,"legacy-codex"));
      Assert(Read("CodexWritingShot")==null,"Upgrade: never silently add screenshots to a legacy Codex profile");
    }
    static void CheckTerminalSettings(){
      Assert(PanelApp.ReadTerminalMode(1,0)==0&&PanelApp.ReadTerminalMode(0,0)==2&&
        PanelApp.ReadTerminalMode(1,2)==2&&PanelApp.ReadTerminalMode(1,"1")==2&&PanelApp.ReadTerminalMode("1",0)==2,
        "Terminal settings: preserve legacy choices and fail closed on malformed values");
      var home=Path.Combine(folder,"terminal-settings");
      var values=new Dictionary<string,int>{{"UseCodex",1},{"CodexWritingShot",0},{"TerminalContext",0},{"TerminalPreview",1}};
      var previous=PanelApp.TestOptions;
      PanelApp probe=null;
      try{
        PanelApp.TestOptions=(name,fallback)=>values.TryGetValue(name,out var value)?value:fallback;
        probe=new PanelApp(home,false);
        var writes=new List<string>();
        probe.TestWriteTerminalOption=(name,value)=>{values[name]=value;writes.Add(name);};
        probe.Get<Button>("NavAI").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var picker=probe.Get<ComboBox>("TerminalContext");
        var hint=probe.Get<TextBlock>("TerminalContextHint");
        var shot=probe.Get<CheckBox>("ModelWritingShot");
        var provider=probe.Get<ComboBox>("Provider");
        provider.SelectedIndex=0;provider.SelectedIndex=3;
        Assert(picker.Items.Count==3&&picker.SelectedIndex==2&&probe.TestTerminalReading(false,false)&&
          shot.IsChecked==false&&writes.Count==0,"Terminal settings: opt-out wins over stale preview and provider changes");
        picker.SelectedIndex=1;
        Assert(probe.TestTerminalReading(true,true)&&hint.Text.Contains("预览文本")&&hint.Text.Contains("生成")&&
          writes.SequenceEqual(new[]{"TerminalPreview","TerminalContext"})&&values["TerminalPreview"]==1&&values["TerminalContext"]==1,
          "Terminal settings: require local preview before granting text access");
        probe.Window.Close();
        probe=new PanelApp(home,false);
        picker=probe.Get<ComboBox>("TerminalContext");
        Assert(picker.SelectedIndex==1&&probe.TestTerminalReading(true,true),"Terminal settings: restore preview on restart");
        writes.Clear();
        probe.TestWriteTerminalOption=(name,value)=>{values[name]=value;writes.Add(name);};
        picker.SelectedIndex=2;
        Assert(writes.SequenceEqual(new[]{"TerminalContext","TerminalPreview"})&&values["TerminalContext"]==0&&
          values["TerminalPreview"]==0&&probe.TestTerminalReading(false,false),"Terminal settings: revoke access before clearing preview");
        probe.TestWriteTerminalOption=(name,value)=>{
          if(name=="TerminalContext")throw new IOException();
          values[name]=value;
        };
        picker.SelectedIndex=1;
        Assert(picker.SelectedIndex==2&&probe.TestTerminalReading(false,false)&&values["TerminalContext"]==0,
          "Terminal settings: failed permission write leaves reading disabled");
        probe.TestWriteTerminalOption=(name,value)=>values[name]=value;
        picker.SelectedIndex=0;
        Assert(probe.TestTerminalReading(true,false)&&values["TerminalContext"]==1&&values["TerminalPreview"]==0&&
          probe.Get<CheckBox>("ModelWritingShot").IsChecked==false,"Terminal settings: automatic mode preserves screenshot opt-out");
      }finally{probe?.Window.Close();PanelApp.TestOptions=previous;}
    }
    static void CheckShortcuts(){
      var defs=Shortcuts.Defaults();
      Assert(Shortcuts.Validate(defs)==null,"Shortcuts: factory bindings have no conflicts "+Shortcuts.Validate(defs));
      Assert(Shortcuts.Code("Language")==0x220&&Shortcuts.Label("Language")=="Ctrl+空格"&&Shortcuts.Label("Command")=="<","Shortcuts: Ctrl+Space, literal opener");
      var language=Shortcuts.All.Single(s=>s.Id=="Language");
      Assert((language.Scope&0x81F)==0x81F&&(language.Scope&0x20)==0&&!language.Title.Contains("Shift"),
        "Shortcuts: one language action for typing, spelling, drafts and chat, excluding answer preview");
      var draftConflict=Shortcuts.Defaults();
      draftConflict["Language"]=draftConflict["Paste"];
      Assert(Shortcuts.Validate(draftConflict)?.Contains("冲突")==true,
        "Shortcuts: a language binding cannot shadow paste in the command editor");
      Click("NavInput");Click("ShortcutSettings");
      Assert(panel.Get<Grid>("ShortcutPage").IsVisible&&panel.Get<TextBlock>("ShortcutCount").Text==defs.Count+" 项",
        "Shortcuts: settings list every action ("+defs.Count+")");
      Snap("shortcuts");
      Box("ShortcutSearch").Text="Ctrl+Space";
      Assert(panel.Get<TextBlock>("ShortcutCount").Text=="1 项","Shortcuts: search English names for Space");
      Box("ShortcutSearch").Text="终端任务中心";
      Assert(panel.Get<TextBlock>("ShortcutCount").Text=="1 项"&&Shortcuts.Label("Terminal")=="Ctrl+Alt+T"&&
        Shortcuts.All.Single(a=>a.Id=="Terminal").Scope==0x1fff,"Shortcuts: find the global terminal center binding by name");
      Box("ShortcutSearch").Text="桌面 AI 指令";
      Assert(panel.Get<TextBlock>("ShortcutCount").Text=="1 项"&&Shortcuts.Label("DesktopCommand")=="Ctrl+Alt+K"&&
        Shortcuts.All.Single(a=>a.Id=="DesktopCommand").Scope==0x1fff,"Shortcuts: find the global desktop command binding");
      Box("ShortcutSearch").Text="翻译";
      Assert(panel.Get<TextBlock>("ShortcutCount").Text=="0 项"&&
        panel.Window.FindName("Translate")==null&&panel.Window.FindName("TranslationPage")==null,
        "Shortcuts: no dedicated translation controls or bindings");
      var migrated=Shortcuts.Decode("Language=24C;Translate=25A;SelectionTranslate=354;TranslationRun=20D;PanelTranslate=254;");
      Assert(Shortcuts.Encode(migrated)=="Language=24C;"&&migrated["Terminal"]==0x354&&!migrated.ContainsKey("SelectionTranslate")&&!migrated.Values.Contains(0x254),
        "Shortcuts: drop old translation bindings and preserve unrelated custom keys");
      var earlier=Shortcuts.Decode("Language=24C;Panel=354;");
      Assert(earlier["Panel"]==0x354&&earlier["Language"]==0x24c&&earlier["Terminal"]==0&&
        Shortcuts.Decode(Shortcuts.Encode(earlier))["Terminal"]==0,
        "Shortcuts: migrate an occupied Ctrl+Alt+T without resetting user bindings");
      var occupied=Shortcuts.Decode("Panel=34B;Language=24C;Command=77;");
      Assert(occupied["Panel"]==0x34b&&occupied["Language"]==0x24c&&occupied["Command"]==0x77&&
        occupied["DesktopCommand"]==0&&Shortcuts.Decode(Shortcuts.Encode(occupied))["DesktopCommand"]==0,
        "Shortcuts: migrate an occupied Ctrl+Alt+K and preserve the custom command opener");
      Box("ShortcutSearch").Text="AI 补全";
      Assert(panel.Get<TextBlock>("ShortcutCount").Text=="2 项","Shortcuts: filter by action");
      Box("ShortcutSearch").Clear();
      panel.TestBinding("Language",0x247);
      Assert(!panel.Get<Button>("ShortcutSave").IsEnabled&&panel.Get<TextBlock>("ShortcutStatus").Text.Contains("冲突"),
        "Shortcuts: prevent Ctrl+G shadowing completion");
      panel.TestBinding("Language",0x24c);
      panel.TestBinding("Panel",0x24c);
      Assert(!panel.Get<Button>("ShortcutSave").IsEnabled,"Shortcuts: global conflict across scopes");
      panel.TestBinding("Panel",0x34c);
      Assert(Shortcuts.Invalid(Shortcuts.All.Single(a=>a.Id=="DesktopCommand"),defs["Command"])!=null,
        "Shortcuts: the desktop typing key cannot be assigned globally");
      panel.TestBinding("DesktopCommand",defs["Terminal"]);
      Assert(!panel.Get<Button>("ShortcutSave").IsEnabled&&panel.Get<TextBlock>("ShortcutStatus").Text.Contains("桌面 AI 指令"),
        "Shortcuts: desktop command cannot shadow the terminal center");
      panel.TestBinding("DesktopCommand",0x74b);
      panel.TestBinding("Terminal",defs["Tasks"]);
      Assert(!panel.Get<Button>("ShortcutSave").IsEnabled&&panel.Get<TextBlock>("ShortcutStatus").Text.Contains("指令中心"),
        "Shortcuts: terminal center cannot shadow the project workspace");
      panel.TestBinding("Terminal",0x754);
      panel.TestBinding("ChatSend",0x20d);
      // Drive a real routed WPF event on the offscreen window. No SendInput.
      panel.TestBinding("Command",0);
      var stroke=new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
        PresentationSource.FromVisual(panel.Window),0,System.Windows.Input.Key.F8){
        RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent};
      panel.Window.RaiseEvent(stroke);
      Assert(stroke.Handled,"Shortcuts: recorder captures a routed function key");
      panel.TestBinding("Pick1",0x32);panel.TestBinding("Pick2",0x31);
      Assert(panel.Get<Button>("ShortcutSave").IsEnabled&&Shortcuts.Code("Language")==0x220,"Shortcuts: allow key swaps, draft isolated");
      Click("ShortcutSave");
      var serialized=Shortcuts.Encode(Shortcuts.Current);
      var restored=Shortcuts.Decode(serialized);
      Assert(serialized.Contains("Language=24C;")&&restored["Command"]==0x77&&restored["ChatSend"]==0x20d&&
        restored["Pick1"]==0x32&&restored["Pick2"]==0x31&&Shortcuts.Label("Language")=="Ctrl+L",
        "Shortcuts: save/load via stable IDs across all surfaces");
      Assert(restored["Terminal"]==0x754&&panel.TestHub.CenterShortcut=="Ctrl+Alt+Shift+T"&&
        panel.Get<Button>("HomeTerminal").ToolTip.ToString().Contains("Ctrl+Alt+Shift+T"),
        "Shortcuts: remapped terminal key round trips and refreshes home and center hints");
      Assert(restored["DesktopCommand"]==0x74b&&Shortcuts.Label("DesktopCommand")=="Ctrl+Alt+Shift+K",
        "Shortcuts: the desktop global key can change independently of the command opener");
      Assert(Shortcuts.Decode("Language=247;")["Language"]==0x220,"Shortcuts: reject invalid saved conflicts");
      Click("ShortcutBack");Click("ShortcutSettings");Click("ShortcutReset");
      Assert(Shortcuts.Code("Language")==0x24c,"Shortcuts: reset requires save");
      Click("ShortcutSave");
      Assert(Shortcuts.Encode(Shortcuts.Current)==""&&Shortcuts.Code("Language")==0x220&&panel.TestHub.CenterShortcut=="Ctrl+Alt+T","Shortcuts: restore factory bindings");
      Click("ShortcutBack");Click("QuickCompose");
    }
    static async Task<string> Result(){
      for(int i=0;i<200&&(!panel.Get<Button>("Confirm").IsEnabled||List.SelectedItem==null);i++)await Task.Delay(20);
      return (List.SelectedItem as Candidate)?.Text;
    }
    static async Task Test(string input,string expected){
      Box("Keys").Text=input;
      var text=await Result();
      Assert(text==expected,input+" = "+text+" (expected "+expected+")");
    }
    public static int Run(Application app){
      // On UTF-8 consoles .NET Framework can prefix redirected Git input with a BOM.
      if(Console.InputEncoding.CodePage==65001)Console.InputEncoding=new System.Text.UTF8Encoding(false);
      Console.OutputEncoding=new System.Text.UTF8Encoding(false);
      app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="chat-recovery-live"&&
         Environment.GetEnvironmentVariable("EEVEE_REAL")=="1")return RecoveryLive(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-host")return TaskHostChecks(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-person-live")return TaskPersonLiveProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-brief-live")return TaskBriefLive(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-contributors-live")return TaskContributorLive(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="resource-focus-live")return TaskContributorLive(app,true);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-progress-live")return TerminalProgressLive(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="team"||Environment.GetEnvironmentVariable("EEVEE_UI")=="team-live")
        return TeamProbe(app,Environment.GetEnvironmentVariable("EEVEE_UI")=="team-live");
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="effect-library")return EffectTrackProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="script-tasks"||Environment.GetEnvironmentVariable("EEVEE_UI")=="script-panel")return ProgramProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-tasks")
        return EffectProbe(app,Environment.GetEnvironmentVariable("EEVEE_REAL")=="1");
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="effort-live"&&Environment.GetEnvironmentVariable("EEVEE_REAL")=="1")
        return ProbeEffort().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-repair")return TerminalRepairProbe().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="cocos-console")return CocosConsoleDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="edit-preview")return EditPreviewProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="stitch")return StitchProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-script")return TerminalScriptWindowProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-live")return TerminalLiveProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="nested-live")return NestedLiveProbe(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="draft-demo")return DraftDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="refill-demo")return RefillDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="combined-demo")return CombinedDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="intro-demo")return IntroDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="asset-pick-demo")return AssetPickDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="mixed-demo")return MixedDemo();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="agent-image-demo")return AgentImageDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="project-routing")return RoutingDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="agent-demo")return AgentDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="history-file-demo")return HistoryFileDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="history-window-demo")return HistoryWindowDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="history-demo")return HistoryDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="asset-demo")return AssetDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="asset-probe")return ProbeAssets();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="project-demo")return RealProjectTest().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="discussion-demo")return DiscussionDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="reopen-demo")return ReopenDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="focus-demo")return FocusDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="speed-demo")return IntentDemo(app,true);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="intent-demo"||Environment.GetEnvironmentVariable("EEVEE_UI")=="navigation-demo")return IntentDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="address-demo")return WebDemo(app,true);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="web-demo")return WebDemo(app);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="writing-qa-demo")return WritingQuestionDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="topics-demo")return TopicDemo().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-demo-codex")return CheckExampleTaskCodex().GetAwaiter().GetResult();
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"){

        panel=new PanelApp(folder,false);app.MainWindow=panel.Window;
        new WindowInteropHelper(panel.Window).EnsureHandle();
        if(Environment.GetEnvironmentVariable("EEVEE_REAL")=="0")
          panel.TestWriter=async (body,tail,ct)=>{
            if(body=="777123"||body=="777124"){
              if(EventWaitHandle.TryOpenExisting(@"Local\EEVEE.TestBackground."+Process.GetCurrentProcess().Id,out var marker))
                using(marker)marker.Set();
              await Task.Delay(350,ct);
            }
            await Task.Delay(135,ct);
            if(body=="777123")throw new InvalidOperationException("模型服务暂时不可用，请稍后重试");
            if(body=="你好"&&tail=="")return "风吹树梢\n月照小桥";
            if(body=="生成一首诗歌")return "微光\n\n花开";
            return "意外输入";
          };
        if(panel.TestWriter!=null)panel.SwapTestProfile(ModelProfile.Preset(ModelProfile.CodexId));
        using var brokerMarker=panel.TestWriter==null?null:
          new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\EEVEE.TestBroker."+Process.GetCurrentProcess().Id);
        panel.StartIme();
        var runTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};int life=90;
        runTimer.Tick+=(s,e)=>{
          if(--life<=0||File.Exists(Path.Combine(where,"stop.test"))){
            runTimer.Stop();panel.Window.Close();app.Shutdown();
          }
        };
        runTimer.Start();return app.Run();
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="delivery"){
        panel=new PanelApp(folder,true);
        var ui=panel.Window;
        ui.ShowActivated=false;
        ui.Title="EEVEE输入法 · 正在验证";
        ui.WindowStartupLocation=WindowStartupLocation.Manual;
        ui.Left=64;ui.Top=64;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
        timer.Tick+=(s,e)=>{timer.Stop();ui.Close();};
        ui.Closed+=(s,e)=>app.Shutdown();
        ui.ContentRendered+=(s,e)=>{
          if(timer.IsEnabled)return;
          timer.Start();
          Console.WriteLine(panel.Get<TextBlock>("Shortcut").Text);
          ui.Hide();
          ui.IsVisibleChanged+=async(sender,evt)=>{
            if(!ui.IsVisible||!timer.IsEnabled)return;
            await Task.Delay(80);
            string note=panel.Get<TextBlock>("Note").Text;
            if(note!="回填目标   JyReceive"){Console.WriteLine("Unexpected target. Aborting.");ui.Close();return;}
            Click("Initials");Box("Keys").Text="wbzdzmb";
            if(await Result()!="我不知道怎么办"){Console.WriteLine("Candidate failed");ui.Close();return;}
            Console.WriteLine("OK selected for own receiver");
            Click("Confirm");
            await Task.Delay(850);
            Console.WriteLine(ui.IsVisible?"Fallback":"Sent");
            ui.Close();
          };
        };
        return app.Run(ui);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="verify"){
        var box=new TextBox{FontSize=17,Margin=new Thickness(6)};
        var message=new TextBlock{Text="回填测试中，完成后自动关闭",Margin=new Thickness(6)};
        var content=new StackPanel();content.Children.Add(message);content.Children.Add(box);
        var test=new Window{Content=content,ShowActivated=false,Width=284,Height=121,WindowStartupLocation=WindowStartupLocation.Manual,Left=64,Top=64,Title="EEVEE输入法 · 接收验证"};
        test.Activated+=(s,e)=>box.Focus();
        test.Closed+=(s,e)=>app.Shutdown();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
        timer.Tick+=(s,e)=>{timer.Stop();test.Close();};timer.Start();
        box.TextChanged+=async(s,e)=>{
          if(!box.Text.Contains("我不知道怎么办"))return;
          await Task.Delay(100);
          Console.WriteLine(box.Text.EndsWith("我不知道怎么办")?"OK received exact Chinese ending":"Wrong ending");test.Close();
        };
        return app.Run(test);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="1"){
        var input=new TextBox{FontSize=19,Margin=new Thickness(12),VerticalContentAlignment=VerticalAlignment.Center};

        var test=new Window{Content=input,Width=380,Height=106,WindowStartupLocation=WindowStartupLocation.Manual,Left=64,Top=64,Title="EEVEE输入法 · 独立输入测试"};
        test.Loaded+=(s,e)=>input.Focus();
        test.Closed+=(s,e)=>app.Shutdown();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(180)};
        timer.Tick+=(s,e)=>{timer.Stop();test.Close();};timer.Start();
        return app.Run(test);
      }
      panel=new PanelApp(folder,false);
      var w=panel.Window;
      w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-2500;w.ShowActivated=false;
      // This test drives the off-screen panel directly. Never take keyboard
      // focus from a user's real foreground application.
      w.ShowInTaskbar=false;w.PreviewGotKeyboardFocus+=(sender,args)=>args.Handled=true;
      w.ContentRendered+=async(s,e)=>{
        try{
          for(int i=0;i<100&&panel.Get<TextBlock>("EngineState").Text=="加载中";i++)await Task.Delay(30);
          Assert(panel.Get<TextBlock>("EngineState").Text=="本地 AI","AI loaded: "+panel.Get<TextBlock>("EngineState").ToolTip);
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="scene-engine"){
            await CheckSceneEngine();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="desktop-routing"){
            await CheckDesktopRouting();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="free-engine"){
            await CheckFreeEngine();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="free-generation"){
            await CheckFreeGeneration();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="scene-generation"){
            await CheckSceneGeneration();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="mac-export"){
            await CheckMacConversion();await CheckMacPackage();await CheckMacDialog();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="export"){
            await CheckTaskExport();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="stickers"){
            await CheckStickers(Environment.GetEnvironmentVariable("EEVEE_REAL")=="1");
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="manager"){
            await CheckCatalogManager();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="orchestration"){
            ProviderSettingsTests();await CheckOrchestration();await CheckRoles();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="aioa"){
            await CheckAioaEvents();await CheckAioaCatalog();await CheckAioaChatSummary();
            await CheckAioaPictures();await CheckAioaChatPictures();
            await CheckAioa();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="learning"){
            await panel.CheckLearning(Assert);w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="desktop-command"){
            await DesktopGenerationQueueChecks.Run(Assert);await CheckIndependentRequests();
            await panel.TestDesktopCommand(Assert);await CheckDesktopProviders();CheckShortcuts();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="external"){
            await CheckExternal();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="models-offline"){
            Click("NavHome");Click("QuickCompose");Click("Initials");await CheckModels();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-providers"){
            await CheckTaskProviders();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="model-parity"){
            await CheckTerminalProviders();await CheckModelParity();await CheckBackgroundWriting();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="websites"){
            CheckWebArchive(folder);CheckWebsiteLibrary(folder);await CheckWebsitePrintLayout();
            await CheckWebsites();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="selected-pages"){
            CheckResearchDocument();CheckPageCandidates();CheckPageText();
            await CheckSelectedPages();
            await CheckResearchPage(panel.TestPictureService());
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="page-read-live"){
            await CheckPublicPageLive();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="address-index"){
            await CheckLiveAddressIndex();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="address-choices"){
            await CheckPanelChoiceClick();
            await CheckProviderAddresses();
            void ToggleNavigationShot(bool enabled){
              var opt=panel.Get<CheckBox>("ModelWritingShot");
              opt.IsChecked=enabled;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await CheckNavigationRecovery(panel.TestPictureService(),ToggleNavigationShot);
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="capture-fallback"){
            Click("NavHome");Click("QuickCompose");
            var model=panel.TestPictureService();
            void SetCapture(bool active){
              var opt=panel.Get<CheckBox>("ModelWritingShot");
              opt.IsChecked=active;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await CheckCommandFields(model,SetCapture);
            await CheckSheetRouting(model);
            await CheckEditorRouting(model);
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="provider-choices"){
            CheckChoiceTables();await CheckPanelChoiceClick();await CheckProviderChoices();await CheckUnifiedChoices();await CheckDeepSeekWriting();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="deepseek-writing"){
            await CheckDeepSeekWriting();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="internal-ime"){
            CheckInternalIme();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="embedded-ime"){
            await CheckFieldHints();await panel.CheckEmbeddedPanel();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="chat-memory"){
            CheckChatRedaction();
            CheckLongHistory();
            await CheckChatMemory();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="chat-recovery"){
            var model=panel.TestPictureService();
            await CheckChatRecovery(model);
            await CheckDiscussion(model);
            await CheckCombined(model);
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="task-web"){
            await CheckTaskWebReader();
            CheckTaskBriefView();
            CheckTaskBriefStore();
            CheckTaskBriefQueries();
            await CheckTaskBriefGeneration();
            await CheckTaskContributors(panel.TestPictureService());
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="shared-typing"){
            await CheckSharedTyping();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="pinyin-local"){
            await CheckLocalPinyin();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-login"){
            await CheckTerminalLogin();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-discussion"){
            await CheckTerminalRevision();await CheckTerminalDiscussion();await CheckEmbeddedDiscussions();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="codex-links"){
            await CheckCodexThreadApi();await CheckCodexLinksPanel();await CheckCodexBindings();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-samples"){
            await CheckTerminalSamples();await CheckTerminalPreviewWindow();w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="favorite-names"){
            await CheckFavoriteNames();w.Close();app.Shutdown(0);return;
          }
          CheckAttachedPictures();
          CheckDraftPictures();
          await CheckDiscussionImages();
          CheckTerminalExcerpt();
          CheckScriptPanel();
          CheckSheetGrid();
          CheckSheetArt();
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="blender"){
            await CheckBlenderPython();
            await CheckBlenderInsert();
            await CheckBlenderPreview();
            await CheckEditorRouting(panel.TestPictureService());
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="sheets"){
            await CheckSheetRouting(panel.TestPictureService());
            await CheckSheetChatChoices(panel.TestPictureService());
            await CheckSheetPreview();
            await CheckSheetTarget();
            w.Close();app.Shutdown(0);return;
          }
          await CheckTerminalReader();
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="background-recovery"){
            await CheckBrokerActivity();
            await CheckBackgroundWriting();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-effects"){
            await CheckTerminalEffects();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-options"){
            CheckCommandLength();
            await CheckTerminalPreviewWindow();
            await CheckTerminalOptionFlow(panel.TestPictureService());
            await CheckTerminalChoiceProviders();
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-commands"){
            void ShotToggle(bool active){
              var opt=panel.Get<CheckBox>("ModelWritingShot");
              opt.IsChecked=active;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            await CheckTerminalCommands(panel.TestPictureService(),ShotToggle);
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-context"){
            CheckTerminalSettings();
            await CheckTerminalContext(panel.TestPictureService());
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="pictures"){
            await CheckResident();
            Click("NavHome");Click("QuickCompose");
            await CheckPanelPictures(panel.TestPictureService());
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="library"){
            await CheckHub();
            Click("NavHome");Click("QuickCompose");
            var service=panel.TestPictureService();
            panel.TestLibraryTyping();
            void ToggleLibraryShot(bool active){
              var opt=panel.Get<CheckBox>("ModelWritingShot");
              opt.IsChecked=active;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            ToggleLibraryShot(true);
            await CheckProjectChoices(service);
            ToggleLibraryShot(false);
            await CheckTasks(service);
            await CheckTopics(service,ToggleLibraryShot);
            await CheckCommandProjects(service);
            await CheckContacts(service,ToggleLibraryShot);
            await CheckProjects(service);
            w.Close();app.Shutdown(0);return;
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="skins"){CheckSkins();w.Close();app.Shutdown(0);return;}
          await CheckHub();
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="hub"){w.Close();app.Shutdown(0);return;}
          await CheckExternal();
          CheckFirstUse();ProviderSettingsTests();
          CheckTerminalSettings();
          CheckSkins();
          CheckLongHistory();
          CheckLongCodex();
          await CheckTeamTransport();
          CheckTeamCSharp();
          await CheckTeamRounds();
          await CheckLongUi();
          CheckCommandLength();
          CheckEffects();
          CheckEffectLibrary();
          await CheckTerminalRevision();
          await CheckTerminalDiscussion();
          await CheckEmbeddedDiscussions();
          await CheckTerminalLogin();
          await CheckTerminalSamples();
          await CheckFavoriteNames();
          CheckCocosFocus();
          Assert(panel.Get<Button>("Pinyin").FontWeight==FontWeights.SemiBold&&
            panel.Get<TextBlock>("Placeholder").Text.Contains("全拼"),"Panel starts in mixed pinyin");
          Click("Example1");
          Assert(Box("Keys").Text=="nihaoshijie"&&await Result()=="你好世界","Default full pinyin example works without switching");
          await Test("srf","输入法");
          await Test("nihaosj","你好世界");
          Click("Clear");Click("Initials");
          Assert(panel.Get<TextBlock>("Placeholder").Text.Contains("首字母"),"Initials still selectable");
          TestModelReadings(panel.TestDecoder);
          await CheckPanelChoiceClick();
          await CheckStickers(false);
          await CheckWriting();
          var speech=panel.Get<CheckBox>("BuddySpeech");
          Assert(speech.IsChecked==true&&PanelMotion.Talk,"Buddy: local speech enabled by default");
          speech.IsChecked=false;speech.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(!PanelMotion.Talk&&!panel.Get<Grid>("BuddyCallout").IsVisible&&panel.Get<Image>("EeveeLogo").IsVisible,
            "Buddy: muting leaves the panel mascot visible");
          speech.IsChecked=true;speech.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(PanelMotion.Talk,"Buddy: reactions can be enabled again");
          Snap("empty");
          Assert(panel.Get<Image>("ExampleBuddy").IsVisible&&panel.Get<Image>("EeveeLogo").Source!=null&&
            panel.Get<Image>("InputBall").Source!=null,"Theme artwork renders on empty input");
          Click("Example1");Assert(await Result()=="今天晚上一起吃饭吗？","Example 1");Snap("one");
          Assert(!panel.Get<Image>("ExampleBuddy").IsVisible,"Panel keeps illustration out of candidate text");
          Assert(!SystemParameters.ClientAreaAnimation||panel.Get<Image>("EeveeLogo").Source!=EeveeArt.Face,
            "Title shows the full mascot during composition");
          Click("Example2");Assert(await Result()=="股价","Context");Snap("context");
          Box("Context").Text="打算几点见面？";await Test("8","八点可以吗？");
          Click("Example3");var personal=await Result();Assert(personal=="稍后联系","Personal "+Box("Keys").Text+" -> "+personal);
          await Test("nsmshhl","你什么时候回来");await Test("jttqzmy","今天天气怎么样");
          await Test("wbzdzmb","我不知道怎么办");
          await Test("nh,xx","你好，谢谢");
          Click("Edit");Box("NewKey").Text="jytst";Box("NewText").Text="EEVEE输入法测试";
          Click("Save");await Test("jytst","EEVEE输入法测试");
          Assert(new MemoryBook(folder).Snapshot()["jytst"]=="EEVEE输入法测试","Personal entry persisted");
          await Test("jytst?","EEVEE输入法测试？");
          Click("Book");Snap("book");Click("Back");
          Click("Pinyin");await Test("woxiangqulvyou","我想去旅游");
          Click("Initials");await Test("NS2","NS2");
          await Test("hs300","沪深300");
          await Test("kybwbgs","可以帮我办个事");
          await Test("wbzdzmb?","我不知道怎么办？");
          var oldPage=List.ItemsSource;w.UpdateLayout();double oldHeight=w.ActualHeight;
          Box("Keys").Text="j";w.UpdateLayout();
          Assert(oldPage!=null&&List.ItemsSource==oldPage&&!List.IsHitTestVisible&&
                 !panel.Get<Button>("Confirm").IsEnabled&&Math.Abs(w.ActualHeight-oldHeight)<1,
                 "Typing keeps the panel stable while old results cannot be selected");
          foreach(var code in new[]{"j","jt","jtw","jtws","jtwsy","jtwsyq","jtwsyqc","jtwsyqcf","jtwsyqcfm"}){
            Box("Keys").Text=code;await Task.Delay(12);
          }
          Assert(await Result()=="今天晚上一起吃饭吗？","Fast typing");
          Assert(List.IsHitTestVisible&&List.ItemsSource!=oldPage,"Fresh candidates replace the old page atomically");
          CheckShortcuts();
          Click("Help");Snap("help");Click("HelpBack");
          await Test("shlx","稍后联系");Click("Clear");
          Assert(!File.ReadAllText(Path.Combine(folder,"phrases.json")).Contains("nsmshhl"),"No automatic history");
          var book=new MemoryBook(folder);
          book.Save("jytst",null);
          Assert(!new MemoryBook(folder).Snapshot().ContainsKey("jytst"),"Personal entry deleted");
          Assert(!await Native.Insert(null,"EEVEE输入法"),"Missing destination rejected");
          var invalid=new Native.Target{Window=new WindowInteropHelper(w).Handle,Process=0};
          Assert(!await Native.Insert(invalid,"EEVEE输入法"),"Process mismatch rejected");
          Assert(!await Native.Insert(invalid,"不发送\r\n"),"Line breaks blocked");
          await CheckPaging();
          await CheckHabits();
          await CheckDeepSeekWriting();
          CheckChoiceTables();await CheckProviderChoices();await CheckUnifiedChoices();
          await CheckProviderAddresses();
          await CheckTaskProviders();await CheckRoles();await CheckTerminalProviders();await CheckModelParity();await CheckBackgroundWriting();
          await CheckModels();
          w.Close();app.Shutdown(0);
        }catch(Exception ex){Console.WriteLine(ex.ToString());app.Shutdown(2);}
      };
      return app.Run(w);
    }
  }
}
#endif
