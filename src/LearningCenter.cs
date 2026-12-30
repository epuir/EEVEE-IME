using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    LearningCenter learning;
    internal bool WelcomePending=>learning?.State.Pending==true;
    internal void Welcome(){
      if(!WelcomePending||closing)return;
      OpenCenter("LearningPage");
      learning.Intro();
    }
    void InitLearning(){
      var state=system?GuideProgress.Local(ImeOptions):new GuideProgress(k=>null,(k,v)=>{});
      learning=new LearningCenter(this,state);
      On("HelpLearn",()=>GoHub("LearningPage"));
      Window.Closed+=(s,e)=>learning.Leave();
      Window.IsVisibleChanged+=(s,e)=>{
        if(!Window.IsVisible)learning.Hidden();
        else learning.ScheduleTip();
      };
    }
    void UpdateLearning(string from,string to){
      if(learning==null)return;
      if(from=="LearningPage"&&from!=to)learning.Leave(true);
      learning.CloseTip();
      if(to=="LearningPage")learning.ShowPage();
      else learning.ScheduleTip();
    }

    sealed partial class LearningCenter {
      readonly PanelApp app;
      readonly StackPanel root;
      readonly ScrollViewer scroller;
      internal readonly GuideProgress State;
      static string Version=>typeof(PanelApp).Assembly.GetName().Version.ToString(3);
      static readonly string[] starter={"input","command","desktop"};
      static readonly string[] glyphs={"\uE765","\uE70F","\uE7F4","\uEB9F","\uE774","\uE80A","\uE790","\uE838","\uE713"};
      readonly FrameworkElement dot;
      string page="lessons",lessonId;
      GuidePractice practice;
      bool guided;
      internal LearningCenter(PanelApp app,GuideProgress state){
        this.app=app;State=state;
        root=app.Get<StackPanel>("LearningContent");
        scroller=app.Get<ScrollViewer>("LearningPage");
        dot=new Border{Background=SkinUI.Accent,Width=6,Height=6,CornerRadius=new CornerRadius(3),Margin=new Thickness(7,0,0,0)};
        ((StackPanel)app.B("NavLearn").Content).Children.Add(dot);
        app.B("NavLearn").Click+=(s,e)=>{if(page!="lessons")Library();};
        app.B("NavLearn").ToolTip="入门练习、问伊布和新版介绍";
        InitTips();Badge();
      }
      void Badge()=>dot.Visibility=State.Reviewed==Version?Visibility.Collapsed:Visibility.Visible;
      internal void Hidden(){
        CloseTip();CancelAsk();
        if(page=="welcome")Library();
      }
      internal void Leave(bool navigated=false){
        CloseTip();CancelAsk();
        if(navigated&&page=="welcome")page="lessons";
        practice?.Dispose();practice=null;
        root.Children.Clear();
      }
      void Start(string screen){
        Leave();page=screen;
        scroller.ScrollToTop();
        if(State.Unavailable)Add(Text("无法保存学习进度，本次仍可练习。",13,SkinUI.Danger));
      }
      internal void ShowPage(){
        switch(page){
          case "welcome":Intro();break;
          case "practice":Practice(lessonId,guided);break;
          case "lesson":Lesson(lessonId);break;
          case "complete":Finish();break;
          case "ask":Ask();break;
          case "news":News();break;
          default:Library();break;
        }
      }
      internal void Back(){
        if(page=="lessons"||page=="welcome"){State.Dismiss();app.GoHub("HomePage");}
        else Library();
      }
      void Add(UIElement element)=>root.Children.Add(element);
      static TextBlock Text(string label,double size=14,Brush ink=null,bool bold=false){
        return new TextBlock{Text=label,FontSize=size,Foreground=ink??SkinUI.Ink,
          TextWrapping=TextWrapping.Wrap,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
          VerticalAlignment=VerticalAlignment.Center,LineHeight=Math.Ceiling(size*1.53)};
      }
      static StackPanel Row()=>new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
      static T Space<T>(T item,double top=0,double right=0,double bottom=0,double left=0)where T:FrameworkElement{
        item.Margin=new Thickness(left,top,right,bottom);return item;
      }
      static Button Btn(string label,Action action,bool primary=false,string name=null){
        var button=new Button{Content=label,FontSize=13,Padding=new Thickness(13,7,13,7),MinHeight=32};
        if(primary)button.SetResourceReference(FrameworkElement.StyleProperty,"primary");
        else button.Background=SkinUI.Soft;
        if(name!=null)button.Name=name;
        AutomationProperties.SetName(button,label);
        button.Click+=(s,e)=>action();return button;
      }
      static Border Card(UIElement content,int padding=16,string color="Card"){
        var b=new Border{Child=content,Padding=new Thickness(padding),CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1)};
        b.SetResourceReference(Border.BackgroundProperty,color);
        b.SetResourceReference(Border.BorderBrushProperty,"HubRule");return b;
      }
      static Image Buddy(int size){
        var icon=new Image{Width=size,Height=size,Stretch=Stretch.Uniform,IsHitTestVisible=false};
        icon.SetResourceReference(Image.SourceProperty,"SkinBuddy");return icon;
      }
      static void Right(DockPanel panel,UIElement item){
        DockPanel.SetDock(item,Dock.Right);panel.Children.Add(item);
      }
      static Border Badge(string text,bool success=false)=>new Border{
        HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,
        Padding=new Thickness(8,2,8,2),CornerRadius=new CornerRadius(7),
        Background=success?SkinUI.SuccessSurface:SkinUI.Soft,Child=Text(text,12,success?SkinUI.Success:SkinUI.Accent,true)};
      void Toolbar(){
        var bar=new DockPanel();
        var prefs=Row();
        var box=new CheckBox{Name="GuideTips",Content="首次提示",IsChecked=!State.TipsOff,FontSize=13,
          VerticalAlignment=VerticalAlignment.Center,ToolTip="新功能第一次使用时显示伊布提示"};
        box.Click+=(s,e)=>State.SetHints(box.IsChecked==true);
        var reset=Btn("重置提示",()=>{State.ResetHints();box.IsChecked=true;} ,false,"GuideReset");
        reset.Background=Brushes.Transparent;reset.Foreground=SkinUI.Accent;
        reset.Click+=(s,e)=>reset.Content=State.Unavailable?"仅本次":"已重置";
        prefs.Children.Add(box);prefs.Children.Add(Space(reset,left:4));Right(bar,prefs);
        var tabs=Row();
        void Tab(string id,string title,Action action){
          var b=Btn(title,action,false,"Guide_"+id);
          b.Foreground=page==id?SkinUI.Accent:SkinUI.Muted;
          b.Background=page==id?SkinUI.Card:Brushes.Transparent;
          b.FontWeight=page==id?FontWeights.SemiBold:FontWeights.Normal;
          b.Padding=new Thickness(13,4,13,4);
          tabs.Children.Add(b);
        }
        Tab("lessons","全部课程",Library);Tab("ask","问伊布",()=>Ask());
        Tab("news",State.Reviewed==Version?"新版介绍":"新版介绍 •",News);
        bar.Children.Add(new Border{Background=SkinUI.Soft,CornerRadius=new CornerRadius(11),
          Padding=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Left,Child=tabs});
        Add(Space(bar,bottom:13));
      }
      void Library(){
        Start("lessons");Toolbar();
        var lessons=GuideCatalog.Lessons;
        int count=lessons.Count(l=>State.Done.Contains(l.Id));
        var hero=new DockPanel();
        Right(hero,Space(Buddy(100),right:16));
        var left=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        var heading=Row();
        heading.Children.Add(Text("跟伊布学输入",22,null,true));
        heading.Children.Add(Space(Badge("已完成 "+count+" / "+lessons.Length,true),left:12));
        left.Children.Add(heading);
        left.Children.Add(Space(Text("用一分钟试试拼音、AI 候选和桌面特效。无需账号。",13,SkinUI.Muted),3,0,11));
        var entry=Row();
        bool resume=starter.Contains(State.Resume);
        entry.Children.Add(Btn(resume?"继续入门":State.Finished?"重新体验":"开始体验",
          ()=>Practice(resume?State.Resume:starter[0],true),true,"GuideStart"));
        entry.Children.Add(Space(Btn("先了解模型和隐私",()=>Lesson("models"),false,"GuideConnect"),left:10));
        left.Children.Add(entry);
        hero.Children.Add(left);
        Add(Space(Card(hero,13,"HubSky"),bottom:9));
        var grid=new UniformGrid{Columns=3,Margin=new Thickness(-5,0,-5,0)};
        for(int i=0;i<lessons.Length;i++){
          var l=lessons[i];
          var card=new StackPanel();
          var top=new DockPanel();
          if(State.Done.Contains(l.Id))Right(top,Text("✓",16,SkinUI.Success,true));
          var icon=Text(glyphs[i%glyphs.Length],16,SkinUI.Accent);
          icon.FontFamily=new FontFamily("Segoe MDL2 Assets");
          top.Children.Add(Space(icon,right:8));
          top.Children.Add(Text(l.Title,15,null,true));
          card.Children.Add(top);
          card.Children.Add(Space(Text(l.Summary,12.5,SkinUI.Muted),6));
          var button=Btn(l.Title,()=>Lesson(l.Id),false,"Lesson_"+l.Id);
          button.Content=card;button.Padding=new Thickness(13,10,11,10);
          button.VerticalContentAlignment=VerticalAlignment.Center;
          button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
          button.MinHeight=91;button.Background=SkinUI.Card;
          button.SetResourceReference(Control.BorderBrushProperty,"HubRule");
          button.ToolTip=l.Question;
          grid.Children.Add(Space(button,5,5,5,5));
        }
        Add(grid);
        var bottom=new DockPanel();
        Right(bottom,Btn("快捷键与帮助",app.ToggleHelp,false,"GuideHelp"));
        bottom.Children.Add(Text("点一节课开始练习。学过的内容也可以重看。",13,SkinUI.Muted));
        Add(Space(bottom,10));
      }
      internal void Intro(){
        Start("welcome");
        State.Dismiss();
        var welcome=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center};
        var buddy=Buddy(146);
        if(SystemParameters.ClientAreaAnimation){
          var lift=new TranslateTransform();
          buddy.RenderTransform=lift;
          lift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(0,-8,TimeSpan.FromMilliseconds(540)){
            AutoReverse=true,RepeatBehavior=new RepeatBehavior(2),EasingFunction=new SineEase()});
        }
        welcome.Children.Add(buddy);
        var headline=Text("你好呀，我是"+SkinUI.Current.Name,25,null,true);
        headline.HorizontalAlignment=HorizontalAlignment.Center;
        welcome.Children.Add(Space(headline,5));
        var caption=Text("用一分钟体验输入法，三个练习都可以离线完成。",15,SkinUI.Muted);
        caption.HorizontalAlignment=HorizontalAlignment.Center;
        welcome.Children.Add(Space(caption,6,0,10));
        Add(Card(welcome,20,"HubSky"));
        var row=new UniformGrid{Columns=3,Margin=new Thickness(-5,12,-5,20)};
        string[] sub={"拼出第一句话","点选并连续填入","预览桌面特效"};
        for(int i=0;i<starter.Length;i++){
          var item=new StackPanel();
          item.Children.Add(Badge("第 "+(i+1)+" 步"));
          item.Children.Add(Space(Text(sub[i],15,null,true),8));
          row.Children.Add(Space(Card(item,15),0,5,0,5));
        }
        Add(row);
        var actions=Row();actions.HorizontalAlignment=HorizontalAlignment.Center;
        actions.Children.Add(Btn("开始体验",()=>Practice(starter[0],true),true,"WelcomeStart"));
        actions.Children.Add(Space(Btn("以后再说",Back,false,"WelcomeLater"),left:10));
        Add(actions);
        var help=Text("随时可以从左侧「学习中心」回来。",13,SkinUI.Muted);
        help.HorizontalAlignment=HorizontalAlignment.Center;Add(Space(help,14));
      }
      void Practice(string id,bool tour){
        Start("practice");lessonId=id;guided=tour;
        int i=Array.IndexOf(starter,id);
        if(i<0){Library();return;}
        if(tour)State.Step(id);
        var item=GuideCatalog.Find(id);
        var header=new DockPanel();
        Right(header,Btn("全部课程",Library,false,"GuideBack"));
        if(tour)header.Children.Add(Space(Badge("入门  "+(i+1)+" / "+starter.Length),right:10));
        header.Children.Add(Text(item.Title,21,null,true));
        Add(Space(header,bottom:10));
        if(tour){
          var steps=new UniformGrid{Columns=starter.Length};
          for(int n=0;n<starter.Length;n++)
            steps.Children.Add(new Border{Background=n<=i?SkinUI.Accent:SkinUI.Soft,Margin=new Thickness(0,0,4,0),Height=4,CornerRadius=new CornerRadius(2)});
          Add(Space(steps,bottom:14));
        }
        var tip=Text("在上面试一试，完成后就能继续。",13,SkinUI.Muted);
        void Move(){
          if(!tour)Lesson(id);
          else if(i+1<starter.Length)Practice(starter[i+1],true);
          else Finish();
        }
        var next=Btn(!tour?"返回课程":i+1==starter.Length?"完成体验":"下一步",Move,true,"GuideNext");
        next.IsEnabled=!tour;
        practice=new GuidePractice(id,success=>{
          State.Complete(id);tip.Text=success;tip.Foreground=SkinUI.Success;next.IsEnabled=true;
          if(tour&&i+1<starter.Length)State.Step(starter[i+1]);
        });
        Add(practice);
        var message=new DockPanel();
        message.Children.Add(Space(Buddy(42),right:10));
        message.Children.Add(tip);
        Add(Space(message,13,0,12));
        var buttons=new DockPanel{LastChildFill=false};
        Right(buttons,next);
        if(tour)Right(buttons,Space(Btn("跳过这步",Move,false,"GuideSkip"),right:8));
        if(i>0&&tour)buttons.Children.Add(Btn("上一步",()=>Practice(starter[i-1],true),false,"GuidePrev"));
        Add(buttons);
      }
      void Finish(){
        Start("complete");State.Finish();
        int count=starter.Count(x=>State.Done.Contains(x));
        var header=new DockPanel();
        Right(header,Buddy(108));
        var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(Text(count==starter.Length?"三步体验完成！":"随时回来接着练",22,null,true));
        title.Children.Add(Space(Text("已完成 "+count+" / 3 个练习。日常拼音输入不需要登录。",14,SkinUI.Muted),7));
        header.Children.Add(title);Add(Card(header,20,"HubSky"));
        Add(Space(Text("接下来，你可以连接自己的 AI",19,null,true),23,0,12));
        Add(Steps(GuideCatalog.Find("models")));
        var options=Row();
        options.Children.Add(Btn("打开模型管理器",()=>Navigate("SettingsPage"),true,"SetupModel"));
        options.Children.Add(Space(Btn("继续本地输入",()=>app.GoHub("HomePage"),false,"StayLocal"),left:9));
        options.Children.Add(Space(Btn("浏览全部课程",Library),left:9));
        Add(Space(options,18));
      }
      void Navigate(string target){
        switch(target){
          case "Desktop":app.OpenDesktopCommand();break;
          case "TerminalPage":app.RevealTerminal();break;
          case "Compose":case "SettingsPage":case "TasksPage":case "InputPage":case "MemoryPage":
          case "ShortcutPage":case "ChatPage":case "WebsitesPage":app.GoHub(target);break;
        }
      }
    }
  }
}
