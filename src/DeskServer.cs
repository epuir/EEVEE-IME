using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EeveeIme {
  // This endpoint is only carried by TaskHostPipe between two verified peers.
  // It is not part of the terminal launch, model or input method protocols.
  internal sealed class DeskAction {
    public string Op,Epoch,Id,Value,File;
    public int Index;
    public double Number;
    public double[] Parameters;
    public string[] Keys;
    public EffectRecord Proposal;
  }
  internal sealed class DeskFrame {
    public string Epoch,Error;
    public bool SupportsTunedReplay;
    public DeskLive[] Live;
    public DeskRow[] Recent,Favorites;
    public string[] Status;
    public double[][] Values;
    public DeskBody[] Bodies;
  }
  internal sealed class DeskBody {
    public string Id,Command,SavedBody;
  }
  internal sealed class DeskRow {
    public EffectRecord Record;
    public string File,Star;
    public bool Login;
    internal static DeskRow Meta(EffectRecord item,string star){
      var copy=item.Copy();
      copy.Command=copy.SavedBody=null;
      return new DeskRow{Record=copy,File=item.SessionFile,Star=star,Login=item.AtLogin};
    }
    internal EffectRecord Restore(bool favorite,Dictionary<string,DeskBody> bodies){
      var r=Record.Copy();
      r.SessionFile=File;r.IsFavorite=favorite;r.Starred=Star!=null;r.AtLogin=Login;
      if(r.Script){
        if(!bodies.TryGetValue(r.Id,out var code))throw new InvalidDataException();
        r.Command=code.Command;r.SavedBody=code.SavedBody;
        if(!r.ValidProgram())throw new InvalidDataException();
      }
      return r;
    }
  }
  internal sealed class DeskLive {
    public HostReply.Visual State;
    public DeskRow Row;
    public long Started;
    public string Playback;
  }

  // The host owns execution, parameter handles, file persistence and shutdown.
  // A fresh epoch invalidates stale clicks even after the host itself restarts.
  internal sealed class DeskServer {
    const string Changed="任务或记录已变化，已刷新，请重新选择。";
    readonly EffectHub hub;
    string epoch=Guid.NewGuid().ToString("N");
    internal DeskServer(EffectHub hub){
      this.hub=hub;
      hub.Changed+=Invalidate;
      hub.LibraryChanged+=Invalidate;
    }
    void Invalidate()=>epoch=Guid.NewGuid().ToString("N");
    static double[] Parameters(ScriptPanel panel)=>panel==null||panel.Closed?null:
      Enumerable.Range(0,panel.Items.Length).Select(i=>panel.Value(i)).ToArray();
    DeskFrame Read(string known){
      var live=hub.Snapshot();
      var frame=new DeskFrame{Epoch=epoch,Error=hub.LibraryError,SupportsTunedReplay=true,
        Status=live.Select(hub.Status).ToArray(),Values=live.Select(t=>Parameters(hub.PanelFor(t))).ToArray()};
      if(known==epoch)return frame;
      frame.Live=live.Select(t=>new DeskLive{State=new HostReply.Visual(t),Playback=t.PlaybackStatus,
        Started=t.Started.Ticks,Row=DeskRow.Meta(hub.CaptureForDesk(t),hub.FavoriteFor(t)?.Id)}).ToArray();
      frame.Recent=hub.Recent().Select(r=>DeskRow.Meta(r,r.Starred?hub.FavoriteFor(r)?.Id:null)).ToArray();
      frame.Favorites=hub.Favorites().Select(r=>DeskRow.Meta(r,r.Id)).ToArray();
      return frame;
    }
    // Large scripts are immutable by record ID. Transfer only cache misses
    // and stay below the pipe frame limit even with JSON escaping.
    DeskFrame Scripts(string[] keys){
      if(keys==null||keys.Length==0||keys.Length>128)throw new InvalidOperationException();
      var pending=new HashSet<string>(keys);
      var result=new List<DeskBody>();
      int units=0;
      foreach(var row in hub.Snapshot().Where(t=>t.Script).Select(t=>t.Program).Concat(hub.Recent()).Concat(hub.Favorites())){
        if(!row.Script||!pending.Remove(row.Id))continue;
        int size=row.Command.Length+(row.SavedBody?.Length??0);
        if(units+size>1024*1024)break;
        units+=size;
        result.Add(new DeskBody{Id=row.Id,Command=row.Command,SavedBody=row.SavedBody});
      }
      return new DeskFrame{Epoch=epoch,Bodies=result.ToArray()};
    }
    internal void Handle(DeskAction q,HostReply reply){
      if(q==null)throw new InvalidOperationException();
      if(q.Op=="read"){reply.Desk=Read(q.Epoch);return;}
      // Saving a preview is an append with a fresh ID. The originating
      // task need not be running and the service may have recycled meanwhile.
      if(q.Epoch!=epoch&&q.Op!="save"){reply.Error=Changed;reply.Desk=Read(null);return;}
      if(q.Op=="scripts"){reply.Desk=Scripts(q.Keys);return;}
      reply.Error=Apply(q);
      reply.Desk=Read(q.Epoch);
    }
    string Apply(DeskAction q){
      var live=hub.Snapshot().FirstOrDefault(t=>t.Id==q.Id);
      switch(q.Op){
        case "stop-all":hub.CloseAllTasks();return null;
        case "clear":return hub.ClearRecent();
        case "save":return hub.SaveDeskRevision(q.Proposal,q.Id,q.File);
        case "window":return TerminalLink.Request(); // Older panel's detach button.
        case "stop":if(live==null)return Changed;hub.CloseTask(live.Id);return null;
        case "star-live":return live==null?Changed:hub.ToggleStar(live);
        case "control":return live==null?Changed:hub.Control(live,q.Value);
        case "set":case "reset":{
          var panel=hub.PanelFor(live);
          if(panel==null||panel.Closed)return Changed;
          if(q.Op=="reset")panel.Reset();
          else{
            if(q.Index<0||q.Index>=panel.Items.Length||double.IsInfinity(q.Number)||double.IsNaN(q.Number))return Changed;
            panel.Set(q.Index,q.Number);
          }
          return null;
        }
      }
      var row=hub.Recent().Concat(hub.Favorites()).FirstOrDefault(r=>r.Id==q.Id);
      if(row==null)return Changed;
      switch(q.Op){
        case "forget":return hub.Forget(row);
        case "login":return q.Value=="on"||q.Value=="off"?hub.SetLogin(row,q.Value=="on"):Changed;
        case "rename":return hub.RenameFavorite(row,q.Value);
        case "replay-tuned":
          return row.Script&&q.Parameters!=null&&q.Parameters.Length>0&&q.Parameters.Length<=16
            ?hub.Replay(row,values:q.Parameters):Changed;
        case "replay":case "star-row":
          // Choose music on the caller's dispatcher before issuing the request.
          // A native picker must not block the task service or a pipe timeout.
          if(row.HasPlayer&&(q.Op=="replay"?!EffectHub.LocalTrack(row.SessionFile)||!File.Exists(row.SessionFile):
              !row.Starred&&row.NeedsFile)){
            if(!EffectHub.LocalTrack(q.File)||!File.Exists(q.File))return "请选择本机音乐文件";
          }
          return q.Op=="replay"?hub.Replay(row,chosen:q.File):hub.ToggleStar(row,q.File);
        default:return Changed;
      }
    }
  }
  internal sealed partial class EffectHub {
    internal EffectRecord CaptureForDesk(EffectState state)=>Capture(state);
    internal string SaveDeskRevision(EffectRecord item,string originalId,string file){
      if(item==null||!Guid.TryParseExact(originalId,"N",out _)||!Guid.TryParseExact(item.Id,"N",out _)||
         item.Executed||item.FavoriteName!=null||
         item.FavoriteId!=null||item.Track!=null||item.SavedBody!=null||string.IsNullOrEmpty(item.Origin)||
         item.Origin.Length>128||item.Source==null||item.Command!=null&&!item.Script||
         item.Script&&!item.ValidProgram())return Missing;
      if(!item.Script){
        if(item.Kind!="snow"&&item.Kind!="rain"&&item.Kind!="stars"&&item.Kind!="confetti"&&!item.Music||
           item.ScriptName!=null||item.DirectoryPath!=null||item.Source!=""&&(item.Music||item.Source!="player"&&item.Source!="output"))
          return Missing;
        if(!item.Music){
          var players=item.Source=="player"?new[]{new EffectState{Kind="music",Id="player"}}:Array.Empty<EffectState>();
          item.Start(players);
        }
        if(file!=null&&(!item.HasPlayer||!LocalTrack(file)))return Missing;
        item.SessionFile=file;
      }
      return library.AddRevision(item,originalId);
    }
  }
}
