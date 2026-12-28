#if CHECK
using System;
using System.Linq;
using System.Text;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckPageText(){
      const string html="text/html",plain="text/plain";
      const string first="长江流域的春天来得早，沿江的油菜花已经陆续开放。";
      const string second="花期一般持续三到四周，具体时间还会受到当地气温的影响。";
      string Read(string source,string type=html)=>PageText.Extract(Encoding.UTF8.GetBytes(source),type);
      string Article(string body)=>"<article><p>"+body+"</p></article>";
      var page="<!doctype html><html><head><title>站点名称</title>"+
        "<style>body { color: red }</style><script>var sample='<article>假文章</article>';</script></head>"+
        "<body><header>全站标题</header><nav>"+second+"</nav><main>频道首页"+
        "<ARTICLE data-title='a > b'><header><h1>花期 &amp; 气温</h1></header>"+
        "<p>长江流域的<strong>春天</strong>来得早，沿江的油菜花已经陆续开放。</p>"+
        "<!-- 隐藏说明 --><noscript>请开启脚本</noscript><template>备用文字</template>"+
        "<aside>推广</aside><div hidden>折叠文字</div><span aria-hidden='true'>其他标题</span>"+
        "<div style='display&#58; none'>不可见文字</div><div class='related'>推荐内容</div>"+
        "<script>let x='</script-other><main>伪造正文</main>';</script><iframe src='https://example.invalid'>未加载的内容</iframe>"+
        "<p>"+second+"</p></ARTICLE>频道底部</main><footer>站点底部</footer></body></html>";
      Assert(Read(page,"Text/HTML; charset=\"UTF-8\"")=="花期 & 气温\n"+first+"\n"+second,
        "Page text prioritizes the article, preserves inline words and excludes inactive content");
      Assert(Read("<div>"+first+"</div><section role='main'><nav>导航</nav><p>"+second+
        "</p><form>搜索框</form><pre>A  B\r\nC&nbsp;D</pre></section>","application/xhtml+xml")==second+"\nA B\nC D",
        "Page text recognizes the main landmark, paragraph boundaries and escaped whitespace");
      Assert(Read("<html><head><title>正常标题</title><body><p>"+first+"<br>"+second+"</p></body>",null)==first+"\n"+second&&
        Read("<p>"+first+"</p><p>3 &lt; 5，&#x6625;天</p>")==first+"\n3 < 5，春天",
        "Page text tolerates absent headers and omitted closing head tags, and decodes visible entities once");
      Assert(Read("  "+first+"\r\n\r\n \t"+second+"  \nA < B &amp; C",plain)==first+"\n"+second+"\nA < B &amp; C",
        "Plain text retains line breaks and literal entity syntax");
      var gb=Encoding.GetEncoding(936);
      Assert(PageText.Extract(gb.GetBytes(Article(first)),"text/html; charset=GB2312")==first&&
        PageText.Extract(gb.GetBytes("<!--<meta charset='utf-8'>--><META CHARSET=GBK>"+Article(second)),html)==second&&
        PageText.Extract(gb.GetBytes("<meta http-equiv='Content-Type' content='text/html; charset=gbk'>"+Article(first)),html)==first&&
        PageText.Extract(Encoding.GetEncoding(54936).GetBytes(second),"text/plain; charset=gb18030")==second,
        "Page text decodes Chinese charsets in headers, metadata and legacy HTTP equivalents");
      byte[] Marked(Encoding codec)=>codec.GetPreamble().Concat(codec.GetBytes(first)).ToArray();
      Assert(PageText.Extract(Marked(new UTF8Encoding(true)),"text/plain; charset=gbk")==first&&
        PageText.Extract(Marked(Encoding.Unicode),plain)==first&&
        PageText.Extract(gb.GetBytes(first),plain)==first,
        "Page text honors Unicode BOMs and can read undeclared Chinese text");
      foreach(var gate in new[]{
        "<title>Just a moment...</title>"+Article(second),
        "<title>安全验证</title>"+Article(first),
        "<form id='challenge-form'><input type='hidden'></form>"+Article(second),
        Article("Verify that you are human before visiting this page. "+first),
        Article("请完成<strong>安全</strong>验证，稍后继续访问该页面。"+second),
        "<title>账号登录</title><form><input type=password></form>"+Article(first),
        "<input type=password><p>请输入账号和密码以访问当前用户的页面内容。</p>",
        Article(first+" 登录后查看全文 "+second),
        Article("Please sign in to continue reading this story. "+second)
      })Assert(Read(gate)=="","Page text rejects login and verification interstitials");
      Assert(Read("<nav>登录 注册</nav>"+Article("验证码的有效期为五分钟。"+first))=="验证码的有效期为五分钟。"+first,
        "A login link or discussion of codes does not suppress a real article");
      Assert(Read("<nav>"+first+"</nav><script>"+second+"</script><div>加载中</div>")==""&&
        Read("<p><a href='/one'>"+first+"</a><a href='/two'>"+second+"</a></p>")==""&&
        Read(" \t \r\n",plain)==""&&Read("123456789012345678901234567890",plain)=="",
        "Page text ignores empty shells, link lists and non-prose responses");
      Assert(PageText.Extract(null,html)==""&&PageText.Extract(Array.Empty<byte>(),plain)==""&&
        Read(first,"image/png")==""&&Read(first,"application/json")==""&&Read(first,"text/html; charset=utf-7")==""&&
        Read(first+"\0"+second,plain)==""&&PageText.Extract(new byte[]{0xff,0xff,0xff},"text/plain; charset=utf-8")=="",
        "Page text rejects unsupported data, control bytes and malformed encodings");
      var padded=first+new string('文',5999-first.Length);
      Assert(Read(Article(padded+"\U0001F33C"+second))==padded&&Read(new string('文',9000),plain).Length==6000,
        "Page text caps UTF-16 output without splitting a surrogate pair");
      var boundary=Encoding.UTF8.GetBytes(first.PadRight(2*1024*1024-Encoding.UTF8.GetByteCount(first)+first.Length,' '));
      Assert(PageText.Extract(boundary,plain)==first&&PageText.Extract(new byte[boundary.Length+1],html)=="",
        "Page text accepts the two MiB boundary and rejects larger responses");
      Assert(Read("<script>"+new string('<',500000)+Article(first))==""&&
        Read("<div title='"+new string('>',500000)+Article(second))==""&&
        Read("<!--"+new string('-',500000)+Article(first))==""&&
        Read(string.Concat(Enumerable.Repeat("<div>",10000))+first)==""&&
        Read(new string('<',110000)+first)==""&&Read(new string('&',120000))=="",
        "Page text handles malformed raw elements, unterminated attributes, deep nesting and delimiter floods");
    }
  }
}
#endif
