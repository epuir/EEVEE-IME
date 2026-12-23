using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace EeveeIme {
  // Windows supplies SQLite. One encrypted row per application, mode and spelling.
  // Neither the spelling nor its completions appear in the database or its journal.
  internal sealed partial class HabitStore : IDisposable {
    const string Library="winsqlite3.dll";
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]
    static extern int sqlite3_open16(string file,out IntPtr db);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]
    static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int size,out IntPtr stmt,IntPtr tail);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_bind_blob(IntPtr stmt,int index,byte[] value,int size,IntPtr lifetime);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr sqlite3_column_blob(IntPtr stmt,int column);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_column_bytes(IntPtr stmt,int column);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_finalize(IntPtr stmt);

    internal const string FileName="habits.sqlite3";
    readonly object sync=new object();
    IntPtr db;
    byte[] secret;
    bool enabled;
    public bool Available{get{lock(sync)return db!=IntPtr.Zero;}}
    public bool Enabled{get{lock(sync)return enabled&&db!=IntPtr.Zero;}}
    public string Problem{get;private set;}
    static void Check(int rc){if(rc!=0)throw new IOException("SQLite "+rc);}
    List<byte[]> Run(string sql,params byte[][] args){
      if(db==IntPtr.Zero)throw new ObjectDisposedException("HabitStore");
      IntPtr stmt;
      Check(sqlite3_prepare16_v2(db,sql,-1,out stmt,IntPtr.Zero));
      try{
        for(int i=0;i<args.Length;i++)
          Check(sqlite3_bind_blob(stmt,i+1,args[i],args[i].Length,new IntPtr(-1)));
        var rows=new List<byte[]>();
        for(;;){
          int rc=sqlite3_step(stmt);
          if(rc==101)return rows;
          if(rc!=100)throw new IOException("SQLite "+rc);
          var data=sqlite3_column_blob(stmt,0);
          int len=sqlite3_column_bytes(stmt,0);
          if(len<=0||len>65536||data==IntPtr.Zero)throw new InvalidDataException();
          var bytes=new byte[len];Marshal.Copy(data,bytes,0,len);rows.Add(bytes);
        }
      }finally{sqlite3_finalize(stmt);}
    }
    void Transaction(Action update){
      Run("BEGIN IMMEDIATE");
      try{update();Run("COMMIT");}
      catch{try{Run("ROLLBACK");}catch{}throw;}
    }
    static byte[] Protect(byte[] data)=>ProtectedData.Protect(data,null,DataProtectionScope.CurrentUser);
    static byte[] Unprotect(byte[] data)=>ProtectedData.Unprotect(data,null,DataProtectionScope.CurrentUser);
    public HabitStore(string folder){
      try{
        Directory.CreateDirectory(folder);
        Check(sqlite3_open16(Path.Combine(folder,FileName),out db));
        Check(sqlite3_busy_timeout(db,300));
        Run("PRAGMA secure_delete=ON");
        Transaction(()=>{
          Run("CREATE TABLE IF NOT EXISTS prefs(name TEXT PRIMARY KEY, value BLOB NOT NULL)");
          Run("CREATE TABLE IF NOT EXISTS habits(id INTEGER PRIMARY KEY, tag BLOB UNIQUE NOT NULL, data BLOB NOT NULL)");
          byte[] seed=Run("SELECT value FROM prefs WHERE name='index'").SingleOrDefault();
          if(seed==null){
            secret=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(secret);
            Run("INSERT INTO prefs VALUES('index',?)",Protect(secret));
          }else secret=Unprotect(seed);
          var setting=Run("SELECT value FROM prefs WHERE name='enabled'").SingleOrDefault();
          enabled=setting==null||setting[0]==1;
        });
      }catch{
        Problem="长期记忆暂不可用，请检查本地数据目录。快选仍可使用。";Dispose();
      }
    }
    public void Dispose(){
      lock(sync){
        if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}
        if(secret!=null){Array.Clear(secret,0,secret.Length);secret=null;}
      }
    }
    public bool SetEnabled(bool value){
      lock(sync){
        try{
          Run("INSERT OR REPLACE INTO prefs VALUES('enabled',?)",new byte[]{(byte)(value?1:0)});
          enabled=value;return true;
        }catch{if(!value)enabled=false;return false;}
      }
    }
    public class Entry {
      public string App{get;set;}
      [ScriptIgnore] public string AppName=>AppScope.Name(App);
      public string Code{get;set;}
      public bool Full{get;set;}
      [ScriptIgnore] public string Spelling=>(Full?"混拼  ":"简拼  ")+Code;
      public string Text{get;set;}
      public int Count{get;set;}
      public long Last{get;set;}
      public double Weight{get;set;}
      public double Score(long now)=>Weight*Math.Pow(0.5,Math.Max(0,now-Last)/(30.0*TimeSpan.TicksPerDay));
    }
    static string Code(string input){
      string k=(input??"").Trim().ToLowerInvariant();
      if(!Regex.IsMatch(k,@"^[a-z][a-z0-9']{0,75}$")||Regex.IsMatch(k,@"\d{4}"))return null;
      return k;
    }
    static bool Eligible(string text){
      return !string.IsNullOrWhiteSpace(text)&&text.Length<=96&&text.Any(c=>c>=0x3400&&c<=0x9fff)&&
        !text.Any(char.IsControl)&&!Regex.IsMatch(text,@"\d{4}|@|://|www\.|[a-zA-Z0-9_-]{20}|密码|验证码|口令|密钥|身份证|银行卡",RegexOptions.IgnoreCase);
    }
    byte[] Index(string code,bool full,string app){
      // Rows written before 2.6 lack an application. Keep those tags addressable
      // for viewing and deletion only. Never infer an owner from the current focus.
      var key=(full?"F":"I")+code;
      if(app!=null)key="app\0"+app+"\0"+key;
      using(var mac=new HMACSHA256(secret))return mac.ComputeHash(Encoding.UTF8.GetBytes(key));
    }
    static List<Entry> Decode(byte[] bytes){
      if(bytes==null)return new List<Entry>();
      return new JavaScriptSerializer().Deserialize<List<Entry>>(Encoding.UTF8.GetString(Unprotect(bytes)));
    }
    List<Entry> Read(byte[] tag)=>Decode(Run("SELECT data FROM habits WHERE tag=?",tag).SingleOrDefault());
    void Write(byte[] tag,List<Entry> entries){
      if(entries.Count==0){Run("DELETE FROM habits WHERE tag=?",tag);return;}
      byte[] payload=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(entries));
      Run("INSERT OR REPLACE INTO habits(tag,data) VALUES(?,?)",tag,Protect(payload));
    }
    public bool Record(string raw,bool full,string chosen,string app=AppScope.Panel){
      var code=Code(raw);
      if(string.IsNullOrEmpty(app)||code==null||!Eligible(chosen))return false;
      string text=chosen.Trim();
      lock(sync){
        if(!enabled||db==IntPtr.Zero)return false;
        try{
          Transaction(()=>{
            long now=DateTime.UtcNow.Ticks;
            var tag=Index(code,full,app);
            var items=Read(tag);
            var row=items.FirstOrDefault(e=>e.Text==text);
            if(row==null){row=new Entry{App=app,Code=code,Full=full,Text=text};items.Add(row);}
            row.Weight=row.Score(now)+1;row.Last=now;row.Count=Math.Min(1000000000,row.Count+1);
            Write(tag,items.OrderByDescending(e=>e.Score(now)).ThenByDescending(e=>e.Last).Take(6).ToList());
            Run("DELETE FROM habits WHERE id <= (SELECT id FROM habits ORDER BY id DESC LIMIT 1 OFFSET 5000)");
          });
          Problem=null;return true;
        }catch{Problem="本次选词未能保存，已有记录已保留。";return false;}
      }
    }
    public string[] Find(string raw,bool full,string app=AppScope.Panel){
      var code=Code(raw);
      if(code==null||string.IsNullOrEmpty(app))return Array.Empty<string>();
      lock(sync){
        if(!enabled||db==IntPtr.Zero)return Array.Empty<string>();
        try{
          long now=DateTime.UtcNow.Ticks;
          return Read(Index(code,full,app)).Where(e=>e.App==app&&e.Code==code&&e.Full==full&&Eligible(e.Text))
            .OrderByDescending(e=>e.Score(now)).ThenByDescending(e=>e.Last).Take(2).Select(e=>e.Text).ToArray();
        }catch{Problem="部分学习记录无法读取。";return Array.Empty<string>();}
      }
    }
    // Only look up matching spellings. A short expression learned in one app
    // can guide a longer sentence there, without reading the entire archive.
    public string[] Examples(string raw,bool full,string app,string[] rejected=null){
      string code=Code(raw);
      if(string.IsNullOrEmpty(app)||code==null)return Array.Empty<string>();
      var keys=new HashSet<string>{code};
      if(!full&&code.Length>=3&&code.All(c=>c>='a'&&c<='z')){
        for(int length=2;length<=Math.Min(4,code.Length-1);length++)
          for(int i=0;i+length<=code.Length;i++)keys.Add(code.Substring(i,length));
      }
      var banned=new HashSet<string>((rejected??Array.Empty<string>()).Select(Lexicon.Identity));
      lock(sync){
        if(!enabled||db==IntPtr.Zero)return Array.Empty<string>();
        try{
          var tags=keys.Select(k=>Index(k,full,app)).ToArray();
          var rows=Run("SELECT data FROM habits WHERE tag IN ("+string.Join(",",tags.Select(t=>"?"))+")",tags);
          var now=DateTime.UtcNow.Ticks;
          return rows.SelectMany(Decode).Where(e=>e.App==app&&e.Full==full&&keys.Contains(e.Code)&&Eligible(e.Text)
              &&!banned.Contains(Lexicon.Identity(e.Text))&&(e.Code==code||e.Text.Length<=e.Code.Length+2))
            .OrderByDescending(e=>e.Code==code).ThenByDescending(e=>e.Score(now)).ThenByDescending(e=>e.Code.Length)
            .ThenByDescending(e=>e.Last).GroupBy(e=>e.Code).SelectMany(g=>g.Take(g.Key==code?2:1))
            .Take(4).Select(e=>e.Code+" → "+e.Text).ToArray();
        }catch{Problem="部分学习记录无法读取。";return Array.Empty<string>();}
      }
    }
    public const string Label="习惯";
    // Manual entries and explicit context rules win. Reserve room for a fresh
    // suggestion so that an old preference can always be corrected.
    public List<Candidate> Rank(string raw,bool full,List<Candidate> original,string app=AppScope.Panel,string contextual=null){
      var learned=Find(raw,full,app);
      if(learned.Length==0)return original;
      var result=new List<Candidate>();
      Action<string,string> add=(text,kind)=>{
        if(result.Count==Lexicon.PageSize||result.Any(c=>Lexicon.Identity(c.Text)==Lexicon.Identity(text)))return;
        result.Add(new Candidate{Text=text,Kind=kind,Number=(result.Count+1).ToString()});
      };
      foreach(var c in original.Where(c=>c.Kind=="个人"||c.Kind=="语境"))add(c.Text,c.Kind);
      if(!string.IsNullOrWhiteSpace(contextual))add(contextual,"智能补全");
      add(learned[0],Label);
      var fresh=original.FirstOrDefault(c=>c.Kind!="原文"&&!learned.Contains(c.Text)&&!result.Any(v=>v.Text==c.Text));
      if(learned.Length>1&&result.Count<Lexicon.PageSize-1)add(learned[1],Label);
      if(fresh!=null)add(fresh.Text,fresh.Kind);
      foreach(var c in original)add(c.Text,c.Kind);
      return result;
    }
    public List<Entry> All(){
      List<byte[]> rows;
      lock(sync)rows=Run("SELECT data FROM habits ORDER BY id DESC");
      var all=new List<Entry>();
      foreach(var row in rows)all.AddRange(Decode(row));
      return all.OrderByDescending(e=>e.Last).ToList();
    }
    public void Remove(Entry item){
      lock(sync)Transaction(()=>{
        var tag=Index(item.Code,item.Full,item.App);
        var items=Read(tag);items.RemoveAll(e=>e.Text==item.Text);
        Write(tag,items);
      });
    }
    public void Clear(){lock(sync)Run("DELETE FROM habits");}
  }
}
