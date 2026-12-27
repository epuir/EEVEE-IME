using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace EeveeIme {
  // Only public fields are serialized in the current-user encrypted store.
  // Commands are immutable snapshots, never launcher receipts or process IDs.
  internal sealed partial class EffectRecord {
    public string Id,Kind,Origin,Color,Source,Track,FavoriteId;
    // Optional on older encrypted records. Only the favorite owns the alias.
    public string FavoriteName;
    public long UtcTicks;
    public double Speed,Wind,Density,Sensitivity;
    public bool Pile,Executed;

    internal string SessionFile;
    internal bool Starred,IsFavorite,AtLogin;
    internal bool Music=>Kind=="music";
    internal bool HasPlayer=>Music||Source=="player";
    internal bool NeedsFile=>HasPlayer&&string.IsNullOrEmpty(SessionFile);
    internal string TrackName=>Path.GetFileName(SessionFile??"");
    internal string OriginalTitle=>Script?ScriptName:new EffectState{Kind=Kind}.Title;
    internal string Title=>FavoriteName??OriginalTitle;
    internal DateTime Created=>new DateTime(UtcTicks,DateTimeKind.Utc).ToLocalTime();
    internal string Status=>IsFavorite?(AtLogin?"开机自启":"已收藏"):Executed?"已运行":"已生成";
    internal string ListSummary {
      get{
        if(Script)return Origin+" · "+Command.Length+" 字符";
        if(Music)return NeedsFile?"运行时选择本地音乐":TrackName;
        var details=new List<string>();
        if(Pile)details.Add("堆积");
        if(Source!="")details.Add(Source=="output"?"系统声音":(NeedsFile?"本地音乐":TrackName));
        if(Speed!=1)details.Add(N(Speed)+"×速");
        if(Density!=1)details.Add("密度 "+N(Density));
        if(Wind!=0)details.Add("风力 "+N(Wind));
        if(Color!="auto")details.Add(Color);
        return details.Count==0?"默认效果":string.Join(" · ",details);
      }
    }
    internal string Summary {
      get{
        if(Script)return ListSummary;
        if(Music)return NeedsFile?"运行时选择本地音乐":"播放选中的本地音乐";
        string audio=Source==""?"不联动":(Source=="output"?"系统声音":"本地音乐")+" · 灵敏度 "+N(Sensitivity)+"×";
        return "速度 "+N(Speed)+"×   密度 "+N(Density)+"×   风力 "+N(Wind)+
          "\n"+(Color=="auto"?"自动配色":Color)+"  ·  "+(Pile?"底部堆积":"不堆积")+"\n"+audio;
      }
    }
    internal EffectRecord Copy()=>(EffectRecord)MemberwiseClone();
    internal static EffectRecord Capture(EffectState state,string file=null)=>new EffectRecord{
      Id=Guid.NewGuid().ToString("N"),UtcTicks=DateTime.UtcNow.Ticks,Origin=state.Origin,
      Kind=state.Kind,Color=state.Color,Speed=state.Speed,Wind=state.Wind,Density=state.Density,
      Pile=state.Pile,Sensitivity=state.Sensitivity,SessionFile=file,
      Source=state.Source==""||state.Source=="output"?state.Source:"player"
    };
    static string N(double value)=>value.ToString("0.###############",CultureInfo.InvariantCulture);
    internal string Options=>Music?"":(" color="+Color+" speed="+N(Speed)+" wind="+N(Wind)+
      " density="+N(Density)+" pile="+(Pile?"on":"off")+" sensitivity="+N(Sensitivity));
    internal bool Same(EffectRecord row)=>Kind==row.Kind&&(Script?
      Origin==row.Origin&&Command==row.Command&&SavedBody==row.SavedBody&&
      string.Equals(DirectoryPath,row.DirectoryPath,StringComparison.OrdinalIgnoreCase):
      Options==row.Options&&Source==row.Source&&
      (!HasPlayer||string.Equals(SessionFile,row.SessionFile,StringComparison.OrdinalIgnoreCase)));
    internal EffectPlan Start(EffectState[] states){
      string source=Source;
      if(source=="player")source=states.SingleOrDefault(s=>s.Music)?.Id??throw EffectPlan.Changed();
      return EffectPlan.Parse("start "+Kind+Options+(source==""?"":" source="+source),"任务中心",states);
    }
  }

  // The two lists share one atomic save but have independent lifetimes.
  // Snapshots returned to the UI stay immutable even across nested file dialogs.
  internal sealed class EffectLibrary {
    internal const int Keep=20;
    // Twenty long scripts and independent favorites share this encrypted file.
    // JSON can expand non-ASCII and quoted source beyond its UTF-16 length.
    const int MaxBytes=64*1024*1024;
    readonly string path;
    readonly TerminalLoginLink login;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=MaxBytes};
    static readonly byte[] salt=Encoding.UTF8.GetBytes("EEVEE.Terminal.Effects.v1");
    internal sealed class Data {
      public List<EffectRecord> Recent=new List<EffectRecord>(),Stars=new List<EffectRecord>();
      // IDs belong to this encrypted library. Copying a command never grants consent.
      public List<string> Login=new List<string>();
      internal Data Clone()=>new Data{
        Login=new List<string>(Login),
        Recent=Recent.Select(t=>t.Copy()).ToList(),Stars=Stars.Select(t=>t.Copy()).ToList()
      };
    }
    Data data=new Data();
    bool unreadable;
    internal string Error{get;private set;}
    internal event Action Changed;
    internal EffectLibrary(string folder){
      if(folder==null)return;
      path=Path.Combine(folder,"terminal-effects-v1.dat");
#if CHECK
      login=new TerminalLoginLink(typeof(EffectLibrary).Assembly.Location,Path.Combine(folder,"test-startup"));
#else
      login=TerminalLoginLink.ForUser(typeof(EffectLibrary).Assembly.Location);
#endif
      try{
        if(!File.Exists(path))return;
        if(new FileInfo(path).Length>MaxBytes)throw new InvalidDataException();
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),salt,DataProtectionScope.CurrentUser);
        var loaded=json.Deserialize<Data>(Encoding.UTF8.GetString(plain));
        if(loaded.Recent.Count>Keep)throw new InvalidDataException();
        var ids=new HashSet<string>();
        foreach(var item in loaded.Stars.Concat(loaded.Recent)){
          if(!Guid.TryParseExact(item.Id,"N",out _)||!ids.Add(item.Id)||item.Created.Year<2000||
             item.Source!=""&&item.Source!="output"&&item.Source!="player"||
             item.Music&&item.Source!=""||string.IsNullOrEmpty(item.OriginalTitle))throw new InvalidDataException();
          if(!FavoriteNaming.Valid(item.FavoriteName))item.FavoriteName=null;
          if(item.Script){
            if(!item.ValidProgram())throw new InvalidDataException();
            continue;
          }
          // Parse the complete typed preset even before presenting it to the user.
          item.Start(item.Source=="player"?new[]{new EffectState{Id="player",Kind="music"}}:Array.Empty<EffectState>());
        }
        foreach(var fav in loaded.Stars){
          if(fav.HasPlayer?!EffectHub.LocalTrack(fav.Track):fav.Track!=null)throw new InvalidDataException();
          fav.SessionFile=fav.Track;
        }
        foreach(var r in loaded.Recent){
          r.FavoriteName=null;
          if(r.Track!=null)throw new InvalidDataException();
          if(r.HasPlayer)r.SessionFile=loaded.Stars.Find(f=>f.Id==r.FavoriteId)?.Track;
        }
        // A removed shortcut, including uninstall, revokes the previous selection.
        var stars=new HashSet<string>(loaded.Stars.Select(f=>f.Id));
        loaded.Login=(loaded.Login??new List<string>()).Where(stars.Contains).Distinct().ToList();
        if(loaded.Login.Count>0&&!login.Registered)loaded.Login.Clear();
        data=loaded;
      }catch{
        unreadable=true;
        Error="任务记录读取失败，原文件已保留。";
      }
    }
    string Save(Action<Data> mutate){
      if(unreadable)return Error;
      var next=data.Clone();
      mutate(next);
      bool removeLink=data.Login.Count!=0&&next.Login.Count==0;
      if(path!=null){
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
          foreach(var r in next.Recent)
            r.FavoriteId=r.HasPlayer?next.Stars.Find(r.Same)?.Id:null;
          var bytes=Encoding.UTF8.GetBytes(json.Serialize(next));
          var encrypted=ProtectedData.Protect(bytes,salt,DataProtectionScope.CurrentUser);
          if(encrypted.Length>MaxBytes)return "收藏空间已满，请先移除部分收藏";
          Directory.CreateDirectory(Path.GetDirectoryName(path));
          File.WriteAllBytes(temp,encrypted);
          if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }catch{
          Error="任务记录未能保存，请检查本地存储";
          Changed?.Invoke();
          return Error;
        }finally{try{File.Delete(temp);}catch{}}
      }
      data=next;
      Error=removeLink?login.Remove():null;
      Changed?.Invoke();
      return Error;
    }
    internal bool HasLogin=>data.Login.Count>0&&login?.Registered==true;
    internal string SetLogin(EffectRecord expected,bool enabled){
      var saved=expected?.IsFavorite==true?data.Stars.Find(r=>r.Id==expected.Id):null;
      if(saved==null||!saved.Same(expected)||saved.FavoriteName!=expected.FavoriteName||
         data.Login.Contains(saved.Id)!=expected.AtLogin)return "这条收藏已更新或移除，请重新选择。";
      if(enabled==expected.AtLogin)return null;
      if(!enabled)return Save(next=>next.Login.Remove(saved.Id));
      if(login==null)return "当前没有可用的本地收藏库。";
      bool existed=login.Registered;
      var error=login.Enable();
      if(error!=null)return error;
      error=Save(next=>{
        if(!existed)next.Login.Clear();
        next.Login.Add(saved.Id);
      });
      if(error!=null&&!existed)login.Remove();
      return error;
    }
    EffectRecord Match(EffectRecord item){
      // A replay of a favorite with no working directory acquires the
      // default directory on launch. Its original favorite ID still matches.
      if(item.Script){
        var exact=data.Stars.Find(r=>r.Id==item.Id);
        if(exact!=null)return exact;
      }
      return data.Stars.Find(item.Same);
    }
    internal bool Starred(EffectRecord item)=>Match(item)!=null;
    internal EffectRecord Favorite(EffectRecord item){
      var copy=item==null?null:Match(item)?.Copy();
      if(copy!=null){
        copy.IsFavorite=copy.Starred=true;
        copy.AtLogin=data.Login.Contains(copy.Id);
      }
      return copy;
    }
    internal string Rename(EffectRecord expected,string name){
      var saved=expected?.IsFavorite==true?data.Stars.Find(r=>r.Id==expected.Id):null;
      if(saved==null||saved.FavoriteName!=expected.FavoriteName||!saved.Same(expected))
        return "这条收藏已更新或移除，请重新选择。";
      name=name?.Trim();
      if(!FavoriteNaming.Valid(name))return "请输入 1 到 32 个字符的单行名称。";
      string alias=name==saved.OriginalTitle?null:name;
      if(alias==saved.FavoriteName)return null;
      return Save(next=>next.Stars.Find(r=>r.Id==saved.Id).FavoriteName=alias);
    }
    internal EffectRecord[] Rows(bool favorites)=>(favorites?data.Stars:data.Recent).Select(r=>{
      var row=r.Copy();
      var favorite=favorites?r:Match(r);
      row.Starred=favorite!=null;row.IsFavorite=favorites;row.FavoriteName=favorite?.FavoriteName;
      row.AtLogin=favorites&&data.Login.Contains(row.Id);
      return row;
    }).ToArray();
    internal EffectRecord Current(EffectRecord row){
      if(row==null)return null;
      return (row.IsFavorite?data.Stars:data.Recent).Find(r=>r.Id==row.Id)?.Copy();
    }
    internal void Add(EffectRecord row){
      AddBatch(new[]{row});
    }
    internal string AddBatch(EffectRecord[] rows){
      return Save(next=>{
        next.Recent.InsertRange(0,rows.Select(r=>r.Copy()));
        if(next.Recent.Count>Keep)next.Recent.RemoveRange(Keep,next.Recent.Count-Keep);
      });
    }
    // Iterating the oldest visible item must not evict the very version
    // selected as the starting point. Leave favorites and login untouched.
    internal string AddRevision(EffectRecord revision,string originalId){
      if(revision==null||revision.Id==originalId||data.Recent.Concat(data.Stars).Any(r=>r.Id==revision.Id))
        return "这个版本已保存，请在最近记录中查看";
      return Save(next=>{
        var copy=revision.Copy();
        copy.UtcTicks=DateTime.UtcNow.Ticks;
        next.Recent.Insert(0,copy);
        if(next.Recent.Count>Keep)next.Recent.RemoveAt(next.Recent.FindLastIndex(r=>r.Id!=originalId));
      });
    }
    internal void Executed(string id,string file,string directory=null){
      if(id==null||!data.Recent.Any(r=>r.Id==id))return;
      Save(next=>{
        var row=next.Recent.Find(r=>r.Id==id);
        row.Executed=true;
        if(row.Script)row.DirectoryPath=directory;
        if(row.HasPlayer)row.SessionFile=file;
      });
    }
    internal string Toggle(EffectRecord item,bool remove){
      var prior=Match(item);
      if(remove&&prior==null)return "这条收藏已移除";
      return Save(next=>{
        if(prior!=null&&remove){
          next.Stars.RemoveAll(r=>r.Id==prior.Id);
          next.Login.Remove(prior.Id);
        }
        else{
          if(prior==null){
            var fav=item.Copy();
            fav.Id=Guid.NewGuid().ToString("N");
            fav.UtcTicks=DateTime.UtcNow.Ticks;
            fav.Track=item.SessionFile;fav.FavoriteId=null;fav.FavoriteName=null;
            next.Stars.Insert(0,fav);
          }
          var recent=next.Recent.Find(r=>r.Id==item.Id);
          if(recent!=null)recent.SessionFile=item.SessionFile;
        }
      });
    }
    internal string Forget(string id)=>Save(next=>next.Recent.RemoveAll(r=>id==null||id==r.Id));
  }
}
