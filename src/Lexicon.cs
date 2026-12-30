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
    internal bool ConsoleCode;
    internal string TaskLaunch;
    public string Text{get;set;}
    public string Intro{get;set;}
    public bool HasIntro=>!string.IsNullOrEmpty(Intro);
    public string Kind{get;set;}
    public string Segments{get;set;}
    public string Number{get;set;}
    public string Access {get {return "候选 "+Number+" "+Text+(HasIntro?" "+Intro:"");}}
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
    public const int PageSize=5;
    public static string Identity(string text){
      return new string(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }
    public static List<Candidate> Page(IEnumerable<Candidate> items){
      var unique=new HashSet<string>();var result=new List<Candidate>();
      foreach(var item in items){
        string key=Identity(item.Text);
        if(!unique.Add(key.Length==0?item.Text:key))continue;
        result.Add(new Candidate{Text=item.Text,Kind=item.Kind,Segments=item.Segments,Number=(result.Count+1).ToString()});
        if(result.Count==PageSize)break;
      }
      return result;
    }
    public static List<Candidate> Regenerate(string raw,string ctx,bool full,IEnumerable<string> seen,Language engine,CancellationToken ct,string pins=null){
      var result=new List<Candidate>();
      if(engine==null)return result;
      var exclude=new HashSet<string>(seen.Select(Identity));
      // Avoid pinning a rejected user-dictionary substitution on every page.
      string path=Normalize(raw);
      full=UsesSyllables(path,full);
      bool asFull=full||pins==null&&Regex.IsMatch(path,"[iuv]")&&Regex.IsMatch(path,"^[a-z ']+$");
      foreach(string value in engine.Decode(path,DecoderContext(ctx),asFull,ct,exclude,pins,parallel:false)){
        ct.ThrowIfCancellationRequested();
        if(!value.Any(c=>c>=0x3400&&c<=0x9fff)||!exclude.Add(Identity(value)))continue;
        result.Add(new Candidate{Text=value,Kind="快选",Number=(result.Count+1).ToString()});
        if(result.Count==PageSize)break;
      }
      return result;
    }
    internal static IEnumerable<string> Phrases=>basic.Values.SelectMany(items=>items);
    // The default permits full syllables and initials. A consonant-only
    // spelling uses the existing initials decoder, dictionary and habits.
    internal static bool UsesSyllables(string input,bool enabled)=>enabled&&
      !Regex.IsMatch(input??"",@"\A[b-df-hj-np-tw-z]+[?.,!;:]*\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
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
    // Personal phrases can also occur inside a combined candidate.
    internal static bool HasPersonalSpelling(string raw,Dictionary<string,string> custom)=>
      custom.Count>0&&custom.Keys.Any(k=>raw.IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0);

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
    // The character model recognizes Chinese field names much more reliably
    // than short Latin abbreviations. Keep the original caret text for the selected model.
    internal static string DecoderContext(string ctx){
      if(string.IsNullOrEmpty(ctx)||ctx.IndexOf("ui",StringComparison.OrdinalIgnoreCase)<0)return ctx??"";
      var expanded=Regex.Replace(ctx,@"(?<![a-zA-Z0-9_])g?ui(?![a-zA-Z0-9_])","界面",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
      if(expanded==ctx)return ctx;
      return Regex.Replace(expanded,@"(?<=[\u3400-\u9fff])[ \t]+(?=界面)|(?<=界面)[ \t]+(?=[\u3400-\u9fff])","");
    }
    public static string PhrasePath(string raw,string ctx,Language engine){
      string path=engine.ContextPath(raw,ctx);
      if(raw.Length>=5){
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
    public static List<Candidate> Guess(string raw,string ctx,bool full,Dictionary<string,string> custom,Language engine,CancellationToken ct,string pins=null){
      raw=raw.Trim();var result=new List<Candidate>();string key=Normalize(raw);ctx=ctx.Trim();
      full=UsesSyllables(key,full);
      if(key.Length==0||pins!=null&&(full||engine==null||!engine.ValidPins(key,pins)))return result;
      ct.ThrowIfCancellationRequested();
      // Cache only the decoder's local page. Personal dictionaries, pinned
      // letters, pagination, per-app learning and task ranking stay live.
      bool plain=engine!=null&&pins==null&&raw==key&&key.Length<=48&&key.All(c=>c>='a'&&c<='z')&&
        !custom.ContainsKey(key)&&(full||!custom.Keys.Any(k=>k.Length>=4&&key.Contains(k)));
      var pages=plain?engine.PagesFor(ctx):null;
      string pageKey=full?"+"+key:key;
      if(pages!=null&&pages.TryRead(pageKey,out var hit))return hit;
      Action<string,string> add=(text,kind)=>{
        if(!ReverseLexicon.Accept(pins,text)||string.IsNullOrWhiteSpace(text)||result.Any(x=>x.Text==text))return;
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
      if(full&&engine!=null&&Regex.IsMatch(clean,@"\A[a-z']+\z")){
        var mixed=engine.Spelling(clean);
        if(mixed!=null){
          foreach(var text in engine.MatchingPhrases(mixed))add(suffix(text),"混拼");
          if(result.Count==0){
            var phrase=engine.ParseSpelling(mixed,clean,ctx,ct,false);
            if(phrase!=null)result.Add(new Candidate{Text=suffix(phrase.Text),Kind="混拼",Segments=phrase.Segments});
          }
        }
      }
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
      string prepared=pins==null?Prepare(raw,custom,full):key;
      if(engine!=null&&result.Count<PageSize){
        if(!full&&result.Count==0&&prepared==raw){
          var reading=engine.Grammar.Parse(clean,ctx,ct);
          if(reading!=null&&ReverseLexicon.Accept(pins,reading.Text))result.Add(new Candidate{Text=suffix(reading.Text),Kind="语法",Segments=reading.Segments});
        }
        bool autoFull=pins==null&&!full&&Regex.IsMatch(prepared,"[iuv]")&&Regex.IsMatch(prepared,"^[a-z ']+$");
        var prompt=DecoderContext(ctx);
        // Keep both readings. A known multi-character term may otherwise fall
        // out of the beam before the last syllable of the sentence is typed.
        var path=pins==null&&!full&&!autoFull&&prepared==raw&&clean.Length>=5&&Regex.IsMatch(clean,"^[a-z]+$")
          ?PhrasePath(clean,ctx,engine):clean;
        if(path!=clean){
          var anchored=engine.Decode(path,prompt,false,ct).Select(suffix).Take(2).ToList();
          var free=engine.Decode(prepared,prompt,false,ct);
          if(ctx.Length>0&&anchored.Count>0)add(anchored[0],"词组");
          if(free.Count>0)add(free[0],"快选");
          foreach(var t in anchored)add(t,"词组");
          foreach(var t in free)add(t,"快选");
        }else{
          var decoded=engine.Decode(prepared,prompt,full||autoFull,ct,pins:pins);
          if(full&&result.Count==0&&prepared==key)engine.OfferSplit(decoded,key,prompt,ct);
          foreach(var text in decoded)add(text,"快选");
          if(result.Count<PageSize&&!full&&!autoFull&&engine.Grammar.TryPair(key,out _,out _,out _)){
            foreach(var text in engine.Decode(prepared,prompt,false,ct,pins:pins,parallel:false))add(text,"快选");
          }
        }
      }
      if(has)foreach(var s in built)add(suffix(s),"常用");
      result=Page(result);
      if(engine!=null&&result.Count<PageSize&&prepared!=raw&&Regex.IsMatch(key,@"^[a-z']+$")){
        foreach(var alternative in Regenerate(raw,ctx,full,result.Select(c=>c.Text),engine,ct))
          add(alternative.Text,"快选");
      }
      if(result.Count==0&&pins==null)add(raw,"原文");
      if(plain)engine.SuggestSpellings(result,key,full,ctx.Length>0,ct);
      if(engine!=null&&pins==null&&raw==key)
        SharedChat.Rank(result,clean,extra,ctx,full,has);
      ct.ThrowIfCancellationRequested();
      var page=Page(result);
      pages?.Remember(pageKey,page);
      return page;
    }
  }
}
