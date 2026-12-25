#if CHECK
using System;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTeamCSharp(){
      var ct=CancellationToken.None;
      const string entry="public class Stage : Form {\n\t// draw only here\n"+
        "public static void Run(){ Console.WriteLine(Sky.ColorAt(1+/**/+2)); }\r\n}";
      const string layer="public static class Sky { public static Color ColorAt(int x){return Color.FromArgb(x,0,0);} }";
      var names=new[]{"Stage","Sky"};
      string Assemble(string a,string b,out string issue,out int index,int max=TerminalCommand.Limit)=>
        TeamCSharp.Assemble(names,new[]{a,b},max,ct,out issue,out index);
      string command=Assemble(entry,layer,out var error,out var i);
      Assert(command!=null&&error==null&&i==-1&&command.Contains("1+ +2")&&!command.Contains("draw only here")&&
        command.EndsWith("[Stage]::Run()",StringComparison.Ordinal)&&TerminalCommand.SingleLine(command)&&
        TerminalValidation.Check("Windows PowerShell",command,ct,out var scope)==null&&scope=="PowerShell + C#",
        "Team C#: combine classes, retain operator boundaries and inspect without running");
      Assert(Assemble(entry,layer,out _,out _,command.Length)==command&&
        Assemble(entry,layer,out _,out _,command.Length-1)==null,"Team C#: limit includes wrapper and quoting");
      const string text="'A‘B’C‚D‛E';$(1+1);'//";
      string quoted=entry.Replace("Console.WriteLine","var s=@\"a\r\nb\";Console.WriteLine(\""+text+"\");Console.WriteLine");
      string body=null;
      command=Assemble(quoted,layer,out _,out _);
      Assert(command!=null&&TerminalCommand.SingleLine(command)&&TerminalShell.Check("Windows PowerShell",command,s=>body=s)==null&&
        body.Contains(text)&&body.Contains(@"a\r\nb"),"Team C#: round-trip smart quotes, literal shell punctuation and verbatim newlines");
      string via=layer.Replace("Color.FromArgb(x,0,0)","Palette.Sample(x)");
      Assert(TeamCSharp.Assemble(new[]{"Stage","Sky","Palette"},new[]{entry,via,
        "public class Palette { public static Color Sample(int x){ return Color.Black; } }"},
        TerminalCommand.Limit,ct,out _,out _)!=null,"Team C#: indirect references connect a third module");
      Assert(Assemble(entry,via,out error,out i)==null&&i==1&&error.Contains("CS")&&
        Assemble(entry,layer.Replace("ColorAt","Other"),out error,out i)==null&&i==0&&error.Contains("CS")&&
        Assemble(entry,layer.Replace("int x","string x").Replace("x,0,0","1,0,0"),out error,out i)==null&&i==0&&error.Contains("CS1503"),
        "Team C#: attribute missing types, methods and incompatible arguments to calling module");
      foreach(string invalid in new[]{"#if true\n"+layer+"\n#endif",layer+" public class Extra {}",
          "using System;\n"+layer,layer.Replace("Sky","Unexpected"),layer.Replace("int x","int"),
          layer.Replace("return Color.FromArgb(x,0,0);","return new UnknownColor();"),
          layer.Replace("{return Color.FromArgb(x,0,0);}","=> Color.Black;")})
        Assert(Assemble(entry,invalid,out error,out i)==null&&i==1&&error!=null,
          "Team C#: reject unsupported or malformed module");
      Assert(Assemble(entry.Replace("static void Run","void Run"),layer,out _,out i)==null&&i==0&&
        Assemble("public class Stage {public static void Run(){Console.WriteLine(\"Sky\");}}",layer,out error,out i)==null&&
        i==0&&error.Contains("Sky"),"Team C#: reject missing entry and disconnected helpers");
      bool stopped=false;
      try{TeamCSharp.Assemble(names,new[]{entry,layer},TerminalCommand.Limit,new CancellationToken(true),out _,out _);}
      catch(OperationCanceledException){stopped=true;}
      Assert(stopped,"Team C#: stop before validating a cancelled team");
    }
  }
}
#endif
