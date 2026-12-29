#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckWebArchive(string folder){
      string root=Path.Combine(folder,"archive-"+Guid.NewGuid().ToString("N"));
      Assert(WebArchive.LocalDirectory(root,true)&&!WebArchive.LocalDirectory(root)&&!Directory.Exists(root),
        "Web archive: creation checks validate the parent without making a folder");
      Directory.CreateDirectory(root);
      Assert(WebArchive.LocalDirectory(root)&&!WebArchive.LocalFolder(root)&&
        !WebArchive.LocalDirectory(@"\\example.com\share")&&WebArchive.Read(root,"a.html")==null,
        "Web archive: reject missing or remote folders without creating anything");
      var page=ResearchDocument.Parse(ExamplePageJson,u=>true,new DateTime(2026,6,1));
      var saved=ResearchPage.Save(root,page,()=>true,CancellationToken.None);
      var file=WebArchive.Read(root,Path.GetFileName(saved.FileName));
      using(var sha=SHA256.Create())
        Assert(file!=null&&!file.Stitched&&file.Title==page.Title&&file.FileName==saved.FileName&&
          file.Sources.Single().Url==ExamplePageUrl&&file.CreatedUtc.Kind==DateTimeKind.Utc&&
          file.Hash==BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(saved.FileName))).Replace("-",""),
          "Web archive: recover dated AI table and fingerprint original bytes");

      const string name="重命名后的网页.HTML";
      string path=Path.Combine(root,"WebPages",name);
      WebArchive Read(string html){
        File.WriteAllText(path,html,new UTF8Encoding(false,true));
        return WebArchive.Read(root,name);
      }
      var pages=new[]{new PageCandidate("示例 A <资料> & '表格'",ExamplePageUrl),
        new PageCandidate("资料 B",ExamplePageUrl+"?x=1&y=2"),new PageCandidate("未取得",ExamplePageUrl+"/extra")};
      string stitch=StitchDocument.Render(pages);
      var group=Read(stitch);
      Assert(group!=null&&group.Stitched&&group.Name==name&&group.Title.Contains(pages[0].Label)&&
        group.Sources.Select(p=>p.Url).SequenceEqual(pages.Select(p=>p.Url))&&
        Read(StitchDocument.Render(pages.Take(1).ToArray())).Hash!=group.Hash,
        "Web archive: recover renamed single and multi-page layouts with encoded titles and URLs");
      var data=new JavaScriptSerializer().Serialize(new{title="选文 <一> & 二",
        summary=new[]{new{text="简要资料",urls=new[]{pages[1].Url,pages[0].Url}}}});
      var merge=ResearchDocument.Parse(data,u=>u!=pages[2].Url,DateTime.Now,pages,new HashSet<string>{pages[1].Url});
      var report=Read(merge.Html);
      Assert(report!=null&&!report.Stitched&&report.Title==merge.Title&&report.Sources.Length==3&&
        report.Sources[0].Url==pages[1].Url&&report.Sources[1].Label==pages[0].Label,
        "Web archive: retain merged sources, including summaries and uncited originals");

      Assert(new[]{null,"",".html","a.htm","b.html.exe","a.html:extra.html","NUL.html","com1.old.html",
          "..\\a.html","x/a.html","f\u202E.html",path}.All(n=>!WebArchive.ValidName(n)&&WebArchive.Read(root,n)==null),
        "Web archive: only plain HTML file names");
      Assert(new[]{"<title>网页拼接 · EEVEE</title>",page.Html.Replace("default-src 'none'","default-src *"),
          page.Html.Replace("<script>","<script>alert(1);"),page.Html.Replace("</h1>","</h1><img src='x'>"),
          page.Html.Replace(ExamplePageUrl,"file:///C:/local"),merge.Html.Replace("href='#s1'","href='#s0'"),
          stitch.Replace("<iframe src=","<iframe onload='x()' src="),stitch.Replace("no-referrer","origin"),
          stitch.Replace(ExamplePageUrl,"https://127.0.0.1/")}.All(text=>Read(text)==null),
        "Web archive: reject altered templates, scripts, references, frames and private URLs");
      File.WriteAllBytes(path,new byte[]{0xff,0xfe,0x3c});
      Assert(WebArchive.Read(root,name)==null,"Web archive: reject malformed UTF-8");
      using(var output=File.Create(path))output.SetLength(2097153);
      Assert(WebArchive.Read(root,name)==null,"Web archive: reject oversized files");
    }
  }
}
#endif
