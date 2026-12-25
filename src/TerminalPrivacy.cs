using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Only guard replay of the original user request after an invalid plan.
  // Never apply these heuristics to generated plans, diagnostics or code.
  internal static class TerminalRequestPrivacy {
    static Regex Rule(string pattern)=>new Regex(pattern,
      RegexOptions.Compiled|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(600));

    // Credentials that do not need a variable name to be identifiable.
    static readonly Regex standalone=Rule(
      @"-----BEGIN [A-Z0-9 ]{0,48}PRIVATE KEY-----|(?<![a-z0-9])sk-[a-z0-9_-]{8}"+
      @"|\b(?:gh[pousr]_|github_pat_)[a-z0-9_]{16}|\beyJ[\w-]{8,1024}\.[\w-]{8,}\.[\w-]{8,}"+
      @"|\bBearer\s+[a-z0-9+/_.=-]+|\bBasic\s+[a-z0-9+/=]{12}|://[^\s/:@]{1,128}:[^\s/@]{1,256}@"+
      @"|\bConvertTo-SecureString\s+(?:-String\s+)?['""][^'""]"+
      @"|(?:验证码|密码|登录码|支付码|授权码)[\s】]{1,5}\d{4,8}\b");
    // LAN chat often renders nick@IP:port. Do not exempt a domain that merely
    // starts with an address, e.g. nick@192.168.1.2.example.test.
    const string Octet=@"(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)";
    static readonly Regex email=Rule(@"[\w.+-]@(?!(?:"+Octet+@"\.){3}"+Octet+@"(?![a-z0-9_-]|\.\w))[\w.-]+\.\w+");
    static readonly Regex groupedNumber=Rule(@"(?<!\d)1[3-9]\d[ -]\d{4}[ -]\d{4}(?!\d)"+
      @"|(?<!\d)\d{4}(?:[ -]\d{4}){3}(?!\d)");
    // Millisecond Unix timestamps are common in message protocols. A named
    // credential/card field is still checked separately, even for 13 digits.
    static readonly Regex personalNumber=Rule(@"(?<!\d)(?![1-3][0-9]{12}(?!\d))\d{11,19}(?!\d)");
    const string Name=@"password|passwd|pwd|passphrase|token|secret|api[ _-]?key|access[ _-]?key|private[ _-]?key|"+
      @"密码|口令|密钥|验证码|身份证号?|银行卡号?|私钥|助记词|登录码|支付码|授权码";
    // Also cover JSON keys, indexers, environment variables and command options.
    static readonly Regex assignment=Rule(
      @"(?:(?:"+Name+@")(?<keyEnd>['""\]]*)\s*(?:(?<colon>[:：])(?!:)|=(?![=>])|是)|(?<!\w)--?(?:"+Name+@")\s+)\s*");
    static readonly Regex reference=Rule(
      @"\G(?:\$|\[[\w.]+\]::|new\s+[\w.]|(?:null|Read-Host|Get-Credential)\b|"+
      @"(?:cancellationToken|token|password|secret)\s*;|[a-z_]\w*\s*(?:[\[(]|\??\.[a-z_]\w*(?=[.\[(;,\s)}]|$)))");

    internal static bool IsSensitive(string text)=>Reason(text)!=null;
    static string Reason(string text){
      if(string.IsNullOrEmpty(text))return null;
      try{
        if(standalone.IsMatch(text))return "疑似凭据";
        if(text.IndexOf('@')>=0&&email.IsMatch(text))return "疑似邮箱";
        if(groupedNumber.IsMatch(text)||personalNumber.IsMatch(text))return "疑似个人号码";
        // Unwrap escaped delimiters in serialized feedback and embedded C#.
        text=text.Replace("\\\"","\"").Replace("\x60\"","\"").Replace("\\'","'");
        for(var match=assignment.Match(text);match.Success;match=match.NextMatch()){
          int start=match.Index+match.Length;
          if(start==text.Length||reference.IsMatch(text,start))continue;
          // A label like "密码：" has only a closing delimiter. JSON keys
          // have a delimiter *before* the colon and still require inspection.
          int i=start;
          while(i<text.Length&&(text[i]=='\''||text[i]=='"'))i++;
          if(i==text.Length)continue;
          if(i==start+1&&match.Groups["colon"].Success&&match.Groups["keyEnd"].Length==0&&
             (char.IsWhiteSpace(text[i])||";,+)}]".IndexOf(text[i])>=0))continue;
          if(i!=start+1&&";,)}]".IndexOf(text[i])>=0)continue;
          return "疑似密钥赋值";
        }
        return null;
      }catch(RegexMatchTimeoutException){return "敏感信息检查超时";}
    }
  }
}
