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
    internal void HubTestSource(string path)=>EditProject(null,new[]{path},true);
    internal void HubTestTaskSource(string path,bool folder)=>SaveTaskFiles(editingProject,editingTask,new[]{path},folder);
  }
  internal static partial class Checks {
    static T LibraryPart<T>(string name,int project=0,int index=0) where T:FrameworkElement {
      panel.Window.UpdateLayout();
      var list=panel.Get<ItemsControl>("LibraryCards");
      var root=list.ItemContainerGenerator.ContainerFromIndex(project);
      System.Collections.Generic.IEnumerable<T> Find(DependencyObject parent){
        if(parent is T found&&found.Name==name)yield return found;
        for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);i++)
          foreach(var item in Find(System.Windows.Media.VisualTreeHelper.GetChild(parent,i)))yield return item;
      }
      return Find(root).ElementAt(index);
    }
    static void LibraryClick(string name,int project=0,int index=0){
      var button=LibraryPart<Button>(name,project,index);
      Assert(button.IsVisible&&button.IsEnabled,"Library: available "+name+" in project "+project);
      button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      panel.Window.UpdateLayout();
    }
    static void CheckLibraryField(string shot){
      var field=Box("LibraryName");
      var original=field.Text;
      field.Text="www 新建子任务 Test Agypq 123";
      field.CaretIndex=field.Text.Length;
      panel.Window.UpdateLayout();
      var host=(ScrollViewer)field.Template.FindName("PART_ContentHost",field);
      var glyph=field.GetRectFromCharacterIndex(0);
      var body=panel.Get<ScrollViewer>("WorkspaceBody");
      Snap(shot);
      Assert(field.IsVisible&&glyph.Height>=field.FontSize&&host.ViewportHeight+0.5>=glyph.Height&&host.ScrollableHeight<0.5&&
        glyph.Top>=0&&glyph.Bottom<=field.ActualHeight+0.5&&body.VerticalOffset==0,
        $"Library: {shot} shows the full text line and title (line {glyph.Height}, viewport {host.ViewportHeight}, offset {body.VerticalOffset})");
      field.Text=original;
    }
    static async Task CheckHub(){
      bool Shown(string id)=>panel.Get<FrameworkElement>(id).IsVisible;
      void Go(string button,string page){
        if(!Shown(button)&&new[]{"NavAI","NavSkin","NavGeneral","NavInput"}.Contains(button)){
          if(!Shown("HubSettings"))throw new Exception("Missing settings entry");
          Click("HubSettings");panel.Window.UpdateLayout();
        }
        if(!Shown(button)||!panel.Get<Button>(button).IsEnabled)throw new Exception("Unavailable route "+button);
        Click(button);panel.Window.UpdateLayout();
        Assert(Shown(page),"Center: "+button+" opens "+page);
      }
      void CheckOption(CheckBox control,bool value){
        control.IsChecked=value;
        control.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        panel.Window.UpdateLayout();
      }
      Assert(Shown("HomePage")&&!Shown("Compose")&&Shown("HubSidebar"),"Center: launch on Home with a visible navigation rail");
      panel.CheckTrayMenu(Assert);
      Assert(panel.Get<StackPanel>("HubNav").Children.OfType<Button>().Select(b=>b.Name).SequenceEqual(
        new[]{"NavHome","NavChat","NavTerminal","NavTasks","NavWebsites"})&&Shown("HubSettings")&&!Shown("SettingsGroup"),
        "Center: five main destinations and one collapsed settings group");
      Go("Help","HelpPage");
      Assert(Shown("HelpLearn")&&Shown("HelpSamples")&&Shown("HelpKeys"),"Center: help unifies lessons, samples and shortcuts");
      Go("HelpKeys","ShortcutPage");Go("ShortcutBack","HelpPage");
      Go("HelpBack","HomePage");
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
          Go("HomeProjects","WorkspaceProjectPane");
          Assert(Shown("ProjectAddFolder")&&Shown("ProjectAddFile")&&panel.Get<Button>("ProjectAddFolder").IsEnabled&&
            !Shown("WorkspaceTaskPane")&&!book.Snapshot().Enabled,"Library: first source is available without any task");
          Snap("hub-empty-library");
          string depot=Directory.CreateDirectory(Path.Combine(folder,"demo","client")).FullName;
          panel.HubTestSource(depot);
          Assert(Box("LibraryName").Text=="client","Library: first directory suggests a project name");
          CheckLibraryField("hub-add-project");
          Box("LibraryName").Text="游园会";
          Go("LibrarySave","LibraryCards");
          var library=panel.Get<ItemsControl>("LibraryCards");
          string projectId=book.Snapshot().Projects.Single().Id;
          Assert(!book.Snapshot().Items.Any()&&book.ProjectsForCommand("code.exe").Single().Id==projectId&&LibraryPart<Button>("ProjectGit").IsVisible,
            "Library: a standalone folder creates a queryable project, independent of task memory");
          CheckOption(LibraryPart<CheckBox>("LibraryEnabled"),false);
          Assert(!book.ProjectsForCommand("code.exe").Any()&&book.Snapshot().ProjectAccess,"Library: disable one project");
          CheckOption(LibraryPart<CheckBox>("LibraryEnabled"),true);
          CheckOption(panel.Get<CheckBox>("ProjectAccess"),false);
          Assert(!book.ProjectsForCommand("code.exe").Any()&&book.Snapshot().Projects.Single().AvailableForCommands,
            "Library: master switch pauses retrieval without changing the per-project preference");
          CheckOption(panel.Get<CheckBox>("ProjectAccess"),true);
          Go("LibraryNew","LibraryEditor");Box("LibraryName").Text="旧名称";Go("LibrarySave","LibraryCards");
          LibraryClick("LibraryRename",1);CheckLibraryField("hub-rename");
          Box("LibraryName").Text="活动配置";Go("LibrarySave","LibraryCards");
          Assert(library.Items.Count==2&&LibraryPart<TextBlock>("ProjectTitle").Text=="游园会"&&
            LibraryPart<TextBlock>("ProjectTitle",1).Text=="活动配置"&&LibraryPart<TextBlock>("SourceTitle").Text.EndsWith("client")&&
            LibraryPart<ItemsControl>("ProjectSources",1).Items.Count==0,
            "Library: both projects in view, second project never inherits the first one's sources");
          Snap("hub-project-list");
          string second=book.Snapshot().Projects.Last().Id;
          string notes=Path.Combine(folder,"活动方案.md");
          File.WriteAllText(notes,"测试");
          Assert(book.Bind(second,new[]{notes},false)&&book.Bind(second,new[]{depot},true),"Library: file and folder fixture");
          Go("WorkspaceTasks","WorkspaceTaskPane");Go("WorkspaceProjects","WorkspaceProjectPane");
          LibraryClick("ProjectRefresh");
          Assert(LibraryPart<ItemsControl>("ProjectSources",1).Items.Count==2&&LibraryPart<TextBlock>("SourceTitle",1).Text=="活动方案.md",
            "Library: both source types visible without a dropdown");
          LibraryClick("ProjectRemove",1,1);
          Assert(book.Snapshot().Projects.First().Files.Single().Path==depot&&book.Snapshot().Projects.Last().Files.Single().Path==notes,
            "Library: removing a shared source in the second project leaves the first intact");
          panel.Get<ScrollViewer>("WorkspaceBody").ScrollToEnd();
          panel.Window.UpdateLayout();
          LibraryClick("NewProjectTask",1);
          CheckLibraryField("hub-new-task");
          Box("LibraryName").Text="核对奖励";Go("LibrarySave","LibraryCards");
          string taskId=book.Snapshot().Items.Single().Id;
          Assert(!book.Snapshot().Pinned&&LibraryPart<TextBlock>("ChildTitle",1).Text=="核对奖励"&&
            LibraryPart<ItemsControl>("ProjectTasks").Items.Count==0,"Library: create a child without changing the current task");
          LibraryClick("LinkProjectTask");CheckLibraryField("hub-find-task");
          Box("LibraryName").Text="无匹配";
          var choices=panel.Get<ItemsControl>("LinkChoices");
          Assert(choices.Items.Count==0&&Shown("LinkEmpty"),"Library: existing tasks are searchable");
          Box("LibraryName").Text="奖励";panel.Window.UpdateLayout();
          var presenter=(ContentPresenter)choices.ItemContainerGenerator.ContainerFromIndex(0);
          var choose=(Button)choices.ItemTemplate.FindName("ChooseTask",presenter);
          Assert(choose.IsVisible&&choose.IsEnabled&&choose.DataContext==choices.Items[0],"Library: filtered task can be picked");
          choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          panel.Window.UpdateLayout();
          Assert(book.Snapshot().Items.Single().CommandProjects.Length==2&&!Shown("LibraryEditor"),"Library: linked and closed editor");
          Assert(LibraryPart<TextBlock>("ChildTitle").Text=="核对奖励"&&
            LibraryPart<TextBlock>("ChildTitle",1).Text=="核对奖励","Library: one existing task shows up in both projects");
          panel.Get<ScrollViewer>("WorkspaceBody").ScrollToTop();Snap("hub-project-children");
          LibraryClick("BindMaterials",1);
          Assert(Shown("MaterialEditor")&&Shown("TaskAddFile")&&Shown("TaskAddFolder")&&!library.IsEnabled,
            "Task materials: dedicated editor targets the selected child");
          Box("TaskSiteName").Text="任务单系统";
          Box("TaskSiteUrl").Text="file:///private";Go("TaskSiteSave","MaterialEditor");
          Assert(Shown("LibraryNotice")&&book.Snapshot().Items.Single().Materials.Count==0,
            "Task materials: invalid site does not dismiss the editor");
          Box("TaskSiteUrl").Text="https://tasks.example.test/#/issues/52";
          Go("TaskSiteSave","LibraryCards");
          Assert(!Shown("MaterialEditor")&&LibraryPart<Button>("OpenTaskSite",1).IsVisible&&
            !LibraryPart<Button>("ClearSnapshot",1).IsVisible&&LibraryPart<TextBlock>("MaterialStamp",1).Text=="仅链接",
            "Task materials: adding a link never loads a page or invents a snapshot");
          string siteId=book.Snapshot().Items.Single().Materials.Single().Id;
          Assert(book.SaveTaskSnapshot(second,taskId,siteId,"核对每日奖励配置",new[]{SnapshotTestJpeg(20),SnapshotTestJpeg(190)})&&
            book.SetAutoRead(second,taskId,true),
            "Task materials: offline snapshot fixture with selected attachments");
          LibraryClick("BindMaterials",1);panel.HubTestTaskSource(notes,false);
          LibraryClick("BindMaterials",1);panel.HubTestTaskSource(depot,true);
          Assert(LibraryPart<ItemsControl>("ChildMaterials").Items.Count==0&&LibraryPart<ItemsControl>("ChildMaterials",1).Items.Count==3&&
            LibraryPart<TextBlock>("MaterialLabel",1).Text=="任务单系统"&&LibraryPart<TextBlock>("MaterialLabel",1,1).Text=="活动方案.md"&&
            LibraryPart<TextBlock>("MaterialStamp",1).Text.StartsWith("快照 · 2 张图")&&
            LibraryPart<Button>("ViewTaskSnapshot",1).IsVisible&&LibraryPart<Button>("ClearSnapshot",1).IsVisible,
            "Task materials: inline site, file and folder belong to one project and task only");
          Assert(!LibraryPart<Button>("RevokeAutoRead").IsVisible&&LibraryPart<Button>("RevokeAutoRead",1).IsVisible&&
            LibraryPart<TextBlock>("ChildReadStatus",1).Text.Contains("已允许"),"Auto read: only the authorized project shows revoke");
          LibraryClick("RevokeAutoRead",1);
          Assert(!book.AutoReadAllowed(second,taskId)&&!LibraryPart<Button>("RevokeAutoRead",1).IsVisible&&
            LibraryPart<TextBlock>("ChildReadStatus",1).Text.Contains("询问"),"Auto read: revoke from the project card and ask again next time");
          LibraryClick("OpenProjectTask",1);Go("WorkspaceProjects","WorkspaceProjectPane");
          Assert(book.Snapshot().PinnedProject==second&&LibraryPart<TextBlock>("ChildBadge").Text==""&&
            LibraryPart<TextBlock>("ChildBadge",1).Text=="已固定","Task materials: pin badge scoped to the exact project");
          panel.Get<ScrollViewer>("WorkspaceBody").ScrollToEnd();panel.Window.UpdateLayout();Snap("hub-task-materials");
          LibraryClick("ClearSnapshot",1);Go("LibraryConfirm","LibraryCards");
          Assert(!LibraryPart<Button>("ClearSnapshot",1).IsVisible&&!LibraryPart<Button>("ViewTaskSnapshot",1).IsVisible&&
            LibraryPart<Button>("OpenTaskSite",1).IsVisible,
            "Task materials: removing a snapshot preserves the web link");
          LibraryClick("RemoveMaterial",1,1);Go("LibraryConfirm","LibraryCards");
          Assert(LibraryPart<ItemsControl>("ChildMaterials",1).Items.Count==2&&File.Exists(notes)&&
            LibraryPart<ItemsControl>("ProjectSources",1).Items.Count==1,"Task materials: unbinding never removes a project source or the original");
          LibraryClick("BindMaterials");panel.HubTestTaskSource(notes,false);
          LibraryClick("UnlinkProjectTask");
          Assert(Shown("LibraryConfirm")&&panel.Get<TextBlock>("LibraryMessage").Text.Contains("快照"),
            "Task materials: show data-loss warning before unlinking");
          Go("LibraryKeep","LibraryCards");
          Assert(LibraryPart<ItemsControl>("ChildMaterials").Items.Count==1,"Task materials: cancelled unlink preserves source");
          LibraryClick("UnlinkProjectTask");
          Go("LibraryConfirm","LibraryCards");
          Assert(book.Snapshot().Items.Single().CommandProjects.Single()==second&&LibraryPart<ItemsControl>("ProjectTasks").Items.Count==0,
            "Library: unlinking is scoped to a single project");
          LibraryClick("OpenProjectTask",1);
          Assert(Shown("WorkspaceTaskPane")&&book.Snapshot().Pinned&&book.Snapshot().Active==taskId&&
            panel.Get<TextBlock>("WorkCurrent").Text.Contains("核对奖励"),"Library: open and pin the correct task");
          Go("WorkspaceProjects","WorkspaceProjectPane");
          LibraryClick("LibraryDelete",1);Go("WorkspaceTasks","WorkspaceTaskPane");Go("WorkspaceProjects","WorkspaceProjectPane");
          Assert(!Shown("LibraryKeep")&&book.Snapshot().Projects.Count==2,"Library: navigating away cancels deletion");
          LibraryClick("LibraryDelete",1);Go("LibraryConfirm","LibraryCards");
          Assert(book.Snapshot().Projects.Single().Id==projectId&&Directory.Exists(depot)&&File.Exists(notes)&&
            book.Snapshot().Items.Single().CommandProjects.Length==0&&book.Delete(taskId),"Library: deletion keeps tasks, files and other project intact");
          Go("WorkBack","HomePage");
          book.UseCodex(true);book.Enable(true);book.Create("活动联调");
          book.Record("code.exe","整理活动入口的脚本");
          book.Record("cocoscreator.exe","调整弹窗标题");
          book.Record("excel.exe","核对每日积分和奖励分组");
          await book.Update(true);
          Go("NavAI","SettingsPage");Snap("hub-ai");
          Assert(Shown("Provider")&&!Shown("SiteMemoryCard")&&!Shown("ImeHints"),"Center: AI settings have their own scope");
          Go("NavTasks","TasksPage");Go("NavMemory","MemoryPage");Snap("hub-memory");
          Go("MemoryWorkspace","TasksPage");Go("NavMemory","MemoryPage");
          Go("WorkingSettings","WorkingPage");Go("WorkingBack","MemoryPage");
          Go("NavHome","HomePage");await Task.Delay(60);Snap("hub-home");
          var hub=panel.TestHub;
          Go("HomeTerminal","TerminalPage");
          bool NoPopups()=>!Application.Current.Windows.OfType<TerminalCenter>().Any()&&panel.Window.FindName("DetachTerminal")==null;
          Assert(NoPopups()&&Shown("TerminalList")&&!Shown("HomePage"),
            "Center: homepage mounts the task list without a separate window");
          Snap("hub-terminal-empty");
          Go("NavHome","HomePage");
          try{
            Assert(!Shown("HomeRunningBadge"),"Center: navigation alone does not start a job");
            Assert(panel.TestHotkey("Terminal"),"Center: dedicated hotkey is recognized");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var list=(Grid)panel.Get<ContentControl>("DeskContent").Content;
            Go("Help","HelpPage");Go("HelpSamples","TerminalPage");
            Assert(((FrameworkElement)list.FindName("SampleList")).IsVisible,"Center: task samples accessible from the help button");
            Press(list,"SamplesBack");
            Assert(NoPopups()&&Shown("TerminalPage")&&!hub.HasTasks&&
              ((TextBlock)list.FindName("CenterShortcut")).Text==Shortcuts.Label("Terminal"),
              "Center: hotkey reuses the control center without launching a command");
            Go("NavAI","SettingsPage");
            Go("NavTerminal","TerminalPage");
            Assert(NoPopups()&&!Shown("SettingsPage"),"Center: sidebar switches to the same inline page");
            Go("NavAI","SettingsPage");Go("ShowTerminalCenter","TerminalPage");
            Go("NavHome","HomePage");
            var ticket=panel.TestReceipt(EffectPlan.Parse("center","CMD",hub.Snapshot()),"CMD");
            Assert(panel.TestRedeem(ticket)==null&&NoPopups()&&Shown("TerminalList")&&!hub.HasTasks,
              "Center: terminal center command navigates locally, without launching a task");
            Go("NavHome","HomePage");
            Assert(hub.Apply(EffectPlan.Parse("start stars","CMD",hub.Snapshot()))==null&&
              Shown("HomeRunningBadge")&&panel.Get<TextBlock>("HomeRunningCount").Text=="1",
              "Center: homepage shows the running count immediately");
            panel.Window.UpdateLayout();Snap("hub-running");
            Go("NavTerminal","TerminalPage");
            void Press(Grid view,string key){
              var b=(Button)view.FindName(key);
              if(!b.IsVisible||!b.IsEnabled)throw new Exception("Invisible task action "+key);
              b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));panel.Window.UpdateLayout();
            }
            Snap("hub-terminal");
            Assert(!((Button)list.FindName("ExportCurrent")).IsVisible,
              "Center: native effects do not advertise script export");
            Press(list,"DiscussCurrent");
            var talk=(Grid)panel.Get<ContentControl>("DeskConversation").Content;
            Assert(Shown("DeskConversation")&&!Shown("TerminalList")&&NoPopups()&&Window.GetWindow(talk)==panel.Window,
              "Center: task discussion mounts in place");
            var discussionInput=(TextBox)talk.FindName("Prompt");
            Assert(InternalIme.Eligible(panel.Window,discussionInput)&&
              !InternalIme.Eligible(panel.Window,(TextBox)talk.FindName("ContentPreview")),
              "Center: only the writable discussion composer opts into EEVEE");
            discussionInput.Text="把星星调得更亮一点，速度保持不变";
            Go("NavHome","HomePage");Go("NavTerminal","TerminalPage");
            Snap("hub-terminal-talk");
            Press(talk,"ReturnToCenter");
            Assert(Shown("TerminalList")&&Shown("ResumeDiscussion")&&panel.InDiscussion,"Center: pending drafts stay accessible");
            Click("ResumeDiscussion");panel.Window.UpdateLayout();
            Assert(panel.TestHotkey("Terminal"),"Center: hotkey works from an active discussion");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert(NoPopups()&&Shown("ResumeDiscussion")&&Shown("TerminalList"),"Center: return to the list without losing the draft");
            Click("ResumeDiscussion");panel.Window.UpdateLayout();
            Assert(InternalIme.Eligible(panel.Window,discussionInput)&&discussionInput.Text.StartsWith("把星星"),
              "Center: resumed draft retains its editor and EEVEE composition");
            Press(talk,"EndDiscussion");Press(talk,"ConfirmEnd");
            Assert(hub.HasTasks&&!panel.InDiscussion,"Center: closing discussion does not stop the task");
            var sample=EffectRecord.Program("Windows PowerShell","Write-Output 'blue'","桌面色彩示例");
            Assert(hub.RecordPrograms(new[]{sample})==null&&hub.ToggleStar(sample)==null,"Center: isolated script fixture");
            Press(list,"RecentTab");
            Press(list,"DiscussRecord");
            var review=(Grid)panel.Get<ContentControl>("DeskConversation").Content;
            Press(review,"ReturnToCenter");
            Press(list,"FavoritesTab");Snap("hub-terminal-favorites");
            Press(list,"DiscussRecord");
            Press((Grid)panel.Get<ContentControl>("DeskConversation").Content,"ReturnToCenter");
            panel.RevealTerminal();panel.Window.UpdateLayout();
            Assert(NoPopups()&&((TextBlock)list.FindName("RecordTitle")).Text==sample.ScriptName&&
              ((ListBox)list.FindName("Records")).IsVisible,"Center: tray entry keeps the selected favorite");
            Press(list,"CurrentTab");
            hub.ToggleStar(hub.Favorites().First(r=>r.Command==sample.Command));hub.Forget(sample);
            var snow=EffectRecord.Program("Windows PowerShell",
              "<#EeveePanel:range|飘雪速度|0|300|5|65;range|雪花密度|10|2000|10|400#>Write-Output 'snow'","轻柔飘雪·自然随风");
            Assert(hub.RecordPrograms(new[]{snow})==null,"Center: add a panel without executing the script");
            Press(list,"RecentTab");
            SkinUI.Apply(5,true);panel.Window.UpdateLayout();
            Snap("hub-recent-night");
            Assert(((Button)list.FindName("ExportRecord")).IsVisible&&!((TextBox)list.FindName("RecordCommand")).IsVisible&&
              ((Grid)list.FindName("RecordArtwork")).IsVisible&&hub.Snapshot().Single().Kind=="stars",
              "Center: recent panel has a themed illustration and direct export without launching a task");
            Press(list,"ToggleRecordCommand");
            Snap("hub-recent-command");
            Press(list,"CurrentTab");
            SkinUI.Apply(5);hub.Forget(snow);
            Go("NavHome","HomePage");
            panel.Window.Hide();panel.Window.Show();panel.Window.UpdateLayout();
            Assert(hub.HasTasks&&hub.Control(hub.Snapshot().Single(),"pause")==null&&!Shown("HomeRunningBadge"),
              "Center: closing the center leaves the task running, then pausing hides the badge");
            Assert(hub.Control(hub.Snapshot().Single(),"resume")==null&&Shown("HomeRunningBadge")&&
              !new EffectState{Kind="script",PlaybackStatus="已结束"}.Running,
              "Center: resumed tasks count, finished scripts do not");
          }finally{
            hub.CloseAllTasks();
          }
          Assert(!Shown("HomeRunningBadge"),"Center: stopping all tasks clears the count");
          Assert(panel.Get<TextBlock>("HomeTask").Text=="活动联调"&&panel.Get<TextBlock>("HomeSources").Text.Contains("Excel")&&
            panel.Get<TextBlock>("HomeMemoryState").Text.Contains("3 条")&&panel.Get<Image>("HomeBuddy").Source==SkinCatalog.Get(5).Buddy,
            "Center: current skin and permitted task render with recent activity");
          Go("HomeCurrent","WorkingPage");Go("WorkingBack","HomePage");
          Go("HomeProjects","TasksPage");Snap("hub-library");
          Go("WorkspaceTasks","WorkspaceTaskPane");
          var projects=panel.Get<WrapPanel>("CommandProjectChoices");
          CheckOption((CheckBox)projects.Children[0],true);
          Assert(book.Snapshot().Items.Single().CommandProjects.Single()==projectId,"Library: optional task association");
          Snap("hub-tasks");
          CheckOption((CheckBox)projects.Children[0],false);
          Assert(book.ProjectsForCommand("code.exe").Single().Id==projectId&&book.Snapshot().Items.Single().CommandProjects.Length==0,
            "Library: removing task preference keeps project access");
          Assert(book.SetCommandProject(book.Snapshot().Active,projectId,true),"Library: restore manual preference for multi-project test");
          var extra=book.CreateProject("测试服",new[]{depot},true);
          book.LearnProjects("code.exe",book.Hint("code.exe"),book.ProjectsForCommand("code.exe").Where(p=>p.Id==extra).ToArray());
          Go("WorkspaceProjects","WorkspaceProjectPane");
          LibraryClick("ProjectRefresh");
          Assert(LibraryPart<TextBlock>("ChildBadge",1).Text.Contains("自动关联")&&
            !LibraryPart<TextBlock>("ChildBadge",0).Text.Contains("自动关联"),"Library: inferred links are visible and distinct from manual links");
          LibraryClick("UnlinkProjectTask",1);
          Assert(book.Snapshot().Items.Single().IgnoredProjects.Contains(extra)&&book.DeleteProject(extra)&&
            book.SetCommandProject(book.Snapshot().Active,projectId,false),"Library: dismissing an automatic link prevents immediate relinking");
          Go("WorkspaceTopics","WorkspaceTopicPane");Snap("hub-topics");
          Go("WorkspaceScope","WorkspaceScopePane");Snap("hub-scope");
          var allProjects=panel.Get<CheckBox>("ProjectAllApps");
          Assert(allProjects.IsVisible&&allProjects.IsChecked==true&&Shown("TopicExclude")&&book.ProjectsForCommand("explorer.exe").Any(),
            "Library: all-app query access is visible and on by default, with exclusions available");
          CheckOption(allProjects,false);
          Assert(!book.Snapshot().ProjectAllApps&&!book.ProjectsForCommand("explorer.exe").Any()&&book.ProjectsForCommand("code.exe").Any()&&
            Shown("WorkAddApp")&&Shown("TopicExclude"),"Library: restrict queries to the editable app list");
          CheckOption(allProjects,true);
          Assert(book.ProjectsForCommand("explorer.exe").Any(),"Library: re-enable Explorer access");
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
          Go("QuickTerminal","TerminalPage");
          Assert(NoPopups()&&Shown("HubSidebar"),"Center: compact entry expands into the inline page");
          Go("QuickCompose","Compose");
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
