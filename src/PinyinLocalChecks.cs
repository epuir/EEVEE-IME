#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckLocalPinyin(){
      var engine=panel.TestDecoder;
      var endpoint=new SimulatedAPI();
      var profile=ModelProfile.Preset(0);profile.Secret="local-fixture";
      panel.TestService(new ModelService(endpoint));
      panel.SwapTestProfile(profile);
      var custom=new Dictionary<string,string>();
      List<Candidate> Page(string raw,string prefix="")=>
        Lexicon.Guess(raw,prefix,true,custom,engine,CancellationToken.None);
      foreach(string sample in new[]{
        "llq 浏览器","zfb 支付宝","dkwx 打开微信","nhsj 你好世界","dn 电脑",
        "bwkyx 帮我看一下","bwkanyixia 帮我看一下","bwxgyx 帮我修改一下","bwyouhuayixia 帮我优化一下",
        "chongxinaz 重新安装","lianxiangllq 联想浏览器","zywqiehuan 中英文切换","xiexien 谢谢你",
        "ybsrf 伊布输入法","wmmtj 我们明天见","woxhni 我喜欢你","nihaosj 你好世界",
        "nihoa 你好","kiahui 开会","shuruffa 输入法","shuurfa 输入法","xiexei 谢谢","mingitanjian 明天见"
      }){
        var p=sample.Split(' ');
        string wire=await panel.TestIme('q',p[0],autoSpelling:true);
        var words=wire.Split('\t').Skip(2).ToArray();
        Assert(words.Length==5&&words.Select(Lexicon.Identity).Distinct().Count()==5&&Lexicon.Identity(words[0])==p[1],
          "Pinyin first: "+sample+" got "+string.Join(" / ",words));
      }
      foreach(string sample in new[]{"mingtina 明天","qignwen 请问","mihao 你好","nihap 你好",
          "bwkanyixa 帮我看一下","mingitnajian 明天见","shuurffa 输入法","shuruga 输入法","dianhuq 电话","weixni 微信"}){
        var p=sample.Split(' ');
        var page=Page(p[0]);
        Assert(page.Take(3).Any(c=>c.Text==p[1]),"Pinyin alternative: "+sample+" got "+string.Join("/",page.Select(c=>c.Text)));
      }
      Assert(Page("nihoa").Any(x=>x.Kind!="纠错")&&Page("nihoa")[0].Kind=="纠错"&&
        Page("nihaoo")[0].Text=="你好哦"&&Page("xi'an")[0].Text=="西安"&&
        !Page("tigaizql").Any(x=>x.Text=="提高准确率"),"Pinyin: keep original, explicit syllables and valid readings");
      Assert(Language.Edits("abdc","abcd",1)==1&&Language.Edits("abdc","abcd",0)>0&&
        Language.Edits("abccdde","abcde",2)==2&&Language.Edits("abf","abg",1)==1&&
        Language.Edits("abcd","bcd",1)==1&&Language.Edits("abcdef","acdf",1)>1,
        "Pinyin: transposition, insertion, replacement, missing letters, bounded distance");
      var first=Page("llq");first[0].Text="changed";first.RemoveAt(1);
      Assert(Page("llq").Count==5&&Page("llq")[0].Text=="浏览器","Pinyin: returned pages cannot mutate cache");
      custom["llq"]="另一个短语";
      Assert(Page("llq")[0].Text==custom["llq"],"Pinyin: dictionary override after a cache hit");
      custom.Clear();
      Assert(Page("llq")[0].Text=="浏览器","Pinyin: removed override is not remembered");
      Assert(Page("gj","股票行情")[0].Text=="股价"&&Page("gj","国际旅游")[0].Text=="国家"&&
        Page("gj")[0].Text=="感觉","Pinyin: contexts stay distinct");
      var canceled=new CancellationToken(true);
      bool stopped=false;
      try{Lexicon.Guess("llq","",true,custom,engine,canceled);}catch(OperationCanceledException){stopped=true;}
      Assert(stopped,"Pinyin: cancellation applies even on a hit");
      var tiny=new Language.PageCache(2);
      tiny.Remember("a",Page("llq"));tiny.Remember("b",Page("dn"));tiny.TryRead("a",out _);
      tiny.Remember("c",Page("zfb"));
      Assert(tiny.Count==2&&tiny.TryRead("a",out _)&&!tiny.TryRead("b",out _),"Pinyin: bounded recent pages");
      var inputs="nihao nh nihaosj nhshijie jtwsyqcfm jtwsyiqichifm woaini waini woxhni woxiangqly srf zhegesrf shurufa wozaijialidn wmingtianqshanghai xian".Split(' ');
      engine.PagesFor("").Clear();
      var watch=new Stopwatch();
      var timings=new List<double>();
      for(int run=0;run<5;run++){
        timings.Clear();
        foreach(var input in inputs){
          watch.Restart();var result=Page(input);watch.Stop();
          if(result.Count==0)throw new InvalidOperationException(input);
          timings.Add(watch.Elapsed.TotalMilliseconds);
        }
        timings.Sort();
        Console.WriteLine("Pinyin timing round "+run+" median "+timings[8].ToString("F3")+"ms max "+timings.Last().ToString("F3")+"ms");
      }
      Assert(endpoint.calls==0,"Pinyin: dictionary, fuzzy lookup and cached edits are offline");
      await CheckGrammar(endpoint);
      await CheckPins(endpoint);
    }
  }
}
#endif
