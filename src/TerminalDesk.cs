using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EeveeIme {
  // The control center owns this client, not the running jobs. Tests may
  // provide a local EffectHub instead of an isolated task host.
  internal sealed class TerminalDesk : IDisposable {
    readonly EffectHub local;
    readonly TaskHostClient client;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly DispatcherTimer clock=new DispatcherTimer(DispatcherPriority.Background);
    readonly Dictionary<string,ScriptPanel> panels=new Dictionary<string,ScriptPanel>();
    Dictionary<string,DeskBody> bodies=new Dictionary<string,DeskBody>();
    EffectState[] live=Array.Empty<EffectState>();
    EffectRecord[] recent=Array.Empty<EffectRecord>(),favorites=Array.Empty<EffectRecord>();
    DeskFrame frame;
    string[] status;
    bool reading,closed,watching;
    long sequence;
    internal Func<FavoriteNaming> CreateNamer;
    internal EmbeddedDiscussions Conversations;
    internal Action<string> Availability,Notice;
    internal Action ParametersChanged;
    internal bool Ready=>local!=null||frame!=null;
    internal TerminalDesk(EffectHub hub){
      local=hub;
#if CHECK
      CreateNamer=()=>hub.CreateNamer?.Invoke();
#endif
    }
    internal TerminalDesk(TaskHostClient owner){
      client=owner;
      clock.Tick+=(s,e)=>Poll();
    }
    internal string CenterShortcut=>local!=null?local.CenterShortcut:client.CenterShortcut;
    internal string LibraryError=>local!=null?local.LibraryError:frame?.Error;
    internal int RunningCount=>local!=null?local.RunningCount:live.Count(s=>s.Running);
    internal EffectState[] Snapshot()=>local!=null?local.Snapshot():live;
    internal EffectRecord[] Recent()=>local!=null?local.Recent():recent;
    internal EffectRecord[] Favorites()=>local!=null?local.Favorites():favorites;
    event Action updated;
    internal event Action Changed {
      add{if(local!=null)local.Changed+=value;}
      remove{if(local!=null)local.Changed-=value;}
    }
    internal event Action LibraryChanged {
      add{if(local!=null)local.LibraryChanged+=value;else updated+=value;}
      remove{if(local!=null)local.LibraryChanged-=value;else updated-=value;}
    }
    int Index(EffectState state)=>Array.IndexOf(live,state);
    internal EffectRecord FavoriteFor(EffectState state){
      if(local!=null)return local.FavoriteFor(state);
      int i=Index(state);
      return i<0||frame==null?null:favorites.FirstOrDefault(r=>r.Id==frame.Live[i].Row.Star);
    }
    internal EffectRecord FavoriteFor(EffectRecord row){
      if(local!=null)return local.FavoriteFor(row);
      if(row==null)return null;
      var id=row.IsFavorite?row.Id:frame?.Recent.FirstOrDefault(r=>r.Record.Id==row.Id)?.Star;
      return favorites.FirstOrDefault(r=>r.Id==id);
    }
    internal string Status(EffectState state){
      if(local!=null)return local.Status(state);
      int i=Index(state);
      return i<0?"":status[i];
    }
    internal ScriptPanel PanelFor(EffectState state){
      if(local!=null)return local.PanelFor(state);
      return state!=null&&Index(state)>=0&&panels.TryGetValue(state.Id,out var panel)?panel:null;
    }

    // Poll only while the list is visible. A legacy host can keep running its
    // jobs: use status probes, which never reset its retirement countdown.
    internal void Watch(bool enable){
      if(closed||client==null)return;
      watching=enable;
      clock.Stop();
      if(!enable)return;
      Poll();
      clock.Start();
    }
    const string Waiting="旧版任务后台仍在运行。已有任务会继续运行，后台空闲后本页会自动连接。";
    const string Failed="正在重新连接任务中心。请核对任务状态，避免重复运行。";
    const string ChangedText="任务已变化，请重新选择。";
    async void Poll(){
      if(reading||!watching||closed)return;
      reading=true;
      long turn=++sequence;
      try{
        if(frame==null){
          var probe=await client.DeskAsync(null,stop.Token,true);
          if(closed||turn!=sequence)return;
          if(!probe.SupportsDesk){Availability?.Invoke(Waiting);return;}
        }
        var reply=await client.DeskAsync(new DeskAction{Op="read",Epoch=frame?.Epoch},stop.Token);
        if(closed||turn!=sequence)return;
        if(reply.Error!=null||reply.Desk==null)throw new InvalidDataException();
        var data=await Complete(reply.Desk,bodies,stop.Token);
        if(closed||turn!=sequence)return;
        Publish(reply.Desk,data);
        Availability?.Invoke(null);
      }catch(Exception){
        if(!closed&&turn==sequence){frame=null;Availability?.Invoke(Failed);}
      }finally{
        reading=false;
        clock.Interval=TimeSpan.FromMilliseconds(!Ready?2750:live.Length==0?1200:550);
      }
    }
    async Task<Dictionary<string,DeskBody>> Complete(DeskFrame next,Dictionary<string,DeskBody> prior,CancellationToken ct){
      if(next.Live==null)return prior;
      var all=next.Live.Select(t=>t.Row).Concat(next.Recent).Concat(next.Favorites);
      var ids=all.Where(r=>r.Record.Script).Select(r=>r.Record.Id).Distinct().ToArray();
      var cache=new Dictionary<string,DeskBody>();
      foreach(string id in ids)if(prior.TryGetValue(id,out var item))cache.Add(id,item);
      while(cache.Count<ids.Length){
        var keys=ids.Where(id=>!cache.ContainsKey(id)).Take(128).ToArray();
        var response=await client.DeskAsync(new DeskAction{Op="scripts",Epoch=next.Epoch,Keys=keys},ct).ConfigureAwait(false);
        if(response.Desk?.Epoch!=next.Epoch||response.Desk.Bodies==null||response.Desk.Bodies.Length==0)
          throw new InvalidDataException();
        foreach(var item in response.Desk.Bodies)cache.Add(item.Id,item);
      }
      return cache;
    }
    void Publish(DeskFrame next,Dictionary<string,DeskBody> cache){
      bool changed=next.Live!=null;
      if(changed){
        var states=next.Live.Select(t=>{
          var state=t.State.Restore();
          state.Started=new DateTime(t.Started,DateTimeKind.Local);
          state.PlaybackStatus=t.Playback;
          if(state.Script)state.Program=t.Row.Restore(false,cache);
          return state;
        }).ToArray();
        var items=next.Recent.Select(t=>t.Restore(false,cache)).ToArray();
        var stars=next.Favorites.Select(t=>t.Restore(true,cache)).ToArray();
        foreach(string id in panels.Keys.Where(id=>!states.Any(s=>s.Id==id&&s.Running)).ToArray()){
          panels[id].Dispose();panels.Remove(id);
        }
        frame=next;live=states;recent=items;favorites=stars;bodies=cache;
      }
      if(next.Epoch!=frame?.Epoch)return;
      status=next.Status;
      bool paramsChanged=false;
      for(int i=0;i<live.Length;i++){
        var values=next.Values[i];
        if(values==null)continue;
        var state=live[i];
        if(!panels.TryGetValue(state.Id,out var panel)){
          panel=ScriptPanel.Parse(state.Program.SavedBody??state.Command);
          if(panel==null||panel.Items.Length!=values.Length)continue;
          panels.Add(state.Id,panel);
        }
        for(int k=0;k<values.Length;k++){
          if(panel.Value(k)==values[k])continue;
          panel.Set(k,values[k]);paramsChanged=true;
        }
      }
      if(changed)updated?.Invoke();
      if(paramsChanged)ParametersChanged?.Invoke();
    }
    // Clicks target one exact host generation. Never retry a mutation after
    // timeout, including replay and save. A later poll recovers the display.
    string Apply(DeskAction action){
      bool save=action.Op=="save";
      if(closed||frame==null&&!save)return Failed;
      ++sequence;
      action.Epoch=frame?.Epoch;
      try{
        var result=client.DeskAsync(action,stop.Token,save).GetAwaiter().GetResult();
        if(result.Desk!=null)
          Publish(result.Desk,Complete(result.Desk,bodies,stop.Token).GetAwaiter().GetResult());
        else Poll();
        return result.Error;
      }catch(Exception){Poll();return Failed;}
    }
    void Report(string error){if(error!=null)Notice?.Invoke(error);}
    internal void CloseTask(string id){
      if(local!=null)local.CloseTask(id);
      else Report(Apply(new DeskAction{Op="stop",Id=id}));
    }
    internal void CloseAllTasks(){
      if(local!=null)local.CloseAllTasks();
      else Report(Apply(new DeskAction{Op="stop-all"}));
    }
    internal string Control(EffectState t,string action)=>local!=null?local.Control(t,action):
      Index(t)<0?ChangedText:Apply(new DeskAction{Op="control",Id=t.Id,Value=action});
    internal void SetParameter(EffectState t,ScriptPanel panel,int index,double value){
      if(panel!=PanelFor(t))return;
      if(local!=null){panel.Set(index,value);ParametersChanged?.Invoke();}
      else Report(Apply(new DeskAction{Op="set",Id=t.Id,Index=index,Number=value}));
    }
    internal void ResetParameters(EffectState t,ScriptPanel panel){
      if(panel!=PanelFor(t))return;
      if(local!=null){panel.Reset();ParametersChanged?.Invoke();}
      else Report(Apply(new DeskAction{Op="reset",Id=t.Id}));
    }
    internal string ToggleStar(EffectState t)=>local!=null?local.ToggleStar(t):
      Index(t)<0?ChangedText:Apply(new DeskAction{Op="star-live",Id=t.Id});
    internal string ToggleStar(EffectRecord r)=>local!=null?local.ToggleStar(r):RowAction(r,"star-row");
#if CHECK
    internal void TestLegacyReplay()=>frame.SupportsTunedReplay=false;
#endif
    internal string Replay(EffectRecord r,double[] values=null){
      if(local!=null)return local.Replay(r,values:values);
      if(values==null)return RowAction(r,"replay");
      if(frame?.SupportsTunedReplay==true)return Apply(new DeskAction{Op="replay-tuned",Id=r.Id,Parameters=values});
      // An older host can outlive an upgrade until all its jobs exit. Only
      // touch the copy returned by this single replay, never retry a launch.
      if(!r.Script||frame==null)return ChangedText;
      var before=live;
      string error=RowAction(r,"replay");
      if(error!=null)return error;
      var added=live.Where(t=>t.Program?.Id==r.Id&&!before.Any(b=>b.Id==t.Id)).ToArray();
      var panel=added.Length==1?PanelFor(added[0]):null;
      const string partial="任务已启动，旧版后台未能应用全部参数，请在「当前」中核对。";
      if(panel==null||panel.Items.Length!=values.Length)return partial;
      for(int i=0;i<values.Length;i++){
        if(values[i]==panel.Value(i))continue;
        if(panel.Closed||Apply(new DeskAction{Op="set",Id=added[0].Id,Index=i,Number=values[i]})!=null)return partial;
      }
      return null;
    }
    string RowAction(EffectRecord row,string op){
      string track=null;
      if(row.HasPlayer&&(op=="replay"?!EffectHub.LocalTrack(row.SessionFile)||!File.Exists(row.SessionFile):!row.Starred&&row.NeedsFile)){
        string before=frame?.Epoch;
        track=EffectHub.SelectTrack();
        if(track==null)return "已取消选曲";
        if(before!=frame?.Epoch)return ChangedText;
      }
      return Apply(new DeskAction{Op=op,Id=row.Id,File=track});
    }
    internal string Forget(EffectRecord r)=>local!=null?local.Forget(r):Apply(new DeskAction{Op="forget",Id=r.Id});
    internal string ClearRecent()=>local!=null?local.ClearRecent():Apply(new DeskAction{Op="clear"});
    internal string RenameFavorite(EffectRecord r,string name)=>local!=null?local.RenameFavorite(r,name):
      FavoriteFor(r)?.FavoriteName!=r.FavoriteName?ChangedText:Apply(new DeskAction{Op="rename",Id=r.Id,Value=name});
    internal string SetLogin(EffectRecord r,bool enabled)=>local!=null?local.SetLogin(r,enabled):
      FavoriteFor(r)?.AtLogin!=r.AtLogin?ChangedText:Apply(new DeskAction{Op="login",Id=r.Id,Value=enabled?"on":"off"});
    internal bool PreviewStarred(EffectRecord r)=>local!=null?local.PreviewStarred(r):client.PreviewStarred(r);
    internal string UsePreview(EffectRecord r,bool run){
      if(local!=null)return local.UsePreview(r,run);
      string error=client.UsePreview(r,run);
      Poll();
      return error;
    }
    internal string Save(EffectRecord item,string sourceId)=>local!=null?local.SaveDeskRevision(item,sourceId,item.SessionFile):
      Apply(new DeskAction{Op="save",Proposal=item,Id=sourceId,File=item.SessionFile});
    internal string Discuss(EffectRecord row){
      if(Conversations==null)return "请在控制中心打开任务讨论。";
      var current=(row.IsFavorite?Favorites():Recent()).FirstOrDefault(r=>r.Id==row.Id);
      if(current==null||!current.Same(row))return ChangedText;
      return Conversations.Open("record:"+row.Id,current,row.Title,"");
    }
    internal string Discuss(EffectState t){
      if(Conversations==null)return "请在控制中心打开任务讨论。";
      int index=Array.IndexOf(Snapshot(),t);
      if(index<0||!Ready)return ChangedText;
      var basis=local!=null?local.CaptureForDesk(t):frame.Live[index].Row.Restore(false,bodies);
      return Conversations.Open("current:"+t.Id,basis,FavoriteFor(t)?.FavoriteName??t.Title,EffectHub.DiscussionTuning(PanelFor(t)));
    }
    public void Dispose(){
      closed=true;clock.Stop();stop.Cancel();stop.Dispose();
      foreach(var p in panels.Values)p.Dispose();
      panels.Clear();bodies.Clear();
    }
  }
}
