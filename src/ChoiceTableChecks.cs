#if CHECK
using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    internal const string PlumColourTable=
      "喜欢梅花那种清冷、淡雅、带一点中式韵味的感觉，可以把截图里的蓝色 00BFFF8B 换成梅花色系。\n\n"+
      "| 配色 | Cocos Color 色值 | 视觉感觉 |\n|---|---|---|\n"+
      "| 🌸 淡梅粉 | F5B7C78B | 温柔、清雅 |\n"+
      "| 🌸 胭脂梅 | D94F708B | 古典、有韵味 |\n"+
      "| 🌸 朱砂梅 | C832468B | 浓郁、亮眼 |\n"+
      "| 🌸 雪中白梅 | FFF5F08B | 清冷、素雅 |\n"+
      "| 🌸 烟粉梅 | DCA0AE8B | 含蓄、柔和 |\n\n"+
      "我最推荐 F5B7C78B，淡梅粉。";
    static void CheckChoiceTables(){
      CommandChoice[] Read(string body,string prompt="梅花",FieldKind field=FieldKind.Text){
        var lines=CommandChoice.DirectLines(ref body,prompt,field,"CocosCreator.exe");
        return CommandChoice.Parse(lines,field,prompt,null,scalar:true,paged:true);
      }
      var colours=Read(PlumColourTable);
      Assert(colours!=null&&colours.Select(c=>c.Value).SequenceEqual(new[]{"F5B7C78B","D94F708B","C832468B","FFF5F08B","DCA0AE8B"})&&
        colours[1].Label=="胭脂梅"&&colours[1].Intro=="古典、有韵味"&&
        CommandChoice.Encode("","",colours,true,true).Contains("\t胭脂梅\tD94F708B\t古典、有韵味\t"),
        "colour table separates display labels, exact RGBA values and descriptions");
      const string mixed="名称 | HEX\n:--- | ---:\n碧蓝 | **\x60#00BFFF8B\x60**\n错 | 12345G\n重复 | #00bfff8b\n白 | #FFFFFF8B";
      var tagged=Read(CommandChoice.Tag+"\n"+mixed,"给几种颜色");
      Assert(tagged.Length==2&&tagged[0].Value=="00BFFF8B"&&tagged[1].Value=="FFFFFF8B"&&
        Read(mixed,"给几种 CSS 颜色")[0].Value=="#00BFFF8B","table recovery preserves leading zeros and explicit prefixes, skips bad rows");
      var names=Read("风格 | 候选值 | 简介\n---|---|---\n简洁 | Snow | 雪\n古典 | Plum | 梅","给两个名字");
      Assert(names.Length==2&&names[1].Label=="古典"&&names[1].Value=="Plum"&&names[1].Intro=="梅",
        "explicit alternative columns share validation with normal choices");
      Assert(Read("配色 | 色值 | 视觉感受\n---|---|---\n红 | XYZ | 浓郁","给我多种配色")?.Length==0,
        "invalid colour tables cannot be inserted as prose");
      const string fieldTag="[[EEVEE_FIELD:背景色]]";
      var marked=fieldTag+"\n"+PlumColourTable;
      var list=fieldTag+"\n00BFFF8B"+CommandChoice.InfoTag+"蓝色\nD94F708B"+CommandChoice.InfoTag+"梅红";
      Assert(CommandChoice.DirectLines(ref marked,"想换成梅花色",FieldKind.Text,"CocosCreator.exe")?.Length==5&&marked==fieldTag&&
        CommandChoice.DirectLines(ref list,"想换成梅花色",FieldKind.Text,"CocosCreator.exe")?.Length==2&&list==fieldTag,
        "field hints survive untagged choice lists and tables");
      Assert(Read("名称 | 浏览量\n---|---\n首页 | 123456\n详情 | 321000","给我推荐几个名称")==null&&
        Read("标题 | 浏览量\n---|---\n首页 | 123456\n详情 | 321000","给我推荐几个标题")==null&&
        Read(mixed,"解释颜色的区别")==null&&Read("\x60\x60\x60\n"+mixed+"\n\x60\x60\x60","给几种颜色")==null&&
        Read(mixed,"颜色",FieldKind.Protected)==null&&Read(mixed,"颜色",FieldKind.Address)==null,
        "data tables, explanations, fenced code and protected or URL fields are not colour choices");
    }
  }
}
#endif
