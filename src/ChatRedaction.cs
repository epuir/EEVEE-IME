using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Chat history is shared by the providers. Keep this transformation separate
  // from the stricter gates for outbound tools, search, learning and screenshots.
  internal static class ChatRedaction {
    const string Hidden="[已脱敏]";
    static Regex Rule(string text)=>new Regex(text,RegexOptions.Compiled|RegexOptions.IgnoreCase|
      RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));

    // Match labelled values first, so quoted passwords containing spaces, emails
    // or another field name are captured as a whole. Keep the label for context.
    const string Code=@"验证码|校验码|动态码|登录码|支付码|授权码";
    const string Chinese=@"密码|密钥|秘钥|口令|令牌|身份证(?:号码?)?|银行卡(?:号码?)?|私钥|助记词|"+Code;
    const string English=@"(?:password|passwd|passphrase|pwd|token|secret|(?:api|access|private|secret)[ _-]?key|(?<![a-z])otp)(?![a-z])";
    const string Intro=@"['""’”\x60】\]*_]{0,4}\s{0,12}(?:[:：=](?![=>])|(?:是|为|设为|设置为|改为|改成)(?!什么|啥|否|用来|用于|为了|怎么|如何|一种|指的?)|"+
      @"is\b(?!\s+(?:used|stored|required|not|needed|a|an|confidential|sensitive|private)\b))[\s:：]{0,32}";
    const string Grouped=@"(?:1[3-9]\d[ -]\d{4}[ -]\d{4}|\d{4}(?:[ -]\d{4}){3}(?:[ -]\d{3})?)(?!\d)";
    const string Bare=@"[^\s,，。；;、：？！""'‘’“”\x60<>\]\[{}()（）]+";
    static readonly Regex field=Rule(
      @"(?:(?=[\u4e00-\u9fff])(?:"+Chinese+@")(?:"+Intro+@"|[*】\s]{0,8}(?=[0-9a-z【]))|"+
      // With no explicit separator, avoid treating ordinary English prose as data.
      English+@"(?:"+Intro+@"|[*\s]{0,8}(?=[a-z0-9])(?=[a-z]{0,15}[\d+/_=-]|[a-z]{16}))|--?"+English+@"\s+)"+
      @"(?!\[已脱敏\])(?<v>""(?:[^""\\\r\n]|\\.)*""|'(?:[^'\\\r\n]|\\.)*'|“[^”\r\n]*”|‘[^’\r\n]*’|【[^】\r\n]*】|\x60[^\x60\r\n]*\x60|"+
      @"(?:bearer|basic)\s+"+Bare+"|"+Grouped+@"|\d{3}[ -]\d{3}(?!\d)|"+Bare+@")");
    static readonly Regex phrase=Rule(
      @"(?:助记词|(?:seed|mnemonic|recovery) phrase)(?:"+Intro+@"|\s+(?=[a-z]))(?<v>[^\r\n,，。;；]+)");
    static readonly Regex block=Rule(
      @"-----BEGIN [A-Z0-9 ]{0,48}PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]{0,48}PRIVATE KEY-----|\z)");
    static readonly Regex secret=Rule(
      @"(?<v>sk-[a-z0-9_-]{8,}|(?:gh[pousr]_|github_pat_)[a-z0-9_]{16,}|eyJ[\w-]{8,}\.[\w-]{8,}\.[\w-]{8,})|"+
      @"(?:Bearer\s+(?!token(?![a-z0-9+/_=.~-])|authentication\b)|Basic\s+(?!authentication\b)(?=[a-z0-9+/=]{12}))(?<v>[a-z0-9+/_=.~-]+)|://(?<v>[^\s/:@]{1,128}:[^\s/@]{1,256})@|"+
      @"(?<v>(?<!\d)(?:\d{17}x|\d{11,19}|"+Grouped+@"|\d{4,8}(?=\s*(?:是|为)(?:您|你)?的?(?:"+Code+@")))(?!\d))");
    // A fixed-width lookbehind prevents quadratic retries on unbroken lines.
    static readonly Regex mail=Rule(@"(?<![a-z0-9.+_%-])(?<v>[a-z0-9.+_%-]+@[a-z0-9.-]+\.[a-z0-9-]+)");
    static readonly Regex unicodeMail=Rule(@"(?<![\w.+%-])(?<v>[\w.+%-]+@[\w.-]+\.\w+)");

    // Values also appear without their original labels in summaries and replies.
    // Collect only for this call. Bound the second pass even on pasted logs.
    sealed class Turn {
      readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
      int length;
      bool overflow;
      void Remember(string token){
        if(token.Length>=4&&token!=Hidden&&!overflow&&seen.Add(token)){
          length+=token.Length;
          overflow=seen.Count>64||length>65536;
        }
      }
      string Hide(Match match){
        var value=match.Groups["v"];
        string token=value.Value.Trim('"','\'','“','”','‘','’','【','】','\x60','*');
        Remember(token);
        // Punctuation and URL query parameters are often omitted by a reply.
        int end=token.IndexOf('&');
        if(end>0)Remember(token.Substring(0,end));
        Remember(token.TrimEnd('.','!','?'));
        return match.Value.Substring(0,value.Index-match.Index)+Hidden+
          match.Value.Substring(value.Index-match.Index+value.Length);
      }
      internal string Clean(string text){
        if(string.IsNullOrEmpty(text))return text;
        if(text.IndexOf("-----",StringComparison.Ordinal)>=0)text=block.Replace(text,Hidden);
        text=phrase.Replace(text,Hide);
        text=field.Replace(text,Hide);
        text=secret.Replace(text,Hide);
        if(text.IndexOf('@')>=0)text=mail.Replace(text,Hide);
        if(text.IndexOf('@')>=0)text=unicodeMail.Replace(text,Hide);
        return text;
      }
      internal string Echoes(string text){
        if(string.IsNullOrEmpty(text)||seen.Count==0)return text;
        if(overflow)return Hidden;
        var values=new List<string>(seen);
        values.Sort((a,b)=>b.Length.CompareTo(a.Length));
        foreach(var value in values)text=text.Replace(value,Hidden);
        return text;
      }
    }
    internal static string Mask(string text){
      string answer=null,evidence=null;
      MaskTurn(ref text,ref answer,ref evidence);
      return text;
    }
    internal static void MaskTurn(ref string question,ref string answer,ref string evidence){
      var turn=new Turn();
      try{
        question=turn.Clean(question);
        answer=turn.Clean(answer);
        evidence=turn.Clean(evidence);
        question=turn.Echoes(question);
        answer=turn.Echoes(answer);
        evidence=turn.Echoes(evidence);
      }catch(RegexMatchTimeoutException){
        if(!string.IsNullOrEmpty(question))question=Hidden;
        if(!string.IsNullOrEmpty(answer))answer=Hidden;
        if(!string.IsNullOrEmpty(evidence))evidence=Hidden;
      }
    }
  }
}
