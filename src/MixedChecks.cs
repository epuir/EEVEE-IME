#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckMixed(SimulatedAPI endpoint){
      int calls=endpoint.calls;
      var engine=panel.TestDecoder;
      foreach(var pair in new[]{
        new[]{"nihaoshijie","你好世界"},new[]{"srf","输入法"},new[]{"nihaosj","你好世界"},
        new[]{"nhshijie","你好世界"},new[]{"jtwsyiqichifm","今天晚上一起吃饭吗"},
        new[]{"wmingtianqshanghai","我明天去上海"},new[]{"woxiangqly","我想去旅游"},
        new[]{"waini","我爱你"},new[]{"zhegesrf","这个输入法"},new[]{"wozaijialidn","我在家里等你"},
        new[]{"woqucsmaidongxi","我去超市买东西"},new[]{"xi'an","西安"},new[]{"shouzm","首字母"},new[]{"tigaozql","提高准确率"}}){
        var rows=(await panel.TestIme('q',pair[0],autoSpelling:true)).Split('\t').Skip(2).ToArray();
        Assert(rows.Length==5&&Lexicon.Identity(rows[0])==pair[1],"Mixed: "+pair[0]+" -> "+rows.FirstOrDefault());
      }
      var first=(await panel.TestIme('q',"woxhni",autoSpelling:true)).Split('\t').Skip(2).ToArray();
      var next=(await panel.TestIme('p',"woxhni",history:first,autoSpelling:true)).Split('\t').Skip(2).ToArray();
      Assert(next.Length==5&&!first.Select(Lexicon.Identity).Intersect(next.Select(Lexicon.Identity)).Any(),"Mixed: distinct next page");
      foreach(string code in new[]{"scyssg","shengcyssg"}){
        var words=(await panel.TestIme('q',code,"<",autoSpelling:true)).Split('\t');
        Assert(words[2]=="生成一首诗歌","Mixed: command "+code+" -> "+words[2]);
      }
      panel.TestHabits.Record("srf",false,"三人分");
      try{
        Assert((await panel.TestIme('q',"srf",autoSpelling:true)).Split('\t')[2]=="三人分","Mixed: reuse initials habits");
      }finally{panel.TestHabits.Clear();}
      Assert(endpoint.calls==calls,"Mixed: quick choices need no cloud requests");
      Assert(engine.FitsSpelling("waini","我爱你")&&engine.FitsSpelling("waini","外你")&&
        !engine.FitsSpelling("w'ai'ni","外你")&&engine.FitsSpelling("nihaosj","你好，世界！")&&
        !engine.FitsSpelling("nihaosj","你很帅气")&&!engine.FitsSpelling("tigaizql","提高准确率"),
        "Mixed: honor full vowels, alternative splits and explicit boundaries");
      var task=new TaskHint("重构项目管理","",()=>true);
      Assert(task.Match(engine,"xiangmgl",true,null)=="项目管理"&&task.Match(engine,"xingmgl",true,null)==null,
        "Mixed: task terms must respect the supplied vowels");
      Assert(!Lexicon.Guess("tigaizql","",true,new Dictionary<string,string>(),engine,CancellationToken.None)
        .Any(c=>c.Text=="提高准确率"),"Mixed: incompatible full syllables block phrase replacement");
      var model=new QwenReadings();
      model.Accept(new[]{"你很帅气","你好世界"},"nihaosj",true,engine,null,null,new HashSet<string>(),false);
      Assert(model.Best.Single()=="你好世界"&&model.Extras(model.Best).Single()=="你很帅气","Mixed: keep unchecked output in extra slots");
    }

    static int MixedDemo(){
      using(var engine=new Language()){
        var words=new Dictionary<string,string>();
        var prompts=(Environment.GetEnvironmentVariable("EEVEE_SPELLINGS")??
          "nihao nh nihaosj nhshijie jtwsyqcfm jtwsyiqichifm woaini waini woxhni woxiangqly "+
          "srf zhegesrf shurufa wozaijialidn wmingtianqshanghai xi'an").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
        if(prompts.Length==0)return 1;
        var elapsed=new List<long>();
        foreach(var raw in prompts){
          var watch=Stopwatch.StartNew();
          var rows=Lexicon.Guess(raw,"",true,words,engine,CancellationToken.None);
          elapsed.Add(watch.ElapsedMilliseconds);
          Console.WriteLine(raw+" "+elapsed.Last()+"ms "+string.Join(" / ",rows.Select(c=>c.Text)));
        }
        elapsed.Sort();
        Console.WriteLine("n="+elapsed.Count+" median="+elapsed[elapsed.Count/2]+"ms p95="+elapsed[elapsed.Count*95/100]+"ms");
      }
      return 0;
    }
  }
}
#endif
