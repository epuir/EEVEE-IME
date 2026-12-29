using System;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  // Print a static document. Neither a saved script nor a remote frame is
  // needed by the renderer. All of the external links remain clickable.
  internal static class WebsitePrintLayout {
    static string Escape(string text)=>WebUtility.HtmlEncode(text);
    static InvalidOperationException Invalid()=>new InvalidOperationException("无法识别网页内容，请重新打开原网页后再试。");

    static string Page(string title,string kind,string info,string body){
      using(var sha=SHA256.Create()){
        string hash=Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(Style.Replace("\r",""))));
        return "<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>"+
          $"<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; base-uri 'none'; form-action 'none'; style-src 'sha256-{hash}'\">"+
          "<meta name='referrer' content='no-referrer'><meta http-equiv='x-dns-prefetch-control' content='off'>"+
          $"<title>{Escape(title)}</title><style>{Style}</style></head><body>"+
          $"<header><span>{Escape(info)}</span><b>EEVEE</b>{Escape(kind)}</header>"+
          $"<main><h1>{Escape(title)}</h1>{body}</main></body></html>";
      }
    }

    // Only for the exact report bytes validated by WebArchive. The report
    // template owns the tags and has already escaped every dynamic field.
    internal static string Report(string verifiedHtml,string title){
      if(string.IsNullOrEmpty(verifiedHtml))throw Invalid();
      string Part(string start,string end){
        int a=verifiedHtml.IndexOf(start,StringComparison.Ordinal);
        if(a<0)throw Invalid();
        a+=start.Length;
        int b=verifiedHtml.IndexOf(end,a,StringComparison.Ordinal);
        if(b<0)throw Invalid();
        return verifiedHtml.Substring(a,b-a);
      }
      string date=Part("<time>","</time>");
      string scope=Part("<a href='#sources'>"," ↓</a>");
      string original=WebUtility.HtmlDecode(Part("<article><div class='lead'><h1>","</h1>"));
      string body=Part("</h1>","<a href='#top'>");
      if(string.IsNullOrWhiteSpace(title))title=original;
      if(body.Contains("<section class='data'>")){
        int start=body.IndexOf("<section class='data'>",StringComparison.Ordinal);
        int end=body.IndexOf("</section>",start,StringComparison.Ordinal);
        if(end<0)throw Invalid();
        body=body.Substring(0,start)+"<section class='data'><h2>数据对照</h2><table>"+
          Part("<table>","</table>")+"</table>"+body.Substring(end);
      }
      var heading=title==original?"":"<p class='original'>原题 · "+Escape(original)+"</p>";
      return Page(title,"AI 生成网页",date+"   ·   "+scope,
        "<article><div class='lead'>"+heading+body+"</footer>");
    }

    // A null excerpts array means the user chose the offline link edition.
    // A null individual excerpt means its source was unavailable.
    internal static string Collection(string title,PageCandidate[] sources,string[] excerpts){
      if(sources==null||sources.Length<1||sources.Length>5||excerpts!=null&&excerpts.Length!=sources.Length)throw Invalid();
      var body=new StringBuilder();
      string info=sources.Length+" 个网站";
      if(excerpts!=null)info+="   ·   已摘录 "+excerpts.Count(s=>!string.IsNullOrWhiteSpace(s))+" 篇";
      for(int i=0;i<sources.Length;i++){
        var source=sources[i];
        if(source==null||!PageCandidate.Allowed(source.Url))throw Invalid();
        string label=string.IsNullOrWhiteSpace(source.Label)?new Uri(source.Url).IdnHost:source.Label;
        string url=Escape(source.Url);
        body.Append("<section class='site'><div class='address'>");
        body.Append($"<h2><b>{i+1:00}</b>{Escape(label)}</h2>");
        body.Append($"<a href='{url}' rel='noopener noreferrer'>{url}</a></div>");
        if(excerpts!=null){
          string text=excerpts[i]?.Trim();
          body.Append(string.IsNullOrWhiteSpace(text)?
            "<p class='missing'>未能读取正文，请打开上方网址查看原文。</p>":
            "<p class='excerpt'>"+Escape(text)+"</p>");
        }
        body.Append("</section>");
      }
      return Page(string.IsNullOrWhiteSpace(title)?"拼接网页":title,excerpts==null?"网址清单":"网页摘录",info,body.ToString());
    }

    const string Style=@"
@page {size:A4 portrait;margin:16mm 16mm 18mm;
  @bottom-right {content:counter(page) ' / ' counter(pages);font:9pt Arial;color:#52677e}
}
* {box-sizing:border-box}
body {margin:0;font:10.5pt/1.7 'Microsoft YaHei UI','Microsoft YaHei',sans-serif;color:#1d3348;
  overflow-wrap:anywhere;print-color-adjust:exact;-webkit-print-color-adjust:exact}
header {color:#536b80;padding-bottom:3mm;border-bottom:1pt solid #196761;font-size:9pt;break-after:avoid}
header b {letter-spacing:1.2pt;color:#11645e;margin-right:4mm}
header span {float:right;font-variant-numeric:tabular-nums}
h1,h2,h3 {color:#132d43;line-height:1.4;break-after:avoid;break-inside:avoid}
h1 {font-size:20pt;margin:6mm 0 4mm}
h2 {font-size:13pt;margin:6mm 0 2mm}
h3 {font-size:11pt;margin:4mm 0 1mm}
p {margin:0 0 2.5mm;orphans:3;widows:3}
.original,footer p {font-size:9pt;color:#52677e}
a {color:#086b68;text-decoration:none}
.ref {display:inline-block;min-width:1.5em;text-align:center;font-size:8pt;font-weight:bold;background:#e0f1ef;border-radius:2pt;margin:0 1pt;padding:0 2pt}
table {width:100%;border-collapse:collapse;table-layout:fixed;font-size:9pt;line-height:1.45;font-variant-numeric:tabular-nums}
thead {display:table-header-group;break-inside:avoid}
tr,li {break-inside:avoid}
th,td {padding:2.2mm 1.6mm;border-bottom:.6pt solid #d8e2eb;text-align:left;vertical-align:top}
th {background:#e0efee;color:#115854}
tbody tr:nth-child(even) {background:#f4f7fa}
th:last-child,td:last-child {width:17mm;text-align:center}
aside {font-size:9.5pt;color:#52677e}
ul,ol {padding-left:6mm;margin:0}
footer {font-size:9.5pt}
footer li {padding:2mm 0;border-bottom:.5pt solid #d8e2eb}
footer strong {color:#1d3348}
footer span {margin-left:3mm;font-size:9pt;color:#52677e}
footer small,.address a {display:block;font:9pt/1.5 'Segoe UI','Microsoft YaHei',sans-serif;margin-top:1mm}
.missing {color:#87531b;font-size:9.5pt}
.site {margin:4mm 0}
.address {padding-top:4mm;border-top:.6pt solid #d8e2eb;break-inside:avoid}
.address:not(:last-child) {break-after:avoid}
.address h2 {margin:0;font-size:12pt}
.address b {margin-right:3mm;font:700 10pt 'Segoe UI',sans-serif;color:#11645e}
.site p {margin-top:3mm}
.excerpt {white-space:pre-wrap}
";
  }
}
