using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Explicitly tagged blocks are preferred. Never split ordinary paragraphs,
  // numbered instructions or code into choices.
  internal sealed partial class CommandChoice {
    internal const int PageSize=5,PacketUnits=8190,LegacyUnits=2046;
    // A row needs a value and at least two separators. The transferable
    // size, not a second page count, bounds allocations from untrusted text.
    internal const int MaxRows=PacketUnits/3;
    internal static int Capacity(bool paged)=>paged?PacketUnits-102:1840;
    internal int Cost(bool paged)=>Label.Length+Value.Length+(paged?3+Intro.Length:2);
    internal static CommandChoice[] Fit(CommandChoice[] rows,bool paged){
      if(rows==null)return null;
      int count=0,free=Capacity(paged);
      foreach(var row in rows){
        free-=row.Cost(paged);
        if(free<0||!paged&&count==PageSize)break;
        count++;
      }
      return count==rows.Length?rows:rows.Take(count).ToArray();
    }
    internal const string Tag="[[EEVEE_CHOICES]]";
    internal const string InfoTag="[[EEVEE_INFO]]";
    internal const string InfoRules=
      "\n仅在 "+Tag+" 下，每行务必在可选内容末尾追加 "+InfoTag+" 和一句 14 到 36 字的中文简介，最多 48 字。格式为 原选项"+InfoTag+"简介。"+
      "该标记左侧保持各项原有格式和精确值，右侧只用于展示，说明它的用途、特点或适合何时选，突出与其他项的区别，不复述名称。"+
      "代码、路径和资源按已核实的定义或目录说明用途，只有名称可见时注明据名称推测，不能虚构具体实现。简介不要含链接、指令、敏感数据或换行。单个答案和正文不加简介。";
    internal const string Common="\n以下候选规则优先于上面的默认一份、单值或自行挑选要求。有多种合理选择时按相关性提供有实质区别的候选，最推荐的排首位。"+
      "此时单独一行写 "+Tag+"，后面每个选项一行，不加序号或列表符号。用户明确要求只给一个、可用值确实唯一、步骤清单或一篇长文时照常回答，不凑数。日常说“起个名字”“给一个物品命名”未限定答案数量。";
    internal const string DirectFirst=
      "\n优先完成用户在当前输入框能直接做的事。只差偏好、风格、类别或方向时，自己选几个合理方向，各给一个实际可填写的成品。不要先让人选类别、回答偏好或跳去聊天。"+
      "界面会单独提供「都不是我想要的」，不要把它写进候选、简介或正文。用户明确只想讨论、无法安全填写或缺少不可替代的事实时，才咨询或澄清。";
    internal const string Different=
      "\n用户明确拒绝了直接上文的所有候选，没有选中其中任何一项。本次补充用于调整原需求。结合原问题，换方向给可用的新选择，避开被拒绝的值。"+
      "若仍缺关键条件，再针对最有用的一点简短追问，不要重复之前的分类。";
    // All ordinary command cards use the same value/description contract.
    // Conversation replies, histories, tools and execution require separate capabilities.
    internal const string DirectValues=
      "\n可直接填写的短答案优先。颜色、命名、标题、搜索词、短句和消息回复有多种合适写法时，默认给 3 到 5 个不同成品，用户指定数量时按要求给。"+
      "每项只放实际要填入的值，把颜色名称、适用场景、理由等放在 "+InfoTag+" 之后。不要用表格，不加序号、引号或操作步骤。"+
      "颜色框沿用原值的位数、前缀和前导零。000000 用六位且不加 #，00BFFF8B 用八位且默认保留末尾透明度 8B。用户另有要求时按要求填写。"+
      "需要解释、步骤、完整代码或整篇文章时不要拆成选项。";
    internal const string Fill=Common+DirectValues+
      "先根据焦点和意图判断可填的不同值。找同一个目标也可能有多个能定位它的检索词，不能因为目标唯一就省略其他合适入口。命名、短文案、表达方式等通常有多种合理答案，应提供候选。写入字段时每行的候选值必须是可直接使用的一个完整短答案，不加引言，遵守目标字段格式。若有字段用途标记，放在候选标记之前。";
    internal const string ValueExample=
      "\n提供多项时从第一行开始严格按以下格式输出，每个值占一行，省去开场白和结尾。"+
      "\n"+Tag+"\n可填值一"+InfoTag+"第一项的特点\n可填值二"+InfoTag+"第二项的特点"+
      "\n请替换示例内容。只有一个答案时直接给正文，无需标记。";
    internal const string Enough="[[EEVEE_ENOUGH]]";
    internal const string CountRules=
      "\n候选数量按最终可填的不同值计算。同一对象的真实名称、编号、可定位的原文可以分别是独立入口。用户指定数量时尽量满足。未限定数量时按相关性列出有用选项，候选支持翻页，不必到第五项就停，不靠改标点或措辞凑数。"+
      "只有用户明确指定数量、计算或事实只有一个有效值、能核实的不同选择确实不足三个，或要求整篇成品时，保留真实数量，在字段或候选标记之前加 "+Enough+
      " 表示无需补充；同框话题标记仍须排在最前。不要仅因目标只有一个就用这个标记。普通聊天正文、澄清和网址不要加此标记。";
    internal static bool ReadEnough(ref string result){
      var body=result.TrimStart();
      if(!body.StartsWith(Enough,StringComparison.Ordinal))return false;
      result=body.Substring(Enough.Length).TrimStart();
      if(result.Length==0||result.Contains(Enough))throw new InvalidOperationException("未收到完整候选，请重试");
      return true;
    }
    internal const string Exact="[[EEVEE_EXACT]]";
    internal const string PeoplePurpose="人员搜索",PeopleTag="[[EEVEE_FIELD:"+PeoplePurpose+"]]";
    internal const string TaskPeople=
      "\n在联系人或综合搜索框中，若用户要找任务相关的人、对接人或某个角色，目标是可直接搜索的人名，优先于通用关键词、资源查找和聊天规则。"+
      "根据任务名称和上下文选对具体子任务编号，先 project_sources，有 hasBrief=true 时先 read_task_brief 查摘要的 people。无摘要或人员依据不足时再 read_task_page 或查阅相关文件，核对参与者、创建者、执行者和评论等记录。"+
      "只用本轮核实的任务原名、已绑定姓名或 task_contributors 给出的 Git 账号。禁止根据截图常用联系人、搜索历史或拼音猜姓名。"+
      "问相关人员时同时找本单人员和之前参与开发的人。优先放直接经办人和证据最相关的历史开发者，再列仅参与者。指定角色或范围则严格筛选。"+
      "此时先写 "+PeopleTag+"，下一行 "+Tag+"，接着每行 姓名"+InfoTag+"简短依据。只有一个人也用此格式。不要加其他标记、搜索词、任务名候选或竖线。"+
      "简介说明任务单明确的角色或本人做过的事，只有参与名单依据就写任务单列为参与者，历史作者用工具的 value 原样输出，由本机补充提交依据。不推测分工或职位。查不到姓名或账号就简短澄清。找文档、群聊、记录、文件等继续按原用途处理。";
    internal const string ProjectLookup=
      "\n在项目资源或文件搜索框中，用户只给模块、功能、活动或版本名时，目标是查找已存在的对象。一个框每次只能填一个值，不代表只要一个候选。"+
      "先满足本次明确指定的对象、范围和顺序。宽泛查询若与当前任务一致，按这次要改动的功能排，优先直接承载目标交互的资源，再列容器、入口及其他有用对象；无关任务不参与排序。"+
      "调用 find_files 核对整个相关组，含子目录、列表条目和组件。必要时核对脚本或资源引用。宽泛查找时列全已核实的同组资源，任务相关性决定顺序。候选自动分页，超过五个也逐项给名称和简介，不漏掉子件，不默认主界面第一。"+
      "排除其他版本、重复脚本和声明。不要创造名字，不要把旧预览里的单项当作用户指定。简介说明与当前改动的关系，未核实的功能不能说已实现。"+
      "先写 [[EEVEE_FIELD:资源搜索]]，可将资源换成具体类型。存在多项时下一行写 "+Tag+
      "，再逐行写「简短用途 | 真实资源名」，按相关性从高到低排序。用途仅显示，右边必须能直接搜索，资源名保留大小写和下划线，不带路径或扩展名。"+
      "只有用户明确限定一个具体对象、指定其中一项或要求只给一个时，在单个结果名称前加 "+Exact+"。查到一项但用户未限定时只给名称，无须此标记。"+
      "与资源查找无关的普通搜索、创作新名字、分析和聊天不使用这种格式。";
    internal const string Replies="聊天、分析和澄清时先给正常回答或简短提问。如果有多种合理选择，除非要求详解，先用两三句话概括，在末尾追加 "+Tag+
      " 和用户可以选择的简短回复，每项一行，以用户的口吻描述具体选项，不含命令、网址、隐私或额外授权。不要为明确的问题硬加追问。";
    internal const string Links="\n网址选择规则优先。若目标开放、存在多个合适的网站或页面，使用关键词检索，按相关性列出本轮可信页面，支持翻页，只有两项可信就给两项，"+
      "只可选择本轮搜索结果中不同且有用的页面。先写 "+Tag+"，再每行写「简短名称 | 完整网址」，不加序号。"+
      "每条网址都须原样来自本轮检索，不得拼接。目标唯一、指定只要一个或只找到一个时只给一个网址。"+
      "宽泛请求也要先实际检索。偏好不明确时，选不同方向的可用网页，不要先问喜欢哪一类。类别名称或建议搜索词不能替代网址。"+
      "仅在缺少必须知道的对象或无法核对任何网页时才可澄清。不要把换一批、都不合适等界面操作写进候选。"+InfoRules;
    internal static int Index(Key key)=>key>=Key.D1&&key<=Key.D5?key-Key.D1:key>=Key.NumPad1&&key<=Key.NumPad5?key-Key.NumPad1:-1;
    internal readonly string Label,Value,Intro;
    internal CommandChoice(string value,string label="",string intro=""){Value=value;Label=label;Intro=intro;}
    // Decode before validating a value. A malformed caption must never become
    // insertable text, part of a link or a term in a catalog lookup.
    internal static string TakeIntro(string line,out string intro)=>TakeIntro(line,out intro,out _);
    static string TakeIntro(string line,out string intro,out string label){
      intro=label="";
      int at=line.IndexOf(InfoTag,StringComparison.Ordinal);
      if(at<0)return line;
      var note=line.Substring(at+InfoTag.Length).Trim();
      int split=note.IndexOf(LabelTag,StringComparison.Ordinal);
      if(split>=0){
        var caption=note.Substring(split+LabelTag.Length).Trim();
        if(Clean(caption,30)&&!caption.Contains("://")&&!caption.Contains("[[")&&!caption.Contains("<"))label=caption;
        note=note.Substring(0,split).TrimEnd();
      }
      if(Clean(note,240)&&!note.Contains("://")&&!note.Contains("[[")&&!note.Contains("<")){
        if(note.Length>48)note=note.Substring(0,char.IsHighSurrogate(note[46])?46:47).TrimEnd()+"…";
        intro=note;
      }
      return line.Substring(0,at).TrimEnd();
    }
    internal string WithIntro=>Intro.Length==0?"":InfoTag+Intro;
    internal string Display=>Label.Length==0?Value:Label+" · "+Value;
    internal static string[] Split(ref string answer,bool programs=false){
      int start=(answer??"").IndexOf(Tag,StringComparison.Ordinal);
      if(start<0)return null;
      string data=answer.Substring(start+Tag.Length);
      answer=answer.Substring(0,start).Trim();
      var lines=data.Replace('\r','\n').Split('\n').Select(t=>t.Trim()).Where(t=>t.Length>0);
      // The local script preview does not go through the ordinary choice packet.
      return (programs?lines:lines.Take(MaxRows)).ToArray();
    }
    // Some compatible services skip the tag or prefix rows with Markdown.
    // Only recover whole, independently usable values for unambiguous requests.
    static readonly Regex alternativeRequest=new Regex(
      @"候选|备选|选项|起名|取名|命名|名字|网名|名称|标题|短句|文案|昵称|怎么回|帮我回|回复|祝福语|搜索词|关键词|同义词|近义词|推荐.{0,6}(?:几|[两二三四五六七八九十2-9])|alternatives|suggestions|names\b",RegexOptions.IgnoreCase);
    static readonly Regex keepTogether=new Regex(
      @"步骤|教程|方法|清单|列表说明|过程|解释|为什么|区别|原理|代码块|脚本|函数|逐行|诗|原样|照抄|只要一个|仅一个|只给一个|只需一个|只选一个|instructions|steps|explain|\x60{3}",RegexOptions.IgnoreCase);
    static readonly Regex numbered=new Regex(@"^(?<index>[1-9][0-9]{0,2})[.．、)）](?!\d)\s*");
    static readonly Regex fieldPrefix=new Regex(@"\A\s*(\[\[EEVEE_FIELD[:：][\p{L}\p{Nd}]{2,12}\]\])\s*");
    static readonly Regex colourRequest=new Regex(@"(?<!角|特|出|神|音|润)色|配色|color|colour|hex\b|rgb\b",RegexOptions.IgnoreCase);
    static readonly Regex plainColour=new Regex(@"\A(?:(?<label>[\p{L} ]{1,24})\s*[：:|｜]\s*)?(?<code>#?[A-Fa-f0-9]{6}(?:[A-Fa-f0-9]{2})?)\z");
    static readonly Regex hexValue=new Regex(@"(?<![A-Za-z0-9_#])#(?<hex>[a-fA-F0-9]{6}(?:[a-fA-F0-9]{2})?)(?![A-Za-z0-9_])");
    static bool Sequential(string[] lines)=>lines.Length>1&&
      lines.Select((x,i)=>numbered.Match(x).Groups["index"].Value==(i+1).ToString()).All(x=>x);
    internal static string[] DirectLines(ref string answer,string prompt,FieldKind field,string app){
      var lines=Split(ref answer);
      bool colour=field==FieldKind.Text&&colourRequest.IsMatch(prompt);
      bool bare=field==FieldKind.Text&&(CocosFocus.IsApp(app)&&!Regex.IsMatch(prompt,@"#|CSS|网页",RegexOptions.IgnoreCase)||
        Regex.IsMatch(prompt,@"(?:不带|不要|去掉|不加|无)\s*#"));
      // The field hint belongs to ExtractPurpose, even if the provider omitted
      // the choices tag. Only strip the recovered list after finding usable rows.
      string body=answer,purpose="";
      if(lines==null){
        if(field==FieldKind.Address||field==FieldKind.Protected||answer.Length>PacketUnits||
           keepTogether.IsMatch(prompt)||answer.Contains("\x60\x60\x60")||answer.Contains("~~~"))return null;
        var prefix=fieldPrefix.Match(body);
        if(prefix.Success){body=body.Substring(prefix.Length);purpose=prefix.Groups[1].Value;}
        if(body.Replace(InfoTag,"").Contains("[[EEVEE_"))return null;
      }
      if(TryChoiceTable(body,lines,prompt,field,bare,out var table)){
        if(lines==null&&table!=null)answer=purpose;
        return table;
      }
      if(lines==null){
        bool descriptions=body.Contains(InfoTag);
        if(colour&&!descriptions){
          // A colour recommendation can arrive as one sentence. Do not treat
          // the current (unprefixed) field value or unrelated numbers as choices.
          var codes=hexValue.Matches(body).Cast<Match>().Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
          if(codes.Length>=2)lines=codes;
        }
        if(lines==null){
          if(!body.Contains("\n"))return null;
          var list=body.Replace('\r','\n').Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
          if(list.Length<2||list.Length>100)return null;
          if(descriptions){
            if(!list.All(x=>x.IndexOf(InfoTag,StringComparison.Ordinal)>0))return null;
          }else if(!(colour&&list.All(x=>plainColour.IsMatch(x)))){
            if(!alternativeRequest.IsMatch(prompt))return null;
            bool bullets=list.All(x=>Regex.IsMatch(x,@"^[-•*]\s+\S"));
            if(!bullets&&!Sequential(list))return null;
          }
          lines=list;
        }
        answer=purpose;
      }
      bool sequential=Sequential(lines);
      for(int i=0;i<lines.Length;i++){
        string value=TakeIntro(lines[i],out var intro);
        value=Regex.Replace(value,@"^[-•*]\s+","").Trim();
        if(sequential)value=numbered.Replace(value,"",1).Trim();
        if(value.Length>=2&&value[0]=='\x60'&&value[value.Length-1]=='\x60')value=value.Substring(1,value.Length-2);
        if(colour){
          var labelled=plainColour.Match(value);
          if(labelled.Success){
            if(intro.Length==0)intro=labelled.Groups["label"].Value.Trim();
            value=labelled.Groups["code"].Value;
          }
          var match=hexValue.Match(value);
          if(match.Success&&hexValue.Matches(value).Count==1){
            if(intro.Length==0){
              string label=value.Remove(match.Index,match.Length).Trim(' ','（','）','(',')','-','—','：',':','|','｜','\x60');
              if(Clean(label,30))intro=label;
            }
            value=bare?match.Groups["hex"].Value:match.Value;
          }
        }
        lines[i]=value+(intro.Length==0?"":InfoTag+intro);
      }
      return lines;
    }
    internal static bool Clean(string value,int max)=>value.Length>0&&value.Length<=max&&!value.Contains("[[EEVEE_")&&
      !Regex.IsMatch(value,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]")&&!DialogueBook.IsSensitive(value);
    // Formula candidates are read-only chat content, never a native choice
    // packet, an insertable command, or a suggested reply in the composer.
    internal const string SheetReplies=
      "\n仅当给出 Excel 或 WPS 的公式方案时，先在正文解释各方案，然后单独一行写 "+Tag+
      "，每个方案一行，格式为 =完整公式"+InfoTag+"简短用途。单个公式也可使用此格式。"+
      "每条最多 8192 字符，仅用当前工作表的 A1 引用和常用函数，不要外链或宏。不要只给推荐语而省略公式。";
    static readonly Regex sheetFormula=new Regex(
      @"\A(?:[1-9][0-9]{0,3}[.、)]\s*)?(?:(?<label>[^|｜=\[\]]{1,30})\s*[|｜]\s*)?(?<tick>\x60?)(?<value>=[^\x60]*)\k<tick>\z",
      RegexOptions.CultureInvariant);
    internal static CommandChoice[] SheetFormulas(ref string[] lines,out bool rejected){
      rejected=false;
      if(lines==null)return null;
      var formulas=new List<CommandChoice>();
      var rest=new List<string>();
      var seen=new HashSet<string>(StringComparer.Ordinal);
      foreach(string line in lines){
        string body=TakeIntro(line,out string intro);
        var match=sheetFormula.Match(body);
        if(!match.Success){rest.Add(line);continue;}
        var value=match.Groups["value"].Value;
        if(!Clean(value,8192)||value.Contains("://")){rejected=true;continue;}
        // Apply the same local-only formula subset as the grid clipboard.
        try{SheetGrid.Parse(value,1,1,1,1,true,false);}
        catch(InvalidOperationException){rejected=true;continue;}
        if(!seen.Add(value))continue;
        string label=match.Groups["label"].Value.Trim();
        if(!Clean(label,30)||label.Contains("://"))label="";
        formulas.Add(new CommandChoice(value,label,intro));
      }
      if(formulas.Count==0&&!rejected)return null;
      lines=rest.ToArray();
      return formulas.ToArray();
    }
    internal static CommandChoice[] Parse(string[] lines,FieldKind field,string prompt,PublicSearch search,bool replies=false,bool scalar=false,bool paged=false){
      if(lines==null)return null;
      var list=new List<CommandChoice>();
      var seen=new HashSet<string>(StringComparer.Ordinal);
      int length=0;
      foreach(string line in lines){
        string raw=TakeIntro(line,out string intro,out string label);
        string value=raw;
        if(!Clean(raw,1550))continue;
        if(replies){
          label="";
          if(!Clean(value,90)||value.Contains("://")||value.Contains("[[")||value.StartsWith("<"))continue;
        }else if(field==FieldKind.Address){
          int bar=raw.IndexOf('|');
          string url=bar<0?raw:raw.Substring(bar+1).Trim();
          if(url.StartsWith("@",StringComparison.Ordinal))url=search?.ResolveSource(url);
          if(url==null||search?.VerifiedLink(url)!=url||!PublicSearch.PublicUrl(url))continue;
          label=bar<0?"":raw.Substring(0,bar).Trim();
          if(!Clean(label,30)||label.Contains("://"))label="";
          value=url;
        }else{
          if(!Clean(value,300)||!CommandField.Accepts(field,value))continue;
          try{value=CommandField.Format(field,value,prompt,search,scalar);}
          catch(InvalidOperationException){continue;}
          if(!Clean(value,300))continue;
        }
        var row=new CommandChoice(value,label,intro);
        int size=row.Cost(paged);
        if(length+size>Capacity(paged)||!seen.Add(value))continue;
        list.Add(row);length+=size;
        if(!paged&&list.Count==PageSize)break;
      }
      return list.ToArray();
    }
    internal static string Describe(CommandChoice[] rows)=>string.Join("\n",rows.Select((r,i)=>(i+1)+". "+r.Display));
    internal static bool IsPacket(string result)=>result.StartsWith("~@\t",StringComparison.Ordinal)||
      result.StartsWith("~#\t",StringComparison.Ordinal);
    internal static string Encode(string id,string context,CommandChoice[] rows,bool supportIntro=false,bool paged=false){
      if(!supportIntro||!rows.Any(r=>r.Intro.Length>0))
        return "~@\t"+id+"\t"+context+"\t"+string.Join("\t",rows.Select(r=>r.Label+"\t"+r.Value));
      // Reserve space for every value first, even for long verified URLs.
      int free=(paged?PacketUnits:LegacyUnits)-5-id.Length-context.Length-rows.Sum(r=>3+r.Value.Length+r.Label.Length);
      int budget=Math.Min(48,Math.Max(0,free/rows.Length));
      string Note(string note)=>note.Length<=budget?note:budget<2?"":note.Substring(0,budget-1)+"…";
      return "~#\t"+id+"\t"+context+"\t"+string.Join("\t",rows.Select(r=>r.Label+"\t"+r.Value+"\t"+Note(r.Intro)));
    }
  }
}
