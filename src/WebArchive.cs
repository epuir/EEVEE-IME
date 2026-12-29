using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace EeveeIme {
  // Recover older, unindexed pages without loading a browser or contacting sources.
  // Only accept data which reproduces the entire document with a known renderer.
  internal sealed class WebArchive {
    internal readonly string Name,FileName,Title,Hash,Html;
    internal readonly bool Stitched;
    internal readonly PageCandidate[] Sources;
    internal readonly DateTime CreatedUtc;

    WebArchive(string path,string title,bool stitched,PageCandidate[] sources,DateTime created,byte[] bytes,string html){
      Name=Path.GetFileName(path);FileName=path;Title=title;
      Html=html;
      Stitched=stitched;Sources=sources;CreatedUtc=created;
      using(var sha=SHA256.Create())Hash=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }

    internal static bool ValidName(string name)=>name!=null&&name.Length>5&&name.Length<=255&&
      name.EndsWith(".html",StringComparison.OrdinalIgnoreCase)&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&
      !Regex.IsMatch(name,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]|^(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *\.",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    internal static bool LocalFolder(string folder){
      if(string.IsNullOrWhiteSpace(folder))return false;
      try{return LocalDirectory(Path.Combine(folder,"WebPages"));}
      catch(Exception e)when(Invalid(e)){return false;}
    }
    internal static bool LocalDirectory(string directory,bool allowMissing=false){
      // Reject UNC and device paths before even asking Windows to normalize them.
      if(string.IsNullOrWhiteSpace(directory)||Regex.IsMatch(directory,@"^[\\/]{2}"))return false;
      try{
        var dir=new DirectoryInfo(Path.GetFullPath(directory));
        if(dir.Root.FullName.Length!=3||new DriveInfo(dir.Root.FullName).DriveType==DriveType.Network)return false;
        var parents=new Stack<DirectoryInfo>();
        for(;dir!=null;dir=dir.Parent)parents.Push(dir);
        // Walk from the volume down so no child below a junction is queried.
        foreach(var parent in parents){
          FileAttributes attrs;
          try{attrs=File.GetAttributes(parent.FullName);}
          catch(FileNotFoundException){return allowMissing&&parent.Parent!=null;}
          catch(DirectoryNotFoundException){return allowMissing&&parent.Parent!=null;}
          if((attrs&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)return false;
        }
        return true;
      }catch(Exception e)when(Invalid(e)){return false;}
    }
    static bool Invalid(Exception e)=>e is IOException||e is UnauthorizedAccessException||e is System.Security.SecurityException||
      e is ArgumentException||e is NotSupportedException||e is RegexMatchTimeoutException||e is FormatException||
      e is InvalidOperationException||e is OverflowException;

    internal static WebArchive Read(string folder,string name){
      if(!ValidName(name)||!LocalFolder(folder))return null;
      try{
        string path=Path.Combine(Path.GetFullPath(folder),"WebPages",name);
        if((File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)return null;
        byte[] bytes;
        DateTime created;
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
          long length=input.Length;
          if(length<=0||length>2097152)return null;
          created=File.GetCreationTimeUtc(path);
          using(var reader=new BinaryReader(input))bytes=reader.ReadBytes((int)length);
          if(bytes.Length!=length)return null;
        }
        string html=new UTF8Encoding(false,true).GetString(bytes).Replace("\r\n","\n");
        if(!html.StartsWith("<!doctype html><html lang='zh-CN'><head>",StringComparison.Ordinal)||
            !html.EndsWith("</body></html>",StringComparison.Ordinal))return null;
        bool stitched=html.Contains("<main data-count='");
        string title,expected;
        PageCandidate[] sources;
        if(stitched){
          sources=Find(html,"<strong title='[^'<>]*'>([^<>]*)</strong>(?:<small title='[^'<>]*'>[^<>]*</small>)?"+
            "<a href='([^'<>]{1,9000})' target='_blank' rel='noopener noreferrer'",6)
            .Select(m=>new PageCandidate(Text(m,1),Text(m,2))).ToArray();
          expected=StitchDocument.Render(sources);
          title=string.Join("、",sources.Take(2).Select(p=>p.Label))+(sources.Length>2?$" 等 {sources.Length} 个网站":"");
        }else{
          expected=Research(html,out title,out sources);
        }
        return expected?.Replace("\r\n","\n")==html?new WebArchive(path,title,stitched,sources,created,bytes,html):null;
      }catch(Exception e)when(Invalid(e)){return null;}
    }

    static IEnumerable<Match> Find(string html,string pattern,int limit)=>
      Regex.Matches(html,pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250)).Cast<Match>().Take(limit);
    static string Text(Match m,int i)=>WebUtility.HtmlDecode(m.Groups[i].Value);

    // Undo just the data fields. The final exact comparison checks structure, CSP,
    // styles, links, escaping, citation numbers, and any inline script together.
    static string Research(string html,out string title,out PageCandidate[] sources){
      title=null;sources=null;
      var head=Find(html,@"<time>([0-9-]{10})</time></span><a [^<>]*>[^<>]+</a></header><article><div class='lead'><h1>([^<>]+)</h1>",1).FirstOrDefault();
      if(head==null||!DateTime.TryParseExact(Text(head,1),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return null;
      int lead=head.Index+head.Length,end=html.IndexOf("</div>",lead,StringComparison.Ordinal);
      if(end<0)return null;
      title=Text(head,2);
      bool merged=html.Contains("<h2>原文对照</h2>");
      var pages=new List<PageCandidate>();
      var available=new HashSet<string>(StringComparer.Ordinal);
      var summaries=new HashSet<string>(StringComparer.Ordinal);
      const string link="<a href='([^'<>]{1,9000})' rel='noopener noreferrer' target='_blank'><strong>([^<>]+)</strong>"+
        "((?:<span(?: class='(?:used|missing)')?>[^<>]+</span>)?)<small>";
      foreach(var m in Find(html,link,389)){
        string url=Text(m,1),badge=m.Groups[3].Value;
        if(!PageCandidate.Allowed(url))return null;
        pages.Add(new PageCandidate(Text(m,2),url));
        if(!badge.Contains("class='missing'"))available.Add(url);
        if(badge.Contains("已有检索摘要"))summaries.Add(url);
      }
      if(pages.Count==0||pages.Count>388)return null;
      sources=pages.ToArray();
      const string refs=@"(?:<a class='ref' href='#s(?<n>[1-9][0-9]{0,2})' aria-label='来源 [0-9]+'>[0-9]+</a>){1,4}";
      string[] Urls(Match m)=>m.Groups["n"].Captures.Cast<Capture>()
        .Select(c=>pages.ElementAtOrDefault(int.Parse(c.Value,CultureInfo.InvariantCulture)-1)?.Url).ToArray();
      var columns=Find(html,"<th scope='col'>([^<>]+)</th>",9).Select(m=>Text(m,1)).ToArray();
      var gaps=Find(html,"<li>([^<>]+)</li>",10).Select(m=>Text(m,1)).ToArray();
      var data=new{
        title,
        summary=Find(html.Substring(lead,end-lead),"<p>([^<>]+) "+refs+"</p>",5).Select(m=>new{text=Text(m,1),urls=Urls(m)}).ToArray(),
        columns=columns.Take(columns.Length-1).ToArray(),
        rows=Find(html,"<tr>(?:<td>(?<cell>[^<>]+)</td>){2,8}<td>"+refs+"</td></tr>",80)
          .Select(m=>new{cells=m.Groups["cell"].Captures.Cast<Capture>().Select(c=>WebUtility.HtmlDecode(c.Value)).ToArray(),urls=Urls(m)}).ToArray(),
        sections=Find(html,"<section class='detail'><h2>([^<>]+)</h2><p>([^<>]+) "+refs+"</p></section>",12)
          .Select(m=>new{heading=Text(m,1),text=Text(m,2),urls=Urls(m)}).ToArray(),
        gaps=gaps.Take(8).ToArray()
      };
      string json=new JavaScriptSerializer().Serialize(data);
      string expected=ResearchDocument.Parse(json,available.Contains,date,merged?sources:null,summaries)?.Html;
      if(expected==null)return null;
      // Extra notices can follow eight user-provided gap entries.
      if(gaps.Length>8){
        string extra=string.Concat(gaps.Skip(8).Select(g=>"<li>"+WebUtility.HtmlEncode(g)+"</li>"));
        if(gaps.Skip(8).Any(g=>g!="已略去来源无法核对或内容不完整的条目。"&&g!="因篇幅限制，部分条目未列出。"))return null;
        expected=expected.Replace("</ul></aside>",extra+"</ul></aside>");
      }
      // Before excerpt retrieval, the merged report used a different mobile
      // footer and did not distinguish excerpts from search summaries.
      const string oldStyle="sha256-GMAFz8vKeiUfgmQ8g7Rkr6610URcYIitgMOknNjXhT4=";
      if(merged&&html.Contains("style-src '"+oldStyle+"'"))
        expected=expected.Replace("sha256-W3uGDUhW/e7/b2e4HTqjbQT7fen3enOkgCXr8rVX+ks=",oldStyle)
          .Replace("footer li a{grid-template-columns:minmax(0,1fr);row-gap:4px}footer span{justify-self:start}","footer small{grid-column:1/-1}")
          .Replace("下方标明每篇文章取得的资料和引用情况。点击文章名称查看原文。</p>","引用依据本轮检索结果，可能仅有摘要。点击文章名称查看原文。</p>")
          .Replace("<span class='used'>正文摘录 · 引用 ","<span class='used'>引用 ")
          .Replace("<span>正文摘录 · 未引用</span>","<span>未采用</span>")
          .Replace("<span class='missing'>未获得可用资料</span>","<span class='missing'>未核实</span>");
      return expected;
    }
  }
}
