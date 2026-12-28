using System;
using System.Management.Automation.Language;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Parse text only. No runspace, command discovery, expansion, script invocation
  // or Add-Type call. A shell we cannot identify is not a syntax error.
  internal static class TerminalShell {
    static bool Is(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static readonly Regex scriptStart=new Regex(@"\A(?:\$[\w:]+\s*=|(?:foreach|for|while|if|switch|param)\s*\(|(?:try|do)\s*\{)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex cmdlet=new Regex(@"\A(?:[\w.]+\\)?[A-Za-z]+-[A-Za-z][A-Za-z0-9]*\z");
    static readonly Regex cmdName=new Regex(@"(?:\A|[\\/])cmd(?:\.exe)?\z",RegexOptions.IgnoreCase);
    static readonly Regex shellName=new Regex(@"(?:\A|[\\/])(powershell|pwsh)(?:\.exe)?\z",RegexOptions.IgnoreCase);
    static readonly Regex commandFlag=new Regex(@"\A[-/](?:c|command)\z",RegexOptions.IgnoreCase);
    // Some directives can trigger module or DSC resource discovery during parsing.
    static readonly Regex directive=new Regex(@"#\s*requires\b|\busing\s+(?:module|assembly)\b|\b(?:configuration\s+[\w$]|Import-DscResource\b)",RegexOptions.IgnoreCase);

    internal static bool HasDirective(string text)=>directive.IsMatch(text);
    internal static bool LooksPowerShell(string command){
      if(string.IsNullOrWhiteSpace(command)||command.Length>TerminalCommand.Limit)return false;
      var line=command.Trim();
      if(Is(line,"NONE")||directive.IsMatch(line))return false;
      return LooksPowerShell(line,Parser.ParseInput(line,out _,out _));
    }

    // In an explicit script context, also allow common aliases, .NET
    // expressions and literal file paths. An arbitrary bare command name
    // could just as easily be the start of a prose response.
    internal static bool ExplicitScript(string command){
      if(!TerminalPayload.ValidScript(command)||directive.IsMatch(command))return false;
      var root=Parser.ParseInput(command,out _,out _);
      var lines=root.EndBlock?.Statements;
      if(lines==null||lines.Count==0||!(lines[0] is PipelineAst pipe)||pipe.PipelineElements.Count==0)return false;
      if(pipe.PipelineElements[0] is CommandExpressionAst expression)
        return !(expression.Expression is StringConstantExpressionAst);
      if(!(pipe.PipelineElements[0] is CommandAst call))return false;
      var name=call.GetCommandName()??"";
      return name.StartsWith(@".\",StringComparison.Ordinal)||name.StartsWith(@"..\",StringComparison.Ordinal)||
        System.IO.Path.IsPathRooted(name)||Regex.IsMatch(name,@"\A(?:cls|echo|ls|dir|cd|pwd|gci|gc|cat|iex|mkdir|sleep|start|sal|set|sc|gps|ps|sort|select|where|foreach)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }

    // Ordinary prose also parses as a native command. Look only at the first
    // statement and its pipeline, never at examples inside arguments or strings.
    // Keep recognizable but broken scripts eligible for preflight repair.
    static bool LooksPowerShell(string line,ScriptBlockAst root){
      if(scriptStart.IsMatch(line)||root.ParamBlock!=null||root.BeginBlock!=null||root.ProcessBlock!=null)return true;
      var statements=root.EndBlock?.Statements;
      if(statements==null||statements.Count==0)return false;
      var first=statements[0];
      if(first is AssignmentStatementAst||first is FunctionDefinitionAst||first is TypeDefinitionAst||
         first is IfStatementAst||first is LoopStatementAst||first is SwitchStatementAst||first is TryStatementAst)return true;
      if(!(first is PipelineAst pipe))return false;
      while(pipe.PipelineElements.Count==1&&pipe.PipelineElements[0] is CommandExpressionAst grouped&&
            grouped.Expression is ParenExpressionAst paren&&paren.Pipeline is PipelineAst inner)pipe=inner;
      foreach(var stage in pipe.PipelineElements){
        if(stage is CommandAst call){
          var name=call.GetCommandName()??"";
          if(shellName.IsMatch(name)||cmdName.IsMatch(name))return false;
          if(cmdlet.IsMatch(name)||call.InvocationOperator==TokenKind.Ampersand||call.InvocationOperator==TokenKind.Dot||
             (name=="%"||name=="?")&&call.CommandElements.Count>1&&call.CommandElements[1] is ScriptBlockExpressionAst)return true;
        }else if(stage is CommandExpressionAst value){
          var expr=value.Expression;
          if(expr.Extent.Text.StartsWith("$",StringComparison.Ordinal)||expr is MemberExpressionAst||expr is ConvertExpressionAst||
             expr is HashtableAst||expr is ArrayExpressionAst||expr is BinaryExpressionAst range&&range.Operator==TokenKind.DotDot)return true;
        }
      }
      return false;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern IntPtr CommandLineToArgvW(string line,out int count);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    // Use the Windows argument decoder. Replacing backslashes by hand would
    // change the embedded C# strings we need to check, especially before quotes.
    static string Wrapped(string line,out bool modern){
      modern=false;
      var argv=CommandLineToArgvW(line,out int count);
      if(argv==IntPtr.Zero)return null;
      try{
        string Arg(int n)=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,n*IntPtr.Size));
        var shell=shellName.Match(Arg(0));
        if(!shell.Success)return null;
        modern=Is(shell.Groups[1].Value,"pwsh");
        for(int i=1;i<count;i++){
          var arg=Arg(i);
          if(Is(arg,"-File")||Is(arg,"-EncodedCommand"))break;
          if(!commandFlag.IsMatch(arg))continue;
          if(++i==count)return "";
          var script=new StringBuilder(Arg(i));
          // Do not feed a second CMD command or a redirection into the PS parser.
          for(i++;i<count;i++){
            var next=Arg(i);
            if(next=="&"||next=="&&"||next=="||"||next=="|"||next.Contains(">")||next.Contains("<"))break;
            script.Append(' ').Append(next);
          }
          return script.ToString();
        }
        return null;
      }finally{LocalFree(argv);}
    }

    // Unlike diagnostic extraction, saving a script must account for every
    // argument and every CMD operator. Require a single literal argument whose
    // contents survive Windows decoding unchanged. Leave complex quoting,
    // percent/delayed expansion, extra switches and pwsh to conversion.
    static readonly Regex literalWrapper=new Regex(
      @"\A(?:powershell(?:\.exe)?|""powershell(?:\.exe)?"") +(?:-NoProfile +)?-(?:Command|c) +"+
      @"(?:""(?<body>[^""%!^]*)""|(?<body>\w[\w.-]*))\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    internal static bool TryScriptBody(string command,out string body){
      body=null;
      if(!TerminalCommand.SingleLine(command))return false;
      var line=command.Trim(' ');
      var match=literalWrapper.Match(line);
      if(!match.Success)return false;
      var script=Wrapped(line,out _);
      if(string.IsNullOrWhiteSpace(script)||script!=match.Groups["body"].Value)return false;
      var trimmed=script.Trim();
      if(trimmed.StartsWith("-",StringComparison.Ordinal)||Is(trimmed,"NONE"))return false;
      body=script;
      return true;
    }

    internal static string Check(string host,string command,Action<string> addCSharp)=>Check(host,command,addCSharp,out _);
    internal static string Check(string host,string command,Action<string> addCSharp,out string scope,Action<ScriptBlockAst> parsed=null){
      scope=null;
      if(string.IsNullOrWhiteSpace(command)||command.Length>TerminalCommand.Limit)return null;
      string line=command.Trim();
      if(host=="Windows PowerShell"||host=="PowerShell 7")
        return PowerShell(line,host=="PowerShell 7",addCSharp,out scope,parsed:parsed);
      if(host!="CMD"&&host!="终端")return null;
      string wrapped=Wrapped(line,out bool modern);
      if(wrapped!=null)return PowerShell(wrapped,modern,addCSharp,out scope,parsed:parsed);
      if(host=="终端")return PowerShell(line,true,addCSharp,out scope,identify:true,parsed:parsed);
      if(host=="CMD"&&!line.Contains("^")&&!line.Contains("\"")){
        scope="CMD 运算符";
        if(line.EndsWith("|")||line.EndsWith("&&")||line.EndsWith(">")||line.EndsWith("<"))
          return "CMD 末尾缺少命令或重定向目标";
      }
      return null;
    }

    static string Literal(Ast value)=>(value as StringConstantExpressionAst)?.Value;

    // Also recognize a literal just before a guarded Add-Type. Only climb
    // through the first statement in try/if bodies, never through a function,
    // a different script scope, an intervening command or a reassignment.
    static string SourceLiteral(CommandAst command,Ast value){
      if(!(value is VariableExpressionAst variable))return Literal(value);
      if(!variable.VariablePath.IsUnscopedVariable||!(command.Parent is PipelineAst pipe)||
        pipe.PipelineElements.Count!=1)return null;
      StatementAst current=pipe;
      for(int depth=0;depth<=4;depth++){
        var statements=(current.Parent as NamedBlockAst)?.Statements??(current.Parent as StatementBlockAst)?.Statements;
        if(statements==null)return null;
        int index=statements.IndexOf(current);
        if(index>0){
          if(!(statements[index-1] is AssignmentStatementAst assign)||assign.Operator!=TokenKind.Equals||
            !(assign.Left is VariableExpressionAst left)||!Is(left.VariablePath.UserPath,variable.VariablePath.UserPath))return null;
          return Literal((assign.Right as CommandExpressionAst)?.Expression);
        }
        if(index!=0||!(current.Parent is StatementBlockAst body))return null;
        if(body.Parent is TryStatementAst attempt&&attempt.Body==body)current=attempt;
        else if(body.Parent is IfStatementAst guard&&guard.Clauses[0].Item2==body&&
            guard.Clauses[0].Item1.Find(a=>a is VariableExpressionAst||a is CommandAst||
              a is AssignmentStatementAst||a is InvokeMemberExpressionAst,true)==null)current=guard;
        else return null;
      }
      return null;
    }

    static string Source(CommandAst command){
      var items=command.CommandElements;
      // A positional string is a TypeDefinition. Other parameter sets load
      // assemblies/files or supply only members, not a C# compilation unit.
      Ast source=items.Count>1?items[1]:null;
      for(int i=1;i<items.Count;i++){
        if(!(items[i] is CommandParameterAst p))continue;
        var name=p.ParameterName;
        if(Is(name,"AssemblyName")||Is(name,"Path")||Is(name,"LiteralPath")||Is(name,"MemberDefinition"))return null;
        var value=p.Argument??(i+1<items.Count?items[i+1]:null);
        if(Is(name,"Language")&&!Is(Literal(value),"CSharp"))return null;
        if(Is(name,"TypeDefinition")||Is(name,"Type"))source=value;
      }
      return SourceLiteral(command,source);
    }

    static string PowerShell(string script,bool modern,Action<string> addCSharp,out string scope,bool nested=false,bool identify=false,Action<ScriptBlockAst> parsed=null){
      scope=null;
      if(string.IsNullOrWhiteSpace(script)){scope="PowerShell 语法";return "PowerShell 的 -Command 缺少脚本";}
      if(script=="-"||directive.IsMatch(script))return null;
      var root=Parser.ParseInput(script,out _,out var errors);
      if(identify&&!LooksPowerShell(script,root))return null;
      if(errors.Length!=0){
        var error=errors[0];
        // The inbox parser targets Windows PowerShell 5.1. New operators,
        // pipeline chains and generic method calls in pwsh have different grammar.
        if(modern&&(error.ErrorId=="InvalidEndOfLine"||error.ErrorId=="UnexpectedToken"||
          error.ErrorId=="MissingArrayIndexExpression"))return null;
        scope="PowerShell 语法";
        return "PowerShell 第 "+error.Extent.StartColumnNumber+" 列语法错误 "+error.ErrorId;
      }
      scope="PowerShell 语法";
      parsed?.Invoke(root);
      foreach(CommandAst call in root.FindAll(a=>a is CommandAst,true)){
        string name=call.GetCommandName();
        if(string.IsNullOrEmpty(name))continue;
        if(Is(name,"Add-Type")||Is(name,@"Microsoft.PowerShell.Utility\Add-Type")){
          var source=Source(call);
          if(source!=null)addCSharp(source);
          continue;
        }
        // In an outer PowerShell script, quotes are PowerShell tokens (not
        // native CMD quoting). Recurse once and only for a fixed literal.
        if(nested||!shellName.IsMatch(name))continue;
        var parts=call.CommandElements;
        if(parts.Count<3||!commandFlag.IsMatch(parts[parts.Count-2].Extent.Text))continue;
        var inner=Literal(parts[parts.Count-1]);
        if(inner==null)continue;
        var diagnostic=PowerShell(inner,Is(shellName.Match(name).Groups[1].Value,"pwsh"),addCSharp,out _,true,parsed:parsed);
        if(diagnostic!=null)return diagnostic;
      }
      return null;
    }
  }
}
