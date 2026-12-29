#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Interop;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckWebsitePrintLayout(){
      bool Static(string html)=>html.Contains("default-src 'none'")&&html.Contains("size:A4 portrait")&&
        !Regex.IsMatch(html,@"<(script|iframe|input|button|form|link|img)\b",RegexOptions.IgnoreCase);
      var report=ResearchDocument.Parse(ExamplePageJson,u=>true,new DateTime(2026,6,1));
      string print=WebsitePrintLayout.Report(report.Html,"测试 <标题> & 原文");
      Assert(Static(print)&&print.Contains("测试 &lt;标题&gt; &amp; 原文")&&print.Contains("示例模型计价")&&
        print.Contains("2026-06-01")&&print.Contains("如何比较")&&print.Contains("资料缺口")&&
        print.Contains("href='#s1'")&&print.Contains("id='s1'")&&print.Contains("href='"+ExamplePageUrl+"'")&&
        !print.Contains("筛选表格")&&!print.Contains("回到顶部"),
        "Website PDF: keep report content, original date, citations and source links without interactive controls");
      var raw=new JavaScriptSerializer().Serialize(new{
        title="多页数据",
        columns=Enumerable.Range(1,8).Select(i=>"第 "+i+" 列").ToArray(),
        rows=Enumerable.Range(1,80).Select(i=>new{
          cells=Enumerable.Range(1,8).Select(j=>i+" 行 "+j+" 列").ToArray(),urls=new[]{ExamplePageUrl}
        }).ToArray()
      });
      string table=WebsitePrintLayout.Report(ResearchDocument.Parse(raw,u=>true,DateTime.Today).Html,null);
      Assert(Static(table)&&Regex.Matches(table,"<tr>").Count==81&&table.Contains("80 行 8 列")&&
        table.Contains("display:table-header-group")&&table.Contains("table-layout:fixed"),
        "Website PDF: print every row and column of a long report with repeating table headers");
      var owner=new WindowInteropHelper(panel.Window).Handle;
      using(var job=new CancellationTokenSource(TimeSpan.FromSeconds(30))){
        var bytes=await WebsitePdf.Print(owner,folder,table,job.Token);
        File.WriteAllBytes(Path.Combine(where,"table.pdf"),bytes);
        string home=Path.Combine(folder,"pdf-names");
        string path=WebsitePdf.Save(home,@"..\example/folder:name.",bytes);
        Assert(Path.GetDirectoryName(path)==WebsitePdf.DirectoryName(home)&&Path.GetExtension(path)==".pdf"&&
          File.ReadAllBytes(path).SequenceEqual(bytes),"Website PDF: keep filenames local and preserve PDF bytes");
        bool incomplete=false;
        try{WebsitePdf.Save(home,"partial",bytes.Take(128).ToArray());}catch(InvalidOperationException){incomplete=true;}
        Assert(incomplete&&Directory.GetFiles(WebsitePdf.DirectoryName(home)).Length==1,"Website PDF: an incomplete result leaves no file behind");
      }
      var sources=new[]{new PageCandidate("资料 <一>",ExamplePageUrl),new PageCandidate("资料二",ExamplePageUrl+"?a=1&b=2")};
      var brief=new JavaScriptSerializer().Serialize(new{
        title="原文汇总",summary=new[]{new{text="摘要内容",urls=new[]{ExamplePageUrl}}}
      });
      var merged=ResearchDocument.Parse(brief,u=>u==ExamplePageUrl,DateTime.Today,sources);
      string article=WebsitePrintLayout.Report(merged.Html,merged.Title);
      Assert(Static(article)&&article.Contains("原文对照")&&article.Contains("未引用的原文")&&article.Contains("未获得可用资料")&&
        article.Contains("摘要内容")&&!article.Contains("<table>"),"Website PDF: preserve cited and unused sources in a text-only merged report");
      string links=WebsitePrintLayout.Collection("收藏 <清单>",sources,null);
      Assert(Static(links)&&links.Contains("网址清单")&&links.Contains("收藏 &lt;清单&gt;")&&
        links.Contains("资料 &lt;一&gt;")&&links.Contains("href='"+ExamplePageUrl+"?a=1&amp;b=2'")&&
        !links.Contains("未能读取正文"),"Website PDF: offline list keeps escaped labels and complete clickable URLs");
      string readings=WebsitePrintLayout.Collection("拼接网页",sources,new[]{"<script>alert(1)</script> &\n第二段",null});
      Assert(Static(readings)&&readings.Contains("&lt;script&gt;alert(1)&lt;/script&gt; &amp;\n第二段")&&
        readings.Contains("已摘录 1 篇")&&Regex.Matches(readings,"未能读取正文").Count==1,
        "Website PDF: excerpt text is inert and only the unavailable document gets a reading notice");
      bool rejected=false;
      try{WebsitePrintLayout.Collection("无效网址",new[]{new PageCandidate("文件","file:///document.html")},null);}
      catch(InvalidOperationException){rejected=true;}
      Assert(rejected,"Website PDF: reject non-public source links before printing");
    }
  }
}
#endif
