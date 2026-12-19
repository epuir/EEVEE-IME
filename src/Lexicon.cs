using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Reflection;
using System.Web.Script.Serialization;

namespace EeveeIme{
  internal class Candidate{
    public string Text{get;set;}
    public string Kind{get;set;}
    public string Number{get;set;}
    public string Access {get {return "候选 "+Number+" "+Text;}}
  }

  internal sealed class MemoryBook{
    readonly string folder,file;
    readonly Dictionary<string,string> values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    public string Problem{get;private set;}
    public MemoryBook(string path){
      folder=path;file=Path.Combine(path,"phrases.json");
      if(!File.Exists(file)){values["shlx"]="稍后联系";return;}
      try{
        var list=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(file,Encoding.UTF8));
        foreach(var p in list)if(!string.IsNullOrWhiteSpace(p.Value))values[p.Key]=p.Value;
      }catch{Problem="词库无法读取，请检查本地 phrases.json 文件。";}
    }
    public Dictionary<string,string> Snapshot(){return new Dictionary<string,string>(values,StringComparer.OrdinalIgnoreCase);}
    public void Save(string key,string value){
      if(Problem!=null)throw new IOException(Problem);
      key=key.Trim().ToLowerInvariant();
      if(key.Length<1||key.Length>80||key.Any(char.IsControl))throw new ArgumentException("请输入 1 到 80 个字符的缩写。");
      var dict=Snapshot();
      if(value==null)dict.Remove(key);
      else{
        value=value.Trim();
        if(string.IsNullOrWhiteSpace(value)||value.Length>240||value.Any(char.IsControl))throw new ArgumentException("请输入 1 到 240 个字符的单行文字。");
        dict[key]=value;
      }
      Directory.CreateDirectory(folder);
      var tmp=file+".new";
      File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(dict),new UTF8Encoding(false));
      if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);
      values.Clear();foreach(var p in dict)values.Add(p.Key,p.Value);
    }
  }
  internal static class Lexicon{
    static Dictionary<string,string[]> basic=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
    static Lexicon(){
      using(var sr=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("phrases.tsv"),Encoding.UTF8)){
        for(string s;(s=sr.ReadLine())!=null;){
          var p=s.Split('\t');
          if(p.Length>=2)basic[p[0]]=p.Skip(1).ToArray();
        }
      }
    }
    public static string Normalize(string s){
      return Regex.Replace(s.Trim().ToLowerInvariant().Replace('，',',').Replace('！','!').Replace('？','?').Replace('。','.').Replace('；',';'),@"\s+"," ");
    }
    public static string Mark(char c){
      switch(c){
        case ',':return "，";case '.':return "。";case '?':return "？";case '!':return "！";case ';':return "；";case ':':return "：";
        default:return c.ToString();
      }
    }
    static string Prepare(string s,Dictionary<string,string> custom,bool full){
      string t=Regex.Replace(s,@"[a-zA-Z0-9]+|.",m=>{
        string piece=m.Value;
        if(custom.ContainsKey(piece))return custom[piece];
        if(piece.Length==1)return Mark(piece[0]);
        if(full)return piece.ToLowerInvariant();
        if(Regex.IsMatch(piece,@"^[A-Z0-9]+$"))return piece;
        piece=Regex.Replace(piece,@"ns2|gpt|api|gpu|cpu|ai|ui|ue5",v=>v.Value.ToUpperInvariant());
        foreach(var pair in custom.Where(x=>x.Key.Length>=4&&x.Key.All(c=>c>='a'&&c<='z')).OrderByDescending(x=>x.Key.Length))
          piece=piece.Replace(pair.Key,pair.Value);
        return piece;
      });
      return t;
    }
    public static string PhrasePath(string raw,string ctx,Language engine){
      string path=engine.ContextPath(raw,ctx);
      if(path==raw&&raw.Length>=7){
        foreach(var term in basic.Where(p=>p.Key.Length>=3&&p.Key.Length<raw.Length&&p.Value.Length==1&&
            p.Value[0].Length==p.Key.Length&&p.Value[0].All(c=>c>=0x3400&&c<=0x9fff)).OrderByDescending(p=>p.Key.Length)){
          if(path.Contains(term.Key))path=path.Replace(term.Key,term.Value[0]);
        }
      }
      return path;
    }
    // Offer one alternate reading of a long conversational opening. In fast
    // typing the last initial of a speech verb is often omitted. Keep the
    // exact spelling paths as well; a short abbreviation by itself is untouched.
    static readonly Dictionary<string,string> openings=new Dictionary<string,string>{
      {"wgj","我感觉"},{"ngj","你感觉"},{"wjd","我觉得"},{"njd","你觉得"},
      {"wrw","我认为"},{"nrw","你认为"},{"wfx","我发现"},{"nfx","你发现"},
      {"wxw","我希望"},{"wyw","我以为"},{"wjy","我建议"},{"njy","你建议"},
      {"wgc","我刚才"},{"nbd","你不懂"},{"wbzd","我不知道"},{"nbzd","你不知道"}
    };
    public static string OpeningPath(string path){
      if(path.Length<9)return null;
      foreach(var form in openings){
        if(path.StartsWith(form.Key,StringComparison.Ordinal))return form.Value+path.Substring(form.Key.Length);
      }
      foreach(var form in openings){
        int n=form.Key.Length-1;
        if(path.StartsWith(form.Key.Substring(0,n),StringComparison.Ordinal)&&
           Regex.IsMatch(path.Substring(n),"^(xz|zg|ng|zh|zj|yq|jt|mt|zy|wm|nm|yy|yh|能|这|那)"))
            return form.Value+path.Substring(n);
      }
      return null;
    }
    public static string RefineComparison(string draft){
      // A comparison pairs two noun phrases with 和. 很/好 share its initial.
      return Regex.Replace(draft,@"(这个|那个|这款|那款|新版|旧版|它|他|她|我们|他们|现在|以前)[很好](?=([\u3400-\u9fff]{2,10})(没什么区别|有什么区别|没有区别|有啥区别|不一样|一样|差不多|相比|比起来))","$1和");
    }
    public static List<Candidate> Guess(string raw,string ctx,bool full,Dictionary<string,string> custom,Language engine,CancellationToken ct){
      raw=raw.Trim();var result=new List<Candidate>();string key=Normalize(raw);ctx=ctx.Trim();
      if(key.Length==0)return result;
      Action<string,string> add=(text,kind)=>{
        if(string.IsNullOrWhiteSpace(text)||result.Any(x=>x.Text==text))return;
        result.Add(new Candidate{Text=text,Kind=kind,Number=(result.Count+1).ToString()});
      };
      string clean=key.TrimEnd('?','!','.',',',';',':');
      string extra=string.Concat(key.Substring(clean.Length).Select(Mark));
      string saved;
      if(custom.TryGetValue(key,out saved))add(saved,"个人");
      if(clean!=key&&custom.TryGetValue(clean,out saved))add(saved+extra,"个人");
      if(ctx.Length>0){
        if(Regex.IsMatch(clean,@"^([01]?\d|2[0-3])$")&&Regex.IsMatch(ctx,"几点|点钟|时间|[一二三四五六七八九十0-9]点|今晚|开会|见面")){
          int hour=int.Parse(clean);string when=hour>10?hour+" 点":"零一二三四五六七八九十"[hour]+"点";
          add(when+"可以吗？","语境");add(when+"见。","语境");add(when+"以后吧。","语境");
        }
        if(clean=="gj"){
          var latest=Regex.Match(ctx,"股|行情|大盘|证券|国际|出国|世界|旅游|国旗",RegexOptions.RightToLeft);
          if(latest.Success)add((Regex.IsMatch(latest.Value,"股|行情|大盘|证券")?"股价":"国家")+extra,"语境");
        }
        if(clean=="zhyb"&&Regex.IsMatch(ctx,"打游戏|排位|开黑|队友"))add("最后一把"+extra,"语境");
      }
      string[] built;
      bool has=basic.TryGetValue(clean,out built)&&(!full||clean.Length>=4);
      Func<string,string> suffix=s=>extra.Length==0?s:s.TrimEnd('。','？','！','，')+extra;
      if(has&&(ctx.Length==0||clean.Length>=4))add(suffix(built[0]),"常用");
      var pieces=Regex.Split(raw.Trim(),@"([,，。.!！?？;；\s]+)");
      if(pieces.Length>=3){
        var sb=new StringBuilder();bool fits=true;
        foreach(var part in pieces){
          if(part.Length==0)continue;
          string[] list;
          if(Regex.IsMatch(part,@"^[,，。.!！?？;；\s]+$")){foreach(char c in part)if(!char.IsWhiteSpace(c))sb.Append(Mark(c));}
          else if(custom.TryGetValue(part,out saved))sb.Append(saved);
          else if(basic.TryGetValue(part,out list))sb.Append(list[0]);
          else if(!Regex.IsMatch(part,"[a-zA-Z]"))sb.Append(part);
          else{fits=false;break;}
        }
        if(fits&&sb.Length>0)add(sb.ToString(),"组合");
      }
      if(has&&ctx.Length==0)foreach(var s in built.Skip(1))add(suffix(s),"常用");
      string prepared=Prepare(raw,custom,full);
      if(engine!=null&&result.Count<3){
        bool autoFull=!full&&Regex.IsMatch(prepared,"[iuv]")&&Regex.IsMatch(prepared,"^[a-z ']+$");
        foreach(var text in engine.Decode(prepared,ctx,full||autoFull,ct))
          add(text,"快选");
      }
      if(has)foreach(var s in built)add(suffix(s),"常用");
      if(result.Count==0||result.Count<3&&prepared!=raw)add(raw,"原文");
      return result.Take(3).ToList();
    }
  }
}
