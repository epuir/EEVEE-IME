using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Only the captured selection determines placement. A response describes
  // cell contents, never an application, workbook, destination or operation.
  internal sealed class SheetGrid {
    internal readonly object[,] Data;
    internal readonly string Tsv;
    internal readonly int Formulas;
    internal readonly string[,] ArtColors;
    internal bool IsArt=>ArtColors!=null;
    internal const int MaxFormula=8192;
    internal int Rows=>Data.GetLength(0);
    internal int Columns=>Data.GetLength(1);
    const int LastRow=1048576,LastColumn=16384;
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static readonly Regex field=new Regex(@"\A *\[\[EEVEE_FIELD[:：][\p{L}\p{Nd}]{2,12}\]\] *(?:\n)?",RegexOptions.CultureInvariant);
    static readonly Regex invalid=new Regex(@"[\p{Cc}-[\n\t]]|[\p{Cf}\p{Zl}\p{Zp}]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]");
    static readonly Regex number=new Regex(@"\A[+-]?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]{1,3})?\z");
    static InvalidOperationException SizeError()=>new InvalidOperationException("单次最多 500 行、64 列、8000 个单元格，请缩小范围");
    static InvalidOperationException FormatError()=>new InvalidOperationException("表格格式不完整，请只返回列数一致的表格，列之间用制表符分隔");
    static void Bounds(int row,int column,int rows,int columns){
      if(rows<1||rows>500||columns<1||columns>64||rows*columns>8000)throw SizeError();
      if(row<1||column<1||row>LastRow-rows+1||column>LastColumn-columns+1)
        throw new InvalidOperationException("表格超出工作表边界，请更换起始单元格");
    }

    // Wrappers may surround a whole grid. Never trim tabs, split on spaces
    // or discard empty columns to make a ragged response fit.
    static string[][] Read(string raw){
      if(string.IsNullOrWhiteSpace(raw)||raw.Length>200000)throw FormatError();
      string text=raw.Replace("\r\n","\n").Replace('\r','\n').TrimStart('\uFEFF').Trim('\n');
      if(invalid.IsMatch(text))throw FormatError();
      bool wrapped=false,tagged=false;
      for(int pass=0;pass<2;pass++){
        var prefix=field.Match(text);
        if(!tagged&&prefix.Success){tagged=true;text=text.Substring(prefix.Length);continue;}
        int line=text.IndexOf('\n');
        if(wrapped||line<0||line>40)break;
        string heading=text.Substring(0,line).Trim();
        if(!Regex.IsMatch(heading,@"\A(?:\x60{3}|~~~) *(?:tsv|text|plaintext|markdown|md|excel)?\z",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase))break;
        string end="\n"+heading.Substring(0,3);
        text=text.TrimEnd(' ');
        if(!text.EndsWith(end,StringComparison.Ordinal)||text.Length<=line+1+end.Length)throw FormatError();
        wrapped=true;text=text.Substring(line+1,text.Length-line-1-end.Length);
      }
      if(string.IsNullOrWhiteSpace(text)||text.IndexOf("[[EEVEE_",StringComparison.OrdinalIgnoreCase)>=0||
         text.Contains("\x60\x60\x60")||text.Contains("~~~"))throw FormatError();
      var lines=text.Split('\n');
      if(lines.Length>501)throw SizeError();
      bool markdown=lines.Length>1&&!text.Contains("\t")&&lines[0].Contains("|")&&lines[1].Contains("|")&&
        MarkdownRow(lines[1]).All(s=>Regex.IsMatch(s,@"\A:?-+:?\z"));
      var rows=new List<string[]>();
      for(int i=0;i<lines.Length;i++){
        if(markdown&&i==1)continue;
        var cells=markdown?MarkdownRow(lines[i]):lines[i].Split('\t');
        if(cells.Length>64)throw SizeError();
        if(rows.Count>0&&cells.Length!=rows[0].Length)throw FormatError();
        rows.Add(cells);
      }
      return rows.ToArray();
    }
    static string[] MarkdownRow(string value){
      string line=value.Trim();
      if(line.StartsWith("|",StringComparison.Ordinal))line=line.Substring(1);
      if(line.EndsWith("|",StringComparison.Ordinal))line=line.Substring(0,line.Length-1);
      return line.Split('|').Select(part=>part.Trim()).ToArray();
    }
    // An unbound table may have been composed for an anchor too close to the
    // sheet edge. Validate the contents now and enforce placement on binding.
    internal static SheetGrid ParsePreview(string raw)=>Parse(raw,1,1,1,1,false,false);
    // Only palette glyphs enter cells. The preview color is presentation
    // metadata and must not appear in the clipboard or worksheet values.
    internal static SheetGrid FromArt(string[,] glyphs,string[,] colors){
      if(glyphs==null||colors==null||glyphs.GetLength(0)!=colors.GetLength(0)||
         glyphs.GetLength(1)!=colors.GetLength(1))throw FormatError();
      int rows=glyphs.GetLength(0),cols=glyphs.GetLength(1);
      Bounds(1,1,rows,cols);
      return new SheetGrid(rows,cols,(r,c)=>{
        if(!SheetArt.IsGlyph(glyphs[r,c])||!Regex.IsMatch(colors[r,c]??"",@"\A#[0-9a-fA-F]{6}\z"))
          throw FormatError();
        return glyphs[r,c];
      },(string[,])colors.Clone());
    }
    internal static SheetGrid Parse(string raw,int row,int column,int rows,int columns,bool fill,bool edit){
      Bounds(row,column,rows,columns);
      var input=Read(raw);
      int h=input.Length,w=input[0].Length;
      if(fill&&rows*columns>1){
        // One formula, a row template, a column template, or an exact grid.
        if(h==1)h=rows;
        if(w==1)w=columns;
      }
      Bounds(row,column,h,w);
      if((edit||fill&&rows*columns>1)&&(rows!=h||columns!=w))
        throw new InvalidOperationException("返回内容与选区大小不符，请按 "+rows+" 行 "+columns+" 列生成");
      if(rows*columns>1&&(h>rows||w>columns))
        throw new InvalidOperationException("表格会超出选区，请选中更大范围或仅选起始单元格");
      return new SheetGrid(h,w,(r,c)=>{
        int sourceRow=input.Length==1?0:r,sourceCol=input[0].Length==1?0:c;
        string token=input[sourceRow][sourceCol];
        if(token.StartsWith("=",StringComparison.Ordinal))return new Formula(token,r-sourceRow,c-sourceCol).Translate();
        if(token.Length>32767)throw new InvalidOperationException("单元格内容超过 32767 个字符");
        if(fill)throw new InvalidOperationException("填充公式时请只返回以等号开头的公式");
        if(token.Length==0||token=="⟦空⟧")return null;
        if(token.Length<=24&&number.IsMatch(token)&&token.Count(char.IsDigit)<=15&&
           double.TryParse(token,NumberStyles.Float,Invariant,out double n)&&!double.IsInfinity(n)&&!double.IsNaN(n))return n;
        return token;
      });
    }

    // Reuse typed values, never reparse the clipboard representation. Its
    // leading quotes protect text IDs and literals on manual paste only.
    internal SheetGrid Relocate(int fromRow,int fromColumn,int toRow,int toColumn,int rows,int columns,bool fill){
      Bounds(fromRow,fromColumn,1,1);
      Bounds(toRow,toColumn,rows,columns);
      if(fill&&Formulas!=Rows*Columns)throw new InvalidOperationException("填充公式时请只返回以等号开头的公式");
      if(!fill&&rows*columns>1&&(Rows>rows||Columns>columns))
        throw new InvalidOperationException("表格会超出选区，请选中更大范围或仅选起始单元格");
      int h=fill?rows:Rows,w=fill?columns:Columns;
      Bounds(toRow,toColumn,h,w);
      int down=toRow-fromRow,right=toColumn-fromColumn;
      if(IsArt||!fill&&down==0&&right==0)return this;
      return new SheetGrid(h,w,(r,c)=>{
        var value=fill?Data[0,0]:Data[r,c];
        if(value is string token&&token.StartsWith("=",StringComparison.Ordinal))
          return new Formula(token,down+(fill?r:0),right+(fill?c:0)).Translate();
        return value;
      });
    }
    SheetGrid(int height,int width,Func<int,int,object> cell,string[,] colors=null){
      ArtColors=colors;
      Data=new object[height,width];
      var copy=new StringBuilder();
      for(int r=0;r<height;r++){
        if(r>0)copy.Append("\r\n");
        for(int c=0;c<width;c++){
          if(c>0)copy.Append('\t');
          object value=Data[r,c]=cell(r,c);
          if(value is double n)copy.Append(n.ToString("G15",Invariant));
          else if(value is string token){
            bool formula=token.StartsWith("=",StringComparison.Ordinal);
            if(formula)Formulas++;
            // A paste is a different trust boundary from COM. Neutralize
            // leading operators and quoting even after invisible whitespace.
            string plain=token.TrimStart();
            if(!formula&&plain.Length>0&&("=+-@＝＋－＠\"'".IndexOf(plain[0])>=0||number.IsMatch(plain)||
               plain.Length>1&&plain[0]=='0'&&char.IsDigit(plain[1])))copy.Append('\'');
            copy.Append(token);
          }
          if(copy.Length>1000000)throw new InvalidOperationException("展开后的表格过长，请缩小选区");
        }
      }
      Tsv=copy.ToString();
    }

    // A small scalar subset of Excel A1 syntax. Only local cell references,
    // literals, operators and explicitly allowed functions are accepted.
    // Parse the entire expression, including arguments, before writing or
    // copying it. A reference inside a quoted literal is never translated.
    sealed class Formula {
      static readonly HashSet<string> aggregates=new HashSet<string>((
        "SUM AVERAGE MIN MAX COUNT COUNTA COUNTBLANK PRODUCT SUMPRODUCT MEDIAN STDEV STDEVP VAR VARP AND OR").Split(' '));
      static readonly HashSet<string> functions=new HashSet<string>((
        "ABS ROUND ROUNDUP ROUNDDOWN INT TRUNC MOD CEILING FLOOR SQRT POWER SIGN EXP LN LOG LOG10 "+
        "IF IFERROR IFNA NOT ISBLANK ISNUMBER ISTEXT ISERROR EXACT TRUE FALSE PI RAND RANDBETWEEN "+
        "DATE DATEVALUE YEAR MONTH DAY DAYS TODAY NOW HOUR MINUTE SECOND TIME EDATE EOMONTH WEEKDAY WEEKNUM "+
        "TEXT VALUE LEFT RIGHT MID LEN TRIM CLEAN SUBSTITUTE REPLACE FIND SEARCH UPPER LOWER PROPER CONCATENATE "+
        "REPT UNICHAR UNICODE TEXTJOIN CONCAT "+
        "SUMIF SUMIFS COUNTIF COUNTIFS AVERAGEIF AVERAGEIFS MAXIFS MINIFS VLOOKUP HLOOKUP MATCH "+
        "PMT IPMT PPMT PV FV NPER RATE").Split(' '));
      readonly string source;
      readonly int down,right;
      readonly StringBuilder result=new StringBuilder("=");
      int at=1;
      char Next=>at<source.Length?source[at]:'\0';
      static bool Letter(char ch)=>ch>='A'&&ch<='Z'||ch>='a'&&ch<='z';
      static bool Digit(char ch)=>ch>='0'&&ch<='9';
      static InvalidOperationException Reject()=>new InvalidOperationException("公式无效或不支持，请使用本表 A1 引用、常用函数和英文逗号，不要使用外部链接");
      static InvalidOperationException Outside()=>new InvalidOperationException("公式平移后的引用超出工作表边界，请更换起始单元格");
      static InvalidOperationException TooLong()=>new InvalidOperationException("单个公式最多 "+MaxFormula+" 个字符，请拆分公式");
      internal Formula(string input,int dr,int dc){source=input;down=dr;right=dc;}
      void Spaces(){while(Next==' ')at++;}
      bool Eat(char c){
        if(Next!=c)return false;
        at++;result.Append(c);return true;
      }
      internal string Translate(){
        if(source.Length>MaxFormula)throw TooLong();
        Expression(0,false);
        if(at!=source.Length)throw Reject();
        if(result.Length>MaxFormula)throw TooLong();
        return result.ToString();
      }
      void Expression(int depth,bool range){
        if(depth>48)throw Reject();
        while(true){
          Spaces();
          while(Eat('+')||Eat('-')){range=false;Spaces();}
          if(Eat('(')){Expression(depth+1,false);if(!Eat(')'))throw Reject();}
          else if(Next=='"')Quoted();
          else if(Digit(Next)||Next=='.')Number();
          else if(Letter(Next)||Next=='$'){
            int start=at;
            while(Letter(Next)||Digit(Next))at++;
            string name=source.Substring(start,at-start).ToUpperInvariant();
            if(Next=='(')Function(name,depth);
            else if(name=="TRUE"||name=="FALSE")result.Append(name);
            else{
              at=start;Cell();Spaces();
              if(Eat(':')){
                if(!range)throw Reject();
                Spaces();Cell();Spaces();
                if(Next!=','&&Next!=')')throw Reject();
                return;
              }
            }
          }else throw Reject();
          Spaces();
          if(Eat('%'))Spaces();
          if(Next==','||Next==')'||Next=='\0')return;
          if(Eat('<')){if(!Eat('='))Eat('>');}
          else if(Eat('>'))Eat('=');
          else if(!Eat('+')&&!Eat('-')&&!Eat('*')&&!Eat('/')&&!Eat('^')&&!Eat('&')&&!Eat('='))throw Reject();
          range=false;
        }
      }
      static bool RangeAllowed(string name,int index){
        if(aggregates.Contains(name))return true;
        switch(name){
          case "CONCAT":return true;
          case "TEXTJOIN":return index>=2;
          case "COUNTIF":return index==0;
          case "SUMIF":case "AVERAGEIF":return index==0||index==2;
          case "COUNTIFS":return index%2==0;
          case "SUMIFS":case "AVERAGEIFS":case "MAXIFS":case "MINIFS":return index==0||index%2==1;
          case "VLOOKUP":case "HLOOKUP":case "MATCH":return index==1;
          default:return false;
        }
      }
      void Function(string name,int depth){
        if(!functions.Contains(name)&&!aggregates.Contains(name))throw Reject();
        result.Append(name);Eat('(');Spaces();
        if(name=="NOW"||name=="TODAY"||name=="TRUE"||name=="FALSE"||name=="PI"||name=="RAND"){
          if(!Eat(')'))throw Reject();
          return;
        }
        int arg=0;
        do{
          if(arg>=255)throw Reject();
          Expression(depth+1,RangeAllowed(name,arg++));
        }while(Eat(','));
        if(!Eat(')')||!Arity(name,arg))throw Reject();
      }
      static bool Arity(string name,int count){
        switch(name){
          case "COUNTBLANK":return count==1;
          case "ROUND":case "ROUNDUP":case "ROUNDDOWN":case "MOD":case "CEILING":case "FLOOR":
          case "POWER":case "IFERROR":case "IFNA":case "EXACT":case "RANDBETWEEN":case "DAYS":
          case "EDATE":case "EOMONTH":case "COUNTIF":return count==2;
          case "DATE":case "TIME":case "MID":return count==3;
          case "REPLACE":return count==4;
          case "TEXT":case "REPT":return count==2;
          case "TEXTJOIN":return count>=3&&count<=254;
          case "CONCAT":return count<=253;
          case "TRUNC":case "LOG":case "WEEKDAY":case "WEEKNUM":case "LEFT":case "RIGHT":return count<=2;
          case "IF":case "FIND":case "SEARCH":case "SUMIF":case "AVERAGEIF":case "MATCH":return count==2||count==3;
          case "SUBSTITUTE":case "VLOOKUP":case "HLOOKUP":return count==3||count==4;
          case "COUNTIFS":return count%2==0;
          case "SUMIFS":case "AVERAGEIFS":case "MAXIFS":case "MINIFS":return count>=3&&count%2==1;
          case "PMT":case "PV":case "FV":case "NPER":return count>=3&&count<=5;
          case "IPMT":case "PPMT":return count>=4&&count<=6;
          case "RATE":return count>=3&&count<=6;
          case "CONCATENATE":return true;
          default:return count==1||aggregates.Contains(name);
        }
      }
      void Quoted(){
        int start=at++;
        while(at<source.Length){
          if(source[at++]!='"')continue;
          if(Next=='"'){at++;continue;}
          result.Append(source,start,at-start);return;
        }
        throw Reject();
      }
      void Number(){
        int start=at;
        while(Digit(Next))at++;
        if(Next=='.'){at++;while(Digit(Next))at++;}
        if(Next=='e'||Next=='E'){
          at++;
          if(Next=='+'||Next=='-')at++;
          while(Digit(Next))at++;
        }
        string value=source.Substring(start,at-start);
        if(!double.TryParse(value,NumberStyles.Float,Invariant,out double n)||double.IsInfinity(n))throw Reject();
        result.Append(value);
      }
      void Cell(){
        bool absoluteColumn=Eat('$');
        int col=0,row=0,start=at;
        while(Letter(Next)){
          if(at-start>=3)throw Reject();
          col=col*26+char.ToUpperInvariant(source[at++])-'A'+1;
        }
        if(col<1||col>LastColumn)throw Reject();
        if(!absoluteColumn)col+=right;
        if(col<1||col>LastColumn)throw Outside();
        string letters="";
        for(int i=col;i>0;i=(i-1)/26)letters=(char)('A'+(i-1)%26)+letters;
        result.Append(letters);
        bool absoluteRow=Eat('$');
        if(Next=='0')throw Reject();
        while(Digit(Next)){
          row=row*10+source[at++]-'0';
          if(row>LastRow)throw Reject();
        }
        if(row<1)throw Reject();
        if(!absoluteRow)row+=down;
        if(row<1||row>LastRow)throw Outside();
        result.Append(row.ToString(Invariant));
      }
    }
  }
}
