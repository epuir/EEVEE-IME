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
    static readonly Regex scriptStart=new Regex(@"\A(?:\$[\w:]+\s*=|[A-Za-z]+-[A-Za-z]+\b|(?:foreach|for|while|if)\s*\()",RegexOptions.IgnoreCase);
    static readonly Regex shellName=new Regex(@"(?:\A|[\\/])(powershell|pwsh)(?:\.exe)?\z",RegexOptions.IgnoreCase);
    static readonly Regex commandFlag=new Regex(@"\A[-/](?:c|command)\z",RegexOptions.IgnoreCase);
    // Some directives can trigger module or DSC resource discovery during parsing.
    static readonly Regex directive=new Regex(@"#\s*requires\b|\busing\s+(?:module|assembly)\b|\b(?:configuration\s+[\w$]|Import-DscResource\b)",RegexOptions.IgnoreCase);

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

    internal static string Check(string host,string command,Action<string> addCSharp)=>Check(host,command,addCSharp,out _);
    internal static string Check(string host,string command,Action<string> addCSharp,out string scope){
      scope=null;
      if(string.IsNullOrWhiteSpace(command)||command.Length>TerminalCommand.Limit)return null;
      string line=command.Trim();
      if(host=="Windows PowerShell"||host=="PowerShell 7")
        return PowerShell(line,host=="PowerShell 7",addCSharp,out scope);
      if(host!="CMD"&&host!="终端")return null;
      string wrapped=Wrapped(line,out bool modern);
      if(wrapped!=null)return PowerShell(wrapped,modern,addCSharp,out scope);
      if(host=="终端"&&scriptStart.IsMatch(line))return PowerShell(line,true,addCSharp,out scope);
      if(host=="CMD"&&!line.Contains("^")&&!line.Contains("\"")){
        scope="CMD 运算符";
        if(line.EndsWith("|")||line.EndsWith("&&")||line.EndsWith(">")||line.EndsWith("<"))
          return "CMD 末尾缺少命令或重定向目标";
      }
      return null;
    }

    static string Literal(Ast value)=>(value as StringConstantExpressionAst)?.Value;

    // Also recognize $src='...'; Add-Type $src. Only the immediately
    // preceding literal assignment is usable, never a live variable value.
    static string SourceLiteral(CommandAst command,Ast value){
      if(!(value is VariableExpressionAst variable))return Literal(value);
      if(!variable.VariablePath.IsUnscopedVariable||!(command.Parent is PipelineAst pipe)||
        pipe.PipelineElements.Count!=1||!(pipe.Parent is NamedBlockAst block))return null;
      int index=block.Statements.IndexOf(pipe);
      if(index<1||!(block.Statements[index-1] is AssignmentStatementAst assign)||assign.Operator!=TokenKind.Equals||
        !(assign.Left is VariableExpressionAst left)||!Is(left.VariablePath.UserPath,variable.VariablePath.UserPath))return null;
      return Literal((assign.Right as CommandExpressionAst)?.Expression);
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

    static string PowerShell(string script,bool modern,Action<string> addCSharp,out string scope,bool nested=false){
      scope=null;
      if(string.IsNullOrWhiteSpace(script)){scope="PowerShell 语法";return "PowerShell 的 -Command 缺少脚本";}
      if(script=="-"||directive.IsMatch(script))return null;
      var root=Parser.ParseInput(script,out _,out var errors);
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
        var diagnostic=PowerShell(inner,Is(shellName.Match(name).Groups[1].Value,"pwsh"),addCSharp,out _,true);
        if(diagnostic!=null)return diagnostic;
      }
      return null;
    }
  }
}
