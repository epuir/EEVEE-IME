using System;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // A user-supplied bookmark may point at an intranet host. This does not
  // grant a public search or a background fetch permission to visit it.
  internal static class TaskWebsite {
    const RegexOptions Ignore=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static readonly Regex authority=new Regex(@"\Ahttps?://[^/?#@%]+(?=[/?#]|\z)",Ignore);
    static readonly Regex invalid=new Regex(@"[\s\p{Cc}\p{Cf}\\""<>]|%(?![0-9a-f]{2})",Ignore);
    static readonly Regex blocked=new Regex(
      @"[\p{Cc}\p{Cf}\\]|[?&#;/\[][\s+]*(?:"+
      @"(?:access|refresh|session|id|api|auth|oauth|csrf|xsrf|security|private)?[-_]?token|"+
      @"(?:api|access|private|session|auth)?[-_]?key|(?:client|app)?[-_]?secret|"+
      @"pass(?:word|wd)?|pwd|auth(?:orization)?|bearer|cookie|credential|session(?:[-_]?id)?|jsessionid|sid|"+
      @"sig(?:nature)?|x-(?:amz|goog)-(?:credential|signature|security-token)|(?:auth[-_]?)?code|ticket"+
      @")[\s+\[\]]*=",Ignore);

    internal static string Normalize(string raw){
      if(string.IsNullOrEmpty(raw)||raw.Length>2048||invalid.IsMatch(raw))return null;
      var host=authority.Match(raw);
      if(!host.Success||host.Value.EndsWith(":",StringComparison.Ordinal))return null;
      try{
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri)||uri.UserInfo.Length!=0||
           uri.Scheme!="https"&&uri.Scheme!="http"||uri.Port<=0||
           uri.HostNameType!=UriHostNameType.Dns&&uri.HostNameType!=UriHostNameType.IPv4&&uri.HostNameType!=UriHostNameType.IPv6)return null;
        string url=uri.AbsoluteUri;
        if(url.Length>2048)return null;
        // Inspect encoded keys and nested redirect parameters without
        // changing the escaping, order or fragment in the stored bookmark.
        string inspect=url;
        for(int i=0;i<4;i++){
          if(blocked.IsMatch(inspect))return null;
          string decoded=Uri.UnescapeDataString(inspect);
          if(decoded==inspect)return url;
          inspect=decoded;
        }
        return null;
      }catch(UriFormatException){return null;}
    }
  }
}
