using System.Text.RegularExpressions;

namespace EeveeIme {
  // The portable player and the task host must agree about line boundaries.
  internal static partial class TerminalCommand {
    internal const int Limit=200000,CmdLine=8191;
    static readonly Regex unsafeText=new Regex(@"[\p{Cc}\p{Cf}\p{Zp}\p{Zl}]");
    internal static bool SingleLine(string value,int limit=Limit)=>!string.IsNullOrWhiteSpace(value)&&
      value.Length<=limit&&!unsafeText.IsMatch(value);
  }
}
