using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class Language {
    readonly Dictionary<char,string[]> readings;
    readonly Dictionary<string,List<string>> phraseIndex=new Dictionary<string,List<string>>();
    // Derive an index from the actual characters, not the shortcut that
    // happened to introduce each phrase. Include polyphonic readings.
    void IndexPhrases(){
      foreach(string phrase in Lexicon.Phrases.Distinct()){
        string text=Lexicon.Identity(phrase);
        if(text.Length<2||!text.All(c=>readings.ContainsKey(c)))continue;
        IEnumerable<string> forms=new[]{""};
        foreach(char c in text)forms=forms.SelectMany(prefix=>initials[c].Select(x=>prefix+x)).Take(32).ToArray();
        foreach(var code in forms){
          if(!phraseIndex.TryGetValue(code,out var list))phraseIndex[code]=list=new List<string>();
          list.Add(phrase);
        }
      }
    }
    static bool Short(string key)=>key=="zh"||key=="ch"||key=="sh"||key.Length==1&&"aoe".IndexOf(key[0])<0;
    internal List<string> Spelling(string raw){
      var keys=Tokens(raw,true);
      return keys.Count>1&&keys.Any(Short)&&keys.Any(k=>!Short(k))&&keys.All(s=>s[0]!='=')?keys:null;
    }
    static string Code(List<string> keys)=>new string(keys.Select(k=>k[0]).ToArray());
    internal bool Aligned(List<string> keys,string text,int start=0){
      if(start+text.Length>keys.Count)return false;
      for(int i=0;i<text.Length;i++){
        string key=keys[start+i];
        if(!readings.TryGetValue(text[i],out var sounds)||
           !sounds.Any(py=>Short(key)?py.StartsWith(key,StringComparison.Ordinal):py==key))return false;
      }
      return true;
    }
    // Check model answers against all legitimate syllable boundaries, not
    // just the local decoder's preferred split. Never cross an apostrophe.
    internal bool FitsSpelling(string raw,string candidate){
      raw=Lexicon.Normalize(raw).TrimEnd('?', '!', '.', ',', ';', ':');
      if(raw.Any(c=>c!='\''&&(c<'a'||c>'z')))return true;
      string text=Lexicon.Identity(candidate);
      if(text.Length==0||text.Length>raw.Length)return false;
      var positions=new HashSet<int>{0};
      foreach(char c in text){
        var next=new HashSet<int>();
        foreach(int start in positions){
          int at=start;
          while(at<raw.Length&&raw[at]=='\'')at++;
          if(at>=raw.Length)continue;
          if(Matches(raw[at],c))next.Add(at+1);
          if(!readings.TryGetValue(c,out var sounds))continue;
          foreach(var py in sounds){
            if(py.Length<2||py[0]!=raw[at])continue;
            if(py[1]=='h'&&"zcs".IndexOf(py[0])>=0&&at+1<raw.Length&&raw[at+1]=='h')next.Add(at+2);
            if(at+py.Length<=raw.Length&&string.CompareOrdinal(raw,at,py,0,py.Length)==0)next.Add(at+py.Length);
          }
        }
        if(next.Count==0)return false;
        positions=next;
      }
      return positions.Contains(raw.TrimEnd('\'').Length);
    }
    internal IEnumerable<string> MatchingPhrases(List<string> keys){
      if(phraseIndex.TryGetValue(Code(keys),out var rows))
        foreach(string phrase in rows)if(Aligned(keys,Lexicon.Identity(phrase)))yield return phrase;
    }
    internal Grammar.Reading ParseSpelling(List<string> keys,string raw,string context,CancellationToken ct,bool writing){
      var grammar=writing?WritingGrammar:Grammar;
      foreach(string code in new[]{raw,Code(keys)}){
        var match=grammar.Parse(code,context,ct);
        if(match==null)continue;
        string text=Lexicon.Identity(match.Text);
        if(text.Length==keys.Count&&Aligned(keys,text))return match;
      }
      return null;
    }
    internal Grammar.Reading CommandReading(string raw,string context,bool full,CancellationToken ct){
      if(!Lexicon.UsesSyllables(raw,full))return WritingGrammar.Parse(raw,context,ct);
      var keys=Spelling(raw);
      return keys==null?null:ParseSpelling(keys,raw,context,ct,true);
    }

    // A complete syllable can hide two keys (e.g. wai vs w + ai).
    // Try at most one competing split for short, unseparated input.
    double bestScore;
    internal void OfferSplit(List<string> rows,string raw,string context,CancellationToken ct){
      if(rows.Count==0||raw.Length<3||raw.Length>24||!raw.All(c=>c>='a'&&c<='z'))return;
      var keys=Tokens(raw,true);
      if(keys.Count<2||keys.Count>6)return;
      int at=keys.FindIndex(k=>k=="zh"||k=="sh"||k=="ch");
      if(at<0){
        string first=keys[0];
        if(first.Length<3||"aoe".Contains(first[0])||!syllable.ContainsKey(first.Substring(1)))return;
        at=0;
      }
      double preferred=bestScore;
      bool fullWord=!keys.Any(Short);
      string part=keys[at];
      keys[at]=part.Substring(0,1);
      keys.Insert(at+1,part.Substring(1));
      var other=Decode(string.Join("'",keys),context,true,ct);
      if(other.Count==0||bestScore<preferred-6)return;
      // Phrase boosts are not comparable across two different partitions.
      // Give a competing split first place only for an unboosted clear win.
      int slot=fullWord&&MixedSupport(keys)==null&&bestScore>preferred+1.5?0:1;
      rows.Insert(slot,other[0]);
    }

    // Apply hints in syllable space. The ONNX beam still scores the sentence
    // once, and every full syllable remains a hard constraint on its character.
    ReverseLexicon.Plan MixedSupport(List<string> keys){
      if(keys.Count<3||!keys.Any(Short)||keys.Any(k=>k[0]=='='))return null;
      string code=Code(keys);
      ReverseLexicon.Plan plan=null;
      for(int at=0;at<keys.Count;at++){
        for(int len=Math.Min(6,keys.Count-at);len>=3;len--){
          if(!phraseIndex.TryGetValue(code.Substring(at,len),out var terms))continue;
          foreach(string term in terms){
            string text=Lexicon.Identity(term);
            if(!Aligned(keys,text,at))continue;
            if(plan==null)plan=new ReverseLexicon.Plan(keys.Count);
            double weight=terms.Count==1?3.8:.45;
            for(int i=0;i<text.Length;i++)plan.Boost(at+i,text[i],weight);
          }
        }
      }
      return plan;
    }
  }
}
