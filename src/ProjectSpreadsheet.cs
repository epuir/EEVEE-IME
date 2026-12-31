using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

namespace EeveeIme {
  // One searchable record per visible cell. Nothing is extracted onto disk,
  // evaluated in Excel or resolved outside the workbook.
  internal static class ProjectSpreadsheet {
    internal static bool Supports(string path){
      var ext=Path.GetExtension(path);
      return string.Equals(ext,".xlsx",StringComparison.OrdinalIgnoreCase)||
        string.Equals(ext,".xlsm",StringComparison.OrdinalIgnoreCase);
    }
    const int MiB=1024*1024;
    static readonly Regex worksheet=new Regex(@"\Axl/worksheets/[A-Za-z0-9_.-]+\.xml\z",RegexOptions.CultureInvariant);
    static readonly Regex opaque=new Regex(@"[A-Za-z0-9_+/=-]{40,}",RegexOptions.CultureInvariant);
    static readonly Regex credentialLabel=new Regex(@"\A(?:密码|密钥|私钥|验证码|口令|助记词|password|passwd|api[ _-]?key|(?:access|private)[ _-]?key|(?:access[ _-]?)?token|secret|authorization|cookie)\s*[:：]?\z",
      RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    const string Credential="\0"; // Cannot occur in XML. Suppresses adjacent values, never rendered.
    static bool Yes(string s)=>s=="1"||s=="true"||s=="on";
    static bool Zero(string s)=>s!=null&&double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&n==0;
    static int Number(string s,int fallback=0)=>int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:fallback;

    sealed class Book {
      readonly ZipArchive zip;
      readonly CancellationToken token;
      readonly List<string> shared=new List<string>();
      readonly HashSet<int> invisibleStyles=new HashSet<int>();
      readonly char[] buffer=new char[4096];
      long budget=512L*MiB;
      internal Book(ZipArchive archive,CancellationToken ct){zip=archive;token=ct;}
      XmlReader Part(string name){
        token.ThrowIfCancellationRequested();
        var entry=zip.GetEntry(name);
        if(entry==null)return null;
        if(entry.Length==0||(budget-=entry.Length)<0)throw new InvalidDataException("工作簿 XML 为空或超出安全大小");
        return XmlReader.Create(entry.Open(),new XmlReaderSettings{CloseInput=true,DtdProcessing=DtdProcessing.Prohibit,
          XmlResolver=null,MaxCharactersInDocument=entry.Length+1,IgnoreComments=true,IgnoreProcessingInstructions=true});
      }
      IEnumerable<KeyValuePair<string,string>> Sheets(){
        var refs=new Dictionary<string,string>(StringComparer.Ordinal);
        using(var r=Part("xl/_rels/workbook.xml.rels")){
          if(r==null)yield break;
          while(r.Read()){
            token.ThrowIfCancellationRequested();
            if(r.NodeType!=XmlNodeType.Element||r.Depth!=1||r.LocalName!="Relationship")continue;
            string mode=r.GetAttribute("TargetMode"),id=r.GetAttribute("Id"),name=r.GetAttribute("Target")?.TrimStart('/');
            if(string.IsNullOrEmpty(id)||string.IsNullOrEmpty(name)||mode!=null&&mode!="Internal")continue;
            if(!name.StartsWith("xl/",StringComparison.Ordinal))name="xl/"+name;
            if(worksheet.IsMatch(name))refs[id]=name;
          }
        }
        using(var r=Part("xl/workbook.xml")){
          if(r==null)yield break;
          while(r.Read()){
            token.ThrowIfCancellationRequested();
            if(r.NodeType!=XmlNodeType.Element||r.Depth!=2||r.LocalName!="sheet")continue;
            string state=r.GetAttribute("state"),name=r.GetAttribute("name"),id=null;
            if(state!=null&&state!="visible"||string.IsNullOrWhiteSpace(name)||name.Length>31||ProjectDocuments.SensitivePageLine(name))continue;
            name=name.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
            while(r.MoveToNextAttribute())if(r.LocalName=="id"){id=r.Value;break;}
            r.MoveToElement();
            if(id!=null&&refs.TryGetValue(id,out string path))yield return new KeyValuePair<string,string>(name,path);
          }
        }
      }
      void Styles(){
        using(var r=Part("xl/styles.xml")){
          if(r==null)return;
          var hidden=new HashSet<int>();
          bool cells=false;
          int index=0;
          while(r.Read()){
            token.ThrowIfCancellationRequested();
            if(r.NodeType!=XmlNodeType.Element)continue;
            if(r.Depth==1)cells=r.LocalName=="cellXfs";
            if(r.Depth!=2)continue;
            if(r.LocalName=="numFmt"&&r.GetAttribute("formatCode")?.Trim()==";;;")hidden.Add(Number(r.GetAttribute("numFmtId"),-1));
            if(cells&&r.LocalName=="xf"){
              if(hidden.Contains(Number(r.GetAttribute("numFmtId"))))invisibleStyles.Add(index);
              index++;
            }
          }
        }
      }
      // Avoid materializing an entire malformed XML payload as one cell.
      string Value(XmlReader r){
        if(r.IsEmptyElement)return "";
        int depth=r.Depth;
        string text=null;
        StringBuilder combined=null;
        while(r.Read()&&r.Depth>depth){
          token.ThrowIfCancellationRequested();
          if(r.Depth!=depth+1||r.NodeType!=XmlNodeType.Text&&r.NodeType!=XmlNodeType.CDATA&&
             r.NodeType!=XmlNodeType.Whitespace&&r.NodeType!=XmlNodeType.SignificantWhitespace)continue;
          int count;
          while((count=r.ReadValueChunk(buffer,0,buffer.Length))>0){
            if(text==null)text=new string(buffer,0,count);
            else (combined??=new StringBuilder(text)).Append(buffer,0,count);
            if((combined?.Length??text.Length)>65536)throw new InvalidDataException("Excel 单元格文本超出安全大小");
          }
        }
        return combined?.ToString()??text??"";
      }
      // Read either a plain <t> or formatted <r><t> runs. Phonetic guides,
      // extension metadata, links and unused shared strings are not records.
      string Rich(XmlReader r){
        if(r.IsEmptyElement)return null;
        int depth=r.Depth;
        bool run=false;
        string text=null;
        StringBuilder combined=null;
        while(r.Read()&&r.Depth>depth){
          token.ThrowIfCancellationRequested();
          if(r.NodeType!=XmlNodeType.Element)continue;
          if(r.Depth==depth+1)run=r.LocalName=="r";
          if(r.LocalName!="t"||r.Depth!=depth+1&&!(run&&r.Depth==depth+2))continue;
          string piece=Value(r);
          if(text==null)text=piece;
          else (combined??=new StringBuilder(text)).Append(piece);
          if((combined?.Length??text.Length)>65536)throw new InvalidDataException("Excel 单元格文本超出安全大小");
        }
        return combined?.ToString()??text;
      }
      static string Clean(string s){
        if(string.IsNullOrWhiteSpace(s))return null;
        if(s.Length>65536)throw new InvalidDataException("Excel 单元格文本超出安全大小");
        if(s.Length<=10&&s[0]>='0'&&s[0]<='9'&&Number(s,-1)>=0)return s;
        if(s.IndexOf("_x",StringComparison.Ordinal)>=0)s=XmlConvert.DecodeName(s).Replace('\0',' ');
        if(s.Length<=40&&credentialLabel.IsMatch(s.Trim()))return Credential;
        // An opaque key in a long description must not erase all later words.
        if(s.Length>=40){
          s=opaque.Replace(s," ");
          if(string.IsNullOrWhiteSpace(s))return null;
        }
        // Keep long cells whole. Overlap the privacy scan so secrets split at
        // a window boundary are still detected, without the code-line cutoff.
        for(int start=0;start<s.Length;start+=15744){
          if(ProjectDocuments.SensitivePageLine(s.Substring(start,Math.Min(16000,s.Length-start))))return null;
        }
        return s.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
      }
      string Cell(XmlReader r){
        string type=r.GetAttribute("t"),value=null;
        int depth=r.Depth;
        while(r.Read()&&r.Depth>depth){
          token.ThrowIfCancellationRequested();
          if(r.NodeType!=XmlNodeType.Element||r.Depth!=depth+1)continue;
          if(type=="inlineStr"&&r.LocalName=="is")value=Rich(r);
          else if(r.LocalName=="v")value=Value(r); // cached result only, never <f>
        }
        if(type=="s"){
          int i=Number(value,-1);
          return i>=0&&i<shared.Count?shared[i]:null;
        }
        if(type=="b"&&(value=="0"||value=="1"))return value=="1"?"TRUE":"FALSE";
        return Clean(value);
      }
      static int Column(string address){
        if(address.Length<2||address.Length>10)return 0;
        int col=0,i=0,row=0;
        for(;i<address.Length&&address[i]>='A'&&address[i]<='Z';i++){
          col=col*26+address[i]-'A'+1;
          if(col>16384)return 0;
        }
        for(;i<address.Length;i++){
          if(address[i]<'0'||address[i]>'9')return 0;
          row=row*10+address[i]-'0';
          if(row>1048576)return 0;
        }
        return row>0?col:0;
      }
      static string Address(int col,int row){
        var result=row.ToString(CultureInfo.InvariantCulture);
        while(col>0){col--;result=(char)('A'+col%26)+result;col/=26;}
        return result;
      }
      IEnumerable<string> Worksheet(string name,string path){
        using(var r=Part(path)){
          if(r==null)yield break;
          var hidden=new bool[16385];
          var styles=new int[16385];
          int row=0,col=0,rowStyle=-1;
          bool columns=false,data=false,hiddenRow=false,zeroHeight=false,privateRow=false;
          while(r.Read()){
            token.ThrowIfCancellationRequested();
            if(r.NodeType!=XmlNodeType.Element)continue;
            if(r.Depth==1){
              if(r.LocalName=="sheetFormatPr")zeroHeight=Yes(r.GetAttribute("zeroHeight"));
              columns=r.LocalName=="cols";data=r.LocalName=="sheetData";continue;
            }
            if(columns&&r.Depth==2&&r.LocalName=="col"){
              bool hide=Yes(r.GetAttribute("hidden"))||Zero(r.GetAttribute("width"));
              int style=Number(r.GetAttribute("style")),end=Math.Min(16384,Number(r.GetAttribute("max")));
              for(int first=Math.Max(1,Number(r.GetAttribute("min")));first<=end;first++){
                hidden[first]|=hide;
                styles[first]=style;
              }
              continue;
            }
            if(!data)continue;
            if(r.Depth==2){
              string flag=r.GetAttribute("hidden"),height=r.GetAttribute("ht");
              hiddenRow=r.LocalName!="row"||Yes(flag)||Zero(height)||zeroHeight&&flag==null&&height==null;
              privateRow=false;
              rowStyle=Number(r.GetAttribute("s"),-1);
              row=Number(r.GetAttribute("r"),row+1);col=0;
            }
            if(hiddenRow||r.Depth!=3||r.LocalName!="c")continue;
            string address=r.GetAttribute("r");
            col=address==null?col+1:Column(address);
            if(r.IsEmptyElement||col<1||col>16384||hidden[col])continue;
            if(invisibleStyles.Contains(Number(r.GetAttribute("s"),rowStyle<0?styles[col]:rowStyle)))continue;
            string value=Cell(r);
            // Continue scanning for additional credential columns in the same header.
            if(value==Credential){hidden[col]=true;privateRow=true;continue;}
            if(!privateRow&&value!=null)yield return name+"!"+(address??Address(col,row))+"\t"+value;
          }
        }
      }
      internal IEnumerable<string> Records(){
        Styles();
        using(var r=Part("xl/sharedStrings.xml")){
          if(r!=null)while(r.Read()){
            token.ThrowIfCancellationRequested();
            if(r.NodeType==XmlNodeType.Element&&r.Depth==1&&r.LocalName=="si")shared.Add(Clean(Rich(r)));
          }
        }
        long remaining=256L*MiB;
        foreach(var sheet in Sheets())
          foreach(var line in Worksheet(sheet.Key,sheet.Value)){
            if((remaining-=line.Length+1)<0)throw new InvalidDataException("工作簿文本超出安全大小");
            yield return line;
          }
      }
    }
    internal static IEnumerable<string> Lines(string path,CancellationToken token){
      token.ThrowIfCancellationRequested();
      if(!Supports(path)||!ProjectDocuments.Local(path,false))yield break;
      using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
        if(file.Length>128L*MiB)throw new InvalidDataException("工作簿超出安全大小");
        using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
          if(zip.Entries.Count>32768)throw new InvalidDataException("工作簿部件过多");
          foreach(var line in new Book(zip,token).Records())yield return line;
        }
      }
    }
  }
}
