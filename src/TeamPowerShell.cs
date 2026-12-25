using System;
using System.Collections.Generic;
using System.Linq;
using System.Management.Automation.Language;
using System.Threading;

namespace EeveeIme {
  internal static class TeamPowerShell {
    internal const string Rules=
      "Windows PowerShell 5.1。每份只写一个单行函数 function 模块ID { param([hashtable]$State) ... }，" +
      "语句以分号分开，不能有注释、换行、反引号续行或函数外代码。共享表从空表开始，键名、类型和单位严格遵循约定。" +
      "入口由系统调用，负责初始化并直接或间接调用全部其他模块。跨模块只直接写 模块ID $State，不要使用动态调用、额外参数或复制表。";

    static bool IsState(Ast node)=>node is VariableExpressionAst variable&&!variable.Splatted&&
      variable.VariablePath.UserPath.Equals("State",StringComparison.OrdinalIgnoreCase)&&variable.VariablePath.IsUnscopedVariable;

    static string Validate(string id,string source,Dictionary<string,int> names,List<int> edges){
      if(!TerminalCommand.SingleLine(source)||TerminalShell.HasDirective(source))return "应为不含指令的单行函数，语句之间用分号";
      var root=Parser.ParseInput(source,out var tokens,out var errors);
      if(errors.Length>0)return "PowerShell 第 "+errors[0].Extent.StartColumnNumber+" 列 "+errors[0].ErrorId;
      if(tokens.Any(t=>t.Kind==TokenKind.Comment)||root.EndBlock?.Statements.Count!=1||
         !(root.EndBlock.Statements[0] is FunctionDefinitionAst fn)||fn.Extent.Text!=source||fn.Name!=id||
         fn.IsFilter||fn.IsWorkflow||fn.Parameters?.Count>0)return "只允许一个同名函数 function "+id+" { param([hashtable]$State) ... }";
      var args=fn.Body.ParamBlock?.Parameters;
      if(args?.Count!=1||!IsState(args[0].Name)||args[0].DefaultValue!=null||
          args[0].Attributes.Count!=1||!(args[0].Attributes[0] is TypeConstraintAst type)||
          !type.TypeName.FullName.Equals("hashtable",StringComparison.OrdinalIgnoreCase))
        return "参数必须完全符合 param([hashtable]$State)";
      foreach(FunctionDefinitionAst nested in fn.Body.FindAll(x=>x is FunctionDefinitionAst,true))
        if(names.ContainsKey(nested.Name))return "不能重新定义协作函数 "+nested.Name;
      foreach(CommandAst call in fn.Body.FindAll(x=>x is CommandAst,true)){
        if(!names.TryGetValue(call.GetCommandName()??"",out int to))continue;
        if(call.InvocationOperator!=TokenKind.Unknown||call.CommandElements.Count!=2||!IsState(call.CommandElements[1]))
          return "跨模块调用请直接写 "+call.GetCommandName()+" $State";
        edges.Add(to);
      }
      return null;
    }

    internal static string Assemble(string[] ids,string[] sources,int limit,CancellationToken ct,out string error,out int index){
      var names=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
      var edges=new List<int>[ids.Length];
      for(int i=0;i<ids.Length;i++)names.Add(ids[i],i);
      for(int i=0;i<ids.Length;i++){
        ct.ThrowIfCancellationRequested();
        error=Validate(ids[i],sources[i],names,edges[i]=new List<int>());
        if(error!=null){index=i;return null;}
      }
      var used=new HashSet<int>();
      void Visit(int i){if(used.Add(i))foreach(int next in edges[i])Visit(next);}
      Visit(0);
      if(used.Count<ids.Length){
        index=0;error="入口没有调用 "+string.Join("、",ids.Where((s,i)=>!used.Contains(i)))+"，请按约定接入";return null;
      }
      string result="& { "+string.Join("; ",sources)+"; "+ids[0]+" @{} }";
      index=-1;error=result.Length>limit?"合并后的命令超过 "+limit+" 字符，请调整命令上限":null;
      return error==null?result:null;
    }
  }
}
