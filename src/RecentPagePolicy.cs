using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // The same checks apply when a page is observed and when it is recalled.
  // No DNS lookup or request to the destination is made here.
  internal static class RecentPagePolicy {
    const RegexOptions Ignore=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    const string Page=@"(?:网页|网站|网址|链接|站点|页面)";
    const string Earlier=@"(?:上|前)一?(?:个|张|条|篇)的?"+Page;
    const string Recent=@"(?:刚才|刚刚|刚|方才|最近)(?:我|自己)?(?:在|用|从)?(?:(?:联想浏览器|SLBrowser|浏览器)[里中上]?)?";
    const string Viewed=@"(?:浏览|访问|打开|点开|看|查到|搜到|找到|逛|看见|查看|点进)(?:过|到|了)?";
    const string Which=@"(?:的)?(?:这|那)?(?:一?[个篇条张])?";
    const string Share=@"(?:安利|推荐|种草|分享|介绍|推广|转发|发给|文案)";
    static readonly Regex pasted=new Regex(@"(?:https?|ftp)[:：]|www[.。]|(?:[a-z0-9-]+[.])+(?:[a-z]{2,}|xn--[a-z0-9-]+)(?![a-z])",Ignore);
    static readonly Regex otherSource=new Regex(
      @"(?<![a-z])(?:(?:google)?chrome|(?:microsoft)?edge|firefox|safari|opera|brave)(?![a-z])|谷歌浏览器|微软浏览器|火狐|夸克|(?:360(?:安全|极速)?|QQ|UC|搜狗|手机|微信(?:自带|内置)?)浏览器"+
      @"|截图|截屏|屏幕|剪贴板|粘贴|聊天记录|聊天内容|聊天框|对话记录|这段话|上一条消息|刚(?:才|刚)?(?:我|你|他|她|群里|朋友)?(?:发|聊|说|提|分享|推荐|复制|粘贴)"+
      @"|(?:群里|聊天|对话|微信里|消息里|邮件里)(?:刚才|刚刚|刚)?(?:那|的|提|发|说|聊|分享)|"+Recent+@"(?:"+Viewed+@")?"+Which+@"(?:对话|消息|聊天|图片|照片|电影)",Ignore);
    // A request for link-free copy is about the reply, not permission to
    // consult the page. Never strip a refusal to read or use its contents.
    static readonly Regex omitLink=new Regex(
      @"(?:不要|请勿|无需|不必|别|不用|不)(?:带|附|加|贴|放|包含|显示|给出|列出|提供)(?:上)?(?:原始|完整|网页|网站)?(?:链接|网址|URL)",Ignore);
    static readonly Regex deny=new Regex(
      @"(?:不要|不用|无需|不必|不许|不准|不想|不需要|禁止|请勿|勿|(?<!特)别(?!人|的)|拒绝|忽略|取消|不是|不再|不去|不应)"+
      @"[^，。！？,!?；;]{0,22}(?:刚|昨|之前|上[一个页]|网页|网站|链接|网址|浏览|页面|记录|访问|参考|读取|使用|引用|"+Share+@")"+
      @"|(?:不|没)(?:要|再)?(?:安利|推荐|分享|引用|参考|读取|使用|访问|浏览)|(?:别|不要|不用)(?:再)?(?:发|提|用|带|看|说|管|记|查|读)");
    static readonly Regex direct=new Regex(Recent+@"(?:"+Viewed+@")?"+Which+Page+
      @"|"+Recent+@"(?:浏览|访问)(?:了|过)?"+Which+@"(?:内容|文章|东西|什么)"+
      @"|"+Recent+@"(?:看|打开)(?:了|过)?"+Which+@"(?:文章|视频)的?(?:链接|网址)"+
      @"|"+Earlier,Ignore);
    static readonly Regex vague=new Regex(
      Recent+@"(?:"+Viewed+@")?"+Which+@"(?:东西|内容|文章)"+
      @"|"+Recent+Viewed+@"的?(?:这个|那个)(?:吧|呗|啊|吗|呀|呢)?(?:\z|[，。！？,!?；;])|上一页|前一页",Ignore);

    internal static bool Requested(string app,FieldKind field,string prompt){
      if(!string.Equals(app,"weixin.exe",StringComparison.OrdinalIgnoreCase)&&
         !string.Equals(app,"wechat.exe",StringComparison.OrdinalIgnoreCase))return false;
      if(field!=FieldKind.Text&&field!=FieldKind.Chat||string.IsNullOrWhiteSpace(prompt)||prompt.Length>720)return false;
      if(pasted.IsMatch(prompt)||DialogueBook.IsSensitive(prompt))return false;
      var text=omitLink.Replace(Regex.Replace(prompt,@"\s+",""),"");
      if(otherSource.IsMatch(text)||deny.IsMatch(text))return false;
      return direct.IsMatch(text)||vague.IsMatch(text)&&Regex.IsMatch(text,Share);
    }
    internal static bool OmitLink(string prompt)=>omitLink.IsMatch(Regex.Replace(prompt,@"\s+",""));
    internal static bool Previous(string prompt)=>!string.IsNullOrEmpty(prompt)&&
      Regex.IsMatch(Regex.Replace(prompt,@"\s+",""),@"上一页|前一页|"+Earlier);

    internal static bool PrivateWindow(string title)=>string.IsNullOrWhiteSpace(title)||
      Regex.IsMatch(title,@"无痕|無痕|隐身|隱身|(?:隐私|隱私|私密|私人)(?:浏览|瀏覽|模式|窗口|視窗|标签|標籤)|InPrivate|Incognito|Private[ -]?(?:Browsing|Window|Mode|Tab)",Ignore);

    static readonly Regex restricted=new Regex(
      @"(?:^|[./;_=-])(?:log(?:in|on|out)|sign[-_]?(?:in|out|up)|register|auth(?:enticate|entication)?|oauth2?|sso|passport|accounts?|identity|password|passwd|reset|token|secret|api[-_]?key|session|callback|authorize|verify|private|privacy|profile|settings|security|admin|dashboard|intranet|internal|localhost|local|vpn|"+
      @"mail|email|webmail|outlook|gmail|inbox|compose|messages?|chats?|drive|onedrive|dropbox|wallet|pay|payment[s]?|paypal|alipay|checkout|billing|bank(?:ing)?|orders?|cart|transactions?)(?:$|[./;_=-])"+
      @"|登录|登陆|注册|支付|付款|账单|收银|银行|钱包|订单|个人中心|隐私|邮箱|邮件|私信|网盘",Ignore);
    static readonly Regex tracking=new Regex(
      @"\A(?:utm_[a-z0-9_]+|spm(?:_id_from)?|vd_source|share_source|share_medium|share_from|share_platform|from|source|ref|ref_src|referrer|fbclid|gclid|msclkid|igshid|si|feature|tracking|track_id)\z",Ignore);
    // Retain only parameters that locate public content. Never shorten an
    // unknown signed, search, redirect or account URL into a different page.
    static readonly Regex contentKey=new Regex(
      @"\A(?:id|aid|article_id|articleid|bvid|cid|vid|v|p|page|pageindex|index|list|t|start|lang|locale|hl|city|category|item|itemid|post|postid|chapter|episode|season|part|version)\z",Ignore);
    static readonly IdnMapping idn=new IdnMapping{UseStd3AsciiRules=true};
    static string Domain(string name)=>idn.GetAscii(name.TrimEnd('.')).ToLowerInvariant();
    static bool Excluded(string host,string blocked){
      foreach(var raw in Regex.Split(blocked??"",@"[\s,，;；、]+")){
        if(raw.Length==0)continue;
        var domain=Domain(raw.TrimStart('*','.'));
        if(host==domain||host.EndsWith("."+domain,StringComparison.Ordinal))return true;
      }
      return false;
    }
    internal static string PublicUrl(string url,string excludedHosts){
      try{
        if(!PublicSearch.PublicUrl(url))return null;
        var u=new Uri(url,UriKind.Absolute);
        var host=Domain(u.IdnHost);
        if(!Regex.IsMatch(host,@"\.(?:[a-z]{2,63}|xn--[a-z0-9-]{2,59})\z")||
           Regex.IsMatch(host,@"(?:^|\.)(?:lan|home|corp|test|invalid|onion|arpa|localdomain|intra|private|local|internal|localhost|localtest\.me|lvh\.me|nip\.io|sslip\.io|xip\.io|docs\.google\.com|wx\.qq\.com)$")||
           restricted.IsMatch(host)||Excluded(host,excludedHosts))return null;
        var path=Uri.UnescapeDataString(u.AbsolutePath);
        if(restricted.IsMatch(path)||DialogueBook.IsSensitive(path)||
           Regex.IsMatch(path,@"[\p{Cc}\p{Cf}\\?#;]|%[0-9a-f]{2}|(?:^|/)[a-z0-9_-]{40,}(?:/|$)",Ignore))return null;
        if(Regex.IsMatch(Uri.UnescapeDataString(u.Fragment),@"(?:token|secret|auth|pass(?:word)?|code|session|key|signature|ticket)=|(?:^#|/)(?:login|payment|checkout|inbox)(?:[/?]|$)",Ignore))return null;
        var keep=new List<string>();
        if(u.Query.Length>1)foreach(var part in u.Query.Substring(1).Split('&')){
          if(part.Length==0)continue;
          int split=part.IndexOf('=');
          if(split<1)return null;
          var key=part.Substring(0,split);
          if(tracking.IsMatch(key))continue;
          if(!contentKey.IsMatch(key))return null;
          var value=Uri.UnescapeDataString(part.Substring(split+1));
          if(!Regex.IsMatch(value,@"\A[\p{L}\p{Nd}_.~-]{1,64}\z")||DialogueBook.IsSensitive(value)||
             restricted.IsMatch(value)||Regex.IsMatch(value,@"\A[A-Za-z0-9_-]{40,}\z"))return null;
          keep.Add(part);
        }
        return u.GetLeftPart(UriPartial.Path)+(keep.Count==0?"":"?"+string.Join("&",keep));
      }catch(ArgumentException){return null;}
       catch(UriFormatException){return null;}
    }
  }
}
