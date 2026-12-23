using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // Parse whole spellings as short Chinese clauses. A partial path may never
  // replace a candidate. The dictionary holds individual words, not sentences.
  internal sealed class Grammar {
    sealed class Word {
      public string Text,Tag;
      public bool Initials;
    }
    sealed class Slot {
      public readonly bool Optional;
      public readonly string[] Tags;
      public Slot(string spec){
        Optional=spec.EndsWith("?",StringComparison.Ordinal);
        Tags=spec.TrimEnd('?').Split('|');
      }
    }
    sealed class Rule {
      public Slot[] Slots;
      public int Weight;
      public bool Parallel;
    }
    public sealed class Reading {
      public string Text,Segments;
      public int Score;
    }
    readonly Dictionary<string,List<Word>> forms=new Dictionary<string,List<Word>>();
    readonly List<Rule> rules=new List<Rule>();
    int longest;
    void AddWord(string key,string tag,string text,bool initials){
      if(!forms.TryGetValue(key,out var words))forms[key]=words=new List<Word>();
      words.Add(new Word{Text=text,Tag=tag,Initials=initials});
      longest=Math.Max(longest,key.Length);
    }
    void AddRule(int weight,string spec,bool parallel=false){
      rules.Add(new Rule{Weight=weight,Parallel=parallel,
        Slots=spec.Split(' ').Select(t=>new Slot(t)).ToArray()});
    }
    readonly bool writing;
    public Grammar(Dictionary<char,string[]> syllables,bool writing=false){
      this.writing=writing;
      using(var file=typeof(Grammar).Assembly.GetManifestResourceStream(writing?"writing.txt":"grammar.txt"))
      using(var reader=new StreamReader(file,Encoding.UTF8)){
        for(string line;(line=reader.ReadLine())!=null;){
          if(line.Length==0||line[0]=='#')continue;
          var fields=line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries);
          foreach(var word in fields.Skip(1)){
            if(word.Any(c=>!syllables.ContainsKey(c)))continue;
            // Use the primary reading for mixed full-word + initials input.
            // Include alternate initials for polyphonic characters.
            var codes=new List<string>{""};
            var full=new StringBuilder();
            foreach(char c in word){
              var readings=syllables[c];
              full.Append(readings[0]);
              codes=codes.SelectMany(s=>readings.Select(py=>s+py[0])).Distinct().Take(16).ToList();
            }
            foreach(var code in codes)AddWord(code,fields[0],word,true);
            if(word.Length>=2)AddWord(full.ToString(),fields[0],word,false);
          }
        }
      }

      if(writing){
        // Keep imperative vocabulary out of normal text. Classifiers select
        // the object type. The model still writes the entire answer.
        foreach(string form in new[]{"首 歌诗","封 信件","段 文本|信件|歌诗","歌诗|信件|文本"}){
          var parts=form.Split(' ');
          var measure=parts.Length==1?"":"数量? "+parts[0]+" ";
          var topic="关于? 话题? 修饰? 的? ";
          AddRule(12,"请求? 写作? "+measure+topic+parts.Last());
          if(parts.Length>1)AddRule(10,"请求? 写作? "+topic+measure+parts.Last());
        }
        AddRule(14,"请求? 写作");
        AddRule(5,"请求? 写作 数量? 首|封|段?");
        AddRule(4,"请求? 处理 文本|信件|歌诗?");
        AddRule(3,"数量 首|封|段");
        AddRule(1,"请求|写作|处理|关于|话题|修饰");
        return;
      }
      // Null subjects, modal questions and explicit subjects share the same
      // verb-object restrictions. Optional particles must still consume keys.
      const string prefix="语篇? 时间? 人称? 原因? 情态|正反问? 否定? ";
      const string noun="平台|界面|资料|指标|甜点|水果|饭菜|饮料|娱乐";
      foreach(string predicate in new[]{
        "可见动作 指示? 界面|指代", "操作 指示? 平台|界面|指代",
        "读写动作 指示? 资料|指代","改良 指示? 指标","改良 技能 能力",
        "观看 娱乐","饮用 饮料","进食 甜点|水果|饭菜","饮食动词 甜点|水果|饭菜|饮料"
      })AddRule(5,prefix+predicate+" 语气?");
      AddRule(7,prefix+"认知 指示? 语言对象|资料 语气?");
      AddRule(8,"语篇? 指示? 平台 原因? 情态|正反问? 否定? 认知 语言对象|资料 语气?");
      AddRule(9,"时间? 人称? 轻动 结构 系 疑问 "+noun+" 语气?");
      AddRule(6,"时间? 人称? 系 原因 语气?");
      AddRule(7,"时间? 人称? 判断 系? "+noun+" 语气?");
      AddRule(7,"时间? 人称? 情态? 同行 安排|活动 语气?");
      AddRule(9,"语篇? 人称? 比较? 喜好? 烹调 持续 食用 语气?");

      // Adjectival predicates in Mandarin do not require a copula.
      foreach(string subject in new[]{"技能 能力","指标","平台","界面","资料"}){
        string tail=subject+" 比较? 程度? 评语 语气?";
        AddRule(7,"语篇? 人称? 判断? 指示? "+tail);
        AddRule(9,"语篇? 人称? 判断? 指示? 平台 结构 "+tail);
      }

      // In a parallel construction the second object should fit the first.
      foreach(string type in new[]{"甜点","水果","饭菜","饮料","活动","娱乐","平台"}){
        string action=type=="饮料"?"饮用? ":type=="娱乐"?"观看? ":
          type=="活动"?"":type=="平台"?"轻动? ":"进食? ";
        string objectPhrase=action+type;
        AddRule(7,"时间? 人称 比较? 喜好 "+objectPhrase+" 语气?");
        AddRule(14,"并列 "+type+" 范围? 人称? 递进 喜好? "+objectPhrase+" 语气?",true);
      }
    }

    // A lexical category may be missing from our small typed dictionary.
    // Detect a parallel frame using only the function words. Its two noun
    // slots will be expanded by the general frequency lexicon.
    public bool TryPair(string raw,out string lead,out string join,out int split){
      lead=join=null;split=0;
      if(raw.Length<8||raw.Length>24||!forms.TryGetValue(raw.Substring(0,2),out var start))return false;
      lead=start.FirstOrDefault(w=>w.Initials&&w.Tag=="并列")?.Text;
      if(lead==null)return false;
      string[] roles={"人称","递进","喜好"};
      string Find(int offset,int slot){
        if(slot==roles.Length)return raw.Length-offset>=2&&raw.Length-offset<=5?"":null;
        for(int n=Math.Min(4,raw.Length-offset);n>0;n--){
          if(!forms.TryGetValue(raw.Substring(offset,n),out var words))continue;
          foreach(var w in words){
            if(!w.Initials||w.Tag!=roles[slot])continue;
            string rest=Find(offset+n,slot+1);
            if(rest!=null)return w.Text+rest;
          }
        }
        return null;
      }
      for(int i=4;i<=7&&i<raw.Length-3;i++){
        join=Find(i,0);
        if(join!=null){split=i;return true;}
      }
      return false;
    }

    sealed class Arc {
      public Word Word;
      public int End;
    }
    public Reading Parse(string raw,string context,CancellationToken cancel){
      if(raw.Length<(writing?1:5)||raw.Length>(writing?76:40)||raw.Any(c=>c<'a'||c>'z'))return null;
      var edges=new List<Arc>[raw.Length];
      for(int i=0;i<edges.Length;i++){
        edges[i]=new List<Arc>();
        for(int n=Math.Min(longest,raw.Length-i);n>0;n--){
          if(!forms.TryGetValue(raw.Substring(i,n),out var tokens))continue;
          foreach(var word in tokens)edges[i].Add(new Arc{Word=word,End=i+n});
        }
        if(i==0&&edges[i].Count==0)return null;
      }
      var path=new Word[raw.Length];
      Reading best=null;
      int budget=6000;
      void Visit(Rule rule,int slot,int at,int count,bool initials){
        if(--budget<0)return;
        if((budget&255)==0)cancel.ThrowIfCancellationRequested();
        if(slot==rule.Slots.Length){
          if(at!=raw.Length||!writing&&(!initials||count<2))return;
          int last=path[count-1].Tag=="语气"?count-2:count-1;
          if(rule.Parallel&&path[1].Text==path[last].Text)return;
          int score=rule.Weight-(writing?count:0);
          bool yesNo=path[count-1].Text=="吗"||path[count-1].Text=="么";
          for(int i=0;i<count;i++){
            var w=path[i];
            // A wh-word or an A-not-A question already marks interrogation.
            if(yesNo&&(w.Tag=="原因"||w.Tag=="疑问"||w.Tag=="正反问"))return;
            // 能 + 不能 can also enter the chart as a modal and a negation.
            // Let the dedicated A-not-A slot handle that reading instead.
            if(i>0&&w.Tag=="否定"&&path[i-1].Tag=="情态"&&w.Text=="不"+path[i-1].Text)return;
            if(w.Tag=="人称")score+=2;
            if(w.Tag=="正反问")score+=3;
            if(w.Tag=="语气"&&yesNo)score++;
            if(w.Tag=="范围")score--;
            if(w.Text.Length>1){
              if(w.Tag=="操作"||w.Tag=="改良"||w.Tag=="可见动作"||w.Tag=="读写动作")score+=2;
              if(context.Contains(w.Text))score+=rule.Parallel&&i==1?12:2;
            }
          }
          if(best!=null&&best.Score>=score)return;
          var parts=path.Take(count).Select(w=>w.Text).ToArray();
          best=new Reading{Text=string.Concat(parts),Segments=string.Join(" / ",parts),Score=score};
          return;
        }
        var field=rule.Slots[slot];
        if(at<raw.Length){
          foreach(var edge in edges[at]){
            if(Array.IndexOf(field.Tags,edge.Word.Tag)<0)continue;
            path[count]=edge.Word;
            Visit(rule,slot+1,edge.End,count+1,initials||edge.Word.Initials);
          }
        }
        if(field.Optional)Visit(rule,slot+1,at,count,initials);
      }
      foreach(var rule in rules){
        cancel.ThrowIfCancellationRequested();
        Visit(rule,0,0,0,false);
      }
      return best;
    }
  }
}
