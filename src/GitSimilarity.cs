using System;
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  internal static class GitSimilarity {
    // Optimal string alignment distance. For keywords the match may start
    // anywhere in the title, while names are compared as whole strings.
    internal static int Distance(string word,string text,bool substring){
      int n=word.Length;
      var prev=Enumerable.Range(0,n+1).ToArray();
      var two=new int[n+1];var next=new int[n+1];
      int best=n;
      for(int j=1;j<=text.Length;j++){
        next[0]=substring?0:j;
        for(int i=1;i<=n;i++){
          next[i]=Math.Min(Math.Min(next[i-1],prev[i])+1,prev[i-1]+(word[i-1]==text[j-1]?0:1));
          if(i>1&&j>1&&word[i-2]==text[j-1]&&word[i-1]==text[j-2])
            next[i]=Math.Min(next[i],two[i-2]+1);
        }
        best=Math.Min(best,next[n]);
        var spare=two;two=prev;prev=next;next=spare;
      }
      return substring?best:prev[n];
    }
    static string Fold(string s)=>new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    internal static int Keyword(string term,string value){
      if(value.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)return 100;
      // Never "correct" an activity ID, version number or hash.
      if(term.Length<3||term.Length>48||term.Any(char.IsDigit))return 0;
      var word=Fold(term);var text=Fold(value);
      if(word.Length<3)return 0;
      if(text.Contains(word))return 97;
      if(word.Length<4&&!word.All(c=>c>=0x3400&&c<=0x9fff))return 0;
      int limit=word.Length>=10?2:1;
      if(text.Length+limit<word.Length)return 0;
      if(!text.Contains(word.Substring(0,2))&&!text.Contains(word.Substring(word.Length-2))&&
        !text.Contains(word.Substring(word.Length/2,1)))return 0;
      int delta=Distance(word,text,true);
      return delta>limit?0:100-100*delta/word.Length;
    }
    internal static int Score(ProjectGit.Entry e,string[] terms){
      int score=0;
      foreach(var term in terms){
        int best=Keyword(term,e.Title);
        foreach(var file in e.Names){
          if(best==100)break;
          best=Math.Max(best,Keyword(term,file));
        }
        if(best==0)return 0;
        score+=best;
      }
      return score;
    }
  }
}
