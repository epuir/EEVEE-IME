using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EeveeIme {
  // Switching between the list and a discussion reuses its original view,
  // including the captured task, unfinished draft and revision history.
  internal sealed class EmbeddedDiscussions : IDisposable {
    sealed class Session {
      internal string Key,Title;
      internal TerminalDiscussionView View;
    }
    readonly Window owner;
    readonly Action<Grid> show;
    readonly Action back;
    readonly Func<RevisionClient> create;
    readonly Func<EffectRecord,string,string> save;
    readonly Dictionary<string,Session> sessions=new Dictionary<string,Session>();
    Session active;
    bool disposed;
    internal bool Active=>active!=null;
    internal bool Busy=>sessions.Values.Any(s=>s.View.HasContent);
    internal Button ResumeButton{get;}=new Button{
      Name="ResumeDiscussion",Content="继续讨论",Padding=new Thickness(10,6,10,6),
      Visibility=Visibility.Collapsed,ToolTip="回到本次打开的任务讨论，包括已经停止的任务"
    };

    internal EmbeddedDiscussions(Window owner,Action<Grid> show,Action back,Func<RevisionClient> create,
        Func<EffectRecord,string,string> save){
      this.owner=owner;this.show=show;this.back=back;this.create=create;this.save=save;
      ResumeButton.SetResourceReference(Control.ForegroundProperty,"Accent");
      ResumeButton.Click+=(s,e)=>Resume();
      owner.Closed+=OwnerClosed;
    }
    void OwnerClosed(object sender,EventArgs args)=>Dispose();

    internal string Open(string key,EffectRecord source,string title,string tuning){
      if(disposed||string.IsNullOrWhiteSpace(key)||source==null)return "任务已变化，请重新选择。";
      if(!sessions.TryGetValue(key,out var session)){
        var basis=source.Copy();
        session=new Session{Key=key,Title=title};
        session.View=new TerminalDiscussionView(title,basis,tuning,create,proposal=>save(proposal,basis.Id),
          Leave,()=>End(session));
        sessions.Add(key,session);
      }
      Attach(session);
      return null;
    }

    void Attach(Session session){
      if(disposed||active==session||!sessions.TryGetValue(session.Key,out var known)||known!=session)return;
      if(active!=null)Leave();
      active=session;
      Refresh();
      show(session.View.Root);
    }

    // Returning to the list preserves unfinished revisions even when the
    // starting task subsequently disappears from Current or Recent.
    internal void Leave(){
      var session=active;
      if(session==null)return;
      active=null;
      if(!session.View.HasContent){
        sessions.Remove(session.Key);
        session.View.Dispose();
      }
      Refresh();
      back();
    }

    void End(Session session){
      if(active!=session)return;
      active=null;
      sessions.Remove(session.Key);
      session.View.Dispose();
      Refresh();
      back();
    }

    void Refresh(){
      ResumeButton.Visibility=!disposed&&active==null&&sessions.Count>0?Visibility.Visible:Visibility.Collapsed;
    }
    void Resume(){
      if(disposed||active!=null||sessions.Count==0)return;
      if(sessions.Count==1){Attach(sessions.Values.Single());return;}
      var menu=new ContextMenu{Placement=PlacementMode.Bottom,PlacementTarget=ResumeButton};
      foreach(var session in sessions.Values){
        var item=new MenuItem{Header=new TextBlock{
          Text=session.Title,MaxWidth=300,
          TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=session.Title
        }};
        item.Click+=(s,e)=>Attach(session);
        menu.Items.Add(item);
      }
      menu.IsOpen=true;
    }

    public void Dispose(){
      if(disposed)return;
      disposed=true;
      owner.Closed-=OwnerClosed;
      active=null;
      foreach(var session in sessions.Values)session.View.Dispose();
      sessions.Clear();
      Refresh();
    }
  }
}
