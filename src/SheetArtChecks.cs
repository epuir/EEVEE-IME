#if CHECK
using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckSheetArt(){
      bool Rejected(Func<SheetGrid> generate,string why=null){
        try{generate();return false;}
        catch(InvalidOperationException ex){return why==null||ex.Message.Contains(why);}
      }
      var heart=SheetArt.Parse(".RR.RR.\nRRRRRRR\nRRRRRRR\n.RRRRR.\n..RRR..\n...R...");
      Assert(heart.IsArt&&heart.Rows==6&&heart.Columns==7&&heart.Formulas==0&&
        (string)heart.Data[0,0]=="⬜"&&(string)heart.Data[0,1]=="🟥"&&heart.ArtColors[0,0]=="#FFFFFF"&&
        heart.ArtColors[0,1]==heart.ArtColors[5,3]&&heart.Tsv.StartsWith("⬜\t🟥\t🟥\t⬜\t🟥\t🟥\t⬜\r\n"),
        "Sheets: compact pixel heart previews and copies as a rectangular glyph grid");
      var moved=heart.Relocate(1,1,28,42,1,1,false);
      Assert(moved.IsArt&&moved.Tsv==heart.Tsv&&moved.ArtColors[2,4]==heart.ArtColors[2,4]&&
        Rejected(()=>heart.Relocate(1,1,1,1,5,7,false))&&Rejected(()=>heart.Relocate(1,1,1,16384,1,1,false))&&
        Rejected(()=>heart.Relocate(1,1,1,1,1,1,true)),
        "Sheets: moving artwork preserves colors, enforces bounds and cannot fill formulas");
      var palette=SheetArt.Parse(".KROYGBPN");
      Assert(palette.ArtColors.Cast<string>().Distinct().Count()==9&&
        SheetArt.Parse("⬜\uFE0F⬛\uFE0F🟥🟧🟨🟩🟦🟪🟫").Tsv==palette.Tsv&&
        SheetArt.Parse(heart.Tsv).Tsv==heart.Tsv&&SheetArt.Parse("\tR\t\nK\t\tK").Tsv=="⬜\t🟥\t⬜\r\n⬛\t⬜\t⬛",
        "Sheets: color squares, presentation selectors and blank TSV cells have correct widths");
      Assert(SheetArt.Parse("........\n..KKK..\n........").Columns==8&&
        Rejected(()=>SheetArt.Parse("........\n..KKKKK"))&&Rejected(()=>SheetArt.Parse("RR\nRRR"))&&
        Rejected(()=>SheetArt.Parse("R\tB\nK"))&&Rejected(()=>SheetArt.Parse("R\tB\nK\tP\t.")),
        "Sheets: one missing white margin is tolerated only on compact drawings");
      foreach(var text in new[]{"","..\n..","K","K\n\nG","R\t=1+1","K\t'abc","R\u200BK","R\uD800","K\t+2","K\t@name",
        "RR\n[[EEVEE_FIELD:用途]]",new string('K',65),string.Join("\n",Enumerable.Repeat("KK",501)),
        string.Join("\n",Enumerable.Repeat(new string('K',64),126))})
        Assert(Rejected(()=>SheetArt.Parse(text)),"Sheets: invalid, unsafe or oversized pixel input refused");
      Assert(Rejected(()=>SheetGrid.FromArt(new[,]{{"=1+2"}},new[,]{{"#FFFFFF"}}))&&
        Rejected(()=>SheetGrid.FromArt(new[,]{{"🟥"}},new[,]{{"invalid"}}))&&
        Rejected(()=>SheetGrid.FromArt(new[,]{{"🟥","🟩"}},new[,]{{"#AABBCC"}})),
        "Sheets: artwork constructor accepts only known glyphs and matching RGB dimensions");
      var longFormula="=Z9"+string.Concat(Enumerable.Repeat("&\""+new string('像',97)+"\"",81))+"&\""+new string('x',86)+"\"";
      var longGrid=SheetGrid.ParsePreview(longFormula);
      Assert(longFormula.Length==SheetGrid.MaxFormula&&longGrid.Tsv==longFormula&&
        Rejected(()=>SheetGrid.ParsePreview(longFormula+"&1"),"8192")&&
        Rejected(()=>longGrid.Relocate(1,1,1,2,1,1,false),"8192"),
        "Sheets: an entire 8192-character formula survives, oversized inputs and translated formulas report the cap");
      var labels=SheetGrid.ParsePreview("=TEXTJOIN(\"\",TRUE,A1:B1,REPT(UNICHAR(9733),2),CONCAT(D1:F2))");
      Assert(labels.Relocate(1,1,2,2,1,1,false).Tsv=="=TEXTJOIN(\"\",TRUE,B2:C2,REPT(UNICHAR(9733),2),CONCAT(E2:G3))"&&
        Rejected(()=>SheetGrid.ParsePreview("=TEXTJOIN(A1:B2,TRUE,C1)"))&&Rejected(()=>SheetGrid.ParsePreview("=REPT(1)"))&&
        Rejected(()=>SheetGrid.ParsePreview("=CONCAT(INDIRECT(\"A1\"))")),
        "Sheets: safe text formulas support local range translation and reject unsafe references");
    }
  }
}
#endif
