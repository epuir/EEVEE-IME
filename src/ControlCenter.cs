using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Path=System.Windows.Shapes.Path;

namespace EeveeIme {
  internal partial class PanelApp {
    static readonly (string Name,string Page,string Title,string Shape)[] sections={
      ("NavHome","HomePage","伊布小屋","M3,10 L12,2.8 21,10 V19 Q21,21 19,21 H15 V14 H9 V21 H5 Q3,21 3,19 Z"),
      ("NavChat","ChatPage","AI 对话","M6,4 H18 Q22,4 22,8 V14 Q22,18 18,18 H11 L5,22 V18 Q2,18 2,14 V8 Q2,4 6,4 Z M7,9 H17 M7,13 H13"),
      ("NavTasks","TasksPage","工作空间","M2,7 Q2,4 5,4 H9 L12,7 H19 Q22,7 22,10 V17 Q22,20 19,20 H5 Q2,20 2,17 Z M2,10 H22"),
      ("NavWebsites","WebsitesPage","网站管理","M2,12 A10,10 0 1 1 22,12 A10,10 0 1 1 2,12 M2,12 H22 M12,2 C6,6 6,18 12,22 C18,18 18,6 12,2"),
      ("NavMemory","MemoryPage","伊布记忆",null),
      ("NavLearn","LearningPage","学习中心",null),
      ("NavInput","InputPage","输入设置",null),
      ("NavAI","SettingsPage","AI 能力",null),
      ("NavSkin","SkinPage","外观",null),
      ("NavGeneral","GeneralPage","通用设置",null)
    };
    static readonly Dictionary<string,string> children=new Dictionary<string,string>{
      {"WorkingPage","短期工作记忆"},{"DictionaryPage","个人词库"},{"ShortcutPage","快捷键"},
      {"Compose","输入面板"},{"HelpPage","使用帮助"},{"CodexLinksPage","对话联通"}
    };
    string settingsOrigin="HomePage",helperOrigin="HomePage",dictOrigin="InputPage",taskOrigin="HomePage",keysOrigin="InputPage";
    bool compactInput;
    bool CommandFocus{get;set;}
    static bool SettingsSection(string page)=>page=="InputPage"||page=="SettingsPage"||page=="SkinPage"||page=="GeneralPage";
    void SettingsExpanded(bool open){
      Show("SettingsGroup",open);
      Label("SettingsArrow").Text=open?"\uE70D":"\uE70E";
      AutomationProperties.SetItemStatus(B("HubSettings"),open?"已展开":"已收起");
      B("HubSettings").ToolTip=open?"收起设置":"输入设置、AI 能力、外观与通用设置";
    }
    void InitCenter(){
      var bar=Get<StackPanel>("HubNav");
      var group=Get<StackPanel>("SettingsGroup");
      void AddEntry(string name,string title,Geometry shape,Action open,bool setting=false){
        var content=new StackPanel{Orientation=Orientation.Horizontal};
        var button=new Button{Name=name,Content=content,FontSize=15,Height=36,Margin=new Thickness(0,2,0,2),
          HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(16,0,0,0)};
        if(shape!=null){
          var glyph=new Path{Data=shape,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,StrokeThickness=1.85,Width=24,Height=24,SnapsToDevicePixels=false};
          glyph.SetBinding(Path.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=button});
          content.Children.Add(new Viewbox{Child=glyph,Width=21,Height=21,Margin=new Thickness(0,0,13,0)});
        }
        content.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center});
        AutomationProperties.SetName(button,title);
        Window.RegisterName(name,button);
        if(setting){
          button.FontSize=14;
          if(name=="NavInput")group.Children.Insert(0,button);
          else group.Children.Add(button);
        }else bar.Children.Add(button);
        button.Click+=(s,e)=>open();
      }
      // One physical control per destination, also used by keyboard and guided navigation.
      Window.RegisterName("NavAI",B("ModelMenu"));
      Window.RegisterName("NavLearn",B("HelpLearn"));
      foreach(var row in sections){
        if(row.Name=="NavAI"||row.Name=="NavLearn"||row.Name=="NavMemory")continue;
        AddEntry(row.Name,row.Title,row.Shape==null?null:Geometry.Parse(row.Shape),()=>GoHub(row.Page),SettingsSection(row.Page));
        if(row.Name=="NavChat")AddEntry("NavTerminal","指令中心",(Geometry)Window.FindResource("TerminalGlyph"),OpenCommandHub);
      }
      On("HubSettings",()=>SettingsExpanded(!group.IsVisible));
      On("NavMemory",()=>GoHub("MemoryPage"));
      On("MemoryWorkspace",()=>GoHub("TasksPage"));
      On("HelpSamples",()=>{RevealTerminal();deskView?.OpenSamples();});
      On("HelpKeys",OpenShortcutPage);
      On("CommandFocusToggle",ToggleCommandFocus);
      WireTerminalCenter();
      Get<Grid>("BrandArea").MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Window.DragMove();};
      On("QuickCompose",()=>GoHub("Compose"));
      On("HubCenter",()=>GoHub("HomePage"));
      On("HomeMemory",()=>GoHub("MemoryPage"));
      On("HomeSkin",()=>GoHub("SkinPage"));
      On("HomeKeys",OpenShortcutPage);
      On("HomeProjects",OpenTasks);
      On("HomeChat",NewDiscussion);
      On("HomeCurrent",()=>{if(taskBook.Hint(AppScope.Panel)!=null)OpenWorking();else OpenTasks();});
      InitHubSections();InitHubChat();InitHubWorkspace();InitWebsites();
      InitLearning();
      var home=Get<Grid>("HomePage");
      var clock=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(12)};
      clock.Tick+=(s,e)=>RefreshHome();
      home.IsVisibleChanged+=(s,e)=>{
        if(home.IsVisible){RefreshHome();clock.Start();}
        else{
          clock.Stop();
          foreach(var id in new[]{"HomeTask","HomeSummary","HomeWhen","HomeSources","HomeGreeting","HomeMemoryState"})Label(id).Text="";
        }
      };
      Window.Closed+=(s,e)=>clock.Stop();
      Window.Activated+=(s,e)=>{if(home.IsVisible)RefreshHome();};
      Page(LandingPage);
    }
    void GoHub(string name){
      if(closing||transferring||name==currentPage)return;
      switch(name){
        case "SettingsPage": Settings();break;
        case "SkinPage": OpenSkins();break;
        case "TasksPage": OpenTasks();break;
        case "WorkingPage": OpenWorking();break;
        case "DictionaryPage": OpenBook(false);break;
        case "ShortcutPage": OpenShortcutPage();break;
        case "Compose": Page(name);Footer();break;
        default: Page(name);break;
      }
    }
    void OpenCenter(string name){
      if(closing||transferring)return;
      if(!Window.IsVisible){
        target=commandTarget=null;
        bool restore=compactInput&&currentPage=="Compose"&&name=="Compose";
        compactInput=false;
        if(restore)Page(name);
      }
      GoHub(name);
      if(!system)return;
      Window.Show();Window.WindowState=WindowState.Normal;
      Window.Activate();Native.SetForegroundWindow(hwnd);
    }
    void ToggleHelp(){
      if(currentPage=="HelpPage")GoHub(helperOrigin);
      else Page("HelpPage");
    }
    void UpdateCenter(string from,string to){
      if(to=="SettingsPage"&&from!="CodexLinksPage")settingsOrigin=from=="Compose"||from=="ChatPage"||from=="LearningPage"||from=="TerminalPage"?from:"HomePage";
      if(to=="DictionaryPage")dictOrigin=from=="Compose"?from:"InputPage";
      if(to=="TasksPage"&&from!="WorkingPage")taskOrigin=from=="Compose"||from=="ChatPage"?from:"HomePage";
      if(to=="ShortcutPage")keysOrigin=from=="HomePage"||from=="Compose"||from=="HelpPage"?from:"InputPage";
      if(to=="HelpPage"&&from!="HelpPage"&&!(from=="ShortcutPage"&&keysOrigin=="HelpPage"))helperOrigin=from;
      if(to=="HomePage")compactInput=false;
      bool compose=to=="Compose",compact=compose&&compactInput;
      Show("HubSidebar",!compact&&!(CommandFocus&&to=="TerminalPage"));Show("QuickCompose",!compose);
      Show("NavMemory",to=="TasksPage");Show("MemoryWorkspace",to=="MemoryPage");
      Show("Book",compose);Show("HubCenter",compact);Show("QuickTerminal",compact);
      Show("HubFooter",compose||to=="DictionaryPage");
      var surface=Get<Border>("HubSurface");
      surface.Width=compact?620:844;
      var bounds=SystemParameters.WorkArea;
      // Keep small displays usable while retaining one layout for every skin.
      double scale=Math.Min(1,Math.Min(bounds.Width/(surface.Width+26),bounds.Height/682));
      var width=Math.Floor((surface.Width+26)*scale);
      if(Window.Width!=width){
        if(system&&Window.IsVisible&&Window.Left>=bounds.Left&&Window.Left<bounds.Right)
          Window.Left=Math.Max(bounds.Left,Math.Min(bounds.Right-width,Window.Left+(Window.Width-width)*.5));
        Window.Width=width;
      }
      Window.Height=Math.Floor(682*scale);
      string selected=to=="WorkingPage"||to=="MemoryPage"?"TasksPage":to=="ShortcutPage"||to=="DictionaryPage"?"InputPage":
        to=="CodexLinksPage"?"SettingsPage":to;
      SettingsExpanded(SettingsSection(selected));
      B("HubSettings").SetResourceReference(Control.ForegroundProperty,SettingsSection(selected)?"Accent":"Muted");
      foreach(var row in sections){
        Show(row.Page,row.Page==to);
        var b=B(row.Name);
        bool active=selected==row.Page;
        if(active)b.SetResourceReference(Control.BackgroundProperty,"Selected");
        else b.Background=Brushes.Transparent;
        b.SetResourceReference(Control.ForegroundProperty,active?"Ink":"Muted");
        b.FontWeight=active?FontWeights.Bold:FontWeights.Normal;
        AutomationProperties.SetItemStatus(b,active?"当前页面":"");
        if(row.Page==to)Label("HubTitle").Text=row.Title;
      }
      foreach(var page in children)Show(page.Key,page.Key==to);
      if(children.TryGetValue(to,out var title))Label("HubTitle").Text=title;
      UpdateTerminalPage(from,to);
      UpdateLearning(from,to);
      Show("SettingsBack",to=="SettingsPage"&&settingsOrigin!="HomePage");
      if(from!=to&&Get<FrameworkElement>(to) is ScrollViewer scroll)scroll.ScrollToTop();
      if(to=="HomePage")RefreshHome();
    }
    void RefreshHome(){
      if(closing||currentPage!="HomePage")return;
      var now=DateTime.Now;
      var who=owner.View();
      string time=now.Hour<5?"夜深了":now.Hour<11?"早上好":now.Hour<14?"中午好":now.Hour<18?"下午好":"晚上好";
      Label("HomeDate").Text=now.ToString("M 月 d 日")+"    星期"+"日一二三四五六"[(int)now.DayOfWeek];
      Label("HomeGreeting").Text=time+(who.Enabled?"，"+who.Nickname:"")+"！";
      Label("HomeLine").Text=PanelMotion.Talk?"我是"+SkinUI.Current.Name+"，今天想一起做点什么？":"欢迎回到伊布小屋。";
      Label("HomeChatLabel").Text=profile.Configured?"和伊布聊聊":"设置对话模型";
      Label("HomeKeysHint").Text=shortcut+"   打开输入面板";
      var task=taskBook.Hint(AppScope.Panel);
      var work=taskBook.WorkSnapshot(task?.Id);
      bool scoped=task!=null&&task.Current()&&work.Available&&work.Id==task.Id;
      var memory=work.Enabled&&work.Available;
      Label("HomeMemoryState").Text=!work.Available?"任务记忆未开启":!memory?"短期记忆已暂停":
        scoped?"近 30 分钟  ·  "+work.Items.Length+" 条记录":"短期记忆已开启";
      Label("HomeTask").Text=scoped?work.Title:!work.Available?"开启跨软件任务记忆":"选择一个工作任务";
      Label("HomeSummary").Text=!scoped?"在工作空间固定任务或开启自动归类，伊布就能在不同软件里接着帮你。":
        memory&&work.Focus.Length>0?work.Focus:work.Summary.Length>0?work.Summary:"已选中此任务，整理后会在这里显示工作摘要。";
      var recent=scoped&&memory?work.Items.FirstOrDefault():null;
      Label("HomeWhen").Text=recent==null?"":recent.Time.ToLocalTime().ToString("HH:mm")+" 更新";
      var apps=recent==null?"":string.Join("   ·   ",work.Items.Select(x=>AppScope.Name(x.App)).Distinct().Take(4));
      Label("HomeSources").Text=!scoped?"前往工作空间  →":apps!=""?apps:work.Projects.Length>0?"关联 "+work.Projects.Length+" 个项目来源":"查看任务记忆  →";
      B("HomeCurrent").ToolTip=scoped?"查看任务详情与短期记忆":"前往工作空间";
    }
  }
}
