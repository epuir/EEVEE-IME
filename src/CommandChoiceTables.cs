using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  internal sealed partial class CommandChoice {
    // Keep display metadata behind InfoTag even when a caller only needs the raw value.
    const string LabelTag="[[EEVEE_LABEL]]";
    static readonly Regex tableRule=new Regex(@"^:?-+:?$");
    static readonly Regex tableColour=new Regex(
      @"^(?:cocos(?:creator)?)?(?:(?:color|colour|颜色|配色)?(?:色值|颜色值|颜色代码|色号|色码|hex|hex值|rgba?|rrggbb(?:aa)?)|color|colour)(?:[（(](?:hex|rgba?|rrggbb(?:aa)?|[68八六]位)[)）])?$",RegexOptions.IgnoreCase);
    static readonly Regex tableValue=new Regex(
      @"^(?:候选值|可填值|填入值|输入值|填写内容|可填内容|候选名称|搜索词|关键词|标题|文案|value|keyword|title)$",RegexOptions.IgnoreCase);
    static readonly Regex tableLabel=new Regex(
      @"^(?:名称|名字|配色|颜色|色名|颜色名|颜色名称|方案|选项|风格|类型|候选|name|label|style)$",RegexOptions.IgnoreCase);
    static readonly Regex tableIntro=new Regex(
      @"^(?:简介|特点|说明|描述|寓意|含义|视觉感觉|视觉感受|视觉效果|感觉|推荐理由|适用场景|适合场景|description|note)$",RegexOptions.IgnoreCase);
    static string Cell(string text){
      var value=text.Trim();
      if(value.Length>=4&&value.StartsWith("**",StringComparison.Ordinal)&&value.EndsWith("**",StringComparison.Ordinal))
        value=value.Substring(2,value.Length-4).Trim();
      if(value.Length>=2&&value[0]=='\x60'&&value[value.Length-1]=='\x60')
        value=value.Substring(1,value.Length-2).Trim();
      return value;
    }
    static string[] Cells(string row){
      string text=row.Trim().Replace('｜','|');
      if(text.StartsWith("|",StringComparison.Ordinal))text=text.Substring(1);
      if(text.EndsWith("|",StringComparison.Ordinal))text=text.Substring(0,text.Length-1);
      return text.Split('|');
    }
    // A recognized table must never fall through to the prose hex scanner.
    // Neither the current value above it nor the recommendation below it is a row.
    static bool TryChoiceTable(string answer,string[] tagged,string prompt,FieldKind field,bool bare,out string[] result){
      result=tagged==null?null:Array.Empty<string>();
      if(tagged!=null&&!tagged.Any(x=>x.Contains("-")&&(x.Contains("|")||x.Contains("｜"))))return false;
      string text=tagged==null?answer:string.Join("\n",tagged);
      if(text.Length>PacketUnits||!text.Contains("-")||(!text.Contains("|")&&!text.Contains("｜")))return false;
      var lines=tagged??text.Replace('\r','\n').Split('\n').Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
      int divider=-1;
      for(int i=1;i<lines.Length-1;i++){
        var columns=Cells(lines[i]);
        if(columns.Length<2||!columns.All(x=>tableRule.IsMatch(x.Trim())))continue;
        if(divider>=0)return true;
        divider=i;
      }
      if(divider<0)return false;
      if(field==FieldKind.Address||field==FieldKind.Protected||keepTogether.IsMatch(prompt)||
         Regex.IsMatch(prompt,@"表格|对比|比较|分析|汇总|统计|markdown|compare",RegexOptions.IgnoreCase)||
         text.Contains("\x60\x60\x60")||text.Contains("~~~")||text.Contains("[[EEVEE_"))return true;
      var names=Cells(lines[divider-1]).Select(x=>Regex.Replace(Cell(x),@"\s","")).ToArray();
      if(names.Length!=Cells(lines[divider]).Length)return true;
      bool colour=field==FieldKind.Text&&names.Any(x=>tableColour.IsMatch(x));
      if(!colour&&tagged==null&&!alternativeRequest.IsMatch(prompt))return true;
      var valueHeader=colour?tableColour:tableValue;
      int value=Array.FindIndex(names,x=>valueHeader.IsMatch(x));
      if(value<0||names.Count(x=>valueHeader.IsMatch(x))!=1)return true;
      int label=Array.FindIndex(names,x=>tableLabel.IsMatch(x));
      int intro=Array.FindIndex(names,x=>tableIntro.IsMatch(x));
      if(tagged==null&&label<0&&intro<0)return true;
      var rows=new List<string>();
      var seen=new HashSet<string>(colour?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
      for(int i=divider+1;i<lines.Length;i++){
        var cells=Cells(lines[i]);
        if(cells.Length<2)break;
        if(cells.Length!=names.Length)continue;
        string item=Cell(cells[value]);
        if(colour){
          if(!Regex.IsMatch(item,@"\A#?[a-fA-F0-9]{6}(?:[a-fA-F0-9]{2})?\z"))continue;
          if(bare)item=item.TrimStart('#');
        }else if(!Clean(item,300)||item.Contains("://")||Regex.IsMatch(item,@"^[=+@-]|[\x60<>{};]"))continue;
        if(!seen.Add(item))continue;
        string caption=label<0?"":Regex.Replace(Cell(cells[label]),@"^[^\p{L}\p{Nd}]+","");
        string note=intro<0?"":Cell(cells[intro]);
        rows.Add(item+InfoTag+note+LabelTag+caption);
      }
      result=rows.ToArray();
      return true;
    }
  }
}
