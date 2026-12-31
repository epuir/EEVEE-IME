using System;
using System.IO;
using System.Linq;

namespace EeveeIme {
  internal sealed partial class EffectHub {
    readonly EffectLibrary library;
    internal string LibraryError=>library.Error;
    internal event Action LibraryChanged {add=>library.Changed+=value;remove=>library.Changed-=value;}
    internal EffectRecord[] Recent()=>library.Rows(false);
    internal EffectRecord[] Favorites()=>library.Rows(true);
    internal EffectRecord FavoriteFor(EffectState state)=>state==null?null:library.Favorite(Capture(state));
    internal EffectRecord FavoriteFor(EffectRecord row)=>library.Favorite(library.Current(row));
    internal string RenameFavorite(EffectRecord target,string name)=>closed?Missing:library.Rename(target,name);
#if CHECK
    internal Func<FavoriteNaming> CreateNamer;
#endif
    internal string Forget(EffectRecord row)=>row==null||row.IsFavorite?"请选择最近记录":library.Forget(row.Id);
    internal string ClearRecent()=>library.Forget(null);
    string PlayerFile(EffectState state){
      var id=state.Music?state.Id:state.Source;
      return tasks.Find(t=>t.State.Id==id&&t.State.Music)?.FileName;
    }
    EffectRecord Capture(EffectState state)=>state.Script?state.Program.Copy():EffectRecord.Capture(state,PlayerFile(state));
    internal void RecordGenerated(EffectPlan plan){
      // Pause and resume are controls, never startable presets.
      if(plan.RecordId!=null||!(plan.Action=="start"||plan.Action=="set"||
         plan.Action=="link"||plan.Action=="unlink"))return;
      var row=Capture(plan.After);
      row.Origin=plan.Origin;
      plan.RecordId=row.Id;
      library.Add(row);
    }
    internal bool Starred(EffectState state)=>state!=null&&library.Starred(Capture(state));
    internal string ToggleStar(EffectState state){
      if(closed||state==null||!tasks.Any(t=>t.State.Id==state.Id&&t.State.Revision==state.Revision))
        return EffectPlan.Changed().Message;
      var item=Capture(state);
      return library.Toggle(item,library.Starred(item));
    }
    const string Missing="记录已更新，请重新选择";
    const string Canceled="已取消选曲";
    internal string ToggleStar(EffectRecord row,string chosen=null){
      var item=library.Current(row);
      if(closed||item==null||library.Starred(item)!=row.Starred)return Missing;
      if(!row.Starred&&item.NeedsFile){
        string track=chosen??PickTrack();
        if(track==null)return Canceled;
        if(closed||library.Current(row)==null)return Missing;
        if(!LocalTrack(track)||!File.Exists(track))return "请选择本地音频文件";
        item.SessionFile=track;
      }
      return library.Toggle(item,row.Starred);
    }
    // Reopen the immutable record, never accept a command from the caller.
    internal string Replay(EffectRecord row,bool atLogin=false,string chosen=null,double[] values=null){
      var item=library.Current(row);
      if(closed||item==null)return Missing;
      if(atLogin&&(!row.IsFavorite||library.Favorite(row)?.AtLogin!=true))return Missing;
      string track=item.SessionFile;
      try{
        if(item.Script)return RunProgram(item,item.DirectoryPath,values:values);
        if(!item.Music&&tasks.Count(t=>!t.State.Music&&!t.State.Script)>=EffectPlan.MaxVisuals)
          return "桌面效果已满，请先在任务中心关闭一个效果";
        if(item.HasPlayer&&(!LocalTrack(track)||!File.Exists(track))){
          if(atLogin)return "找不到收藏的本地音乐文件。";
          track=chosen??PickTrack();
          if(track==null)return Canceled;
          if(closed||library.Current(row)==null)return Missing;
          if(!LocalTrack(track)||!File.Exists(track))return "请选择本地音频文件";
        }
        EffectState added=null;
        if(item.HasPlayer){
          var active=tasks.SingleOrDefault(t=>t.State.Music);
          if(active!=null){
            if(!string.Equals(active.FileName,track,StringComparison.OrdinalIgnoreCase))
              return "已有其他音乐任务，请先在任务中心关闭它";
            if(active.State.Paused){
              var error=Control(active.State,"resume");
              if(error!=null)return error;
            }
            if(item.Music){
              library.Executed(item.Id,track);
              return null;
            }
          }else{
            var player=EffectPlan.Parse("start music","任务中心",Snapshot());
            if(item.Music)player.RecordId=item.Id;
            var error=Apply(player,track);
            if(error!=null||item.Music)return error;
            added=player.After;
          }
        }
        var plan=item.Start(Snapshot());
        plan.RecordId=item.Id;
        string result=Apply(plan);
        // Roll back only the player created by this failed compound launch.
        // Never touch an existing or subsequently replaced player.
        if(result!=null&&added!=null){
          var fresh=tasks.FirstOrDefault(t=>t.State==added);
          if(fresh!=null)Remove(fresh);
        }
        return result;
      }catch(InvalidOperationException ex){return ex.Message;}
    }
  }
}
