#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestPage(string raw,bool isFull,string[] history,string before=""){
      return Candidates('p',isFull,raw,"",System.Threading.CancellationToken.None,before,"",history);
    }
    internal Task<string> TestFirst(string raw,bool isFull){
      return Candidates('q',isFull,raw,"",System.Threading.CancellationToken.None);
    }
  }
  internal static partial class Checks {
    static async Task CheckPaging(){
      Assert(Lexicon.Identity("我想去！")==Lexicon.Identity("我 想去?")&&
        Lexicon.Identity("提交 GitHub")==Lexicon.Identity("提交github。"),"No cosmetic duplicates");
      foreach(string spelling in new[]{"w","wx","nh","wo","gj","zgsdyymxm","woxiangqulvyou"}){
        bool isFull=spelling=="wo"||spelling=="woxiangqulvyou";
        var seen=new List<string>();
        var different=new HashSet<string>();
        for(int i=0;i<3;i++){
          var response=i==0?await panel.TestFirst(spelling,isFull):await panel.TestPage(spelling,isFull,seen.ToArray());
          var items=response.Split('\t').Skip(2).ToArray();
          Console.WriteLine("PAGE "+spelling+" "+(i+1)+" "+string.Join(" / ",items));
          Assert(items.Length==5&&items.All(s=>different.Add(Lexicon.Identity(s))),"Five unseen choices per page "+spelling+" "+(i+1));
          seen.AddRange(items);
        }
        Assert((await panel.TestFirst(spelling,isFull)).Split('\t').Skip(2).SequenceEqual(seen.Take(5)),"Fresh input restores the first page "+spelling);
      }
      var dropped=new List<string>();
      for(int i=0;i<60;i++){
        var reply=i==0?await panel.TestFirst("zhei",true):await panel.TestPage("zhei",true,dropped.ToArray());
        if(reply.StartsWith("!\t"))break;
        var more=reply.Split('\t').Skip(2).ToList();
        Assert(more.Count>0&&more.Count<=5&&!more.Any(s=>dropped.Contains(s)),"Small syllable set has no padding");
        dropped.AddRange(more);
      }
      Assert((await panel.TestPage("zhei",true,dropped.ToArray())).StartsWith("!\t"),"Exhaustion does not recycle a page");
      await Test("w","我");
      await WaitFor(()=>panel.Get<Button>("NextPage").IsEnabled);
      Func<string[]> texts=()=>List.Items.Cast<Candidate>().Select(c=>c.Text).ToArray();
      var first=texts();Assert(first.Length==5,"Panel displays five candidates");Snap("five-first");
      Click("NextPage");await WaitFor(()=>panel.Get<TextBlock>("PageNumber").Text=="2");
      var second=texts();Assert(second.Length==5&&!second.Intersect(first).Any(),"Panel second page is new");
      Assert(List.Items.Cast<Candidate>().Select(c=>c.Number).SequenceEqual(new[]{"1","2","3","4","5"}),"Numbers reset on each page");Snap("five-next");
      Click("PreviousPage");Assert(texts().SequenceEqual(first),"Panel previous page is stable");
      Click("NextPage");Assert(texts().SequenceEqual(second),"Panel restores a visited page");
      Click("NextPage");await Test("nh","你好");await Task.Delay(150);
      Assert(panel.Get<TextBlock>("PageNumber").Text=="1"&&!panel.Get<Button>("PreviousPage").IsEnabled&&texts()[0]=="你好","Editing cancels a pending page and resets the index");
      Click("Clear");
    }
  }
}
#endif
