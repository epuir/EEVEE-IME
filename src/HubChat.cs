using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal sealed partial class DialogueBook {
    internal sealed class PanelTurn {
      internal string Id,Question,Answer,App;
      internal DateTime Time;
      internal bool Asking;
    }

    // Same scope as ResumeTask. Never enumerate other tasks or isolated
    // windows. Long messages are loaded only when a turn is opened.
    internal PanelTurn[] PanelHistory(TaskHint task){
      if(task==null||!task.Current())return Array.Empty<PanelTurn>();
      string Preview(string text){
        string s=ChatRedaction.Mask(text??"").Trim();
        if(s.StartsWith("【历史-",StringComparison.Ordinal)&&s.Contains("\n"))s=s.Substring(s.IndexOf('\n')+1);
        return Cut(s,100).Replace('\r',' ').Replace('\n',' ').Replace('\t',' ').Trim();
      }
      lock(io){
        return Load(task.Id).AsEnumerable().Reverse()
          .Where(t=>!t.Contact&&Allowed(t,task,"panel"))
          .Select(t=>new PanelTurn{Id=t.Id,Question=Preview(t.ShortQuestion),Answer=Preview(t.ShortAnswer),
            App=AppScope.Name(t.App),Time=new DateTime(t.Time,DateTimeKind.Utc).ToLocalTime(),Asking=t.Asking}).ToArray();
      }
    }
  }

  internal partial class PanelApp {
    int chatRevision;
    void InitHubChat(){
      var page=Get<ScrollViewer>("ChatPage");
      page.IsVisibleChanged+=(s,e)=>{
        if(page.IsVisible)RefreshHubChat();
        else{
          chatRevision++;
          Get<StackPanel>("ChatHub").Children.Clear();
        }
      };
      // A separate chat may have progressed while this page was in back.
      Window.Activated+=(s,e)=>{if(page.IsVisible)RefreshHubChat();};
    }

    static TextBlock ChatLine(string text,double size,Brush ink,bool bold=false)=>
      new TextBlock{Text=text,FontSize=size,Foreground=ink,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
        VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    static Button ChatAction(string name,string caption,Action click){
      var b=new Button{Name=name,Content=caption,Foreground=SkinUI.Accent,FontSize=13,Padding=new Thickness(10,6,10,6)};
      b.Click+=(s,e)=>click();
      return b;
    }
    static void ChatRight(DockPanel parent,FrameworkElement child){
      DockPanel.SetDock(child,Dock.Right);parent.Children.Add(child);
    }
    void ActivateChatWindow(Button anchor){
      var rooms=discussions.OrderByDescending(d=>d.Unread).ToArray();
      void Return(Window room){
        if(!discussions.Any(d=>d.View==room)){RefreshHubChat();return;}
        if(room.WindowState==WindowState.Minimized)room.WindowState=WindowState.Normal;
        room.Activate();
      }
      if(rooms.Length==0){RefreshHubChat();return;}
      if(rooms.Length==1){Return(rooms[0].View);return;}
      var menu=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,
        Background=SkinUI.Paper,Foreground=SkinUI.Ink,BorderBrush=SkinUI.Border};
      foreach(var room in rooms){
        string unread=room.Unread>0?"   ·   "+room.Unread+" 条未读":"";
        var choice=new MenuItem{Header=(menu.Items.Count+1)+"   "+((TextBlock)room.View.FindName("Origin")).Text+unread};
        choice.Click+=(s,e)=>Return(room.View);menu.Items.Add(choice);
      }
      menu.IsOpen=true;
    }

    async void RefreshHubChat(){
      var page=Get<ScrollViewer>("ChatPage");
      if(closing||!page.IsVisible||currentPage!="ChatPage")return;
      int revision=++chatRevision;
      var book=taskBook;
      var task=book.Hint(AppScope.Panel);
      var host=Get<StackPanel>("ChatHub");
      bool active=profile.Configured;
      bool Current()=>!closing&&revision==chatRevision&&currentPage=="ChatPage"&&page.IsVisible&&book==taskBook;
      bool Allowed()=>task!=null&&task.Current()&&book.Hint(AppScope.Panel)?.Id==task.Id;
      host.Children.Clear();
      var header=new DockPanel{Margin=new Thickness(0,2,0,8)};
      var start=new Button{Name="StartHubChat",Style=(Style)Window.FindResource("primary"),
        Content=active?"＋  新建对话":"设置模型"};
      start.Click+=(s,e)=>NewDiscussion();
      ChatRight(header,start);
      if(discussions.Count>0){
        Button live=null;
        live=ChatAction("LiveHubChat",discussions.Count==1?"回到聊天":"已打开 "+discussions.Count+" 个窗口  ﹀",()=>ActivateChatWindow(live));
        live.Margin=new Thickness(0,0,8,0);
        ChatRight(header,live);
      }
      var scope=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0)};
      var title=ChatLine(task?.Title??"独立对话",17,SkinUI.Ink,true);
      title.ToolTip=title.Text;
      scope.Children.Add(title);
      var about=ChatLine(!active?"配置模型后即可在独立窗口中聊天。":
        task==null?"使用独立窗口聊天，不会自动上屏。":"同一任务共用聊天窗，最小化后仅提醒。",12,SkinUI.Muted);
      about.Margin=new Thickness(0,4,0,0);scope.Children.Add(about);
      header.Children.Add(scope);host.Children.Add(header);

      var toolbar=new DockPanel{Margin=new Thickness(0,18,0,5)};
      ChatRight(toolbar,ChatAction("ReloadHubChat","刷新",RefreshHubChat));
      var heading=ChatLine("最近问答",16,SkinUI.Ink,true);
      toolbar.Children.Add(heading);host.Children.Add(toolbar);
      var rows=new StackPanel();
      host.Children.Add(rows);
      void Status(string text,bool empty=false){
        rows.Children.Clear();
        if(empty){
          var buddy=SkinUI.Mascot(86,0);
          buddy.Margin=new Thickness(0,52,0,0);
          rows.Children.Add(buddy);
        }
        var label=ChatLine(text,13,SkinUI.Muted);
        label.HorizontalAlignment=HorizontalAlignment.Center;
        label.TextWrapping=TextWrapping.Wrap;label.TextAlignment=TextAlignment.Center;label.LineHeight=23;
        label.Margin=new Thickness(12,empty?16:32,12,12);rows.Children.Add(label);
      }
      if(task==null){
        Status("还没有可查看的任务。\n选择任务并允许 EEVEE 面板使用记忆后，就能在这里继续问答。",true);
        var manage=ChatAction("HubChatTasks","去工作空间  ›",()=>GoHub("TasksPage"));
        manage.HorizontalAlignment=HorizontalAlignment.Center;rows.Children.Add(manage);
        return;
      }
      if(!active){Status("配置模型后可以继续当前任务的问答。",true);return;}
      DialogueBook.PanelTurn[] turns;
      try{turns=await Task.Run(()=>book.Dialogues.PanelHistory(task));}
      catch{if(Current())Status("暂时无法读取本机记录，请刷新重试。");return;}
      if(!Current())return;
      if(!Allowed()){Status("任务或权限有变化，请刷新。");return;}
      if(turns.Length==0){Status("还没有可继续的问答。\n新建对话后，可以从这里接着聊。",true);return;}
      heading.Text="最近问答  ·  "+turns.Length;
      int shown=0;
      void More(){
        int end=Math.Min(turns.Length,shown+8);
        while(shown<end){
          var turn=turns[shown++];
          var entry=ChatEntry(turn);
          entry.Click+=async(s,e)=>{
            if(!Current())return;
            if(!Allowed()){RefreshHubChat();return;}
            rows.IsEnabled=false;
            try{
              var restored=await Task.Run(()=>book.Dialogues.ResumeTask(task,turn.Id));
              if(!Current())return;
              if(restored==null||!Allowed()){RefreshHubChat();return;}
              Present(restored,true);
            }catch{if(Current())Status("这条问答暂时无法打开，请刷新后重试。");}
            finally{rows.IsEnabled=true;}
          };
          rows.Children.Add(entry);
        }
        if(shown<turns.Length){
          var more=new Button{Content="查看更多",Foreground=SkinUI.Accent,Margin=new Thickness(0,8,0,0)};
          more.Click+=(s,e)=>{rows.Children.Remove(more);More();};
          rows.Children.Add(more);
        }
      }
      More();
    }

    Button ChatEntry(DialogueBook.PanelTurn turn){
      var box=new DockPanel();
      var arrow=ChatLine("\uE76C",12,SkinUI.Accent);
      arrow.FontFamily=new FontFamily("Segoe MDL2 Assets");arrow.Margin=new Thickness(14,0,0,0);
      ChatRight(box,arrow);
      var text=new StackPanel();
      var question=new DockPanel();
      var when=turn.Time.ToString(turn.Time.Date==DateTime.Today?"HH:mm":turn.Time.Year==DateTime.Today.Year?"MM-dd HH:mm":"yyyy-MM-dd");
      var time=ChatLine(when,12,SkinUI.Muted);time.Margin=new Thickness(10,0,0,0);
      ChatRight(question,time);
      question.Children.Add(ChatLine(turn.Question,14,SkinUI.Ink,true));
      text.Children.Add(question);
      var detail=new DockPanel{Margin=new Thickness(0,5,0,0)};
      var source=ChatLine(turn.App+(turn.Asking?" · 待补充":""),12,SkinUI.Accent);
      source.MaxWidth=134;source.Margin=new Thickness(0,0,10,0);detail.Children.Add(source);
      detail.Children.Add(ChatLine(turn.Answer,12,SkinUI.Muted));
      text.Children.Add(detail);box.Children.Add(text);
      var entry=new Button{Name="HubChatEntry",Style=(Style)Window.FindResource("HubAction"),Content=box,
        Padding=new Thickness(16,12,16,12),Margin=new Thickness(0,0,0,8),ToolTip="打开这条问答，继续追问"};
      AutomationProperties.SetName(entry,"继续对话 "+turn.Question);
      return entry;
    }
  }
}
