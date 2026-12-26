#if CHECK
using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckSheetGrid(){
      Assert(WpsWriter.DocumentClasses("OpusApp","_WwG")&&!WpsWriter.DocumentClasses("XLMAIN","EXCEL7")&&
        !WpsWriter.DocumentClasses("OpusApp","Edit")&&!WpsWriter.DocumentClasses("OpusApp","Qt5QWindowIcon")&&
        !WpsWriter.DocumentClasses("#32770","_WwG")&&!WpsWriter.DocumentClasses("XLMAIN","_WwG"),
        "WPS Writer: only the document canvas in a Writer frame, never a sheet, toolbar or dialog");
      var protectedWriter=new Native.Target{App="wps.exe",Window=new IntPtr(1),Focus=new IntPtr(2),Process=1,Field=FieldKind.Protected};
      Assert(!WpsWriter.IsDocument(protectedWriter,2)&&!WpsWriter.IsDocument(null,2)&&
        !WpsWriter.IsDocument(protectedWriter,0),"WPS Writer: protected targets and unknown callers stay blocked");
      SheetGrid Grid(string s,int rows=1,int cols=1,bool fill=false,bool edit=false)=>
        SheetGrid.Parse(s,1,1,rows,cols,fill,edit);
      bool Reject(string s,int rows=1,int cols=1,bool fill=false,bool edit=false){
        try{Grid(s,rows,cols,fill,edit);return false;}
        catch(InvalidOperationException){return true;}
      }
      var budget=Grid("[[EEVEE_FIELD:财务表]]\r\n\x60\x60\x60tsv\r\n"+
        "部门\t收入\t成本\t净额\r\n销售 一组\t1250.5\t350\t=B2-C2\r\n"+
        "门店\t-15\t0\t=IFERROR(ROUND(B3-C3,2),0)\r\n合计\t=SUM(B2:B3)\t=SUM(C2:C3)\t=SUM(D2:D3)\r\n\x60\x60\x60");
      Assert(budget.Rows==4&&budget.Columns==4&&budget.Formulas==5&&(double)budget.Data[2,1]==-15&&
        (double)budget.Data[1,1]==1250.5&&(string)budget.Data[1,0]=="销售 一组"&&
        budget.Tsv.StartsWith("部门\t收入\t成本\t净额\r\n")&&budget.Tsv.EndsWith("=SUM(D2:D3)"),
        "Sheet: finance TSV, field wrapper, code fence, numeric values and totals");
      var md=Grid("| 项目 | 金额 | 备注 |\n| :--- | ---: | --- |\n| 水电 | 109 | |");
      Assert(md.Rows==2&&md.Columns==3&&md.Data[1,2]==null&&md.Tsv.EndsWith("水电\t109\t"),
        "Sheet: Markdown alignment and empty trailing column");
      var blank=Grid("\t0012\t\n⟦空⟧\t ⟦空⟧ \t⟦空⟧",2,3,false,true);
      Assert(blank.Data[0,0]==null&&(string)blank.Data[0,1]=="0012"&&blank.Data[0,2]==null&&
        blank.Data[1,0]==null&&(string)blank.Data[1,1]==" ⟦空⟧ "&&blank.Data[1,2]==null&&
        Grid("⟦空⟧",edit:true).Data[0,0]==null,"Sheet: exact blank marker only and leading zero text IDs");
      var copied=Grid("  +cmd\t-1+2\t@SUM(A1)\t  =blocked\t\"x\"\t12345678901234567890");
      Assert(copied.Tsv.Split('\t').All(t=>t.StartsWith("'"))&&copied.Formulas==0,
        "Sheet: untrusted text cannot turn into formulas when pasted");
      var fill=SheetGrid.Parse("=IF(A2=\"A1\"\"B2\",$B2*C$3+$XFD$1048576,Z2)",2,4,3,2,true,false);
      Assert(fill.Rows==3&&fill.Columns==2&&fill.Formulas==6&&
        (string)fill.Data[2,1]=="=IF(B4=\"A1\"\"B2\",$B4*D$3+$XFD$1048576,AA4)",
        "Sheet: relative rows and columns advance, dollar locks and quoted A1 literals stay intact");
      var two=Grid("=SUMIF($A$1:$A$5,\"收入\",B1:B5)\t=COUNTIFS(A1:A5,\">0\",B1:B5,\"<10\")",2,2,true);
      Assert((string)two.Data[1,0]=="=SUMIF($A$1:$A$5,\"收入\",B2:B6)"&&
        (string)two.Data[1,1]=="=COUNTIFS(A2:A6,\">0\",B2:B6,\"<10\")",
        "Sheet: fill a row template of aggregate formulas");
      Assert((string)Grid("=A1\n=A2*2",2,3,true).Data[1,2]=="=C2*2"&&
        Grid("=B2\t=C2\n=B3\t=C3",2,2,true,true).Formulas==4&&
        Grid("=TODAY()",fill:true).Tsv=="=TODAY()","Sheet: column template, complete grid and one formula");
      Assert(Reject("A\tB\nC")&&Reject("a",2,2,false,true)&&Reject("a\tb",2,1)&&
        Reject("=A1\n=B2",3,1,true)&&Reject("=A1\t数字",3,2,true)&&Reject("仅解释",1,1,true),
        "Sheet: reject ragged, partial edits, out-of-selection writes and incomplete fills");
      Assert(Reject("=XFD1",1,2,true)&&Reject("=A1048576",2,1,true)&&Reject("=A0")&&Reject("=XFE1")&&
        Reject("=A1048577")&&Reject("=A1\t=B1",1,65)&&Reject("A",501,1)&&Reject("A",500,17),
        "Sheet: Excel edges, translated references and per-request limits");
      foreach(var bad in new[]{"=cmd|' /c calc'!A0","=HYPERLINK(\"file:///c:/\")","=WEBSERVICE(\"https://example.invalid\")",
        "=[book]Sheet1!A1","='Sheet 1'!A1","=IF(1,INDIRECT(\"A1\"),0)","=A1:A2","=SUM(A1:B2","=A1#",
        "=foo","=A1+","=SUM(1,,2)","=ROUND(A1)","=SUMIFS(A1:A5,A2:A6)","=1;=2","=1\u202E+2","[[EEVEE_FIELD:用途]]\n[[EEVEE_CHAT]]\nx\ty"})
        Assert(Reject(bad),"Sheet: reject malformed or executable output "+bad.Replace('\u202E','?').Replace('\n',' '));
      bool edge=false;
      try{SheetGrid.Parse("A\tB",1,16384,1,1,false,false);}
      catch(InvalidOperationException){edge=true;}
      Assert(edge,"Sheet: source anchor cannot expand past XFD");
      bool InvalidMove(Func<SheetGrid> move){
        try{move();return false;}
        catch(InvalidOperationException){return true;}
      }
      var shifted=budget.Relocate(1,1,5,25,1,1,false);
      Assert(shifted.Formulas==5&&shifted.Rows==4&&shifted.Columns==4&&
        (string)shifted.Data[1,3]=="=Z6-AA6"&&shifted.Tsv.EndsWith("=SUM(AB6:AB7)")&&
        shifted.Relocate(5,25,1,1,4,4,false).Tsv==budget.Tsv&&budget.Tsv.EndsWith("=SUM(D2:D3)"),
        "Sheet: reselect across Z, shift ranges, then return without mutating the original preview");
      var refill=fill.Relocate(2,4,8,9,4,3,true);
      Assert(refill.Rows==4&&refill.Columns==3&&refill.Formulas==12&&
        (string)refill.Data[3,2]=="=IF(H11=\"A1\"\"B2\",$B11*J$3+$XFD$1048576,AG11)"&&
        refill.Relocate(8,9,2,4,1,1,true).Tsv==(string)fill.Data[0,0],
        "Sheet: refill new shape from shifted anchor, preserving dollar locks and quoted text");
      var typed=SheetGrid.ParsePreview("0012\t\t  =blocked\t50\t-123\t@X\t=SUM(D1:E1)").Relocate(1,1,2,2,1,1,false);
      Assert(typed.Formulas==1&&(string)typed.Data[0,0]=="0012"&&typed.Data[0,1]==null&&
        (double)typed.Data[0,4]==-123&&typed.Tsv=="'0012\t\t'  =blocked\t50\t-123\t'@X\t=SUM(E2:F2)",
        "Sheet: relocated preview preserves text IDs, blank cells, numbers and paste protection");
      var detached=SheetGrid.ParsePreview("收入\t成本\n15\t4");
      Assert(InvalidMove(()=>detached.Relocate(1,16384,1,16384,1,1,false))&&
        InvalidMove(()=>detached.Relocate(1,16384,1,1,1,2,false))&&
        detached.Relocate(1,16384,1,1,1,1,false).Tsv=="收入\t成本\r\n15\t4"&&
        InvalidMove(()=>detached.Relocate(1,1,1,1,1,1,true)),
        "Sheet: a table at XFD or larger than the selection stays available for a valid placement");
      Assert(InvalidMove(()=>Grid("=A1").Relocate(1,2,1,1,1,1,false))&&
        InvalidMove(()=>Grid("=$A1").Relocate(2,1,1,1,1,1,true))&&
        InvalidMove(()=>Grid("=XFD1").Relocate(1,1,1,2,1,1,false))&&
        InvalidMove(()=>Grid("=A1048576").Relocate(1,1,2,1,1,1,true))&&
        InvalidMove(()=>fill.Relocate(2,4,2,4,500,17,true))&&
        InvalidMove(()=>fill.Relocate(0,4,2,4,1,1,true))&&InvalidMove(()=>fill.Relocate(2,4,0,4,1,1,true)),
        "Sheet: relocated references reject underflow and overflow, invalid anchors and oversized fills");
    }
  }
}
#endif
