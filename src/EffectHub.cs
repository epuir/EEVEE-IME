using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Windows.Threading;

namespace EeveeIme {
  // The backend owns these instances independently of any window, shell or
  // receipt. Only the center has removal actions; plans can adjust, never close.
  internal sealed partial class EffectHub : IDisposable {
    sealed class Active : IDisposable {
      internal EffectState State;
      internal TaskParticles View;
      internal TaskPlayer Player;
      internal TerminalJob Job;
      internal string FileName;
      public void Dispose(){
        Job?.Dispose();
        View?.Dispose();
        Player?.Dispose();
      }
    }
    readonly List<Active> tasks=new List<Active>();
    readonly DispatcherTimer pulse=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(33)};
    readonly bool preview;
    TaskAudio output;
    TaskPlayer music;
    TerminalCenter center;
    string centerShortcut=Shortcuts.Label("Terminal");
    internal string CenterShortcut{
      get=>centerShortcut;
      set{centerShortcut=value;if(center!=null)center.SetShortcut(value);}
    }
    bool choosing,closed;
    internal event Action Changed;
    internal event Action<string> Error;
    internal bool HasTasks=>choosing||tasks.Any(item=>!item.State.Script||item.Job!=null);
    internal int RunningCount=>tasks.Count(item=>item.State.Running);
    internal bool Busy=>HasTasks||center!=null;
    internal EffectHub(bool preview=false,string folder=null){
      this.preview=preview;
      programFolder=folder;
      library=new EffectLibrary(folder);
      pulse.Tick+=(s,e)=>Tick();
      jobs.Tick+=(s,e)=>CheckJobs();
    }
    internal EffectState[] Snapshot()=>tasks.Select(t=>t.State).ToArray();
    internal void Open(){
      if(closed)return;
      if(center==null){
#if CHECK
        center=Checks.OffscreenTasks(this);
#else
        center=new TerminalCenter(this);
#endif
        center.Closed+=(s,e)=>{center=null;Changed?.Invoke();};
        center.Show();
      }
      if(center.WindowState==System.Windows.WindowState.Minimized)center.WindowState=System.Windows.WindowState.Normal;
      if(!preview)center.Activate();
    }
    internal string Status(EffectState state){
      if(state.PlaybackStatus!="")return state.PlaybackStatus;
      if(state.Script)return "运行中";
      if(state.Paused)return "已暂停";
      if(state.Music)return tasks.Any(t=>t.State.Id==state.Id&&t.Player?.Ready==true)?"播放中":"加载中";
      if(state.Source=="")return "运行中";
      if(state.Source!="output"&&tasks.Any(t=>t.State.Id==state.Source&&t.State.Paused))return "音源暂停";
      bool system=state.Source=="output";
      if(system?output?.Available!=true:music?.Ready!=true)return "等待音源";
      return "联动 "+((system?output.Read():music.Level)*100).ToString("0.#")+"%";
    }
    internal string Control(EffectState snapshot,string operation){
      if(snapshot==null||string.IsNullOrWhiteSpace(operation))return "缺少操作目标";
      var parts=operation.Split(new[]{' '},2);
      if(parts[0]=="start"||parts[0]=="center")return "请选择任务操作";
      try{
        var plan=EffectPlan.Parse(parts[0]+" "+snapshot.Id+(parts.Length==2?" "+parts[1]:""),snapshot.Origin,Snapshot());
        if(plan.Before.Revision!=snapshot.Revision)throw EffectPlan.Changed();
        return Apply(plan);
      }catch(InvalidOperationException e){return e.Message;}
    }
    internal string Apply(EffectPlan plan,string track=null){
      if(closed||!plan.Current(Snapshot()))return EffectPlan.Changed().Message;
      if(plan.Action=="center"){Open();return null;}
      if(plan.After==null||plan.Action=="stop")return "请在终端任务中心手动关闭任务";
      if(plan.Before==null){
        var item=new Active{State=plan.After};
        try{
          if(item.State.Music){
            if(choosing)return "请先完成当前选曲";
            var chosenFile=track??PickTrack();
            if(chosenFile==null)return null;
            if(closed||!plan.Current(Snapshot()))return EffectPlan.Changed().Message;
            if(!LocalTrack(chosenFile)||!File.Exists(chosenFile))
              return "请选择电脑上的音频文件";
            item.FileName=chosenFile;
          }else{
            item.View=new TaskParticles(preview);
            item.View.Apply(item.State);
            item.View.Show();
          }
          item.State.Started=DateTime.Now;
          tasks.Add(item);
        }catch{item.Dispose();return "无法启动任务，请检查显示或音频设备";}
        if(item.State.Music)StartPlayer(item,plan.RecordId);
      }else{
        var item=tasks.Single(t=>t.State.Id==plan.Before.Id);
        if(item.State.Music){
          item.State=plan.After;
          if(item.Player==null){
            if(!item.State.Paused)StartPlayer(item,plan.RecordId);
          }else{
            try{item.Player.Pause(item.State.Paused);}
            catch(Exception){PlaybackEnded(item,item.Player,false);return "音乐播放失败，请检查播放设备后重试";}
          }
        }else{
          item.View.Apply(plan.After);
          if(plan.After.Source!=item.State.Source||plan.After.Paused)item.View.Pulse(0);
          item.State=plan.After;
        }
      }
      if(!plan.After.Music)library.Executed(plan.RecordId,PlayerFile(plan.After));
      Refresh();
      return null;
    }
    async void StartPlayer(Active item,string recordId){
      TaskPlayer player=null;
      item.Player=player=new TaskPlayer(ok=>PlaybackEnded(item,player,ok));
      try{
        await player.Open(item.FileName);
        if(tasks.Contains(item)&&item.Player==player){
          library.Executed(recordId,item.FileName);
          Changed?.Invoke();
        }
      }catch(Exception){PlaybackEnded(item,player,false);}
    }
    // End of media releases the device, not the task or its links. Never
    // auto-restart a song, and ignore callbacks from an earlier playback.
    void PlaybackEnded(Active item,TaskPlayer player,bool ok){
      if(!tasks.Contains(item)||item.Player!=player)return;
      item.Player=null;
      item.State=item.State.Next();
      item.State.Paused=true;
      item.State.PlaybackStatus=ok?"已播完":"播放失败";
      player.Dispose();
      Refresh();
      if(!ok)Error?.Invoke("音乐播放失败，请检查文件和设备后在任务中心重试。");
    }
    internal static bool LocalTrack(string file){
      if(string.IsNullOrEmpty(file)||file.Length<4||file[1]!=':'||file[2]!='\\'||file.IndexOf(':',2)>=0)return false;
      return new[]{".mp3",".wav",".flac",".wma",".m4a",".aac"}.Contains(Path.GetExtension(file).ToLowerInvariant())
        &&Uri.TryCreate(file,UriKind.Absolute,out var uri)&&uri.IsFile&&!uri.IsUnc;
    }
    string PickTrack(){
      if(choosing)return null;
      choosing=true;
      try{return ChooseFile();}
      finally{choosing=false;Changed?.Invoke();}
    }
    string ChooseFile(){
#if CHECK
      if(preview)return TestFile;
#endif
      var dlg=new Microsoft.Win32.OpenFileDialog{Title="选择本机音乐 · 不会上传",CheckFileExists=true,
        Filter="音频文件|*.wav;*.mp3;*.flac;*.wma;*.m4a;*.aac",Multiselect=false};
      return dlg.ShowDialog()==true?dlg.FileName:null;
    }
    internal void CloseTask(string id){
      var item=tasks.Find(t=>t.State.Id==id);
      if(item!=null)Remove(item);
    }
    void Remove(Active item){
      if(!tasks.Remove(item))return;
      item.Dispose();
      // A missing player must never silently turn into system-wide audio.
      foreach(var t in tasks.Where(t=>t.State.Source==item.State.Id)){
        t.State=t.State.Next();t.State.Source="";
        t.View.Apply(t.State);t.View.Pulse(0);
      }
      Refresh();
    }
    internal void CloseAllTasks(){
      if(tasks.Count==0)return;
      // Detach the whole batch before disposing. Late player callbacks and
      // selection refreshes must not see half a group or affect new tasks.
      var current=tasks.ToArray();
      tasks.Clear();
      foreach(var item in current)item.Dispose();
      Refresh();
    }
    void Refresh(){
      if(tasks.Any(t=>t.Job!=null))jobs.Start();else jobs.Stop();
      bool hear=tasks.Any(t=>!t.State.Paused&&t.State.Source=="output");
      bool local=tasks.Any(t=>t.State.Music&&!t.State.Paused)&&
        tasks.Any(t=>!t.State.Paused&&t.State.Source!=""&&t.State.Source!="output");
      if(!preview||UseMeters){
        if(!hear){output?.Dispose();output=null;}
        else if(output==null)output=new TaskAudio();
        var player=tasks.FirstOrDefault(t=>t.State.Music)?.Player;
        player?.Follow(local);
        music=local?player:null;
      }
      if(output!=null||music!=null)pulse.Start();
      else pulse.Stop();
      Tick();Changed?.Invoke();
    }
    void Tick(){
      SendLevels(output?.Read()??0,music?.Level??0);
    }
    void SendLevels(double system,double player){
      foreach(var t in tasks)if(t.View!=null&&t.State.Source!=""&&!t.State.Paused){
        var signal=t.State.Source=="output"?system:player;
        if(signal>0)t.View.Pulse(Math.Sqrt(signal)); // let the render clock decay between beats
      }
    }
#if CHECK
    internal string TestFile{get;set;}
    internal bool UseMeters{get;set;}
    internal TaskParticles View(string id)=>tasks.Single(t=>t.State.Id==id).View;
    internal void TestLevels(double system,double player)=>SendLevels(system,player);
#else
    const bool UseMeters=false;
#endif
    public void Dispose(){
      if(closed)return;
      closed=true;
      jobs.Stop();
      pulse.Stop();
      center?.Close();
      foreach(var t in tasks.ToArray())t.Dispose();
      tasks.Clear();
      output?.Dispose();
    }
  }
}
