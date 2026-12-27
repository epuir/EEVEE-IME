using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // A short local address book for unambiguous, standalone "go to X"
  // requests. A label, article, previous turn or model output cannot add
  // entries. Other sites and specific content still go through live search.
  internal static class SiteNavigation {
    internal const string Rules=
      "先区分去某个网站、找站内具体内容、查关于它的报道。单独点名想去、看或逛某个平台时，按该平台的常用别名识别官网，首项须是其官方网站首页。"+
      "要看站内具体内容时首选原站对应的具体页面。核对实际域名和页面用途，标题提及该平台不代表官网。相关第三方仅作后续备选，标明来源，不用新闻、教程或下载站替代入口。"+
      "明确找评论、报道或比较时按用户指定的内容找。";
    static readonly Dictionary<string,CommandChoice> sites=Build();
    static Dictionary<string,CommandChoice> Build(){
      var result=new Dictionary<string,CommandChoice>(StringComparer.OrdinalIgnoreCase);
      void Add(string host,string title,params string[] aliases){
        var home=new CommandChoice("https://"+host+"/",title+"官网","进入"+title+"首页 · "+host);
        result.Add(title,home);
        foreach(string alias in aliases)result.Add(alias,home);
      }
      Add("www.bilibili.com","哔哩哔哩","B站","bilibili","哔站");
      Add("www.youtube.com","YouTube","油管");
      Add("github.com","GitHub");
      Add("www.douyin.com","抖音");
      Add("www.baidu.com","百度");
      Add("www.wikipedia.org","维基百科","Wikipedia");
      return result;
    }
    // Consume the entire utterance. Any subject, filter, negation, question
    // or comparison outside this narrow form is left to the model.
    static readonly Regex Entry=new Regex(
      @"\A(?:请)?(?:帮我|带我|我想要?|我要|想要?|我打算)?(?:去|上|到)?(?:打开|进入|访问|看一?看|看(?:一下)?|逛逛?|刷刷?|上)?(?<site>[\p{L}\p{Nd}]+?)(?:的?(?:官网|首页|官方网站|主页))?(?:了|吧|啦|呀|啊)?[。.!！]*\z");
    internal static string SiteName(string prompt){
      if(string.IsNullOrEmpty(prompt)||prompt.Length>64)return null;
      var m=Entry.Match(Regex.Replace(prompt,@"\s+",""));
      var name=m.Groups["site"].Value;
      if(name.Length<2||name.Length>32||DialogueBook.IsSensitive(name))return null;
      return name;
    }
    internal static CommandChoice Direct(string prompt){
      var name=SiteName(prompt);
      return name!=null&&sites.TryGetValue(name,out var home)?home:null;
    }

    // A live worker can nominate an HTTPS homepage before seeing results.
    // Bind it to an exact URL in this lookup, even when an article ranked higher.
    internal static bool IsHome(string url)=>url!=null&&url.Length<=240&&
      Regex.IsMatch(url,@"\Ahttps://[a-zA-Z0-9.-]+/?\z")&&PublicSearch.PublicUrl(url);

    internal static CommandChoice[] Prioritize(CommandChoice home,CommandChoice[] rows,bool paged=false){
      if(home==null)return rows;
      var host=new Uri(home.Value).Host;
      string Bare(string name)=>name.StartsWith("www.",StringComparison.Ordinal)?name.Substring(4):name;
      var alternatives=new List<CommandChoice>();
      foreach(var row in rows??Array.Empty<CommandChoice>()){
        var u=new Uri(row.Value);
        bool same=Bare(u.Host)==Bare(host);
        if(same&&u.AbsolutePath=="/"&&u.Query.Length==0&&u.Fragment.Length==0)continue;
        // Do not let an external article call itself the official site.
        if(!same&&!u.Host.EndsWith("."+Bare(host),StringComparison.Ordinal)){
          var source=CommandChoice.Clean(u.Host,30)?u.Host:"第三方网页";
          alternatives.Add(new CommandChoice(row.Value,source,row.Intro));
        }else alternatives.Add(row);
      }
      return ChoiceRefill.Merge(new[]{home},alternatives.ToArray(),true,paged);
    }
  }
}
