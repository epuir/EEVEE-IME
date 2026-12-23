using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace EeveeIme {
  internal sealed class DiscussionWindow {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SetProp(IntPtr hwnd,string name,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr hwnd,string name);
    const string Composer="EEVEE.Discussion.Input.v1";
    readonly PanelMotion buddy;
    void MarkInput(){
      var handle=new WindowInteropHelper(View).Handle;
      if(handle==IntPtr.Zero)return;
      if(View.IsActive&&input.IsKeyboardFocused&&input.IsEnabled&&!input.IsReadOnly&&!closed)SetProp(handle,Composer,handle);
      else RemoveProp(handle,Composer);
    }
    internal readonly Window View;
    readonly StackPanel turns;
    readonly ScrollViewer history;
    readonly TextBlock notice;
    readonly TextBox input;
    readonly Button send;
    readonly Func<Discussion,string,CancellationToken,Task<Discussion>> submit;
    Discussion last;
    StackPanel activeOptions;
    string selectedDraft;
    bool changingChoice;
    CancellationTokenSource pending;
    bool closed;
    internal static double SideLeft(Rect area,double width,double focusX,int index){
      double pad=28+32*(index%6);
      return focusX>=area.Left+area.Width/2?Math.Min(area.Right-width-8,area.Left+pad):
        Math.Max(area.Left+8,area.Right-width-pad);
    }
    const string idle="仅聊天，不上屏   ·   追问不自动截图";
    T Find<T>(string name)where T:FrameworkElement=>(T)View.FindName(name);
    static Brush Ink(string color)=>(Brush)new BrushConverter().ConvertFromString(color);
    static TextBlock Caption(string text)=>new TextBlock{Text=text,FontSize=12,Foreground=Ink("#896248"),VerticalAlignment=VerticalAlignment.Center};
    internal DiscussionWindow(Discussion first,Func<Discussion,string,CancellationToken,Task<Discussion>> sendTurn,bool activate,int index,OwnerMemory owner){
      last=first;submit=sendTurn;
      using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Discussion.xaml"))View=(Window)XamlReader.Load(xml);
      View.ShowActivated=activate;
      var area=SystemParameters.WorkArea;
      View.Height=Math.Min(View.Height+(first.Options?.Length>=4?75:0),area.Height-28);
      View.Width=Math.Min(View.Width,area.Width-24);
      View.Left=Math.Max(area.Left+8,area.Right-View.Width-28-(index%6)*32);
      View.Top=Math.Max(area.Top+8,area.Top+(area.Height-View.Height)/2-30+(index%5)*15);
      if(first.Alongside){
        var cursor=first.Anchor??System.Windows.Forms.Cursor.Position;
        var work=System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        // The native card remains on the original side of the workspace.
        // Never activate or move the application to make space.
        View.SourceInitialized+=(s,e)=>{
          var source=PresentationSource.FromVisual(View);
          var transform=source.CompositionTarget.TransformFromDevice;
          var screen=Rect.Transform(new Rect(work.X,work.Y,work.Width,work.Height),transform);
          View.Width=Math.Min(View.Width,screen.Width-24);View.Height=Math.Min(View.Height,screen.Height-28);
          View.Left=SideLeft(screen,View.Width,transform.Transform(new Point(cursor.X,cursor.Y)).X,index);
          View.Top=Math.Max(screen.Top+8,screen.Top+(screen.Height-View.Height)/2);
        };
      }
      View.Icon=EeveeArt.Face;
      string app=AppScope.Name(first.App);
      var origin=Find<TextBlock>("Origin");
      origin.Text=app+(first.Title==null?"  ·  独立对话":"  ·  "+first.Title);
      origin.ToolTip=origin.Text;
      turns=Find<StackPanel>("Turns");history=Find<ScrollViewer>("History");
      notice=Find<TextBlock>("Notice");input=Find<TextBox>("Input");send=Find<Button>("Send");
      RefreshShortcutHints();
      buddy=new PanelMotion(View,input,Find<Image>("Avatar"),null,owner);
      var pin=Find<Button>("Pin");
      pin.Click+=(s,e)=>{
        View.Topmost=!View.Topmost;
        buddy.Say(View.Topmost?"钉好啦，我不乱跑":"松开爪子啦");
        pin.Content=View.Topmost?"\uE840":"\uE718";
        pin.Background=View.Topmost?Ink("#FAE6CB"):Brushes.Transparent;
        pin.ToolTip=View.Topmost?"取消置顶":"置顶";
      };
      Find<Button>("Close").Click+=(s,e)=>View.Close();
      Find<Button>("Minimize").Click+=(s,e)=>View.WindowState=WindowState.Minimized;
      var hint=Find<TextBlock>("Hint");
      input.IsKeyboardFocusedChanged+=(s,e)=>MarkInput();
      View.Activated+=(s,e)=>MarkInput();
      View.Deactivated+=(s,e)=>MarkInput();
      View.Closing+=(s,e)=>{closed=true;MarkInput();};
      View.PreviewKeyDown+=(s,e)=>{
        // Let the active system IME finish composing before interpreting chat keys.
        if(e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
        if(Shortcuts.Match("ChatCancel",e)&&pending!=null){e.Handled=true;pending.Cancel();return;}
        if(pending!=null||activeOptions==null||e.IsRepeat)return;
        bool reject=Shortcuts.Match("ChatReject",e);
        int index=reject?last.Options.Length:ChoiceKeys.Index("ChatPick",last.Options.Length,e);
        if(index<0&&!input.IsKeyboardFocusWithin){
          reject=Shortcuts.Match("Reject",e);
          index=reject?last.Options.Length:ChoiceKeys.Index("Pick",last.Options.Length,e);
        }
        if(index<0||!reject&&index>=last.Options.Length||index>=activeOptions.Children.Count)return;
        e.Handled=true;
        ((Button)activeOptions.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      };
      input.TextChanged+=(s,e)=>{if(!changingChoice)selectedDraft=null;hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;Update();};
      input.PreviewKeyDown+=async(s,e)=>{
        if(e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
        if(Shortcuts.Match("ChatNewline",e)){
          e.Handled=true;
          if(!input.IsReadOnly&&input.Text.Length-input.SelectionLength+Environment.NewLine.Length<=input.MaxLength){
            int start=input.SelectionStart;
            input.SelectedText=Environment.NewLine;
            input.CaretIndex=start+Environment.NewLine.Length;
          }
          return;
        }
        if(!Shortcuts.Match("ChatSend",e)){
          // AcceptsReturn would otherwise keep Shift+Enter as a second newline key.
          if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Shift)e.Handled=true;
          return;
        }
        e.Handled=true;
        if(pending==null&&!e.IsRepeat)await Send();
      };
      send.Click+=async(s,e)=>{if(pending!=null)pending.Cancel();else await Send();};
      View.Closed+=(s,e)=>{closed=true;pending?.Cancel();};
      View.Loaded+=(s,e)=>{history.ScrollToHome();if(activate)input.Focus();};
      if(first.Answer!=null){
        Message(first.Question,true,first.Image?"已附原窗口截图":null);
        Message(first.Answer,false,first.Status);
      }else{
        var start=Caption("可以直接提问，也可以接着聊当前任务。");
        start.HorizontalAlignment=HorizontalAlignment.Center;start.Margin=new Thickness(0,35,0,10);
        turns.Children.Add(start);
      }
      Ready();
    }
    bool CanContinue=>last.LocalProfile||last.Answer==null||!string.IsNullOrEmpty(last.Id);
    string OptionHint()=>ChoiceKeys.Labels("ChatPick",last.Options.Length)+(last.ChoosingLink?
      " 复制网址   ·   不会自动打开":" 选择   ·   可修改，"+Shortcuts.Label("ChatSend")+" 发送");
    internal void RefreshShortcutHints(){
      var label=Find<TextBlock>("ChatKeyHint");
      label.Text=Shortcuts.Label("ChatSend")+" 发送    "+Shortcuts.Label("ChatNewline")+" 换行";
      if(activeOptions!=null&&CanContinue){
        if(pending==null&&!last.RejectNext)notice.Text=OptionHint();
        if(activeOptions.Children.Count>last.Options.Length)
          LabelReject((Button)activeOptions.Children[last.Options.Length]);
      }
      Update();
    }
    static void LabelReject(Button reject){
      reject.Content=Shortcuts.Label("ChatReject")+"    都不是我想要的    ·    补充要求  ›";
      reject.ToolTip=Shortcuts.Label("ChatReject")+" 补充要求，不自动发送";
    }
    void Ready(){
      notice.Text=CanContinue?(last.Navigation?"补充要求可继续找网址   ·   仅聊天，不上屏":idle):"本轮未保存，无法继续引用。你仍可复制回答。";
      if(last.Alongside&&CanContinue)notice.Text="在原输入框选词上屏   ·   在这里继续追问";
      if(activeOptions!=null&&CanContinue)notice.Text=OptionHint();
      input.IsEnabled=CanContinue;Update();
    }
    void Update(){
      send.IsEnabled=pending!=null||CanContinue&&!string.IsNullOrWhiteSpace(input.Text);
      send.Content=pending==null?"发送":"停止";
      send.ToolTip=pending==null?Shortcuts.Label("ChatSend")+" 发送":Shortcuts.Label("ChatCancel")+" 停止";
    }
    void OfferChoices(StackPanel card,Discussion turn){
      if(activeOptions!=null)activeOptions.IsEnabled=false;
      activeOptions=null;
      if(turn.Options==null||!CanContinue&&!turn.ChoosingLink)return;
      var list=activeOptions=new StackPanel{Margin=new Thickness(0,6,0,0)};
      card.Children.Add(list);
      var detail=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Foreground=Ink("#533326")};
      var bubble=new Border{Background=Ink("#FFFEF9"),BorderBrush=Ink("#EBC688"),BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(9),Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,5,0,0),
        Visibility=Visibility.Collapsed,Child=detail};
      card.Children.Add(bubble);
      for(int i=0;i<turn.Options.Length;i++){
        var row=turn.Options[i];
        string number=(i+1).ToString();
        var content=new DockPanel{LastChildFill=true};
        var chip=new Border{CornerRadius=new CornerRadius(6),Background=Ink("#FFD99E"),Width=23,Height=23,Margin=new Thickness(0,0,9,0),
          Child=new TextBlock{Text=number,FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Ink("#843C1B"),
           HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        DockPanel.SetDock(chip,Dock.Left);content.Children.Add(chip);
        var action=Caption(turn.ChoosingLink?"复制":"选用");
        action.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(action,Dock.Right);content.Children.Add(action);
        var title=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=14,Foreground=Ink("#533326"),VerticalAlignment=VerticalAlignment.Center};
        title.Text=turn.ChoosingLink&&row.Label.Length>0?row.Label+"\n"+row.Value:row.Value;
        content.Children.Add(title);
        var button=new Button{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=row.Intro.Length>0?row.Intro:row.Value,Margin=new Thickness(0,4,0,0),
          Background=Ink("#FFF2DF"),Padding=new Thickness(9,7,9,7)};
        button.Click+=async(s,e)=>{
          if(closed||pending!=null||last!=turn)return;
          if(!turn.ChoosingLink&&input.Text.Length>0&&input.Text!=selectedDraft){
            notice.Text="已保留你的草稿，清空后可以选择回复。";input.Focus();return;
          }
          turn.RejectNext=false;
          Ready();
          foreach(Button item in list.Children)item.Background=Ink("#FFF2DF");
          button.Background=Ink("#FFDEAC");
          detail.Text=number+"  简介    "+row.Intro;
          bubble.Visibility=row.Intro.Length>0?Visibility.Visible:Visibility.Collapsed;
          if(turn.ChoosingLink){
            try{Clipboard.SetText(row.Value);action.Text="已复制";buddy.Say("网址收好啦","带走这一条！");}catch{action.Text="请重试";}
            await Task.Delay(1400);action.Text="复制";return;
          }
          buddy.Browse();
          changingChoice=true;
          try{input.Text=selectedDraft=row.Value;}finally{changingChoice=false;}
          input.CaretIndex=input.Text.Length;input.Focus();Ready();
        };
        list.Children.Add(button);
      }
      if(!CanContinue)return;
      var reject=new Button{Margin=new Thickness(0,5,0,0),
        HorizontalContentAlignment=HorizontalAlignment.Left,Background=Ink("#F8EDDC"),Foreground=Ink("#824326"),
        Padding=new Thickness(12,7,9,7)};
      LabelReject(reject);
      reject.Click+=(s,e)=>{
        if(closed||pending!=null||last!=turn)return;
        buddy.Say("再换个方向吧","这窝都不合适？");
        if(input.Text==selectedDraft)input.Clear();
        foreach(Button item in list.Children)item.Background=Ink("#FFF2DF");
        reject.Background=Ink("#FFDEAC");bubble.Visibility=Visibility.Collapsed;
        turn.RejectNext=true;
        notice.Text="你更想要什么样的？补充一句，我换个方向。";
        input.Focus();input.CaretIndex=input.Text.Length;Update();
      };
      list.Children.Add(reject);
    }
    Border Message(string text,bool mine,string meta){
      var body=new TextBox{Text=text,IsReadOnly=true,IsReadOnlyCaretVisible=false,IsTabStop=false,
        Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=Ink("#422D24"),
        FontSize=15,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(0),FocusVisualStyle=null,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
      TextBlock.SetLineHeight(body,24);
      body.PreviewMouseWheel+=(s,e)=>{history.ScrollToVerticalOffset(history.VerticalOffset-e.Delta*0.55);e.Handled=true;};
      var stack=new StackPanel();
      if(!mine||meta!=null){
        var heading=new DockPanel{Margin=new Thickness(2,0,0,6)};
        var label=Caption((mine?"":"Codex")+(meta==null?"":mine?meta:"  ·  "+meta));
        label.FontWeight=FontWeights.SemiBold;
        if(!mine&&!last.ChoosingLink){
          var copy=new Button{Content="复制",Background=Ink("#F9EFE1"),Padding=new Thickness(10,3,10,3),FontSize=12};
          DockPanel.SetDock(copy,Dock.Right);heading.Children.Add(copy);
          copy.Click+=async(s,e)=>{
            try{Clipboard.SetText(text);copy.Content="已复制";buddy.Say("复制好啦","没沾上爪印！");}catch{copy.Content="请重试";}
            await Task.Delay(1500);copy.Content="复制";
          };
        }
        heading.Children.Add(label);stack.Children.Add(heading);
      }
      bool showFirst=!mine&&last.Options!=null&&(text.Length>130||text.Count(c=>c=='\n')>=4);
      if(showFirst){
        OfferChoices(stack,last);body.Margin=new Thickness(0,10,0,0);
      }
      stack.Children.Add(body);
      if(!mine&&!showFirst)OfferChoices(stack,last);
      var card=new Border{Background=Ink(mine?"#FFE2AD":"#FFFFFF"),BorderThickness=new Thickness(1),
        BorderBrush=Ink(mine?"#F6D59C":"#EFDFCE"),Padding=new Thickness(12,10,12,11),Child=stack,
        CornerRadius=mine?new CornerRadius(14,4,14,14):new CornerRadius(4,14,14,14),
        HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Stretch,
        Margin=new Thickness(mine?28:0,0,0,13)};
      turns.Children.Add(card);
      return card;
    }
    async Task Send(){
      string draft=input.Text;
      string question=draft.Trim().Replace("\r\n","\n").Replace('\r','\n').Replace('\t',' ');
      if(closed||pending!=null||!CanContinue||question.Length==0)return;
      if(last.Answer==null)turns.Children.Clear();
      var bubble=Message(question,true,null);
      using(var request=new CancellationTokenSource()){
        pending=request;if(activeOptions!=null)activeOptions.IsEnabled=false;
        input.Clear();input.IsReadOnly=true;MarkInput();Update();
        buddy.Say("我帮你守着","等我抖抖耳朵","让我想想呀");
        notice.Text=OwnerMemory.IsQuery(question)?"正在查看本机偏好…":"Codex 正在思考…";history.ScrollToEnd();
        try{
          var next=await submit(last,question,request.Token);
          request.Token.ThrowIfCancellationRequested();
          last=next;
          buddy.Say("有回音啦！","一起看看？","等到啦！");
          var answer=Message(next.Answer,false,next.Status);
          while(turns.Children.Count>80)turns.Children.RemoveAt(0);
          Ready();history.UpdateLayout();
          history.ScrollToVerticalOffset(answer.TranslatePoint(new Point(),turns).Y);
        }catch(Exception e){
          if(closed)return;
          turns.Children.Remove(bubble);
          input.Text=draft;input.CaretIndex=input.Text.Length;
          notice.Text=request.IsCancellationRequested?"已停止，消息已放回输入框":e is InvalidOperationException?e.Message:"发送失败，请重试";
        }finally{
          pending=null;
          if(!closed){if(activeOptions!=null)activeOptions.IsEnabled=true;input.IsReadOnly=false;MarkInput();Update();if(View.IsActive)input.Focus();}
        }
      }
    }
  }
}
