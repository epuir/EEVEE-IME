using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace EeveeIme {
  // A bounded text reader for an already downloaded response. No DOM,
  // scripting, external entities, stylesheets or subresource requests.
  internal static class PageText {
    const int Limit=6000,MaxBytes=2*1024*1024;
    internal static string Extract(byte[] bytes,string contentType){
      if(bytes==null||bytes.Length==0||bytes.Length>MaxBytes||contentType?.Length>4096)return "";
      string mime="",charset=null;
      if(!string.IsNullOrWhiteSpace(contentType)){
        if(!MediaTypeHeaderValue.TryParse(contentType,out var type))return "";
        mime=type.MediaType.ToLowerInvariant();
        if(mime!="text/html"&&mime!="application/xhtml+xml"&&mime!="text/plain")return "";
        charset=type.CharSet;
      }
      string source;
      try{source=Decode(bytes,charset,mime!="text/plain");}
      catch(ArgumentException){return "";}
      catch(NotSupportedException){return "";}
      if(string.IsNullOrWhiteSpace(source)||source.IndexOf('\0')>=0||source.StartsWith("%PDF-",StringComparison.Ordinal))return "";
      foreach(char c in source)if(char.IsControl(c)&&!char.IsWhiteSpace(c))return "";
      if(mime.Length==0){
        char first=source.TrimStart()[0];
        if(first=='{'||first=='[')return "";
        mime=first=='<'?"text/html":"text/plain";
      }
      if(mime=="text/plain"){
        var plain=new Paragraphs();
        plain.Append(source,false,true);
        return Accept(plain,"",false);
      }
      return ReadHtml(source);
    }

    static string Decode(byte[] bytes,string charset,bool html){
      bool Starts(byte a,byte b)=>bytes.Length>=2&&bytes[0]==a&&bytes[1]==b;
      string Read(int code,int start=0)=>Encoding.GetEncoding(code,EncoderFallback.ExceptionFallback,
        DecoderFallback.ExceptionFallback).GetString(bytes,start,bytes.Length-start);
      if(Starts(0xef,0xbb)&&bytes.Length>=3&&bytes[2]==0xbf)return Read(65001,3);
      if(Starts(0xff,0xfe))return Read(1200,2);
      if(Starts(0xfe,0xff))return Read(1201,2);
      if(html&&string.IsNullOrWhiteSpace(charset)){
        // Only the leading bytes can declare a document encoding. Reuse
        // the same tag scanner so comments and script literals are ignored.
        var start=Encoding.ASCII.GetString(bytes,0,Math.Min(bytes.Length,8192));
        int pos=0;
        while((pos=start.IndexOf('<',pos))>=0){
          var tag=ReadTag(start,ref pos);
          if(tag.Name=="body")break;
          if(tag.Name=="meta"&&!string.IsNullOrEmpty(tag.Charset)){charset=tag.Charset;break;}
        }
      }
      switch((charset??"").Trim(' ','\t','\'','"').ToLowerInvariant()){
        case "":
          try{return Read(65001);}
          catch(DecoderFallbackException){return Read(54936);}
        case "utf8":case "utf-8":case "us-ascii":return Read(65001);
        case "utf-16":case "utf-16le":return Read(1200);
        case "utf-16be":return Read(1201);
        case "gbk":case "gb2312":case "gb_2312-80":case "cp936":case "x-gbk":case "windows-936":return Read(936);
        case "gb18030":return Read(54936);
        case "big5":case "big5-hkscs":case "cp950":return Read(950);
        case "iso-8859-1":case "windows-1252":return Read(1252);
        default:return "";
      }
    }

    sealed class Paragraphs {
      readonly StringBuilder text=new StringBuilder();
      char pending;
      internal int Letters,NonLink;
      internal bool Full=>text.Length>=Limit;
      internal void Break(){pending='\n';}
      internal void Append(string value,bool link,bool preserveLines=false){
        foreach(char c in value){
          if(Full)break;
          if(char.IsWhiteSpace(c)){
            if(preserveLines&&(c=='\r'||c=='\n'))Break();
            else if(pending==0)pending=' ';
            continue;
          }
          if(char.IsControl(c)||c=='\u200b'||c=='\ufeff'||c=='\u00ad'||(c>='\u202a'&&c<='\u202e'))continue;
          if(pending!=0&&text.Length>0)text.Append(pending);
          pending='\0';
          if(Full)break;
          text.Append(c);
          if(char.IsLetter(c)){Letters++;if(!link)NonLink++;}
        }
      }
      internal string Result(){
        if(text.Length>0&&char.IsHighSurrogate(text[text.Length-1]))text.Length--;
        return text.ToString().TrimEnd();
      }
    }

    static bool Contains(string text,params string[] phrases){
      foreach(var phrase in phrases)if(text.IndexOf(phrase,StringComparison.OrdinalIgnoreCase)>=0)return true;
      return false;
    }
    static string Accept(Paragraphs content,string title,bool login){
      if(content.NonLink<16||content.NonLink*3<content.Letters)return "";
      var text=content.Result();
      string heading=title.Trim();
      if(Contains(heading,"just a moment","attention required","access denied","security check","captcha",
          "verify you are human","安全验证","访问验证","人机验证","访问受限","登录后查看","百度安全验证"))return "";
      if(heading.Length<64&&(heading.StartsWith("登录",StringComparison.Ordinal)||
          heading.StartsWith("sign in",StringComparison.OrdinalIgnoreCase)||
          heading.StartsWith("log in",StringComparison.OrdinalIgnoreCase)||
          Contains(heading,"用户登录","账号登录","账户登录","密码登录","扫码登录","请登录","账号登陆")))return "";
      string lead=text.Substring(0,Math.Min(text.Length,600)).Replace('\n',' ');
      string compact=lead.Replace(" ","");
      if(Contains(compact,"请完成安全验证","请完成人机验证","请完成验证","访问过于频繁","检测到异常访问","请拖动滑块",
          "请输入验证码","请进行安全验证","登录后才能查看","登录后继续阅读","登录后查看全文","请先登录后",
          "登录后可查看全文","登录后查看完整","请登录后继续","请登录后查看","登录后阅读全文"))return "";
      if(Contains(lead,"verify you are human","verify that you are human","checking your browser",
          "checking if the site connection is secure","enable javascript and cookies to continue",
          "unusual traffic from your computer network","please complete the security check",
          "sign in to continue","log in to continue","sign in to read","subscribe to continue reading"))return "";
      if(content.NonLink<250&&(login||Contains(lead,"请先登录","请登录后","登录后可见","验证码验证","请启用JavaScript",
          "please log in","please sign in","access denied","enable javascript","page not found","页面不存在","页面已删除",
          "just a moment","complete the captcha","人机验证","正在验证","验证后继续","访问异常","加载中，请稍候")))return "";
      return text;
    }

    [Flags] enum Scope { Visible=0,Hidden=1,Article=2,Main=4,Link=8,Pre=16 }
    struct Tag {
      internal string Name,Charset,Title;
      internal bool Close,Single,Password,Challenge;
      internal Scope Flags;
      internal void Attribute(string key,string value){
        if(Name=="meta"){
          if(key=="charset")Charset=value;
          else if(key=="content"&&MediaTypeHeaderValue.TryParse(value,out var type))Charset=type.CharSet;
          return;
        }
        if(key=="hidden"||key=="inert"||key=="aria-hidden"&&value=="true")Flags|=Scope.Hidden;
        if(key=="type"&&Name=="input"&&value=="password")Password=true;
        if(key=="style"){
          var style=value.Replace(" ","").Replace("\t","").Replace("\r","").Replace("\n","");
          if(style.Contains("display:none")||style.Contains("visibility:hidden"))Flags|=Scope.Hidden;
        }
        if(key!="id"&&key!="class"&&key!="role"&&key!="itemprop")return;
        foreach(var word in value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries)){
          switch(word){
            case "article":case "articlebody":case "article-content":case "entry-content":case "post-content":
              Flags|=Scope.Article;break;
            case "main":case "main-content":Flags|=Scope.Main;break;
            case "challenge-form":case "cf-challenge-running":case "cf-error-details":case "captcha-container":
              Challenge=true;break;
            case "navigation":case "navbar":case "nav":case "menu":case "sidebar":case "banner":
            case "contentinfo":case "footer":case "breadcrumb":case "breadcrumbs":case "advertisement":
            case "ads":case "comments":case "related":case "share":case "cookie-banner":
              Flags|=Scope.Hidden;break;
          }
        }
      }
    }

    static bool Letter(char c)=>c>='a'&&c<='z'||c>='A'&&c<='Z';
    static bool EndName(char c)=>char.IsWhiteSpace(c)||c=='>'||c=='/';
    // pos always advances, including for incomplete tags. Raw elements are
    // consumed up to their matching end tag, never tokenized as nested HTML.
    static Tag ReadTag(string s,ref int pos){
      int n=s.Length;
      var tag=new Tag();
      if(++pos>=n)return tag;
      if(s[pos]=='!'||s[pos]=='?'){
        string end=pos+3<=n&&string.CompareOrdinal(s,pos,"!--",0,3)==0?"-->":
          pos+8<=n&&string.CompareOrdinal(s,pos,"![CDATA[",0,8)==0?"]]>":">";
        int stop=s.IndexOf(end,pos,StringComparison.Ordinal);
        pos=stop<0?n:stop+end.Length;return tag;
      }
      if(s[pos]=='/'){tag.Close=true;pos++;}
      if(pos>=n||!Letter(s[pos]))return tag;
      int begin=pos,attrs=0;
      while(pos<n&&!EndName(s[pos]))pos++;
      string name=pos-begin<=64?s.Substring(begin,pos-begin).ToLowerInvariant():"?";
      while(pos<n&&s[pos]!='>'){
        if(char.IsWhiteSpace(s[pos])){pos++;continue;}
        if(s[pos]=='/'){tag.Single=++pos<n&&s[pos]=='>';continue;}
        if(++attrs>256){pos=n;return default;}
        int keyStart=pos;
        while(pos<n&&!EndName(s[pos])&&s[pos]!='=')pos++;
        string key=pos-keyStart<=24?s.Substring(keyStart,pos-keyStart).ToLowerInvariant():"";
        while(pos<n&&char.IsWhiteSpace(s[pos]))pos++;
        string value="";
        if(pos<n&&s[pos]=='='){
          pos++;
          while(pos<n&&char.IsWhiteSpace(s[pos]))pos++;
          char quote=pos<n&&(s[pos]=='\''||s[pos]=='"')?s[pos++]:'\0';
          int from=pos;
          while(pos<n&&(quote==0?s[pos]!='>'&&!char.IsWhiteSpace(s[pos]):s[pos]!=quote))pos++;
          if(pos-from<=2048)value=WebUtility.HtmlDecode(s.Substring(from,pos-from)).ToLowerInvariant();
          if(quote!=0&&pos<n)pos++;
        }
        if(!tag.Close){tag.Name=name;tag.Attribute(key,value);}
      }
      if(pos>=n)return default;
      pos++;tag.Name=name;
      if(!tag.Close&&(name=="script"||name=="style"||name=="title"||name=="textarea"||name=="iframe")){
        string close="</"+name;
        int end=pos;
        while((end=s.IndexOf(close,end,StringComparison.OrdinalIgnoreCase))>=0){
          int after=end+close.Length;
          if(after<n&&EndName(s[after]))break;
          end=after;
        }
        if(name=="title"&&end>=pos)tag.Title=WebUtility.HtmlDecode(s.Substring(pos,Math.Min(256,end-pos)));
        int finish=end<0?-1:s.IndexOf('>',end);
        pos=finish<0?n:finish+1;tag.Single=true;
      }
      return tag;
    }

    static HashSet<string> Names(string words)=>new HashSet<string>(words.Split(' '),StringComparer.Ordinal);
    static readonly HashSet<string> skip=Names("head nav aside footer menu form button select template noscript svg canvas object dialog audio video");
    static readonly HashSet<string> empty=Names("area base br col embed hr img input link meta param source track wbr");
    static readonly HashSet<string> blocks=Names("article main section div p h1 h2 h3 h4 h5 h6 br hr ul ol li dt dd blockquote pre tr td th figcaption");
    static string ReadHtml(string source){
      var stack=new List<(string Name,Scope Flags)>();
      var body=new Paragraphs();var main=new Paragraphs();var article=new Paragraphs();
      int pos=0,count=0;
      bool login=false;
      string title="";
      Scope Current()=>stack.Count==0?Scope.Visible:stack[stack.Count-1].Flags;
      while(pos<source.Length){
        var flags=Current();
        int open=source.IndexOf('<',pos);
        if(open<0)open=source.Length;
        if(open>pos&&(flags&Scope.Hidden)==0){
          string value=WebUtility.HtmlDecode(source.Substring(pos,open-pos));
          bool link=(flags&Scope.Link)!=0,pre=(flags&Scope.Pre)!=0;
          body.Append(value,link,pre);
          if((flags&Scope.Main)!=0)main.Append(value,link,pre);
          if((flags&Scope.Article)!=0)article.Append(value,link,pre);
        }
        if(open==source.Length)break;
        if(++count>100000)return "";
        pos=open;
        var tag=ReadTag(source,ref pos);
        var name=tag.Name;
        if(name==null){
          if(pos==open+1&&(flags&Scope.Hidden)==0){
            body.Append("<",false);
            if((flags&Scope.Main)!=0)main.Append("<",false);
            if((flags&Scope.Article)!=0)article.Append("<",false);
          }
          continue;
        }
        if(tag.Title!=null)title=tag.Title;
        if(tag.Challenge)return "";
        login|=tag.Password;
        if((flags&Scope.Hidden)==0&&blocks.Contains(name)){
          body.Break();main.Break();article.Break();
        }
        if(tag.Close){
          for(int i=stack.Count-1;i>=0;i--)if(stack[i].Name==name){stack.RemoveRange(i,stack.Count-i);break;}
          continue;
        }
        if(tag.Single||empty.Contains(name))continue;
        if(name=="body"&&stack.Count>0&&stack[stack.Count-1].Name=="head")stack.RemoveAt(stack.Count-1);
        if(stack.Count>0&&stack[stack.Count-1].Name==name&&(name=="p"||name=="li"||name=="td"||name=="tr"))
          stack.RemoveAt(stack.Count-1);
        if(stack.Count>=192)return "";
        flags=Current()|tag.Flags;
        if(skip.Contains(name)||name=="header"&&(flags&Scope.Article)==0)flags|=Scope.Hidden;
        if(name=="a")flags|=Scope.Link;
        if(name=="pre")flags|=Scope.Pre;
        if(name=="article")flags|=Scope.Article;
        if(name=="main")flags|=Scope.Main;
        stack.Add((name,flags));
      }
      var best=article.NonLink>=16?article:main.NonLink>=16?main:body;
      return Accept(best,title,login);
    }
  }
}
