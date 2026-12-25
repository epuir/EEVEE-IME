using System;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  // Keep each original document, its scripts and its media in a separate browsing context.
  internal static class StitchDocument {
    static string Hash(string text){
      using(var sha=SHA256.Create())
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text.Replace("\r",""))));
    }

    internal static string Render(PageCandidate[] pages){
      if(pages==null||pages.Length<1||pages.Length>5)return null;
      var tabs=new StringBuilder();
      var panels=new StringBuilder();
      for(int i=0;i<pages.Length;i++){
        var page=pages[i];
        if(page==null||!PageCandidate.Allowed(page.Url))return null;
        int n=i+1;
        string url=WebUtility.HtmlEncode(page.Url);
        string host=WebUtility.HtmlEncode(new Uri(page.Url).IdnHost);
        string label=CommandChoice.Clean(page.Label??"",100)&&!string.IsNullOrWhiteSpace(page.Label)&&page.Label!=page.Url
          ?WebUtility.HtmlEncode(page.Label):host;
        string title=$"{n} · {label}"+(label==host?"":" · "+host);
        tabs.Append($"<button aria-controls='page{n}' aria-pressed='false' title='单独查看 {title}'><b>{n}</b><span>{label}</span></button>");
        panels.Append($"<section id='page{n}' aria-label='{title}'><div class='bar'><b>{n}</b><strong title='{label}'>{label}</strong>");
        if(label!=host)panels.Append($"<small title='{host}'>{host}</small>");
        panels.Append($"<a href='{url}' target='_blank' rel='noopener noreferrer' aria-label='打开原站 {title}' title='在新标签页打开 {host}'>打开原站 ↗</a></div>");
        panels.Append($"<iframe src='{url}' title='{title}' referrerpolicy='no-referrer' "+
          "sandbox='allow-scripts allow-same-origin allow-forms allow-popups' allowfullscreen "+
          "allow=\"picture-in-picture *; encrypted-media *; autoplay 'none'; camera 'none'; microphone 'none'; "+
          "geolocation 'none'; display-capture 'none'; payment 'none'; clipboard-read 'none'; clipboard-write 'none'\"></iframe></section>");
      }

      var html=new StringBuilder("<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'>");
      html.Append("<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; base-uri 'none'; form-action 'none'; "+
        $"frame-src https: http:; style-src 'sha256-{Hash(Style)}'; script-src 'sha256-{Hash(SwitchView)}'\">");
      html.Append("<meta name='viewport' content='width=device-width,initial-scale=1'><meta name='referrer' content='no-referrer'>");
      html.Append($"<title>网页拼接 · EEVEE</title><style>{Style}</style></head><body>");
      html.Append("<header><h1><i></i>EEVEE<span>网页拼接</span></h1>");
      if(pages.Length>1){
        html.Append("<div role='group' aria-label='显示全部网页' hidden>"+
          "<button data-layout='tiles' aria-pressed='true' title='平铺全部网页'>平铺</button>"+
          "<button data-layout='stack' aria-pressed='false' title='上下排列全部网页'>纵排</button></div>");
        html.Append($"<nav aria-label='单独查看网页' hidden>{tabs}</nav>");
      }
      html.Append($"</header><main data-count='{pages.Length}' data-layout='tiles'>{panels}</main>");
      html.Append("<footer>联网加载原站。若网站禁止嵌入，或登录、播放受限，请点「打开原站」在新标签页查看。</footer>");
      if(pages.Length>1)html.Append($"<script>{SwitchView}</script>");
      return html.Append("</body></html>").ToString();
    }

    // Never move or recreate an iframe. Reparenting it can reload the site and reset its player.
    const string SwitchView=@"
const main=document.querySelector('main');
const layouts=document.querySelectorAll('button[data-layout]');
const tabs=document.querySelectorAll('nav button');
let layout='tiles', active=null, savedTop=0;
function show(tab, nextLayout=layout){
  if(nextLayout!==layout)savedTop=0;
  else if(!active)savedTop=main.scrollTop;
  layout=nextLayout;
  active=tab;
  main.dataset.layout=active?'single':layout;
  for(const button of layouts)button.setAttribute('aria-pressed',!active && layout===button.dataset.layout);
  for(const button of tabs){
    const panel=document.getElementById(button.getAttribute('aria-controls'));
    panel.hidden=!!active && active!==button;
    button.setAttribute('aria-pressed',active===button);
    button.title=(active===button?'返回全部网页':'单独查看')+' '+panel.getAttribute('aria-label');
  }
  main.scrollTop=active?0:savedTop;
}
for(const button of layouts)button.addEventListener('click',()=>show(null,button.dataset.layout));
for(const button of tabs)button.addEventListener('click',()=>show(active===button?null:button));
document.addEventListener('keydown',e=>{if(active && e.key==='Escape')show(null);});
for(const item of document.querySelectorAll('header [hidden]'))item.hidden=false;";

    const string Style=@"
