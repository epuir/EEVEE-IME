using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    // Only a deliberate analysis request does a content search. Short typing
    // never walks the code and spreadsheet repositories in their entirety.
    sealed class Hit {
      internal Item File;
      internal int Score;
      internal string Family;
      internal bool Table,Documentation;
    }
    static readonly HashSet<string> stop=new HashSet<string>(("帮我 帮忙 对比 比对 一下 代码 配置 配表 活动 实现 版本 需求 区别 差异 说明 任务 功能 说明 "+
      "检查 分析 解释 问题 看看 查询 不同 需要 内容 具体 对应 是否 以及 当前 有没有 什么 文件 项目 这个 两个 这个 那个 主要 其中 根据 除了 资料").Split(' '));
    static string[] Keys(string value){
      var words=new List<string>();
      foreach(Match m in Regex.Matches(value??"", @"[0-9]{2,9}|[a-zA-Z][a-zA-Z0-9_]{2,}|[\u3400-\u9fff]{2,}")){
        string word=m.Value;
        if(word[0]<128){words.Add(word);continue;}
        for(int n=4;n>=2;n--)
          for(int i=0;i+n<=word.Length;i++){
            string part=word.Substring(i,n);
            if(!stop.Contains(part)&&!stop.Contains(part.Substring(0,2))&&!stop.Contains(part.Substring(n-2)))
              words.Add(part);
          }
      }
      return words.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(k=>char.IsDigit(k[0])?15:k.Length).Take(36).ToArray();
    }
    static int KeyScore(string text,string[] terms){
      int score=0;
      foreach(string word in terms){
        if(char.IsDigit(word[0])){
          for(int p=text.IndexOf(word,StringComparison.Ordinal);p>=0;p=text.IndexOf(word,p+1,StringComparison.Ordinal)){
            if((p==0||!char.IsDigit(text[p-1]))&&(p+word.Length==text.Length||!char.IsDigit(text[p+word.Length]))){
              score+=word.Length>=3?95:24;break;
            }
          }
        }else if(text.IndexOf(word,word[0]<128?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)>=0){
          score+=word.Length>=4?62:word.Length==3?30:6;
        }
      }
      return score;
    }
    static string Family(string file){
      string name=Path.GetFileNameWithoutExtension(file);
      var words=Regex.Matches(name,@"[A-Z]+(?=[A-Z][a-z]|\b)|[A-Z]?[a-z]+|[\u3400-\u9fff]+")
        .Cast<Match>().Select(m=>m.Value.ToLowerInvariant()).Take(2).ToList();
      return words.Count==2?string.Concat(words):name.ToLowerInvariant();
    }
    static bool IsTable(string ext)=>ext==".xlsx"||ext==".tsv"||ext==".csv";
    static bool Expected(Exception e)=>e is IOException||e is UnauthorizedAccessException||e is InvalidDataException||
      e is System.Xml.XmlException||e is ArgumentException||e is NotSupportedException||e is System.Security.SecurityException;
    static string Probe(Item file,string ext,CancellationToken token){
      if(ext==".docx")return ProjectDocuments.Read(file.Path,token);
      if(!ProjectDocuments.Local(file.Path,false))return "";
      using(var stream=new FileStream(file.Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan)){
        if(ext==".xlsx"){
          if(stream.Length>16*1024*1024)return "";
          // Only short-list workbooks here. Re-open the finalists via the
          // visible-cell reader, and never attach any raw archive XML.
          using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
            if(zip.Entries.Count>3000)return "";
            var text=new StringBuilder();
            foreach(string path in new[]{"xl/workbook.xml","xl/sharedStrings.xml","xl/worksheets/sheet1.xml"}){
              var entry=zip.GetEntry(path);if(entry==null||entry.Length>6000000)continue;
              token.ThrowIfCancellationRequested();
              var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=entry.Length+1};
              using(var part=entry.Open())
              using(var xml=XmlReader.Create(part,settings)){
                bool value=false,shared=false;
                int count=0;
                while(xml.Read()&&text.Length<240000&&count++<60000){
                  if((count&1023)==0)token.ThrowIfCancellationRequested();
                  if(xml.NodeType==XmlNodeType.Element){
                    if(xml.LocalName=="sheet")text.AppendLine(xml.GetAttribute("name"));
                    if(xml.LocalName=="c")shared=xml.GetAttribute("t")=="s";
                    value=xml.LocalName=="t"||xml.LocalName=="v"&&!shared;
                  }else if(value&&xml.NodeType==XmlNodeType.Text)text.AppendLine(xml.Value);
                }
              }
            }
            return text.ToString();
          }
        }
        if(stream.Length>8*1024*1024)return "";
        using(var reader=new StreamReader(stream,Encoding.UTF8,true,8192)){
          var buffer=new char[(int)Math.Min(128000L,stream.Length)];
          return new string(buffer,0,reader.ReadBlock(buffer,0,buffer.Length));
        }
      }
    }
    internal volatile string Report;
    string AnalyzeFiles(string query,string title,CancellationToken token){
      Report="正在检索已绑定的项目资料…";
      var question=Keys(query);var topic=Keys(title);
      var terms=question.Concat(topic).Distinct().Where(k=>k.Length>=3||char.IsDigit(k[0])).Take(25).ToArray();
      if(terms.Length==0)terms=question.Concat(topic).Distinct().Take(10).ToArray();
      else terms=terms.Concat(topic.Where(k=>k.Length==2).Take(2)).Distinct().ToArray();
      if(terms.Length==0&&!links.Any(l=>!l.Folder)){Report="未找到检索关键词，请补充文件名、功能名或编号";return "";}
      var catalog=Find(token,true);
      var hits=new Hit[catalog.Length];
      var watch=Stopwatch.StartNew();
      int partial=0;
      Parallel.For(0,catalog.Length,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=token},i=>{
        var file=catalog[i];var ext=Path.GetExtension(file.Path).ToLowerInvariant();
        string name=Path.GetFileName(file.Path);
        int score=KeyScore(file.Name,question)*2+KeyScore(file.Name,topic);
        bool named=query.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0;
        if(named)score+=3000;
        if(file.Explicit)score+=150;
        bool doc=ext==".md"||ext==".docx"||ext==".txt";
        bool scan=file.Explicit||score>0||IsTable(ext)||doc||ext==".json"||
          !new[]{".prefab",".fire",".scene",".css",".html",".xml"}.Contains(ext)&&!name.EndsWith(".d.ts",StringComparison.OrdinalIgnoreCase);
        if(scan&&terms.Length>0&&watch.ElapsedMilliseconds<22000){
          try{
            var text=Probe(file,ext,token);
            score+=KeyScore(text,terms);
          }catch(Exception e)when(Expected(e)){}
        }else if(scan&&terms.Length>0)Interlocked.Exchange(ref partial,1);
        hits[i]=new Hit{File=file,Score=score,Family=Family(name),Documentation=doc,Table=IsTable(ext)};
      });
      token.ThrowIfCancellationRequested();
      // Follow common identifiers across conventions (ClassName / class_name).
      var families=hits.Where(h=>h.Family.Length>=5&&!h.Documentation)
        .GroupBy(h=>h.Family).Where(g=>g.Any(h=>h.Score>=20))
        .Select(g=>new{Key=g.Key,Weight=Math.Min(130,g.Max(h=>h.Score)/2)+Math.Min(6,g.Count(h=>h.Score>=20))*8+
          (g.Any(h=>h.Table)&&g.Any(h=>!h.Table&&h.Score>=20)?130:0)})
        .OrderByDescending(h=>h.Weight).Take(10).ToDictionary(h=>h.Key,h=>h.Weight);
      foreach(var hit in hits){
        if(families.TryGetValue(hit.Family,out int weight))hit.Score+=weight;
        if(hit.Score>0&&!hit.Table&&!hit.Documentation)hit.Score+=25;
      }
      var groups=hits.Where(h=>h.Score>0).GroupBy(h=>h.File.Root).Select(g=>g
        .OrderByDescending(h=>h.Score).ThenByDescending(h=>h.File.Updated).Take(18).ToArray()).ToList();
      var picked=new List<Excerpt>();
      var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var max=Math.Max(12,links.Length);
      int each=Math.Max(820,Math.Min(3200,16000/Math.Max(1,Math.Min(max,groups.Sum(g=>g.Length)))));
      for(int pass=0;pass<max&&picked.Count<max;pass++){
        bool more=false;
        foreach(var group in groups){
          if(picked.Count==max)break;
          var items=group.Where(h=>!used.Contains(h.File.Path));
          if(pass==0)items=items.OrderByDescending(h=>h.File.Explicit||!h.Documentation);
          foreach(var h in items){
            token.ThrowIfCancellationRequested();used.Add(h.File.Path);
            try{
              var item=Pick(h.File,question,topic,query,"",null,true,token,each);
              if(item==null)continue;
              item.Rank=h.Score;
              picked.Add(item);more=true;break;
            }catch(Exception e)when(Expected(e)){}
          }
        }
        if(!more)break;
      }
      Report="上次分析选取了 "+picked.Count+" 个文件，覆盖 "+picked.Select(h=>h.Root).Distinct().Count()+" / "+links.Length+" 个来源"+(partial!=0?"，已达检索时限":"");
      if(picked.Count==0)return "";
      return new JavaScriptSerializer().Serialize(picked.Select(h=>new{来源=h.Source,文件=h.Name,节选=h.Text}).ToArray());
    }
  }
}
