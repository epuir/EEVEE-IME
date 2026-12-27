using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace EeveeIme {
  // Read only visible text. No Office automation, formulas, hyperlinks, macros,
  // external relationships or extraction of archive members to the filesystem.
  internal static class ProjectDocuments {
    internal const string Extensions=".ts .tsx .js .jsx .cs .cpp .c .h .hpp .lua .py .java .kt .go .rs .vue .css .html .xml .json .jsonc .yaml .yml .proto .sql .shader .prefab .scene .fire .md .txt .csv .tsv .docx .xlsx";
    static readonly HashSet<string> formats=new HashSet<string>(Extensions.Split(' '),StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> ignored=new HashSet<string>(
      "node_modules Library temp tmp-cache cache logs dist target build builds bin obj vendor packages coverage generated __pycache__ AppData Windows ProgramData".Split(' '),
      StringComparer.OrdinalIgnoreCase);
    static readonly Regex privateName=new Regex(@"secret|credential|password|passwd|private[-_]?key|api[-_]?key|auth[-_.]|token|vault|service[-_]?account|密钥|密码|隐私|证书|锁定文件|\.min\.|(?:package|pnpm|yarn)[.-]lock|^~",RegexOptions.IgnoreCase);
    static readonly Regex sensitive=new Regex(@"密钥|密码|验证码|口令|身份证|银行卡|(?i:authorization|bearer\s|api[ _-]?key|password|passwd|access[ _-]?key|private[ _-]?key|client[ _-]?secret|secret|token|cookie|connectionstring|sk-[a-z0-9_-]{8,}|[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,})|[A-Za-z0-9_+/=-]{40,}|(?<!\d)1[3-9]\d{9}(?!\d)|[A-Za-z]:[\\/]|\\\\[^\\]+\\",RegexOptions.CultureInvariant);
    internal static bool Sensitive(string line){
      // Ignore minified and binary-like lines before looking for credentials.
      return line.Length>8192||sensitive.IsMatch(line);
    }
    // A reviewed page may be one long paragraph. Apply the same redactions
    // before paging, without the minified-code heuristic used for files.
    internal static bool SensitivePageLine(string line)=>line.Length>TaskMaterial.MaxSnapshot||
      sensitive.IsMatch(line)||DialogueBook.IsSensitive(line);
    internal static bool Skip(string name)=>name.StartsWith(".")||ignored.Contains(name)||privateName.IsMatch(name);
    internal static bool Supported(string path)=>formats.Contains(Path.GetExtension(path))&&!Skip(Path.GetFileName(path));
    internal static bool Local(string path,bool folder)=>LocalEntry(path,folder)&&(folder||Supported(path));
    // Names from the separate asset catalog can be verified without making
    // binary files eligible for binding, text search or document reads.
    internal static bool LocalEntry(string path,bool folder){
      try{
        if(string.IsNullOrEmpty(path)||path.Length>255||!Regex.IsMatch(path,@"^[A-Za-z]:\\")||path.IndexOf(':',2)>=0||
           !string.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))return false;
        string root=Path.GetPathRoot(path);
        if(root==path||new DriveInfo(root).DriveType!=DriveType.Fixed)return false;
        if(folder&&string.Equals(path,Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),StringComparison.OrdinalIgnoreCase))return false;
        for(string p=path;p!=null&&p.Length>root.Length;p=Path.GetDirectoryName(p)){
          var attrs=File.GetAttributes(p);
          if((attrs&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Hidden|FileAttributes.System))!=0||
             Skip(Path.GetFileName(p))||p==path&&attrs.HasFlag(FileAttributes.Directory)!=folder)return false;
        }
        return true;
      }catch{return false;}
    }
    static XmlDocument Xml(ZipArchive archive,string name,ref long remaining){
      var entry=archive.GetEntry(name);
      if(entry==null||entry.Length<1||entry.Length>remaining||entry.Length>6*1024*1024)return null;
      remaining-=entry.Length;
      var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,
        MaxCharactersInDocument=entry.Length+1,IgnoreComments=true};
      using(var stream=entry.Open())
      using(var reader=XmlReader.Create(stream,settings)){
        var doc=new XmlDocument{XmlResolver=null};doc.Load(reader);return doc;
      }
    }
    static string Text(XmlNode node)=>string.Concat(node.SelectNodes(".//*[local-name()='t']").Cast<XmlNode>().Select(n=>n.InnerText));
    static string Office(Stream file,bool word,CancellationToken ct){
      long budget=12*1024*1024;
      var output=new StringBuilder();
      using(var zip=new ZipArchive(file,ZipArchiveMode.Read,true)){
        if(zip.Entries.Count>3000)return "";
        if(word){
          var doc=Xml(zip,"word/document.xml",ref budget);
          if(doc==null)return "";
          foreach(XmlNode p in doc.SelectNodes("//*[local-name()='p']")){
            ct.ThrowIfCancellationRequested();
            if(p.SelectSingleNode(".//*[local-name()='vanish']")==null)output.AppendLine(Text(p));
            if(output.Length>=128000)break;
          }
        }else{
          var shared=Xml(zip,"xl/sharedStrings.xml",ref budget);
          var table=shared==null?Array.Empty<string>():shared.SelectNodes("//*[local-name()='si']").Cast<XmlNode>().Select(Text).ToArray();
          var book=Xml(zip,"xl/workbook.xml",ref budget);
          var rels=Xml(zip,"xl/_rels/workbook.xml.rels",ref budget);
          if(book==null||rels==null)return "";
          foreach(XmlElement sheet in book.SelectNodes("//*[local-name()='sheet']").Cast<XmlElement>().Take(24)){
            ct.ThrowIfCancellationRequested();
            if(sheet.HasAttribute("state")&&sheet.GetAttribute("state")!="visible")continue;
            string id=sheet.Attributes.Cast<XmlAttribute>().FirstOrDefault(a=>a.LocalName=="id")?.Value;
            var rel=rels.DocumentElement.ChildNodes.OfType<XmlElement>().FirstOrDefault(r=>r.GetAttribute("Id")==id);
            if(rel==null||rel.GetAttribute("TargetMode")=="External")continue;
            var name=rel.GetAttribute("Target").TrimStart('/');
            if(!name.StartsWith("xl/"))name="xl/"+name;
            if(!Regex.IsMatch(name,@"^xl/worksheets/[A-Za-z0-9_-]+\.xml$"))continue;
            var doc=Xml(zip,name,ref budget);if(doc==null)continue;
            output.AppendLine("工作表 "+sheet.GetAttribute("name"));
            var hidden=new HashSet<int>();
            foreach(XmlElement col in doc.SelectNodes("//*[local-name()='col' and (@hidden='1' or @hidden='true')]")){
              if(int.TryParse(col.GetAttribute("min"),out int low)&&int.TryParse(col.GetAttribute("max"),out int high))
                for(int i=Math.Max(1,low);i<=Math.Min(16384,high);i++)hidden.Add(i);
            }
            foreach(XmlElement row in doc.SelectNodes("//*[local-name()='sheetData']/*[local-name()='row']")){
              ct.ThrowIfCancellationRequested();
              if(row.GetAttribute("hidden")=="1"||row.GetAttribute("hidden")=="true")continue;
              var cells=new List<string>();
              foreach(XmlElement cell in row.ChildNodes.OfType<XmlElement>().Where(n=>n.LocalName=="c").Take(100)){
                var address=cell.GetAttribute("r");
                int column=0;
                foreach(char c in address.TakeWhile(c=>c>='A'&&c<='Z').Take(3))column=26*column+c-'A'+1;
                if(hidden.Contains(column))continue;
                var type=cell.GetAttribute("t");
                var value=type=="inlineStr"?Text(cell):cell.SelectSingleNode("./*[local-name()='v']")?.InnerText;
                if(type=="s"&&int.TryParse(value,out int ix))value=ix>=0&&ix<table.Length?table[ix]:null;
                if(!string.IsNullOrWhiteSpace(value))cells.Add(address+" "+value.Substring(0,Math.Min(value.Length,450)));
              }
              if(cells.Count>0)output.AppendLine(string.Join(" | ",cells));
              if(output.Length>=128000)break;
            }
            if(output.Length>=128000)break;
          }
        }
      }
      return output.ToString();
    }
    internal static string Read(string path,CancellationToken ct){
      if(!Local(path,false))return "";
      ct.ThrowIfCancellationRequested();
      var ext=Path.GetExtension(path).ToLowerInvariant();
      using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
        if(ext==".xlsx"||ext==".docx")return file.Length>16*1024*1024?"":Office(file,ext==".docx",ct);
        if(file.Length>8*1024*1024)return "";
        string content;
        using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true,4096,true)){
          var chars=new char[128000];
          try{content=new string(chars,0,reader.ReadBlock(chars,0,chars.Length));}
          catch(DecoderFallbackException){
            if(ext!=".csv"&&ext!=".txt"&&ext!=".tsv")return "";
            file.Position=0;
            using(var legacy=new StreamReader(file,Encoding.GetEncoding(54936),true,4096,true))
              content=new string(chars,0,legacy.ReadBlock(chars,0,chars.Length));
          }
        }
        return content.Contains("\0")||content.IndexOf("PRIVATE KEY-----",StringComparison.OrdinalIgnoreCase)>=0?"":content;
      }
    }
  }
}
