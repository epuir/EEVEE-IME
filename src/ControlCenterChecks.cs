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
          Snap("hub-compact");Click("Clear");Click("ContextButton");
          Go("HubCenter","HomePage");Go("QuickCompose","Compose");
          Assert(Shown("HubSidebar")&&!Shown("QuickCompose"),"Center: compose entry keeps navigation in the full window");
        }finally{panel.taskBook=old;panel.HubTestProvider(prior);SkinUI.Apply(skin);}
      }
    }
  }
}
#endif
