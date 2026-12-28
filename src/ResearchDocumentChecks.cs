#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    const string ExamplePageUrl="https://www.example.com/pricing";
    const string ExamplePageJson="{\"title\":\"示例模型计价\","+
      "\"summary\":[{\"text\":\"以下按每百万 token 的美元价格比较两个示例型号。\",\"urls\":[\""+ExamplePageUrl+"\"]}],"+
      "\"columns\":[\"生效日期\",\"型号\",\"普通输入\",\"缓存输入\",\"输出\"],\"rows\":["+
      "{\"cells\":[\"2026-01-01\",\"示例 A\",\"1.50\",\"0.15\",\"6.00\"],\"urls\":[\""+ExamplePageUrl+"\"]},"+
      "{\"cells\":[\"2026-02-01\",\"示例 B\",\"2.00\",\"未核实\",\"8.00\"],\"urls\":[\""+ExamplePageUrl+"\"]}],"+
      "\"sections\":[{\"heading\":\"如何比较\",\"text\":\"两行对应不同型号，无法据此推断同一型号涨价。\",\"urls\":[\""+ExamplePageUrl+"\"]}],"+
      "\"gaps\":[\"示例 B 的缓存输入价格\"]}";

    static void CheckResearchDocument(){
      var now=new DateTime(2026,3,2);
      ResearchDocument Parse(string raw)=>ResearchDocument.Parse(raw,url=>url==ExamplePageUrl,now);
      var page=Parse(ExamplePageJson);
      Assert(page?.Title=="示例模型计价"&&page.SourceCount==1&&page.Html.Contains("2026-03-02")&&
        page.Html.Contains("缓存输入")&&page.Html.Contains("如何比较")&&page.Html.Contains("资料缺口")&&
        page.Html.Contains("href='#s1'")&&page.Html.Contains("href='"+ExamplePageUrl+"'")&&
        page.Html.Contains("rel='noopener noreferrer'")&&page.Html.Contains("default-src 'none'")&&
        page.Html.Contains("script-src 'sha256-")&&!page.Html.Contains("unsafe-inline"),"Research page: local report with dated, deduplicated citations and fixed script");
      Assert(new[]{null,"","{}","[]","{bad","<html>",new string('x',131073),ExamplePageJson.Replace(ExamplePageUrl,ExamplePageUrl+"/more")}
        .All(raw=>Parse(raw)==null),"Research page: require valid, bounded data and exact evidence from this search");
      Assert(new[]{"file:///C:/local","javascript:alert(1)","https://private.local/path","https://127.0.0.1/",
          ExamplePageUrl+"?token=123",ExamplePageUrl+"?%74oken=123",ExamplePageUrl+"/sk-123456789",ExamplePageUrl+"\u202e"}
        .All(url=>ResearchDocument.Parse(ExamplePageJson.Replace(ExamplePageUrl,url),u=>true,now)==null),
        "Research page: reject sensitive and non-public sources independently of search evidence");
      var json=new JavaScriptSerializer();
      var urls=new[]{ExamplePageUrl};
      string attack="</title><script>alert(1)</script><img src=x>";
      var mixed=Parse(json.Serialize(new{
        title=attack,summary=new object[]{new{text=attack,urls},new{text="未证实结论",urls=new[]{ExamplePageUrl,ExamplePageUrl+"x"}}},
        columns=new[]{"时间","对象"},rows=new object[]{new{cells=new[]{"缺列"},urls},new{cells=new[]{"周一","无依据"}}},
        sections=new[]{new{heading="未证实段落",text="没有引用"}},gaps=new[]{attack}
      }));
      Assert(mixed!=null&&mixed.Html.Contains("&lt;script&gt;")&&
        new[]{"<script>","<img","未证实","缺列","无依据","<table>"}.All(s=>!mixed.Html.Contains(s)),
        "Research page: escape model text, omit malformed and unsupported entries, allow narrative reports");
      Assert(Parse(json.Serialize(new{title="示例",gaps=new[]{"只有缺口"},summary=new[]{new{text="无来源"}}}))==null,
        "Research page: no document from gaps or unsupported claims alone");
      string second=ExamplePageUrl+"?a=1&b=2";
      var multi=ResearchDocument.Parse(json.Serialize(new{title="示例",columns=new[]{"甲","乙"},
        rows=new[]{new{cells=new[]{"一","二"},urls=new[]{second,ExamplePageUrl,second}}}}),
        u=>u==second||u==ExamplePageUrl,now);
      Assert(multi?.SourceCount==2&&multi.Html.Contains("?a=1&amp;b=2")&&multi.Html.Contains("href='#s2'"),
        "Research page: table-only report preserves distinct sources and encodes URL attributes");
      Assert(multi.SelectedCount==0&&multi.UsedCount==0&&multi.Html.Contains("2 个来源")&&!multi.Html.Contains("原文对照"),
        "Research page: topic search stays separate from merging");

      string missing=ExamplePageUrl+"/unverified",unused=ExamplePageUrl+"/extra",outside=ExamplePageUrl+"/other";
      string unusedSummary=ExamplePageUrl+"/brief";
      var chosen=new[]{new PageCandidate(attack,ExamplePageUrl,"候选简介不作证据"),new PageCandidate("同站另一篇",second),
        new PageCandidate("未用文章",unused),new PageCandidate("未用摘要",unusedSummary),
        new PageCandidate("待核文章",missing),new PageCandidate("重复文章",second),
        new PageCandidate("危险链接",ExamplePageUrl+"?%74oken=123"),null};
      var merge=json.Serialize(new{title="原文合并",summary=new[]{
          new{text="共同点",urls=new[]{second,ExamplePageUrl,second}},new{text="不可信摘要",urls=new[]{missing}},
          new{text="越界摘要",urls=new[]{outside}},new{text="混合依据",urls=new[]{unused,outside}}},
        columns=new[]{"日期","对象"},rows=new[]{new{cells=new[]{"今天","越界表格"},urls=new[]{outside}}},
        sections=new[]{new{heading="差异",text="可核对的部分",urls},
          new{heading="越界段落",text="不可采用",urls=new[]{ExamplePageUrl,missing}}},
        gaps=new[]{"同站另一篇仅见检索摘要",outside},sources=new[]{outside}});
      // Unavailable and unselected URLs in a summary set must grant no authority.
      var summaries=new HashSet<string>(StringComparer.OrdinalIgnoreCase){second,unusedSummary,missing,outside,unused.ToUpperInvariant()};
      var report=ResearchDocument.Parse(merge,u=>u!=missing,now,chosen,summaries);
      Assert(report?.SelectedCount==5&&report.SourceCount==2&&report.UsedCount==2&&
        new[]{"已选 5 篇 · 引用 2 篇","原文对照","共同点","差异","同站另一篇仅见检索摘要","引用 2 次","引用 1 次",
          "href='#s2'","?a=1&amp;b=2","&lt;script&gt;","default-src 'none'","style-src 'sha256-","script-src 'sha256-"}
          .All(report.Html.Contains),"Research merge: compare selected pages, count only distinct accepted citations and link uncited originals");
      bool Marked(string url,string badge){
        int start=report.Html.IndexOf("href='"+System.Net.WebUtility.HtmlEncode(url)+"'",StringComparison.Ordinal);
        int end=start<0?-1:report.Html.IndexOf("</a>",start,StringComparison.Ordinal);
        return end>start&&report.Html.Substring(start,end-start).Contains(">"+badge+"</span>");
      }
      Assert(Marked(ExamplePageUrl,"正文摘录 · 引用 2 次")&&Marked(second,"已有检索摘要 · 引用 1 次")&&
        Marked(unused,"正文摘录 · 未引用")&&Marked(unusedSummary,"已有检索摘要 · 未引用")&&
        Marked(missing,"未获得可用资料"),
        "Research merge: exact evidence type and citation status per selected link, including uncited and unavailable pages");
      var original=ResearchDocument.Parse(ExamplePageJson,u=>true,now,chosen);
      Assert(original?.UsedCount==1&&original.Html.Contains("正文摘录 · 引用 4 次")&&!original.Html.Contains("已有检索摘要"),
        "Research merge: verified selections default to excerpts when no summary set is provided");
      Assert(new[]{outside,"越界","混合依据","不可信摘要","重复文章","危险链接","候选简介","<img","<script>","<table>","id='s3'"}
          .All(s=>!report.Html.Contains(s))&&report.Html.IndexOf(unused,StringComparison.Ordinal)>report.Html.IndexOf("</ol>",StringComparison.Ordinal)&&
          report.Html.IndexOf(missing,StringComparison.Ordinal)>report.Html.IndexOf("</ol>",StringComparison.Ordinal),
        "Research merge: exclude other pages and mixed claims, escape display names, keep uncited links outside references");
      Assert(ResearchDocument.Parse(ExamplePageJson,u=>true,now,Array.Empty<PageCandidate>())==null&&
        ResearchDocument.Parse(ExamplePageJson,u=>true,now,new[]{chosen[1]})==null&&
        ResearchDocument.Parse(ExamplePageJson,u=>u!=ExamplePageUrl,now,chosen)==null&&
        ResearchDocument.Parse(merge,u=>false,now,chosen,summaries)==null,
        "Research merge: an empty selection, a same-host match or a selected URL alone cannot authorize any claim");
    }
  }
}
#endif
