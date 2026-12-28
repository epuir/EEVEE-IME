using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace EeveeIme {
  internal sealed partial class DiscussionWindow {
    // Only identity travels across command cards. A window is not a source
    // of model history; each follow-up still uses its own authorized turn.
    readonly Tuple<string,string,string,string,bool> scope;
    static Tuple<string,string,string,string,bool> ScopeOf(Discussion turn){
      if(turn.LocalProfile||turn.ExternalQuery||turn.Answer==null||string.IsNullOrEmpty(turn.Id))return null;
      if(!turn.Navigation&&!string.IsNullOrEmpty(turn.TaskId))
        return Tuple.Create(turn.TaskId,"","","",false);
      if(string.IsNullOrEmpty(turn.App)||string.IsNullOrEmpty(turn.Owner)||string.IsNullOrEmpty(turn.FieldKey))return null;
      return Tuple.Create("",turn.App,turn.Owner,turn.FieldKey,turn.Navigation);
    }
    internal bool Accepts(Discussion turn)=>!closed&&last.Recipient==turn.Recipient&&scope!=null&&scope.Equals(ScopeOf(turn));

    Discussion draftParent;
    Border pendingQuestion;
    bool HasDraft=>input.Text.Length>0||HasFiles||reading||editing!=null;
    void SetOrigin(Discussion turn){
      var origin=Find<TextBlock>("Origin");
      origin.Text=AppScope.Name(turn.App)+"  ·  "+(turn.Title??"独立对话");
      origin.ToolTip=origin.Text;
    }
    string ReplyHint(){
      var question=(draftParent.Question??"").Replace('\r',' ').Replace('\n',' ').Trim();
      if(question.Length>20)question=question.Substring(0,char.IsHighSurrogate(question[19])?19:20)+"…";
      return "正在回复「"+question+"」";
    }
    void ReleaseEmptyDraft(){
      if(draftParent==null||HasDraft)return;
      draftParent=null;
      Ready();
    }
    void TrimHistory(){
      // Keep complete pairs, including when the live reply has a temporary bubble.
      while(turns.Children.Count>80)turns.Children.RemoveRange(0,2);
    }
    internal void Receive(Discussion turn,bool activate){
      var existing=turns.Children.OfType<Border>().FirstOrDefault(b=>turn.Id.Equals(b.Tag));
      if(activate){
        if(View.WindowState==WindowState.Minimized)View.WindowState=WindowState.Normal;
        View.Activate();
      }
      if(existing!=null){
        // Restoring a specific historical question is an explicit user action.
        // A duplicate delivery from the broker must be a complete no-op.
        if(activate){
          if(pending==null&&!HasDraft){
            draftParent=last.Id==turn.Id?null:turn;
            Ready();
          }
          ScrollTo(existing);
        }
        return;
      }
      if(pending==null&&draftParent==null&&(HasDraft||last.RejectNext))draftParent=last;
      last=turn;selectedDraft=null;
      SetOrigin(turn);
      // Keep an in-flight chat question paired with its live answer at the
      // bottom. Its cancellation can then remove only its own two elements.
      string source=AppScope.Name(turn.App)+(turn.Image?"  ·  已附原窗口截图":"");
      Message(turn.Question,true,source,pendingQuestion,turn.Pictures);
      var answer=Message(turn.Answer,false,turn.Status,pendingQuestion);
      TrimHistory();
      if(pending==null){
        context.Visibility=Visibility.Collapsed;
        Ready();
      }else Update();
      ShowReply(answer);
    }

    internal int Unread{get;private set;}
    Border latestUnread;
    void ScrollTo(Border answer){
      if(answer.Parent!=turns)return;
      history.UpdateLayout();
      history.ScrollToVerticalOffset(answer.TranslatePoint(new Point(),turns).Y);
    }
    void ShowReply(Border answer){
      if(View.WindowState!=WindowState.Minimized){ScrollTo(answer);return;}
      latestUnread=answer;
      Unread++;
      // Keep the exact window title used by the installer to protect drafts.
      // The taskbar receives a count only, never the question or the answer.
      if(View.TaskbarItemInfo==null)View.TaskbarItemInfo=new TaskbarItemInfo();
      View.TaskbarItemInfo.Overlay=Badge(Unread);
      if(Unread==1)FlashTaskbar(true);
    }
    void ReadOnRestore(){
      if(Unread==0||View.WindowState==WindowState.Minimized)return;
      Unread=0;
      FlashTaskbar(false);
      View.TaskbarItemInfo.Overlay=null;
      var answer=latestUnread;latestUnread=null;
      ScrollTo(answer);
    }
    static ImageSource Badge(int count){
      var group=new DrawingGroup();
      using(var dc=group.Open()){
        dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(207,61,45)),new Pen(Brushes.White,1),new Point(8,8),7.5,7.5);
        var text=new FormattedText(count>9?"9+":count.ToString(),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
          new Typeface("Segoe UI Bold"),count>9?9:11,Brushes.White,1.0);
        dc.DrawText(text,new Point(8-text.Width/2,8-text.Height/2));
      }
      var image=new DrawingImage(group);
      image.Freeze();
      return image;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo {
      internal uint Size;
      internal IntPtr Handle;
      internal uint Flags,Count,Timeout;
    }
    [DllImport("user32.dll")]static extern bool FlashWindowEx(ref FlashInfo info);
    void FlashTaskbar(bool start){
      var info=new FlashInfo{Size=(uint)Marshal.SizeOf(typeof(FlashInfo)),Handle=new WindowInteropHelper(View).Handle,
        Flags=start?2u:0u,Count=start?3u:0u};
      if(info.Handle!=IntPtr.Zero)FlashWindowEx(ref info);
    }
  }
}
