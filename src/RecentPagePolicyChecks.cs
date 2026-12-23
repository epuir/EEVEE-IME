#if CHECK
using System;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckRecentPagePolicy(){
      bool Ask(string prompt,string app="weixin.exe",FieldKind field=FieldKind.Chat)=>
        RecentPagePolicy.Requested(app,field,prompt);
      foreach(var yes in new[]{
        "可以安利一下刚才的东西吗","帮我给群里安利一下刚才看的东西","安利上一页",
        "帮我安利一下刚才在联想浏览器看的网页","安利刚才看的网页，不要带链接","安利刚才那个网站，不附网址",
        "帮我推荐刚才那篇文章","安利刚才看的那个","给我刚才网页的链接",
        "请把刚才那个网站推荐给朋友","把我刚在浏览器里打开的网页介绍一下","刚才浏览的内容是什么",
        "刚刚那个链接是啥","介绍刚才的网站，不要太长","帮我概括上一个网页"})
        Assert(Ask(yes)&&Ask(yes,"WeChat.EXE",FieldKind.Text),"Recent page: explicit request in both WeChat editions "+yes);
      const string share="请推荐刚才的网站";
      Assert(!Ask(share,"msedge.exe")&&!Ask(share,"mywechat.exe")&&!Ask(share,null)&&
        !Ask(share,field:FieldKind.Search)&&!Ask(share,field:FieldKind.Protected)&&!Ask(share,field:FieldKind.Address),
        "Recent page: only WeChat text and chat fields");
      foreach(var no in new[]{
        null,"","你好","刚才的东西呢","刚才说了啥","帮我安利一个网站","给群里安利刚才看的电影",
        "不要推荐刚才的网站","别使用刚才浏览的内容","刚才那个网页不用推荐了","按截图介绍刚才的网站",
        "安利刚才的网站，别用浏览记录","帮我介绍刚才看的东西，但不要读取刚才的网页","不要引用刚才网页的链接",
        "帮我推荐刚才看的那个电影","帮忙推荐刚才那条消息","照截屏介绍刚才的网站",
        "安利刚才看的网页，来自 Chrome","给我谷歌浏览器刚才网页的链接","安利 Edge 刚才看的那个",
        "帮我推荐 Microsoft Edge 刚才那篇文章","请介绍 Google Chrome 刚才的网站，不附网址",
        "请安利刚才聊天里发的链接","安利刚才的消息","安利上一个聊天对象","帮我翻到上一页",
        "介绍刚才的网站 https://example.com/demo","介绍刚才的网页 example.com","帮我推荐刚才的网页和验证码"})
        Assert(!Ask(no),"Recent page: no implied or overridden recall "+no);
      Assert(RecentPagePolicy.Previous("请安利上一页")&&RecentPagePolicy.Previous("发一下上一个网站")&&
        !RecentPagePolicy.Previous("帮我安利一下刚才打开的网站")&&!RecentPagePolicy.Previous("分享刚刚看的内容"),
        "Recent page: previous page is explicit");
      foreach(var title in new[]{"无痕模式 - 联想浏览器","Chrome 隐身窗口","InPrivate - Microsoft Edge","New Incognito Tab","Private Browsing","隱私瀏覽",""})
        Assert(RecentPagePolicy.PrivateWindow(title),"Recent page: exclude private or unknown window "+title);
      Assert(!RecentPagePolicy.PrivateWindow("新疆旅行攻略 - 联想浏览器"),"Recent page: ordinary title");

      string Url(string url,string excluded="")=>RecentPagePolicy.PublicUrl(url,excluded);
      Assert(Url("https://www.bilibili.com/video/BV1Ab4/?spm_id_from=333.3&p=2&vd_source=abc#intro")==
        "https://www.bilibili.com/video/BV1Ab4/?p=2","Recent page: remove attribution but keep part number");
      Assert(Url("https://www.youtube.com/watch?v=ab_C-X9&utm_source=share&si=secret#t=3")==
        "https://www.youtube.com/watch?v=ab_C-X9"&&Url("http://example.com/news?id=23#more")=="http://example.com/news?id=23",
        "Recent page: retain public content query");
      foreach(var raw in new[]{"https://example.com/story#intro","http://example.com/","https://example.com/watch?v=example&utm_source=share"}){
        var clean=Url(raw);
        Assert(PublicSearch.PublicUrl(clean)&&Url(clean)==clean,"Recent page: stable URL accepted by public search");
      }
      const string blocked="news.example.com,  shop.example.org \ntravel.example.net";
      Assert(Url("https://NEWS.example.com/story",blocked)==null&&Url("https://my.shop.example.org/p",blocked)==null&&
        Url("https://travel.example.net/p",blocked)==null&&Url("https://othernews.example.com/p",blocked)!=null&&
        Url("https://example.com/p",blocked)!=null&&Url("https://a.xn--fsqu00a.com/p","例子.com")==null,
        "Recent page: exclude whole DNS labels including IDNs, never a partial suffix");
      foreach(var bad in new[]{
        null,"not a url","file:///c:/local","javascript:alert(1)","http://server/","http://localhost/","http://127.0.0.1/",
        "http://[::1]/","http://192.168.0.1/","http://portal.corp/","https://test.home.arpa/","http://127.0.0.1.nip.io/",
        "https://user:pass@example.com/","https://example.com:8443/","https://accounts.example.com/","https://mail.example.com/",
        "https://example.com/login","https://example.com/%6cogin","https://example.com/oauth2/callback","https://example.com/pay/1",
        "https://example.com/my/profile","https://example.com/inbox","https://example.com/a%40example.org",
        "https://example.com/?id=8&access_token=abc","https://example.com/?%74oken=abc","https://example.com/?q=private",
        "https://example.com/?id=a%26token%3Dx","https://example.com/?redirect=https://private.example.org/",
        "https://example.com/#access_token=123","https://example.com/a%0ab"})
        Assert(Url(bad)==null,"Recent page: unsafe or non-public URL "+bad);
    }
  }
}
#endif
