using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class Language {
    // Use the actual selected spelling to disambiguate polyphones. Never
    // manufacture a reading for a mistyped or unrelated custom shortcut.
    internal string[] SelectedReading(string text,string raw){
      if(!SharedChat.Han(text,6))return null;
      string code=(raw??"").Replace("'","");
      var preferred=SharedChat.Reading(text);
      if(code.Length==0)return preferred;
      if(code.Length>36||code.Length<text.Length)return null;
      var result=new string[text.Length];
      var seen=new HashSet<int>();
      bool Search(int n,int start){
        if(n==text.Length)return start==code.Length;
        if(start>=code.Length||!seen.Add(n*40+start)||!readings.TryGetValue(text[n],out var sounds))return false;
        foreach(var py in preferred==null?sounds:new[]{preferred[n]}.Concat(sounds)){
          if(py.Length==0||py[0]!=code[start])continue;
          result[n]=py;
          if(start+py.Length<=code.Length&&string.CompareOrdinal(code,start,py,0,py.Length)==0&&Search(n+1,start+py.Length))return true;
          if(py.Length>1&&py[1]=='h'&&"zcs".Contains(py[0])&&start+1<code.Length&&code[start+1]=='h'&&Search(n+1,start+2))return true;
          if(Search(n+1,start+1))return true;
        }
        return false;
      }
      return Search(0,0)?result:null;
    }
  }

  internal sealed partial class HabitStore {
    // One bounded encrypted group per application. Store only confirmed
    // neighbours, never the surrounding text, caret or focused document.
    sealed class Neighbour {
      public string Word,Full,Short;
      public int Cut,Count,SpellingCut;
      public long Time;
      internal string Left=>Word.Substring(0,Cut);
      internal string Right=>Word.Substring(Cut);
      internal double Score(long now)=>Count*Math.Pow(.5,Math.Max(0,now-Time)/(30.0*TimeSpan.TicksPerDay));
    }
    sealed class Group {
      public string App;
      public List<Neighbour> Items=new List<Neighbour>();
    }
    static Group DecodeGroup(byte[] bytes){
      if(bytes==null)return null;
      return new JavaScriptSerializer().Deserialize<Group>(Encoding.UTF8.GetString(Unprotect(bytes)));
    }
    Group recentGroup;
    string dataVersion;
    Group Pairs(string app){
      var version=Encoding.ASCII.GetString(Run("PRAGMA data_version").Single());
      if(recentGroup?.App==app&&dataVersion==version)return recentGroup;
      var bytes=Run("SELECT data FROM word_pairs WHERE tag=?",Index("pairs",false,app)).SingleOrDefault();
      var group=DecodeGroup(bytes)??new Group{App=app};
      if(group.App!=app)throw new InvalidDataException();
      dataVersion=version;
      return recentGroup=group;
    }
    void Persist(Group group){
      recentGroup=null;
      var tag=Index("pairs",false,group.App);
      if(group.Items.Count==0){Run("DELETE FROM word_pairs WHERE tag=?",tag);return;}
      var data=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(group));
      if(data.Length>65536)throw new InvalidDataException();
      Run("INSERT OR REPLACE INTO word_pairs(tag,data) VALUES(?,?)",tag,Protect(data));
      Run("DELETE FROM word_pairs WHERE id <= (SELECT id FROM word_pairs ORDER BY id DESC LIMIT 1 OFFSET 128)");
    }
    internal void JoinSelections(Language decoder,string app,string raw,string word,string previousCode,string previous,string olderCode,string older){
      if(decoder==null||string.IsNullOrEmpty(app)||!Enabled||!SharedChat.Han(previous,5)||!SharedChat.Han(word,5)||
        previous==word||previous.Length+word.Length>6||!Eligible(previous+word))return;
      var a=decoder.SelectedReading(previous,previousCode);
      var b=decoder.SelectedReading(word,raw);
      if(a==null||b==null)return;
      var extra=SharedChat.Han(older,4)&&older.Length+previous.Length+word.Length<=6&&older!=previous?
        decoder.SelectedReading(older,olderCode):null;
      lock(sync){
        if(!enabled||db==IntPtr.Zero)return;
        try{
          Transaction(()=>{
            var group=Pairs(app);
            long now=DateTime.UtcNow.Ticks;
            void Add(string left,IEnumerable<string> codes){
              string joined=left+word;
              if(!Eligible(joined))return;
              var entry=group.Items.FirstOrDefault(p=>p.Word==joined&&p.Cut==left.Length);
              if(entry==null)group.Items.Add(entry=new Neighbour{Word=joined,Cut=left.Length});
              entry.Short=new string(codes.Select(s=>s[0]).ToArray());
              entry.Full=string.Concat(codes);
              entry.SpellingCut=entry.Full.Length-b.Sum(s=>s.Length);
              entry.Count=Math.Min(255,entry.Count+1);
              entry.Time=now;
            }
            Add(previous,a.Concat(b));
            if(extra!=null)Add(older+previous,extra.Concat(a).Concat(b));
            group.Items=group.Items.OrderByDescending(p=>p.Time).Take(256).ToList();
            Persist(group);
          });
        }catch{recentGroup=null;Problem="本次组词没有保存。";}
      }
    }
    Neighbour[] LocalPairs(string app){
      if(string.IsNullOrEmpty(app))return Array.Empty<Neighbour>();
      lock(sync){
        if(!enabled||db==IntPtr.Zero)return Array.Empty<Neighbour>();
        try{return Pairs(app).Items.ToArray();}
        catch{Problem="暂时无法读取组词，继续使用内置词库。";return Array.Empty<Neighbour>();}
      }
    }
    internal string[] Predict(string prefix,string app){
      if(!SharedChat.Han(prefix,20)||!Eligible(prefix))return Array.Empty<string>();
      long now=DateTime.UtcNow.Ticks;
      return LocalPairs(app).Where(p=>prefix.EndsWith(p.Left,StringComparison.Ordinal))
        .OrderByDescending(p=>p.Cut).ThenByDescending(p=>p.Score(now)).Select(p=>p.Right)
        .Concat(SharedChat.Next(prefix)).Where(Eligible).Distinct().Take(Lexicon.PageSize).ToArray();
    }
    // The first joint conversion is a suggestion, not a forced new default.
    // Wait for a second occurrence before promoting it above the normal best.
    internal List<Candidate> ApplyPairs(string raw,bool full,List<Candidate> rows,string app,string context){
      if(string.IsNullOrEmpty(raw)||raw.Length>36||raw.Any(c=>c<'a'||c>'z'))return rows;
      var pairs=LocalPairs(app);
      if(pairs.Length==0)return rows;
      string key=raw;
      long now=DateTime.UtcNow.Ticks;
      var matches=pairs.Where(p=>(full?p.Full:p.Short)==key)
        .OrderByDescending(p=>p.Score(now)).ThenByDescending(p=>p.Time).Take(2).ToArray();
      string related=null;
      if(!string.IsNullOrEmpty(context)){
        related=pairs.Where(p=>context.EndsWith(p.Left,StringComparison.Ordinal)&&p.Count>=2&&
          (full?p.Full.Substring(p.SpellingCut)==key:p.Short.Substring(p.Cut)==key))
          .OrderByDescending(p=>p.Cut).ThenByDescending(p=>p.Score(now)).Select(p=>p.Right).FirstOrDefault();
      }
      if(matches.Length==0&&related==null)return rows;
      var list=rows.ToList();
      int at=list.TakeWhile(c=>c.Kind=="个人"||c.Kind=="语境"||c.Kind==Label||c.Kind=="任务").Count();
      if(related!=null)list.Insert(at++,new Candidate{Text=related,Kind="习惯"});
      foreach(var p in matches){
        if(p.Count==1&&at==0&&list.Count>0&&list[0].Kind!="原文")at++;
        list.Insert(at++,new Candidate{Text=p.Word,Kind="组词"});
      }
      return Lexicon.Page(list);
    }
    static IEnumerable<Entry> PairEntries(byte[] data){
      var group=DecodeGroup(data);
      return group.Items.GroupBy(p=>p.Word).Select(g=>new Entry{App=group.App,Code=g.First().Short,
        Text=g.Key,Count=g.Sum(p=>p.Count),Last=g.Max(p=>p.Time),Combined=true});
    }
    bool RemovePair(string app,string text,bool includeNext){
      var group=Pairs(app);
      if(group.Items.RemoveAll(p=>p.Word==text||includeNext&&p.Right==text)==0)return false;
      Persist(group);return true;
    }
    internal bool Forget(string raw,string text,string app){
      if(string.IsNullOrEmpty(app)||!Eligible(text)||raw==null||raw.Length>78||raw.Length!=0&&Code(raw)==null)return false;
      lock(sync){
        bool removed=false;
        try{
          Transaction(()=>{
            if(raw.Length>0){
              // A joined phrase may later have been selected directly by
              // either spelling. Remove that preference along with the pair.
              var codes=new HashSet<string>{Code(raw)};
              foreach(var pair in Pairs(app).Items.Where(p=>p.Word==text)){
                codes.Add(pair.Full);codes.Add(pair.Short);
              }
              foreach(var code in codes)foreach(bool full in new[]{false,true}){
                var tag=Index(code,full,app);
                var entries=Read(tag);
                if(entries.RemoveAll(e=>e.Text==text)>0){removed=true;Write(tag,entries);}
              }
            }
            removed|=RemovePair(app,text,true);
          });
          return removed;
        }catch{recentGroup=null;Problem="暂时无法忘记此词。";return false;}
      }
    }
  }
}
