#if CHECK
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Xml;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckProjectSpreadsheet(){
      var root=Directory.CreateDirectory(Path.Combine(folder,"spreadsheet")).FullName;
      var sample=Path.Combine(root,"表格.xlsx");
      SampleTable(sample,"42");
      string[] ReadBook(string path)=>ProjectSpreadsheet.Lines(path,CancellationToken.None).ToArray();
      Assert(ReadBook(sample).SequenceEqual(new[]{"活动商店!A1\t兑换道具","活动商店!B1\t每周限购次数","活动商店!A2\t紫藤徽章","活动商店!B2\t42"}),
        "Spreadsheet: visible cells retain coordinates and shared, inline and numeric values");

      var full=Path.Combine(root,"全表.XLSM");
      string tail=new string('长',32000)+"可见尾部";
      using(var stream=File.Create(full))
      using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
        var numbers=Enumerable.Range(1,27);
        Member(zip,"xl/workbook.xml","<workbook xmlns:r='urn:relationship'><sheets>"+
          string.Concat(numbers.Select(n=>"<sheet name='第"+n+"页' r:id='s"+n+"'"+(n==2?" state='veryHidden'":"")+"/>"))+"</sheets></workbook>");
        Member(zip,"xl/_rels/workbook.xml.rels","<Relationships>"+
          string.Concat(numbers.Select(n=>"<Relationship Id='s"+n+"' Target='/xl/worksheets/sheet"+n+".xml'"+(n==3?" TargetMode='External'":"")+"/>"))+"</Relationships>");
        Member(zip,"xl/styles.xml","<styleSheet><numFmts><numFmt numFmtId='166' formatCode=';;;'/></numFmts><cellXfs><xf/><xf numFmtId='166'/></cellXfs></styleSheet>");
        Member(zip,"xl/sharedStrings.xml","<sst><si><t>未引用</t></si><si><r><t>星河</t></r><r><t>寻灯</t></r>"+
          "<rPh><t>不读取拼音</t></rPh></si><si><t>测试密码</t></si></sst>");
        Member(zip,"xl/worksheets/sheet1.xml","<worksheet xmlns='urn:example'><cols><col min='2' max='3' hidden='true'/><col min='6' max='6' width='0'/><col min='8' max='8' style='1'/></cols><sheetData>"+
          "<row r='7'><c t='s'><v>1</v></c><c><v>隐藏列</v></c><c r='C7'><v>隐藏列</v></c>"+
          "<c t='inlineStr'><is><r><t>多</t></r><r><t>段</t></r></is></c><c t='b'><v>1</v></c><c><v>零宽</v></c>"+
          "<c><f>不读取公式</f><v>123</v></c><c><v>隐藏格式列</v></c><c s='1'><v>隐藏格式</v></c><c t='s'><v>2</v></c><c><f>无缓存</f></c></row>"+
          "<row ht='0'><c><v>零高</v></c></row><row hidden='true'><c><v>隐藏行</v></c></row>"+
          "<row s='1'><c><v>隐藏格式行</v></c></row><row><c r='K11' t='inlineStr'><is><t>API Key</t></is></c><c><v>不应显示的右侧值</v></c><c><v>密码</v></c></row>"+
          "<row><c r='K12'><v>不应显示的列值</v></c><c r='M12'><v>第二个敏感列值</v></c></row>"+
          "<row r='9999'>"+string.Concat(Enumerable.Repeat("<c/>",110))+"<c t='inlineStr'><is><t>百列后</t></is></c></row>"+
          "</sheetData></worksheet>");
        foreach(int n in new[]{2,3})Member(zip,"xl/worksheets/sheet"+n+".xml","<worksheet><sheetData><row><c><v>隐藏或外部</v></c></row></sheetData></worksheet>");
        Member(zip,"xl/worksheets/sheet27.xml","<worksheet><sheetData><row><c t='inlineStr'><is><t>"+new string('x',8500)+"仍可查</t></is></c></row>"+
          "<row r='1048576'><c r='XFD1048576' t='inlineStr'><is><t>"+tail+
          "</t></is></c></row></sheetData></worksheet>");
      }
      Assert(ReadBook(full).SequenceEqual(new[]{"第1页!A7\t星河寻灯","第1页!D7\t多段","第1页!E7\tTRUE","第1页!G7\t123",
        "第1页!DG9999\t百列后","第27页!A1\t 仍可查","第27页!XFD1048576\t"+tail}),
        "Spreadsheet: all sheets, wide rows and long values, cached results only, no hidden, unused, private or external cells");
      var invalid=Path.Combine(root,"不安全.xlsx");
      using(var stream=File.Create(invalid))
      using(var zip=new ZipArchive(stream,ZipArchiveMode.Create))
        Member(zip,"xl/sharedStrings.xml","<!DOCTYPE sst [<!ENTITY bad 'not allowed'>]><sst><si><t>&bad;</t></si></sst>");
      bool blocked=false,cancelled=false;
      try{ReadBook(invalid);}catch(XmlException){blocked=true;}
      try{ProjectSpreadsheet.Lines(full,new CancellationToken(true)).ToList();}catch(OperationCanceledException){cancelled=true;}
      Assert(blocked&&cancelled&&!ProjectSpreadsheet.Supports("demo.xls")&&!ProjectSpreadsheet.Supports("demo.xlsx.exe"),
        "Spreadsheet: cancellation, DTD rejection and strict file extensions");
    }
  }
}
#endif