*{box-sizing:border-box}
:root{--ink:#162e38;--muted:#516971;--line:#d6e1df;--teal:#006d61;--mint:#e2f3ed}
[hidden]{display:none!important}
body{margin:0;height:100vh;height:100dvh;display:grid;grid-template-rows:auto minmax(0,1fr) auto;
  color:var(--ink);background:#eff4f2;font:14px/1.5 system-ui,'Microsoft YaHei',sans-serif}
header,h1,header div,nav,button,.bar{display:flex;align-items:center}
header{background:white;border-bottom:1px solid var(--line);padding:10px 16px;gap:18px;min-width:0}
h1{font:800 17px Arial;letter-spacing:2px;margin:0;white-space:nowrap}
i{width:16px;height:15px;transform:skew(-18deg);border-block:4px solid var(--teal);margin-right:10px;
  background:linear-gradient(transparent 25%,var(--teal) 25% 75%,transparent 75%)}
h1 span{margin-left:10px;letter-spacing:0;font:600 15px system-ui,'Microsoft YaHei',sans-serif}
header div{background:#eff4f2;padding:3px;border-radius:9px}
button,a{font:inherit;color:inherit;cursor:pointer;white-space:nowrap;border:0;background:none;border-radius:6px}
button{height:32px;padding:0 12px;gap:7px;color:var(--muted)}
button:hover,a:hover{background:var(--mint);color:var(--teal)}
button[aria-pressed=true]{color:white;background:var(--teal);font-weight:600}
:focus-visible{outline:2px solid #be6314;outline-offset:1px}
button[data-layout]:before{content:'';width:14px;height:14px;border:1.5px solid currentColor;border-radius:3px;box-sizing:border-box;
  background:linear-gradient(currentColor,currentColor) center/100% 1px no-repeat}
button[data-layout=tiles]:before{background-image:linear-gradient(currentColor,currentColor),linear-gradient(currentColor,currentColor);background-size:100% 1px,1px 100%}
nav{min-width:0;gap:4px;flex:1}
nav button{min-width:70px;padding:0 9px}
b{display:inline-block;flex:none;min-width:20px;padding:0 4px;border-radius:5px;background:var(--mint);
  color:var(--teal);font:600 12px/20px system-ui;text-align:center}
button[aria-pressed=true] b{background:white}
nav span,strong,small{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
main{display:flex;flex-wrap:wrap;gap:10px;overflow:auto;padding:10px 12px 0;min-width:0}
section{display:grid;grid-template-rows:auto minmax(0,1fr);flex:1 0 30%;min-width:min(360px,100%);min-height:min(300px,100%);
  background:white;border:1px solid var(--line);border-radius:10px;overflow:hidden}
main[data-count='4'] section{flex-basis:45%}
main[data-layout=stack] section{flex-basis:100%;min-height:max(400px,94%)}
.bar{padding:5px 9px 5px 12px;gap:9px;min-width:0;border-bottom:1px solid var(--line)}
strong{font-weight:600}
small{color:var(--muted);font-size:12px;flex:none;max-width:42%}
a{margin-left:auto;padding:4px 6px;color:var(--teal);text-decoration:none;font-size:13px;font-weight:600}
iframe{display:block;width:100%;height:100%;min-width:0;border:0}
footer{padding:7px 14px;font-size:12px;color:var(--muted);text-align:center}
@media(max-width:960px){
  header{flex-wrap:wrap;gap:6px;padding:7px 10px}
  header div{margin-left:auto}
  nav{flex-basis:100%}
  nav button{padding:0 6px;gap:5px}
  main{padding:7px 6px 0;gap:7px}
}
@media(max-width:540px){
  h1{font-size:14px;letter-spacing:1px}
  h1 span{font-size:13px;margin-left:6px}
  button{padding:0 7px;font-size:13px}
  nav{overflow-x:auto;padding:2px}
  nav button{min-width:74px}
  .bar{gap:6px;padding-left:8px}
  footer{padding:5px 10px}
}";
  }
}
