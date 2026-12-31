using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace EeveeIme {
  internal enum ProjectRead { None, Sources, Failed, Empty, Matched }

  // Only the user's own text and the caller can require a workspace read.
  // Neither the model's field label nor an attached picture grants access.
  internal static class ProjectRequest {
    static bool Has(string s,string pattern)=>Regex.IsMatch(s,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static string Label(ProjectRead state){
      switch(state){
        case ProjectRead.Matched:return "已查项目";
        case ProjectRead.Empty:return "已查无匹配";
        case ProjectRead.Failed:return "项目查询失败";
        case ProjectRead.Sources:return "仅查来源";
        default:return "未查项目";
      }
    }
    internal static bool Table(string s)=>Has(s,@"配置?表|数据表|(?:相关的?|对应的?|哪[个些张份])表(?!情|演|达|述|现)|表格文件|\.xls[xm]?\b|\.[ct]sv\b|Excel\s*表");
    internal static string TableKeyword(string prompt){
      if(string.IsNullOrEmpty(prompt)||prompt.Length>128||Creative(prompt))return null;
      var m=Regex.Match(prompt.Trim(),@"^(?:请|帮我|给我|麻烦|在项目里|搜索|查找|查询|找一下|查一下|找出|列出|所有|和|与|包含)*[「“‘【""]?([\p{L}\d_-]{2,64}?)[」”’】""]?\s*(?:相关|对应)的?(?:所有|全部)?(?:配置?|数据|Excel\s*)?表(?:格|文件)?[？?。！!]*$",RegexOptions.IgnoreCase);
      if(!m.Success)return null;
      var key=m.Groups[1].Value;
      return Has(key,@"不要|排除|仅|只|第[一二三\d]|项目|仓库|哪些|几个|多少|跨库|对比")||ProjectDocuments.SensitivePageLine(key)?null:key;
    }
    internal static bool FileField(string label)=>Has(label??"",@"(?:资源|预制体|文件|配表|配置表|表格|项目|prefab|excel)(?:搜索|检索|查找|筛选|过滤)");
    internal static bool Creative(string s)=>Has(s,@"不要查|不用查|无需查|别查|不查项目|不读项目|翻译|润色|改写|写一|生成|新建|创建|取名|起名|命名|重命名|搜索语法|怎么搜|怎么查|只要关键词|只给关键词");
    internal static bool Files(string app,FieldKind field,string s){
      if(field!=FieldKind.Search&&field!=FieldKind.Text||Creative(s))return false;
      bool target=Table(s)||Has(s,@"文件名|文件列表|相关的?文件|项目文件|资源文件");
      bool locate=Has(s,@"查找|搜索|搜[索一下出]|找[到出一下]|找找|帮我找|在哪|哪些|哪个|哪张|列出|相关的?|对应的?|文件名");
      // Explorer also accepts ordinary Windows search expressions. A search
      // box by itself does not mean the user wants to read a project.
      if(Has(s,@"^(?:kind|type|name|date|size|ext|datemodified):|[*?]"))return false;
      return app=="explorer.exe"&&(target||Has(s,@"项目|仓库|工作空间|预制体|\.prefab\b")&&locate)||
        target&&(field==FieldKind.Search||locate);
    }
    internal static bool Fact(string s)=>!Creative(s)&&
      (Table(s)||Has(s,@"工作空间|项目[里中内的]|仓库[里中内的]|项目资料|本地项目|当前项目|这个项目|该项目|预制体|代码库|(?:查|搜|找|核对)(?:一下)?(?:项目|仓库)"))&&
      Has(s,@"查|找|搜|核对|确认|检索|对比|有哪些|哪个|在哪|列出|多少|怎么实现|是否|有没有|是谁|什么|对应|相关");

    internal const string FileRules="\n本轮要定位项目中已存在的文件。依据本轮本地索引的实际命中，证据不足再选对项目调用 find_files 或 search_text 取证。"+
      "找配置表时先查功能名的原文和表格正文，必要时再查文件名、别名或代码引用。只输出本轮工具实际返回且与问题匹配的文件名，保留扩展名。"+
      "用 [[EEVEE_FIELD:文件搜索]] 和候选格式。不要给拼音、猜测的关键词或历史名称。没有查到就回答未查到，不得凑数。";
  }

  internal partial class PanelApp {
    sealed partial class CommandTurn {
      bool projectFiles,projectFact;
      ProjectRead priorQuery;
      ProjectRead QueryState=>agent?.ReadStatus??priorQuery;
      string QueryLabel=>ProjectRequest.Label(QueryState);
      string ProjectNotice=>address||field==FieldKind.Address||previewOnly||inspecting||nested!=null?null:QueryLabel;
      bool RequiresProof=>projectFact||projectFiles||historyRequest;
      bool MissingProof=>historyRequest&&agent?.HasGitEvidence!=true||
        projectFact&&QueryState!=ProjectRead.Matched||QueryState==ProjectRead.Empty||QueryState==ProjectRead.Failed;

      string UnverifiedProject(){
        // Keep the notice out of insertion, chat suggestions, memory and refills.
        string reason;
        switch(QueryState){
          case ProjectRead.Failed:reason="请检查项目来源是否可读，再重试。";break;
          case ProjectRead.Sources:reason="还没有查到具体资料，请补充项目名或文件线索。";break;
          case ProjectRead.None:reason="本轮没有读取项目资料，请指定项目或补充文件线索。";break;
          default:reason=historyRequest?"未核实到相关提交，请补充作者、时间或文件名。":
            projectFiles?"未核实到匹配的文件，请补充模块名、表名或编号。":"未找到足够依据，请缩小查询范围。";break;
        }
        return "!\t"+QueryLabel+" · "+reason;
      }

      // A file-picker answer is data, not free-form prose. Validate before
      // chat routing, field edits, refill and recovery can consume the reply.
      async Task<string> VerifiedFileAnswer(){
        if(agent==null||QueryState!=ProjectRead.Matched)return UnverifiedProject();
        string body=answer.Replace(CommandChoice.Exact,"").Trim();
        CommandChoice.ReadEnough(ref body);
        int note=body.IndexOf(Discussion.ExplainTag,StringComparison.Ordinal);
        if(note>=0)body=body.Substring(0,note).Trim();
        var lines=CommandChoice.Split(ref body);
        if(lines==null)CommandField.ExtractPurpose(ref body);
        purpose="文件搜索";
        var verified=await Task.Run(()=>agent.VerifiedFiles(lines??new[]{body},prompt,ct),ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        if(verified.Length==0)return UnverifiedProject();
        if(chat?.CanChoose==true)SetChoices(CommandChoice.Fit(verified,paged));
        return Finish(verified[0].Value,agent.Evidence);
      }
    }
  }
}
