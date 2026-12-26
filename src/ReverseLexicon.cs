using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // Word lattice indexed by initials. We keep homophones separate. A pin
  // constrains every crossing arc, even if the arc starts before the pin.
  internal sealed class ReverseLexicon {
    internal sealed class Entry {
      public string Word;
      public double Weight;
      public bool Noun;
    }
    readonly Dictionary<string,List<Entry>> forms=new Dictionary<string,List<Entry>>();
    public ReverseLexicon(Dictionary<char,string> initials,Action<string> frequent=null){
      using(var zip=new GZipStream(typeof(ReverseLexicon).Assembly.GetManifestResourceStream("words.tsv.gz"),CompressionMode.Decompress))
      using(var file=new StreamReader(zip,Encoding.UTF8)){
        for(string line;(line=file.ReadLine())!=null;){
          var row=line.Split('\t');var word=row[0];
          var key=new char[word.Length];bool valid=true;
          for(int i=0;i<key.Length;i++){
            if(!initials.TryGetValue(word[i],out var options)||options.Length==0){valid=false;break;}
            key[i]=options[0];
          }
          if(!valid)continue;
          int frequency=int.Parse(row[1]);
          var e=new Entry{Word=word,Noun=row[2]=="1",Weight=Math.Log(1+frequency)};
          if(frequency>=300)frequent?.Invoke(word);
          Add(new string(key),e);
          // One alternate pronunciation at a time avoids a cross product.
          for(int k=0;k<key.Length;k++){
            var variants=initials[word[k]];
            for(int j=1;j<variants.Length;j++){
              key[k]=variants[j];Add(new string(key),e);
            }
            key[k]=variants[0];
          }
        }
      }
    }
    void Add(string code,Entry word){
      if(!forms.TryGetValue(code,out var group))forms[code]=group=new List<Entry>();
      group.Add(word);
    }
    public static bool Compatible(string mask,int start,string text){
      if(mask==null)return true;
      if(start+text.Length>mask.Length)return false;
      for(int i=0;i<text.Length;i++)
        if(mask[start+i]!='.'&&mask[start+i]!=text[i])return false;
      return true;
    }
    public static bool Accept(string mask,string text){
      if(mask==null)return true;
      text=text.TrimEnd('。','？','！','，','!','?',',','.');
      return mask.Length==text.Length&&Compatible(mask,0,text);
    }

    // Max-sum segmentation from the last initial towards the first. The
    // continuation value and any right-side pins affect pruning on the left.
    public Plan Build(string raw,string pins,Grammar grammar,CancellationToken ct,bool parallel){
      var plan=new Plan(raw.Length);
      var right=new double[raw.Length+1];
      for(int i=raw.Length-1;i>=0;i--){
        ct.ThrowIfCancellationRequested();
        right[i]=right[i+1];
        for(int n=2;n<=5&&i+n<=raw.Length;n++){
          if(!forms.TryGetValue(raw.Substring(i,n),out var entries))continue;
          int count=0;
          bool crossing=pins!=null&&pins.Substring(i+1,n-1).Any(c=>c!='.');
          foreach(var e in entries){
            if(!Compatible(pins,i,e.Word))continue;
            if(++count>90)break;
            double weight=Math.Max(.2,e.Weight-3.3)+.7*(n-2)+(crossing?7:0);
            double tail=weight+right[i+n];
            right[i]=Math.Max(right[i],tail);
            // Store the extra support over leaving this initial ungrouped.
            double bonus=Math.Max(0,tail-right[i+1])*(crossing?.42:.085);
            plan.Boost(i,e.Word[0],Math.Min(crossing?4:.65,bonus));
          }
        }
      }
      if(parallel&&grammar.TryPair(raw,out var begin,out var middle,out var split)){
        int a=begin.Length,b=split+middle.Length;
        var left=Nouns(raw,pins,a,split-a);
        var last=Nouns(raw,pins,b,raw.Length-b);
        if(left.Count>0&&last.Count>0&&Compatible(pins,0,begin)&&Compatible(pins,split,middle)){
          plan.Fix(begin,0);plan.Fix(middle,split);
          plan.Restrict(a,left);plan.Restrict(b,last);
          // A shared head (e.g. two kinds of ball) is evidence, not a
          // requirement. Propagate it from the right slot to the first.
          var endings=new HashSet<char>(last.Take(32).Select(s=>s[s.Length-1]));
          foreach(string x in left)if(endings.Contains(x[x.Length-1]))plan.Boost(a,x[0],1.8);
          plan.Left=a;plan.LeftEnd=split;plan.Second=b;
        }
      }
      return plan;
    }
    List<string> Nouns(string raw,string mask,int start,int length){
      if(!forms.TryGetValue(raw.Substring(start,length),out var group))return new List<string>();
      return group.Where(w=>w.Noun&&Compatible(mask,start,w.Word)).Take(180).Select(w=>w.Word).ToList();
    }
    internal sealed class Plan {
      public int Left=-1,LeftEnd,Second;
      public bool Paired=>Left>=0;
      readonly Dictionary<char,double>[] bonus;
      readonly Dictionary<string,HashSet<char>>[] allowed;
      readonly HashSet<char>[] columns;
      readonly int[] span;
      public readonly char[] Fixed;
      public Plan(int size){
        bonus=new Dictionary<char,double>[size];
        allowed=new Dictionary<string,HashSet<char>>[size];columns=new HashSet<char>[size];span=new int[size];Fixed=new char[size];
      }
      public void Boost(int i,char c,double weight){
        if(weight==0)return;
        var table=bonus[i]??(bonus[i]=new Dictionary<char,double>());
        if(!table.TryGetValue(c,out var prev)||prev<weight)table[c]=weight;
      }
      public void Fix(string text,int at){text.CopyTo(0,Fixed,at,text.Length);}
      public void Restrict(int at,List<string> words){
        for(int k=0;k<words[0].Length;k++){
          int i=at+k;
          span[i]=k;
          var row=allowed[i]=new Dictionary<string,HashSet<char>>();
          columns[i]=new HashSet<char>();
          foreach(var word in words){
            var head=word.Substring(0,k);
            if(!row.TryGetValue(head,out var letters))row[head]=letters=new HashSet<char>();
            letters.Add(word[k]);columns[i].Add(word[k]);
          }
        }
      }
      public double Support(int i,char c){
        return bonus[i]!=null&&bonus[i].TryGetValue(c,out var value)?value:0;
      }
      public HashSet<char> Column(int i)=>columns[i];
      public HashSet<char> Following(int i,string prefix){
        if(allowed[i]==null)return null;
        // Each retained noun prefix has at least one legal next character.
        return allowed[i][span[i]==0?"":prefix.Substring(i-span[i])];
      }
      public double Joint(string text){
        if(!Paired)return 0;
        if(text.Substring(Left,LeftEnd-Left)==text.Substring(Second))return -12;
        return text[LeftEnd-1]==text[text.Length-1]?3.5:0;
      }
    }
  }
}
