#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp{
    internal ModelProfile HubTestProvider(ModelProfile next){var saved=profile;profile=next;ModelHint();return saved;}
    internal void HubTestCompact(){compactInput=true;Page("Compose");}
  }
  internal static partial class Checks {
    static async Task CheckHub(){
      bool Shown(string id)=>panel.Get<FrameworkElement>(id).IsVisible;
      TerminalCenter OpenTerminal(string entry){
        Assert(Shown(entry)&&panel.Get<Button>(entry).IsEnabled,"Center: visible task entry "+entry);
        Click(entry);
        return Application.Current.Windows.OfType<TerminalCenter>().Single();
      }
      void Go(string button,string page){
        if(!Shown(button)||!panel.Get<Button>(button).IsEnabled)throw new Exception("Unavailable route "+button);
        Click(button);panel.Window.UpdateLayout();
        Assert(Shown(page),"Center: "+button+" opens "+page);
      }
      Assert(Shown("HomePage")&&!Shown("Compose")&&Shown("HubSidebar"),"Center: launch on Home with a visible navigation rail");
      var old=panel.taskBook;
      var testProfile=ModelProfile.Preset(4);
      testProfile.Auto=false;
      var prior=panel.HubTestProvider(testProfile);
      int skin=SkinUI.Current.Id;
      using(var book=new TaskBook(Path.Combine(folder,"control-center"),null,
        (rules,data,ct)=>Task.FromResult("1|活动联调|正在核对活动入口、弹窗样式和每日积分奖励，准备与测试确认验收范围。"))){
        try{
          panel.taskBook=book;
          SkinUI.Apply(5);
          Go("NavInput","InputPage");Snap("hub-input");
          Go("HubDictionary","DictionaryPage");Go("Back","InputPage");
          Go("ShortcutSettings","ShortcutPage");Go("ShortcutBack","InputPage");
          Go("NavHome","HomePage");Snap("hub-fresh");
          book.UseCodex(true);book.Enable(true);book.Create("活动联调");
          book.Record("code.exe","整理活动入口的脚本");
          book.Record("cocoscreator.exe","调整弹窗标题");
          book.Record("excel.exe","核对每日积分和奖励分组");
          await book.Update(true);
          Go("NavAI","SettingsPage");Snap("hub-ai");
          Assert(Shown("Provider")&&!Shown("SiteMemoryCard")&&!Shown("ImeHints"),"Center: AI settings have their own scope");
          Go("NavMemory","MemoryPage");Snap("hub-memory");
          Go("WorkingSettings","WorkingPage");Go("WorkingBack","MemoryPage");
          Go("NavHome","HomePage");await Task.Delay(60);Snap("hub-home");
          var hub=panel.TestHub;
          var center=OpenTerminal("HomeTerminal");
          try{
            Assert(center.IsVisible&&Shown("HomePage")&&!Shown("HomeRunningBadge"),
              "Center: a window alone is not a running task");
            center.WindowState=WindowState.Minimized;
            Assert(panel.TestHotkey("Terminal"),"Center: dedicated hotkey is recognized");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert(Application.Current.Windows.OfType<TerminalCenter>().Single()==center&&
              center.WindowState==WindowState.Normal&&Shown("HomePage")&&!hub.HasTasks&&
              ((TextBlock)center.FindName("CenterShortcut")).Text==Shortcuts.Label("Terminal"),
              "Center: hotkey restores one center without changing the page or launching a command");
            center.WindowState=WindowState.Minimized;
            Go("NavAI","SettingsPage");
            Assert(center==OpenTerminal("NavTerminal")&&center.WindowState==WindowState.Normal&&Shown("SettingsPage"),
              "Center: sidebar restores the same task window without navigating away");
            Assert(center==OpenTerminal("ShowTerminalCenter"),"Center: legacy settings entry reuses the same task window");
            Go("NavHome","HomePage");
            Assert(hub.Apply(EffectPlan.Parse("start stars","CMD",hub.Snapshot()))==null&&
              Shown("HomeRunningBadge")&&panel.Get<TextBlock>("HomeRunningCount").Text=="1",
              "Center: homepage shows the running count immediately");
            panel.Window.UpdateLayout();Snap("hub-running");
            center.Close();
            Assert(hub.HasTasks&&hub.Control(hub.Snapshot().Single(),"pause")==null&&!Shown("HomeRunningBadge"),
              "Center: closing the center leaves the task running, then pausing hides the badge");
            Assert(hub.Control(hub.Snapshot().Single(),"resume")==null&&Shown("HomeRunningBadge")&&
              !new EffectState{Kind="script",PlaybackStatus="已结束"}.Running,
              "Center: resumed tasks count, finished scripts do not");
          }finally{
            if(center.IsVisible)center.Close();
            hub.CloseAllTasks();
          }
          Assert(!Shown("HomeRunningBadge"),"Center: stopping all tasks clears the count");
          Assert(panel.Get<TextBlock>("HomeTask").Text=="活动联调"&&panel.Get<TextBlock>("HomeSources").Text.Contains("Excel")&&
            panel.Get<TextBlock>("HomeMemoryState").Text.Contains("3 条")&&panel.Get<Image>("HomeBuddy").Source==SkinCatalog.Get(5).Buddy,
            "Center: current skin and permitted task render with recent activity");
          Go("HomeCurrent","WorkingPage");Go("WorkingBack","HomePage");
          Go("HomeProjects","TasksPage");Snap("hub-tasks");
          Go("WorkspaceTopics","WorkspaceTopicPane");Snap("hub-topics");
          Go("WorkspaceScope","WorkspaceScopePane");Snap("hub-scope");
          Go("NavGeneral","GeneralPage");Snap("hub-general");
          var landing=panel.Get<ComboBox>("LandingPage");
          landing.SelectedIndex=3;panel.Reveal();panel.Window.UpdateLayout();
          Assert(Shown("MemoryPage"),"Center: the tray opens the chosen landing page");
          Go("NavGeneral","GeneralPage");landing.SelectedIndex=0;
          Go("HubHelp","HelpPage");Go("HelpBack","GeneralPage");
          Go("NavChat","ChatPage");await Task.Delay(80);Snap("hub-emptychat");
          Go("NavSkin","SkinPage");Snap("hub-skins");Go("NavHome","HomePage");
          Click("HomeKeys");Go("ShortcutBack","HomePage");
          SkinUI.Apply(0);Click("NavInput");Click("NavHome");Snap("hub-original");
          Assert(panel.Get<TextBlock>("HomeLine").Text.Contains("我是伊布，"),"Center: greeting follows the selected skin");
          book.Exclude(AppScope.Panel,true);Click("NavAI");Go("NavHome","HomePage");
          Assert(!panel.Get<TextBlock>("HomeTask").Text.Contains("活动联调")&&
            !panel.Get<TextBlock>("HomeSummary").Text.Contains("积分"),"Center: excluded panel does not expose a task summary");
          panel.HubTestCompact();panel.Window.UpdateLayout();
          Assert(!Shown("HubSidebar")&&Shown("Keys")&&Shown("HubCenter"),"Center: input shortcut retains compact composer");
          Go("Configure","SettingsPage");Go("SettingsBack","Compose");
          Assert(!Shown("HubSidebar"),"Center: settings returns to the compact input shortcut");
          Click("Example2");await Result();panel.Window.UpdateLayout();
          var confirm=panel.Get<Button>("Confirm");
          Assert(confirm.TranslatePoint(new Point(0,confirm.ActualHeight),panel.Window).Y<panel.Window.ActualHeight-40,
            "Center: a contextual candidate does not push confirm off screen");
          Snap("hub-compact");
          var draft=panel.Get<TextBox>("Keys").Text;
          OpenTerminal("QuickTerminal").Close();
          Assert(draft.Length>0&&panel.Get<TextBox>("Keys").Text==draft&&Shown("Keys")&&!Shown("HubSidebar"),
            "Center: the compact terminal shortcut keeps the draft and composer");
          Click("Clear");Click("ContextButton");
          Go("HubCenter","HomePage");Go("QuickCompose","Compose");
          Assert(Shown("HubSidebar")&&Shown("NavTerminal")&&!Shown("QuickTerminal")&&!Shown("QuickCompose"),
            "Center: full input window has just the sidebar task shortcut");
        }finally{panel.taskBook=old;panel.HubTestProvider(prior);SkinUI.Apply(skin);}
      }
    }
  }
}
#endif
