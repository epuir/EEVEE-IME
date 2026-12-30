using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class LearningCenter {
      // A page may use a different tip and anchor while sharing the lesson and its actions.
      static readonly (string Page,string Anchor,string Id,string Copy)[] hints={
        ("InputPage","ShortcutSettings","input","这里可以更改切换中英文、确认候选和打开指令框的快捷键。"),
        ("ShortcutPage","ShortcutSearch","input","搜索功能名或按键就能找到快捷键。改完记得点「保存快捷键」。"),
        ("Compose","Keys","command",null),
        ("ChatPage","NavChat","vision",null),
        ("TerminalPage","CommandTab","desktop",null),
        ("WebsitesPage","WebSearch","web",null),
        ("SettingsPage","Provider","models",null),
        ("MemoryPage","ManageOwner","memory","可以单独管理称呼和语气，随时修改或关闭主人记忆。"),
        ("TasksPage","WorkspaceProjects","memory",null)
      };
      Canvas layer;
      int epoch;
      bool tipsLive;
      void InitTips(){
        tipsLive=app.system;
        layer=app.Get<Canvas>("LearningOverlay");
        app.Window.Deactivated+=(s,e)=>CloseTip();
        app.Window.PreviewMouseDown+=(s,e)=>{if(!layer.IsMouseOver)CloseTip();};
        app.Window.PreviewMouseWheel+=(s,e)=>CloseTip();
        app.Window.PreviewKeyDown+=(s,e)=>{
          if(!layer.IsKeyboardFocusWithin&&!Shortcuts.Match("PanelCancel",e))CloseTip();
        };
        app.Window.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>{
          if(layer.IsVisible&&(e.VerticalChange!=0||e.HorizontalChange!=0))CloseTip();
        }));
      }
      internal bool CloseTip(){
        epoch++;
        if(layer==null||layer.Visibility!=Visibility.Visible)return false;
        layer.Visibility=Visibility.Collapsed;layer.Children.Clear();return true;
      }
      bool Eligible(string key)=>tipsLive&&!State.TipsOff&&!State.Seen.Contains(key);
      internal void ScheduleTip(){
        string key=app.currentPage;
        if(!app.Window.IsVisible||app.compactInput||!Eligible(key))return;
        var info=Array.Find(hints,h=>h.Page==key);
        if(info.Id==null)return;
        int request=++epoch;
        app.Window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
          if(request!=epoch||app.closing||app.currentPage!=key||!app.Window.IsVisible||
            app.compactInput||!Eligible(key)||app.Window.WindowState==WindowState.Minimized)return;
          var anchor=key=="TerminalPage"?app.deskView?.EmbeddedView.FindName(info.Anchor) as FrameworkElement:
            app.Get<FrameworkElement>(info.Anchor);
          if(key=="TerminalPage"&&app.desktopTabs?.NewTab.IsVisible==true)anchor=app.desktopTabs.NewTab;
          var lesson=GuideCatalog.Find(info.Id);
          if(lesson==null||anchor==null||!anchor.IsVisible||anchor.ActualWidth<=0||anchor.ActualHeight<=0)return;
          var host=(FrameworkElement)layer.Parent;
          var point=anchor.TranslatePoint(new Point(),host);
          double w=host.ActualWidth,h=host.ActualHeight;
          if(point.X<0||point.Y<0||point.Y+anchor.ActualHeight>h||point.X+anchor.ActualWidth>w||w<340||h<300)return;
          var stack=new StackPanel();
          var title=new DockPanel();
          title.Children.Add(Space(Buddy(36),right:8));
          title.Children.Add(Text(lesson.Title,15,null,true));
          stack.Children.Add(title);
          stack.Children.Add(Space(Text(info.Copy??lesson.Tip,13),6,0,10));
          var options=Row();
          options.Children.Add(Btn("知道了",()=>CloseTip(),true,"HintDismiss"));
          options.Children.Add(Space(Btn("看教程",()=>{CloseTip();app.GoHub("LearningPage");Lesson(lesson.Id);},false,"HintLearn"),right:6,left:6));
          options.Children.Add(Btn("关闭提示",()=>{State.SetHints(false);CloseTip();},false,"HintOff"));
          stack.Children.Add(options);
          var pop=Card(stack,13);pop.Width=298;pop.BorderBrush=SkinUI.Accent;
          pop.Measure(new Size(pop.Width,double.PositiveInfinity));
          double top=point.Y+anchor.ActualHeight+9;
          if(top+pop.DesiredSize.Height>h-10)top=point.Y-pop.DesiredSize.Height-9;
          Canvas.SetLeft(pop,Math.Max(10,Math.Min(w-pop.Width-10,point.X)));
          Canvas.SetTop(pop,Math.Max(10,top));
          var outline=new Border{Width=anchor.ActualWidth+6,Height=anchor.ActualHeight+6,
            CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(2),BorderBrush=SkinUI.Accent,IsHitTestVisible=false};
          Canvas.SetLeft(outline,point.X-3);Canvas.SetTop(outline,point.Y-3);
          layer.Children.Clear();layer.Children.Add(outline);layer.Children.Add(pop);
          layer.Visibility=Visibility.Visible;State.Saw(key);
        }));
      }
      // Secondary previews stay in their own window and never change focus or run a command.
      internal void HintPreview(Window window,string id,string copy){
        if(!(window.Content is DockPanel main)||!Eligible(id))return;
        window.Loaded+=(s,e)=>{
          if(!Eligible(id)||!window.IsVisible||main.ActualHeight<410)return;
          var body=new DockPanel();
          var hint=Card(body,7,"HubSide");Space(hint,bottom:8);
          void Dismiss()=>main.Children.Remove(hint);
          Right(body,Btn("知道了",Dismiss));
          Right(body,Space(Btn("关闭提示",()=>{State.SetHints(false);Dismiss();}),right:6));
          body.Children.Add(Space(Buddy(32),right:8));
          body.Children.Add(Space(Text(copy,13),right:8));
          DockPanel.SetDock(hint,Dock.Top);main.Children.Insert(0,hint);State.Saw(id);
        };
      }
    }
  }
}
