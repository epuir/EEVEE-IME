using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EeveeIme {
  // Only the validated, assembled source is wrapped for the terminal. No
  // runspace, compilation output, generated assembly load or user paths.
  internal static class TeamCSharp {
    const string Header="using System;using System.Collections.Generic;using System.Linq;using System.Drawing;"+
      "using System.Drawing.Drawing2D;using System.Windows.Forms;using System.Runtime.InteropServices;";
    const string Assemblies="System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll";
    internal const string Rules="Windows PowerShell 5.1 将用 Add-Type 加载 C# 5。每人只写一个名称与模块 id 完全一致的 public 非泛型类，帮助类型嵌套在类内。"+
      "首个类提供 public static void Run()，从入口直接或间接引用其余所有模块。禁用命名空间声明、额外 using、预处理指令、字符串插值、表达式体及新版语法。"+
      "已提供 "+Header+" 只引用 mscorlib 和 "+Assemblies+"。其他命名空间的类型请写全名，不依赖额外程序集。";
    static readonly CSharpParseOptions options=new CSharpParseOptions(LanguageVersion.CSharp5);
    static readonly Lazy<MetadataReference[]> references=new Lazy<MetadataReference[]>(()=>new[]{
      typeof(object),typeof(Uri),typeof(Enumerable),typeof(System.Drawing.Graphics),typeof(System.Windows.Forms.Form)
    }.Select(t=>MetadataReference.CreateFromFile(t.Assembly.Location)).ToArray());

    static string DiagnosticText(Diagnostic d){
      string message=d.GetMessage(CultureInfo.InvariantCulture).Split('\r','\n')[0];
      return d.Id+" "+(message.Length>220?message.Substring(0,220):message);
    }

    static string AppendClass(StringBuilder code,string id,string source,bool first,CancellationToken ct){
      if(string.IsNullOrWhiteSpace(source)||source.Length>TerminalCommand.Limit||
          !Regex.IsMatch(id??"",@"\A[A-Za-z_][A-Za-z0-9_]*\z"))return "C# 模块为空、过长或名称无效";
      var tree=CSharpSyntaxTree.ParseText(source,options,cancellationToken:ct);
      var root=tree.GetCompilationUnitRoot(ct);
      if(root.ContainsDirectives)return "模块不能使用预处理指令";
      var syntax=tree.GetDiagnostics(ct).FirstOrDefault(d=>d.Severity==DiagnosticSeverity.Error);
      if(syntax!=null)return "第 "+(syntax.Location.GetLineSpan().StartLinePosition.Line+1)+" 行 "+DiagnosticText(syntax);
      if(root.Usings.Count!=0||root.Externs.Count!=0||root.AttributeLists.Count!=0||root.Members.Count!=1||
         !(root.Members[0] is ClassDeclarationSyntax cls)||cls.Identifier.Text!=id||cls.TypeParameterList!=null||
         !cls.Modifiers.Any(SyntaxKind.PublicKeyword))return "只输出一个 public class "+id+"，不要加 using、命名空间或其他顶层类型";
      if(first&&!cls.Members.OfType<MethodDeclarationSyntax>().Any(m=>m.Identifier.Text=="Run"&&m.Body!=null&&
          m.TypeParameterList==null&&m.ParameterList.Parameters.Count==0&&m.Modifiers.Any(SyntaxKind.PublicKeyword)&&
          m.Modifiers.Any(SyntaxKind.StaticKeyword)&&!m.Modifiers.Any(SyntaxKind.AsyncKeyword)&&
          m.ReturnType is PredefinedTypeSyntax p&&p.Keyword.IsKind(SyntaxKind.VoidKeyword)))
        return "首个模块须提供同步入口 public static void Run()";

      // Preserve spelling and separation between tokens, even for a comment
      // separating two operators. Convert line breaks *inside* literals to
      // escapes instead of joining lines or changing their value.
      int end=-1;
      foreach(var token in cls.DescendantTokens()){
        ct.ThrowIfCancellationRequested();
        if(end!=token.SpanStart)code.Append(' ');
        string text=token.Text;
        if(token.IsKind(SyntaxKind.StringLiteralToken)&&text.IndexOfAny(new[]{'\r','\n','\t'})>=0)
          text=SyntaxFactory.Literal(token.ValueText).Text;
        code.Append(text);
        end=token.Span.End;
      }
      return null;
    }

    // A type name in a comment, string or unrelated nested class cannot
    // connect a module. Follow references to the actual top-level symbols.
    static int Disconnected(CSharpCompilation compilation,SyntaxTree tree,CancellationToken ct){
      var model=compilation.GetSemanticModel(tree);
      var classes=tree.GetCompilationUnitRoot(ct).Members.Cast<ClassDeclarationSyntax>().ToArray();
      var types=classes.Select(c=>model.GetDeclaredSymbol(c,ct)).ToArray();
      var seen=new bool[classes.Length];
      void Visit(int i){
        seen[i]=true;
        foreach(var name in classes[i].DescendantNodes().OfType<IdentifierNameSyntax>()){
          for(int j=0;j<types.Length;j++){
            if(seen[j]||name.Identifier.ValueText!=types[j].Name)continue;
            if(SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name,ct).Symbol,types[j]))Visit(j);
          }
        }
      }
      Visit(0);
      return Array.IndexOf(seen,false);
    }

    internal static string Assemble(string[] ids,string[] sources,int limit,CancellationToken ct,out string error,out int index){
      ct.ThrowIfCancellationRequested();
      index=-1;
      if(ids==null||sources==null||ids.Length<2||ids.Length>3||ids.Length!=sources.Length||
         ids.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=ids.Length){
        error="需要 2 到 3 个不同名称的完整模块";return null;
      }
      var code=new StringBuilder(Header);
      var offsets=new int[ids.Length];
      for(int i=0;i<ids.Length;i++){
        offsets[i]=code.Length;
        error=AppendClass(code,ids[i],sources[i],i==0,ct);
        if(error!=null){index=i;return null;}
      }
      var body=code.ToString();
      // Windows PowerShell recognizes U+2018..201B as single quotes too.
      string quoted=Regex.Replace(body,@"['\u2018-\u201B]","$0$0");
      string command="Add-Type -ReferencedAssemblies "+Assemblies+" -TypeDefinition '"+quoted+"' -ErrorAction Stop;["+ids[0]+"]::Run()";
      if(command.Length>limit){error="合并命令共 "+command.Length+" 字符，超过上限 "+limit;return null;}
      if(!TerminalCommand.SingleLine(command,limit)||!TerminalPayload.ValidScript(command,limit)){
        error="合并命令含无效字符或协议标记";return null;
      }
      // Check the exact source that would reach Add-Type, not just each
      // worker in isolation. Missing external libraries are errors here.
      var tree=CSharpSyntaxTree.ParseText(body,options,cancellationToken:ct);
      var compilation=CSharpCompilation.Create("TeamPreview",new[]{tree},references.Value,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,concurrentBuild:false));
      var issue=compilation.GetDiagnostics(ct).FirstOrDefault(d=>d.Severity==DiagnosticSeverity.Error);
      if(issue!=null){
        int at=issue.Location.SourceSpan.Start;
        index=Array.FindLastIndex(offsets,n=>n<=at);
        error=DiagnosticText(issue);return null;
      }
      int missing=Disconnected(compilation,tree,ct);
      if(missing>=0){index=0;error="入口未连接模块 "+ids[missing]+"，请按约定直接或间接引用它";return null;}
      string extracted=null;
      if(TerminalShell.Check("Windows PowerShell",command,s=>extracted=s)!=null||extracted!=body){
        error="无法完整解析合并后的 PowerShell 引号和 C# 正文";return null;
      }
      ct.ThrowIfCancellationRequested();
      error=null;return command;
    }
  }
}
