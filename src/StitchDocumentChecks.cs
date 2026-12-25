#if CHECK
using System;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckStitchDocument(){
      var a=new PageCandidate("课程 'A' & 目录","https://example.org/watch?a=1&part=2#player","简介不替代网页");
      var b=new PageCandidate("</button><script>bad()</script>","http://www.example.com/news");
      var pages=new[]{a,b,new PageCandidate(null,"https://example.org/watch?a=1&part=3#reviews"),
        new PageCandidate("四","https://example.net/four"),new PageCandidate("五","https://example.net/five")};
      string html=StitchDocument.Render(pages);
      string[] Links(string pattern)=>Regex.Matches(html,pattern).Cast<Match>()
        .Select(m=>WebUtility.HtmlDecode(m.Groups[1].Value)).ToArray();
      Assert(Links("<iframe src='([^']*)'").SequenceEqual(pages.Select(p=>p.Url))&&
        Links("<a href='([^']*)' target='_blank' rel='noopener noreferrer'").SequenceEqual(pages.Select(p=>p.Url))&&
        html.Contains("禁止嵌入")&&html.Contains("打开原站")&&!html.Contains(a.Intro),
        "Stitch: preserve all chosen URLs, query strings, anchors and order with independent original-site links");
      Assert(html.Contains("&lt;script&gt;")&&html.Contains("&#39;A&#39; &amp;")&&!html.Contains(b.Label)&&
        html.Contains("default-src 'none'")&&html.Contains("frame-src https: http:")&&
        Regex.Matches(html,"sandbox='allow-scripts allow-same-origin allow-forms allow-popups'").Count==pages.Length&&
        new[]{"allowfullscreen","picture-in-picture","autoplay 'none'","camera 'none'","microphone 'none'"}.All(html.Contains)&&
        new[]{"unsafe-inline","allow-top-navigation","allow-popups-to-escape-sandbox","srcdoc","<script src="}.All(s=>!html.Contains(s)),
        "Stitch: escape untrusted names and keep remote scripts and media in sandboxed frames");
      string Content(string tag)=>Regex.Match(html,"<"+tag+">(.*?)</"+tag+">",RegexOptions.Singleline).Groups[1].Value;
      bool HasHash(string tag){
        using(var hash=SHA256.Create()){
          var bytes=Encoding.UTF8.GetBytes(Content(tag).Replace("\r",""));
          return html.Contains(tag+"-src 'sha256-"+Convert.ToBase64String(hash.ComputeHash(bytes))+"'");
        }
      }
      string script=Content("script");
      Assert(HasHash("style")&&HasHash("script")&&Regex.Matches(html,"<script>").Count==1&&
        html.Contains("data-layout='stack'")&&html.Contains("data-layout='tiles'")&&
        Links("aria-controls='(page[0-9]+)'").SequenceEqual(Enumerable.Range(1,5).Select(n=>"page"+n))&&
        script.Contains("panel.hidden")&&new[]{"bad()","example.org","innerHTML","replaceChildren",".src","reload","fetch("}
          .All(s=>!script.Contains(s))&&StitchDocument.Render(new[]{b,a}).Contains("<script>"+script+"</script>"),
        "Stitch: CSP matches fixed local styles and view controls, never rewrite frames when switching");
      string single=StitchDocument.Render(new[]{a});
      Assert(single.Contains("<iframe ")&&!single.Contains("<nav")&&!single.Contains("<script>")&&
        StitchDocument.Render(null)==null&&StitchDocument.Render(Array.Empty<PageCandidate>())==null&&
        StitchDocument.Render(pages.Concat(new[]{a}).ToArray())==null&&StitchDocument.Render(new[]{a,null})==null&&
        new[]{null,"file:///C:/test","javascript:alert(1)","https://localhost/a","https://127.0.0.1/",
          "https://example.org/login",a.Url+"&%74oken=secret"}.All(url=>StitchDocument.Render(new[]{a,new PageCandidate("x",url)})==null),
        "Stitch: support a single page and reject invalid selections in full without dropping originals");
    }
  }
}
#endif
