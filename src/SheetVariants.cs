using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Never pass a grid through TSF's short, single-line candidate packet.
  // Separate alternatives only at a dedicated, whole-line boundary.
  internal sealed class SheetVariants {
    internal readonly List<string> Labels=new List<string>();
    internal readonly List<SheetGrid> Grids=new List<SheetGrid>();
    static readonly Regex header=new Regex(@"(?m)^ *\[\[EEVEE_SHEET[:：]([^\]\r\n\t]{1,64})\]\] *\n",
      RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
    static string Unfence(string text){
      if(!text.EndsWith("\n\x60\x60\x60",StringComparison.Ordinal))return text;
      var start=Regex.Match(text,@"\A\x60{3} *(?:tsv|text|plaintext|excel|pixel|pixels)? *\n",RegexOptions.IgnoreCase);
      return start.Success&&start.Length+4<text.Length?text.Substring(start.Length,text.Length-start.Length-4):text;
    }
    internal static SheetVariants Parse(SheetCommand request,string raw,int count,int row,int column,int rows,int columns){
      if(string.IsNullOrWhiteSpace(raw)||raw.Length>Writing.Limit)
        throw new InvalidOperationException("表格结果为空或超过 20 万字符，请减少方案或行数");
      var answer=Unfence(raw.Replace("\r\n","\n").Replace('\r','\n').TrimStart('\uFEFF').Trim('\n'));
      var result=new SheetVariants();
      var unique=new HashSet<string>(StringComparer.Ordinal);
      InvalidOperationException firstError=null;
      void Add(string label,string block){
        if(result.Grids.Count>=count)return;
        try{
          string data=Unfence(block.Trim('\n'));
          var grid=request.Art?SheetArt.Parse(data):request.Fill||request.Edit
            ?SheetGrid.Parse(data,row,column,rows,columns,request.Fill,request.Edit)
            :SheetGrid.ParsePreview(data);
          if(!request.Fill&&!request.Edit&&grid.Rows==1&&grid.Columns==1)
            throw new InvalidOperationException("没有收到多格表格，请说明需要的列或行数");
          if(!unique.Add(grid.Tsv))return;
          label=label.Trim();
          result.Grids.Add(grid);
          result.Labels.Add(CommandChoice.Clean(label,24)&&!result.Labels.Contains(label)?label:"方案 "+result.Grids.Count);
        }catch(InvalidOperationException ex){
          // One bad formula or ragged drawing must not erase a separate,
          // complete alternative. Never salvage individual cells or rows.
          if(firstError==null)firstError=ex;
        }
      }
      var matches=header.Matches(answer);
      if(matches.Count>5||matches.Count>0&&matches[0].Index!=0)
        throw new InvalidOperationException("表格方案格式有误，请生成 1 至 5 个完整方案");
      if(matches.Count>0){
        for(int i=0;i<matches.Count;i++){
          var m=matches[i];
          int start=m.Index+m.Length,end=i+1<matches.Count?matches[i+1].Index:answer.Length;
          Add(m.Groups[1].Value,answer.Substring(start,end-start));
        }
      }else if(request.Fill&&answer.StartsWith(CommandChoice.Tag+"\n",StringComparison.Ordinal)){
        // Compatibility with legacy one-formula-per-candidate responses.
        int tried=0;
        foreach(var line in answer.Substring(CommandChoice.Tag.Length+1).Split('\n')){
          if(string.IsNullOrWhiteSpace(line))continue;
          if(++tried>5)break;
          int at=line.IndexOf(CommandChoice.InfoTag,StringComparison.Ordinal);
          Add("",(at<0?line:line.Substring(0,at)).Trim());
        }
      }else Add("",answer);
      if(result.Grids.Count==0)throw firstError??new InvalidOperationException("未收到完整表格，请重试");
      return result;
    }
  }
}
