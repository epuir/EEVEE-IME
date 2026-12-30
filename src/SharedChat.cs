using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace EeveeIme {
  // Read the same offline words and successor lists as the portable decoder.
  // No learned data enters this index or the shared page cache.
  internal static class SharedChat {
    static readonly Dictionary<string,List<string>> words=new Dictionary<string,List<string>>();
    static readonly Dictionary<string,List<string>> mixed=new Dictionary<string,List<string>>();
    static readonly Dictionary<string,string[]> sounds=new Dictionary<string,string[]>();
    static readonly Dictionary<string,string[]> links=new Dictionary<string,string[]>();
    static readonly int longest;
    static void Add(Dictionary<string,List<string>> index,string key,string text){
      if(!index.TryGetValue(key,out var rows))index.Add(key,rows=new List<string>());
      if(!rows.Contains(text))rows.Add(text);
    }
    static SharedChat(){
      using(var data=typeof(SharedChat).Assembly.GetManifestResourceStream("SharedChat.tsv")){
        if(data==null)return;
        using(var reader=new StreamReader(data,Encoding.UTF8)){
          string line;
          while((line=reader.ReadLine())!=null){
            var fields=line.Split('\t');
            if(fields.Length<3)continue;
            string text=fields[1];
            if(fields[0]=="N"){
              longest=Math.Max(longest,text.Length);
              links[text]=fields.Skip(2).ToArray();continue;
            }
            var py=fields[2].Split(' ');
            if(text.Length!=py.Length||py.Any(s=>s.Length==0))continue;
            sounds[text]=py;
            if(fields[0]!="W")continue;
            Add(words,string.Concat(py),text);
            if(py.Length<3)continue;
            // Most common mixed forms are a full prefix and initial suffix
            // or the reverse. Arbitrary splits remain with the main decoder.
            string shortCode=new string(py.Select(s=>s[0]).ToArray());
            Add(mixed,shortCode,text);
            for(int cut=1;cut<py.Length;cut++){
              Add(mixed,string.Concat(py.Take(cut))+shortCode.Substring(cut),text);
              Add(mixed,shortCode.Substring(0,cut)+string.Concat(py.Skip(cut)),text);
            }
          }
        }
      }
    }
    internal static string[] Reading(string word)=>sounds.TryGetValue(word,out var py)?py:null;
    internal static bool Han(string text,int max)=>!string.IsNullOrEmpty(text)&&text.Length<=max&&
      text.All(c=>c>='\u4e00'&&c<='\u9fff');
    internal static IEnumerable<string> Next(string context){
      if(string.IsNullOrEmpty(context))yield break;
      var seen=new HashSet<string>();
      for(int i=Math.Min(longest,context.Length);i>0;i--)
        if(links.TryGetValue(context.Substring(context.Length-i),out var choices))
          foreach(var text in choices)if(seen.Add(text))yield return text;
    }
    internal static void Rank(List<Candidate> rows,string key,string suffix,string context,bool full,bool shortcut){
      if(key.Length==0||key.Any(c=>c<'a'||c>'z'))return;
      var preferred=new List<Candidate>();
      void Offer(string word,string kind){
        var row=rows.FirstOrDefault(c=>Lexicon.Identity(c.Text)==word);
        preferred.Add(new Candidate{Text=suffix.Length==0?row?.Text??word:word+suffix,Kind=kind,Segments=row?.Segments});
      }
      foreach(string next in Next(context)){
        var py=Reading(next);
        if(py==null)continue;
        if(full&&string.Concat(py)==key||!full&&py.Length==key.Length&&py.Select(p=>p[0]).SequenceEqual(key))
          Offer(next,"语境");
      }
      bool exact=full&&words.ContainsKey(key);
      bool strong=preferred.Count>0;
      if(!shortcut){
        if(exact){
          foreach(var word in words[key])Offer(word,"常用");
        }else if(key.Length>=3&&mixed.TryGetValue(key,out var shortlist)){
          foreach(var word in shortlist)Offer(word,"混拼");
        }
      }
      if(preferred.Count==0)return;
      // Explicit entries, strong context and locked positions take precedence.
      // Avoid replacing a valid contextual model answer with a generic homophone.
      int pos=rows.TakeWhile(c=>c.Kind=="个人"||c.Kind=="语境").Count();
      if(!strong&&(context.Length>0&&rows.Count>0&&rows[0].Kind!="原文"||
         !exact&&(key.Length<4||preferred.Count>1)))pos=Math.Max(pos,1);
      rows.InsertRange(Math.Min(pos,rows.Count),preferred);
    }
  }
}
