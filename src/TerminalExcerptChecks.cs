#if CHECK
using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTerminalExcerpt(){
      var ps=TerminalExcerpt.From("PS C:\\> echo stale\r\nstale\r\n"+
        "PS C:\\Users\\Demo User\\work> Get-ChlidItem\r\n\u001b[31mGet-ChlidItem : 无法将“Get-ChlidItem”识别为 cmdlet\u001b[0m\r\n"+
        "所在位置 行:1 字符:1\r\n    + CategoryInfo : ObjectNotFound\r\n    + FullyQualifiedErrorId : CommandNotFoundException\r\n"+
        "PS C:\\Users\\Demo User\\work> \r\n\r\n");
      Assert(ps?.Shell=="PowerShell"&&ps.Error&&ps.Redacted&&!ps.Sensitive&&ps.Text.Contains("Get-ChlidItem")&&
        ps.Text.Contains("FullyQualifiedErrorId")&&!ps.Text.Contains("Demo User")&&!ps.Text.Contains("stale")&&
        !ps.Text.Contains("\u001b"),"Terminal text: PowerShell failure keeps its command and stack without unrelated data");
      var cmd=TerminalExcerpt.From("C:\\work>notthere\n'notthere' is not recognized as an internal or external command,\n"+
        "operable program or batch file.\nC:\\work>");
      Assert(cmd?.Shell=="CMD"&&cmd.Error&&cmd.Text.StartsWith(@"C:\work>notthere")&&
        cmd.Text.EndsWith("batch file."),"Terminal text: CMD command and error without trailing prompt");
      var prior="PS C:\\work> broken\nParserError: missing ')'\nPS C:\\work> echo ok\nok\nPS C:\\work>";
      var failure=TerminalExcerpt.From(prior);
      var last=TerminalExcerpt.From(prior,false);
      Assert(failure.Error&&failure.Text.Contains("broken")&&!failure.Text.Contains("echo ok")&&
        !last.Error&&last.Text.Contains("echo ok")&&!last.Text.Contains("broken"),
        "Terminal text: latest output and recent failed command are independently scoped");
      var normal=TerminalExcerpt.From("PS C:\\> dotnet build\n0 个错误\n0 errors\nPS C:\\>");
      Assert(normal!=null&&!normal.Error,"Terminal text: zero errors is not a failure");
      Assert(TerminalExcerpt.From("PS C:\\> bad\nError: stale\nC:\\>")==null&&
        TerminalExcerpt.From("PS C:\\> old\nError: stale\nC:\\> echo hello\nhello\nC:\\>").Text=="C:\\> echo hello\nhello",
        "Terminal text: never infer a stale shell across a new prompt");
      var open=TerminalExcerpt.From("C:\\temp>python demo.py\nTraceback (most recent call last):\n  File \"demo.py\", line 10\nTypeError: wrong type");
      Assert(open?.Shell==null&&open.Error&&open.Text.Contains("demo.py"),
        "Terminal text: no shell assumption from an earlier prompt while the program is running");
      var secret=TerminalExcerpt.From("PS C:\\> tool --password abcd123\nAuthorization: Bearer REDACTED-example\n"+
        "Set-Cookie: auth=example\n$env:OPENAI_API_KEY = 'demo_example'\n-----BEGIN OPENSSH PRIVATE KEY-----\n"+
        "obscure\nfragment\n-----END OPENSSH PRIVATE KEY-----\nsecretToken:\nsecondLine\nerror: bad option\nPS C:\\>");
      Assert(secret?.Redacted==true&&secret.Sensitive&&secret.Error&&secret.Text=="[已隐藏敏感行]\nerror: bad option",
        "Terminal text: credentials, wrapped assignments and multiline key blocks are hidden");
      var only=TerminalExcerpt.From("prefix\nopaque\n-----END PRIVATE KEY-----\nPS C:\\>");
      Assert(only?.Sensitive==true&&only.Text.Length==0&&TerminalExcerpt.From(" \nPS C:\\>  ")==null,
        "Terminal text: clipped key block and empty prompt cannot produce a sendable excerpt");
      var ticket=TerminalExcerpt.From("C:\\>\"C:\\Program Files\\EEVEE-IME\\EEVEE-IME.exe\" --task "+
        new string('f',32)+" run\n找不到指定的文件。\nC:\\>");
      Assert(ticket.Error&&ticket.Sensitive&&!ticket.Text.Contains("--task")&&!ticket.Text.Contains(new string('f',32)),
        "Terminal text: never include a terminal task launcher or receipt");
      var wrapped=TerminalExcerpt.From("PS C:\\> & 'EEVEE-IME.exe' --task "+new string('b',11)+"\n"+
        new string('c',21)+" run\npassword:\n\nunsafeResponse\nfatal: missing file\nPS C:\\>");
      Assert(wrapped.Sensitive&&wrapped.Text=="[已隐藏敏感行]\nfatal: missing file",
        "Terminal text: conceal wrapped tickets and a password after a blank line");
      var longText=TerminalExcerpt.From("C:\\>run\n"+new string('中',8400)+"\nError E319: missing file\n"+
        string.Concat(Enumerable.Repeat("🔧",4500))+"\nlast frame\nC:\\>");
      Assert(longText?.Error==true&&longText.Text.Length<=8000&&longText.Text.StartsWith("C:\\>run")&&
        longText.Text.Contains("E319")&&longText.Text.EndsWith("last frame")&&
        new System.Text.UTF8Encoding(false,true).GetBytes(longText.Text).Length>0,
        "Terminal text: bound large diagnostics without losing the command, error or final frame");
      var clipped=TerminalExcerpt.From("stale\n"+string.Concat(Enumerable.Repeat("line\n",110))+
        "\u001b]0;private title\u0007fatal: bad revision\n");
      Assert(clipped?.Error==true&&clipped.Text.Split('\n').Length<=100&&!clipped.Text.Contains("stale")&&
        !clipped.Text.Contains("private title"),"Terminal text: cap scope and strip OSC sequences");
    }
  }
}
#endif
