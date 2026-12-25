using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // A model can describe a payload, never choose a window or request execution.
  // Only ordinary text commands accept these types. TSF scope, protected fields,
  // address validation and explicit chat take precedence outside this parser.
  internal sealed class InputPlan {
    internal const string Rules=
      "\n对任意应用先独立判断两件事。第一，结合系统控件类型、当前焦点和可见选区推断具体输入位置，区分同一软件中的编辑器、搜索、命名、属性、聊天等。"+
      "第二，结合用户当下的目的判断要填的成品类型。不能只凭软件名决定。无截图时不可假装看到了界面。"+
      "仅当应制作可直接填入的结构化成品时，用下面一种格式代替单值、聊天、解释和多候选格式。保留必要的上文决策标记，随后单独一行标记，再换行给一份完整原文。"+
      "代码编辑器中的源代码用 [[EEVEE_INPUT:CODE]]，表格区域用 [[EEVEE_INPUT:TABLE]] 加制表符分列和换行分行，公式栏用 [[EEVEE_INPUT:FORMULA]]，"+
      "JSON、配置或其他有严格排版的多行编辑区用 [[EEVEE_INPUT:BLOCK]]。必须保留所有换行、缩进和符号，不能省略中段、给操作步骤或包 Markdown 代码围栏。"+
      "知道要做什么但不确定当前控件能否容纳该成品时用 [[EEVEE_INPUT:PREVIEW]] 加完整内容，只有预览。意图不明沿用澄清规则。"+
      "普通文案、聊天、翻译、数值、名称、搜索、地址栏、选区替换继续使用各自原有规则。不要把要求解释代码或讨论公式当作要填入代码。";
    internal readonly string Kind,Body;
    internal InputPlan(string kind,string body){Kind=kind;Body=body;}
    internal string Label=>Kind=="CODE"?"源代码":Kind=="TABLE"?"表格数据":Kind=="FORMULA"?"公式":Kind=="BLOCK"?"多行内容":"内容预览";
    // Metadata never includes user text, titles, URLs or raw accessibility IDs.
    internal static string EditorHint(string id,string cls,bool document){
      var s=(id??"")+" "+(cls??"");
      if(Regex.IsMatch(s,@"\b(?:scintilla|monaco[-_ ]?editor|code[-_ ]?(?:editor|mirror)|ace_editor|vseditpane|sourceeditor)\b",RegexOptions.IgnoreCase))
        return "代码编辑器";
      if(Regex.IsMatch(s,@"\b(?:formula[-_ ]?(?:bar|input)|fxbar)\b",RegexOptions.IgnoreCase))return "公式栏";
      return document?"文档区域":null;
    }

    static readonly Regex header=new Regex(@"\A\[\[EEVEE_INPUT:(CODE|TABLE|FORMULA|BLOCK|PREVIEW|BLENDER)\]\][ \t]*\r?\n");
    static readonly Regex field=new Regex(@"\A\[\[EEVEE_FIELD[:：]([\p{L}\p{Nd}]{2,12})\]\][ \t]*\r?\n");
    internal static InputPlan Read(string raw){
      var text=(raw??"").TrimStart();
      var m=header.Match(text);
      if(!m.Success){
        if(text.StartsWith("[[EEVEE_INPUT",StringComparison.Ordinal))
          throw new InvalidOperationException("没有识别出完整的输入类型，请重新生成");
        // Recover a multiline answer with a legacy single-value label.
        // Do not split choices, convert URLs or grant edit rights.
        m=field.Match(text);
        if(!m.Success){
          if(text.StartsWith("```",StringComparison.Ordinal)&&text.EndsWith("\n```",StringComparison.Ordinal))
            return new InputPlan("PREVIEW",Unfence(text));
          return null;
        }
        var body=text.Substring(m.Length);
        if(body.Contains("[[EEVEE_")||body.Length<=300&&!body.Contains("\n"))return null;
        return new InputPlan("PREVIEW",body);
      }
      var value=text.Substring(m.Length);
      if(string.IsNullOrWhiteSpace(value)||value.Any(c=>char.IsControl(c)&&c!='\r'&&c!='\n'&&c!='\t'))
        throw new InvalidOperationException("没有收到可用的正文，请重新生成");
      if(value.Contains("[[EEVEE_"))return new InputPlan("PREVIEW",value);
      return new InputPlan(m.Groups[1].Value,Unfence(value));
    }
    internal static string Unfence(string value){
      var text=value.Trim();
      if(!text.StartsWith("```",StringComparison.Ordinal)||!text.EndsWith("\n```",StringComparison.Ordinal))return value;
      int start=text.IndexOf('\n')+1;
      if(start==0||text.Length<=start+4||start>42)return value;
      var inner=text.Substring(start,text.Length-start-4).TrimEnd('\r');
      return inner.Contains("```")?value:inner;
    }
    internal bool NeedsPreview(bool longText,bool positioned){
      return Kind=="PREVIEW"||Kind=="TABLE"||Kind=="BLENDER"||Body.Contains("\t")||
        Body.Length>(longText?Writing.Limit:Writing.ResultLimit)||
        !positioned||
        Kind=="FORMULA"&&(Body.IndexOfAny(new[]{'\r','\n'})>=0||!Body.StartsWith("=",StringComparison.Ordinal));
    }
  }
}
