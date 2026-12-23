using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace EeveeIme {
  // This model contains only settings and bounded counters. No draft, answer,
  // app name, URL, screenshot or historical conversation is serialized.
  internal sealed partial class OwnerMemory {
    internal const string FileName="owner-v1.dat";
    internal sealed class State {
      public int Version=1;
      public bool Enabled,Learn=true;
      public string Nickname="主人";
      public int Tone,Detail,Count;
      public int[] Tones=new int[3],Lengths=new int[2],Activities=new int[4];
      internal State Copy(){
        var next=(State)MemberwiseClone();
        next.Tones=(int[])Tones.Clone();next.Lengths=(int[])Lengths.Clone();next.Activities=(int[])Activities.Clone();
        return next;
      }
    }
    internal sealed class Snapshot {
      internal bool Enabled,Learn;
      internal int Tone,Detail,Count,Level,Favorite,EffectiveTone,EffectiveDetail;
      internal string Nickname,Greeting,Summary,Problem;
    }
    static readonly string[] voices={"自动","温柔","活泼","沉稳"};
    static readonly string[] lengths={"随内容调整","简短","详细"};
    static readonly string[] activities={"","聊天和代写","编程和命令","学习和查资料","日常规划"};
    readonly object sync=new object();
    readonly string path;
    readonly bool system;
    State state=new State();
    int revision;
    bool damaged;
    string problem="";
#if !CHECK
    string published;
#endif
    static bool ValidName(string s)=>s!=null&&Regex.IsMatch(s,@"\A[A-Za-z0-9\u3400-\u4dbf\u4e00-\u9fff]{1,6}\z");
    static bool ValidScores(int[] a,int n)=>a?.Length==n&&a.All(v=>v>=0&&v<=1000000);
    static bool Valid(State s)=>s!=null&&s.Version==1&&ValidName(s.Nickname)&&s.Tone>=0&&s.Tone<=3&&
      s.Detail>=0&&s.Detail<=2&&s.Count>=0&&s.Count<=1000000&&ValidScores(s.Tones,3)&&
      ValidScores(s.Lengths,2)&&ValidScores(s.Activities,4);
    internal OwnerMemory(string folder,bool live=false){
      path=Path.Combine(folder,FileName);system=live;
      try{
        if(File.Exists(path)){
          if(new FileInfo(path).Length>16384)throw new InvalidDataException();
          var raw=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
          var saved=new JavaScriptSerializer().Deserialize<State>(Encoding.UTF8.GetString(raw));
          if(!Valid(saved))throw new InvalidDataException();
          state=saved;
        }
      }catch{
        damaged=true;problem="主人记忆无法读取，已暂停。原文件保留，可清空后重新设置。";
      }
      Publish();
    }
    static int Lead(int[] values,int minimum){
      int high=values.Max();
      return high>=minimum&&values.Count(v=>v==high)==1?Array.IndexOf(values,high)+1:0;
    }
    static int Voice(State s)=>s.Tone!=0?s.Tone:Math.Max(1,Lead(s.Tones,2));
    static int Length(State s)=>s.Detail!=0?s.Detail:Lead(s.Lengths,2);
    static int Level(State s)=>s.Count>=20?2:s.Count>=5?1:0;
    static int Favorite(State s)=>Lead(s.Activities,3);
    static string Welcome(State s){
      string name=s.Nickname;
      if(Voice(s)==3)return name+"，我在。";
      if(Voice(s)==2)return Level(s)==0?name+"，来啦！":name+"，又见面啦！";
      return name+(Level(s)==0?"，我在听。":Level(s)==1?"，回来啦。":"，我陪你呀。");
    }
    internal string Greeting(){
      lock(sync)return state.Enabled?Welcome(state):null;
    }
    internal Snapshot View(){
      lock(sync){
        var s=state;
        int level=Level(s),favorite=Favorite(s),tone=Voice(s),detail=Length(s);
        string summary=s.Count==0?"初识 · 还在慢慢了解你":(level==0?"初识":level==1?"渐渐熟悉":"很有默契")+" · 已一起完成 "+s.Count+" 次指令";
        if(favorite!=0)summary+=" · 最常用的是"+activities[favorite];
        summary+="\n"+(s.Tone!=0?"固定语气":Lead(s.Tones,2)>0?"学到的语气":"初始语气")+"「"+voices[tone]+"」"+
          (detail==0?"，篇幅随内容调整。":"，"+(s.Detail!=0?"固定篇幅":"偏好篇幅")+"「"+lengths[detail]+"」。");
        return new Snapshot{Enabled=s.Enabled,Learn=s.Learn,Nickname=s.Nickname,Tone=s.Tone,Detail=s.Detail,Count=s.Count,
          Level=level,Favorite=favorite,EffectiveTone=tone,EffectiveDetail=detail,Summary=summary,Greeting=Welcome(s),Problem=problem};
      }
    }
    internal static string BuddyValue(State s)=>s.Enabled?s.Nickname+"|"+Voice(s)+"|"+Level(s)+"|"+Favorite(s):"";
    void Publish(){
#if !CHECK
      if(!system)return;
      string next=BuddyValue(state);
      if(next==published)return;
      try{
        using(var prefs=Registry.CurrentUser.CreateSubKey(@"Software\EEVEE-IME")){
          if(next.Length==0)prefs.DeleteValue("OwnerBuddyV1",false);
          else prefs.SetValue("OwnerBuddyV1",ProtectedData.Protect(Encoding.Unicode.GetBytes(next),null,DataProtectionScope.CurrentUser),RegistryValueKind.Binary);
        }
        published=next;
      }catch{published=null;problem="主人记忆已保存在本机，系统气泡未能同步，请重新保存。";}
#endif
    }
    void Save(State next,bool settings){
      if(damaged)throw new InvalidOperationException(problem);
      var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var bytes=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(next));
        File.WriteAllBytes(tmp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
      }catch{
        problem="主人记忆未能保存，请检查数据目录后再试。";
        throw new InvalidOperationException(problem);
      }finally{try{if(File.Exists(tmp))File.Delete(tmp);}catch{}}
      state=next;if(settings)revision++;
      problem="";Publish();
    }
    internal void Configure(bool enabled,bool learn,string nickname,int tone,int detail){
      lock(sync){
        var next=state.Copy();
        next.Nickname=string.IsNullOrWhiteSpace(nickname)?"主人":nickname.Trim();
        next.Enabled=enabled;next.Learn=learn;next.Tone=tone;next.Detail=detail;
        if(!ValidName(next.Nickname))throw new ArgumentException("称呼请用 1 到 6 个汉字、英文字母或数字。");
        if(!Valid(next))throw new ArgumentException("请选择有效的语气和篇幅。");
        Save(next,true);
      }
    }
    internal void ForgetLearned(){
      lock(sync){
        Save(new State{Enabled=state.Enabled,Learn=state.Learn,Nickname=state.Nickname,Tone=state.Tone,Detail=state.Detail},true);
      }
    }
    internal void Clear(){
      lock(sync){
        try{File.Delete(path);}catch{throw new InvalidOperationException("未能清空主人记忆，请重试。");}
        state=new State();revision++;damaged=false;problem="";Publish();
        if(problem.Length!=0)throw new InvalidOperationException(problem);
      }
    }
  }
}
