#if CHECK
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckFields(){
      CheckFocus();
      FieldKind Identify(string app,string id,string cls,string name,bool doc=false,bool pwd=false,FieldKind scope=FieldKind.Text)=>
        CommandField.Identify(app,scope,id,cls,name,doc,pwd);
      Assert(Identify("msedge.exe","addressEditBox","","",scope:FieldKind.Search)==FieldKind.Address,"Field: Edge omnibox outranks generic search");
      Assert(Identify("chrome.exe","","OmniboxViewViews","")==FieldKind.Address,"Field: Chrome toolbar address control");
      Assert(Identify("firefox.exe","urlbar-input","","")==FieldKind.Address,"Field: Firefox location");
      Assert(Identify("msedge.exe","","","地址和搜索栏")==FieldKind.Address,"Field: localized address bar");
      Assert(Identify("msedge.exe","addressEditBox","OmniboxViewViews","地址和搜索栏",true)!=FieldKind.Address,"Field: a webpage cannot impersonate the toolbar");
      Assert(Identify("SLBrowser.exe","view_1012","","地址和搜索栏",doc:true,scope:FieldKind.Search)==FieldKind.Search&&
        Identify("SLBrowser.exe","searchBox","","搜索",doc:true)==FieldKind.Search&&
        Identify("SLBrowser.exe","view_1012","","地址和搜索栏",pwd:true)==FieldKind.Protected,
        "Field: Lenovo Browser page searches and passwords stay out of navigation");
      Assert(Identify("msedge.exe","","","",false,true,FieldKind.Address)==FieldKind.Protected,"Field: password wins over URL scope");
      Assert(Identify("notepad.exe","","","地址栏")==FieldKind.Text,"Field: application name and label alone cannot force a URL");
      Assert(Identify("chrome.exe","","","搜索",true)==FieldKind.Search&&Identify("chrome.exe","messageInput","","",true)==FieldKind.Chat,"Field: page search vs chat");
      Assert(Identify("outlook.exe","","","主题")==FieldKind.Subject,"Field: mail subject");
      Assert(CommandField.Scope("u",out var u)&&u==FieldKind.Address&&CommandField.Scope("s",out var s)&&s==FieldKind.Search&&
        CommandField.Scope("c",out var c)&&c==FieldKind.Chat&&CommandField.Scope("n",out var n)&&n==FieldKind.Number&&
        !CommandField.Scope("bad",out _),"Field: bounded TSF metadata");
      Assert(CommandField.Format(FieldKind.Number,"42","结果",null)=="42"&&
        CommandField.Format(FieldKind.Subject,"主题：进度确认","写主题",null)=="进度确认","Field: numeric value and subject formatting");
      bool blocked=false;
      try{CommandField.Format(FieldKind.Number,"42 个","数量",null);}catch(InvalidOperationException){blocked=true;}
      Assert(blocked,"Field: numbers exclude commentary");
      foreach(var bad in new[]{"javascript:alert(1)","data:text/html,hello","file:///C:/notes","https://user:abc@example.com/","https://127.0.0.1/",
          "http://localhost:7456","https://host.internal/","https://example.com/\ntext","https://example.com/%0a","https://example.com/?token=secret"})
        Assert(!PublicSearch.PublicUrl(bad),"Field: reject non-public or unsafe destination");
      var q=PublicSearch.For("天气");
      string valid="https://www.example.com/weather?city=one";
      q.Sources(new object[]{new Dictionary<string,object>{{"type","text_result"},{"url",valid}}});
      Assert(q.VerifiedLink(valid)==null,"Field: a search must complete");
      q.Call(new Dictionary<string,object>{{"query","天气"}},query=>"只说明了天气。");
      Assert(q.VerifiedLink("说明\n[天气]("+valid+")")==valid&&q.VerifiedLink(valid+"0")==null&&
        q.VerifiedLink("https://other.example.com/")==null,"Field: only exact links from this search survive");
    }
    static async Task CheckCommandFields(ModelService client,Action<bool> ToggleShot){
      var old=client.TestCodex;
      try{
        string link="https://www.example.com/city";
        var image=new byte[]{1,2,3};
        int frames=0;
        var shot=WindowShot.ForTest("msedge.exe",()=>true,()=>{frames++;return image;});
        ToggleShot(true);
        await CheckVisualIntent(client);
        shot.SetSelection("200,300,800,400");
        string browser="Microsoft Edge";
        client.TestCodex=(role,input,picture,ct,update)=>{
          Assert(input.Contains(browser)&&role.Contains(CommandField.AddressRule)&&client.TestSearch.LinkOnly&&
                 client.TestSearch.BrowserName==browser&&picture==null&&client.TestAgent==null,
                 "Field: no screenshot or project tools in known address bar");
          var search=client.TestSearch;
          search.Sources(new object[]{new Dictionary<string,object>{{"type","text_result"},{"url",link}}});
          search.Call(new Dictionary<string,object>{{"query","深圳 天气"}},q=>link);
          return Task.FromResult("深圳今天晴。来源："+link+"\n别的链接 https://other.example.com");
        };
        var response=await panel.TestAddress("深圳天气",shot);
        Assert(frames==0&&response.EndsWith("\t"+link)&&response.Contains("网址 · 已联网 · 仅本框"),"Field: single verified URL in preview");
        ToggleShot(false);
        Assert((await panel.TestAddress("深圳天气",shot)).EndsWith("\t"+link)&&frames==0,
          "Field: a late address-bar classification uses Codex text even with an obsolete capture flag");
        ToggleShot(true);
        // The Lenovo toolbar exposes a generic view ID and a localized accessible name.
        var lenovo=AppScope.FromFile(@"D:\SLBrowser\SLBrowser.exe");
        var toolbar=CommandField.Identify(lenovo,FieldKind.Search,"view_1012","","地址和搜索栏",false,false);
        Assert(toolbar==FieldKind.Address,"Field: Lenovo Browser toolbar overrides the search input scope");
        browser="联想浏览器";
        var navigation=await panel.TestFollow(lenovo,"深圳天气",field:toolbar);
        Assert(navigation.Contains("网址 · 已联网")&&navigation.EndsWith("\t"+link),"Field: Lenovo Browser returns a verified URL instead of keywords");
        int calls=0;
        client.TestCodex=(role,input,picture,ct,update)=>{calls++;return Task.FromResult("https://invented.example.com");};
        Assert((await panel.TestAddress("深圳天气",shot)).StartsWith("?@\t")&&calls==2,"Field: an older client gets a non-insertable question after retry");
        Assert((await panel.TestAddress("不要联网查天气",shot)).StartsWith("!\t")&&calls==2,"Field: respect web opt out");
        Assert((await panel.TestFollow("chrome.exe","天气",field:FieldKind.Protected)).StartsWith("!\t")&&calls==2,"Field: protected input sends nothing");
        client.TestCodex=(role,input,picture,ct,update)=>{
          Assert(client.TestSearch?.Used==false&&role.Contains("搜索框"),"Field: search input does not run a web search");
          return Task.FromResult("关键词：深圳 今日天气");
        };
        Assert((await panel.TestFollow("msedge.exe","深圳今天天气",field:FieldKind.Search)).EndsWith("\t深圳 今日天气"),"Field: keywords only");
        Assert(CommandField.Clarification(FieldKind.Chat,"你几点到？")==null&&
          CommandField.Clarification(FieldKind.Address,"目的地是哪里？")=="目的地是哪里？","Field: a drafted message is distinct from a navigation clarification");
        client.TestCodex=(role,input,picture,ct,update)=>Task.FromResult(CommandField.AskTag+"你希望看哪个展馆？");
        var ask=await panel.TestFollow("msedge.exe","帮我查那个展馆的预约入口",field:FieldKind.Address);
        var values=ask.Split('\t');
        Assert(values.Length==4&&values[0]=="?@"&&values[3]=="你希望看哪个展馆？","Field: separate non-insertable question");
        client.TestCodex=(role,input,picture,ct,update)=>{
          Assert(input.Contains("直接上文")&&input.Contains("预约入口")&&input.Contains("等待补充")&&input.Contains("美术馆"),
            "Field: original request and clarification reach the next turn");
          var search=client.TestSearch;
          search.Call(new Dictionary<string,object>{{"query","美术馆"}},q=>"NONE");
          search.Call(new Dictionary<string,object>{{"query","美术馆 预约入口"}},q=>{
            search.Sources(new object[]{new Dictionary<string,object>{{"type","text_result"},{"url",link}}});
            return link;
          });
          Assert(search.VerifiedLink("https://invented.example.com")==null,"Field: no silent URL substitution");
          return Task.FromResult(link);
        };
        var reply=await panel.TestFollow("msedge.exe","美术馆",values[1],field:FieldKind.Address);
        Assert(reply.StartsWith("+@\t")&&reply.EndsWith("\t"+link)&&reply.Contains("参考 1 轮"),"Field: refined search produces the final verified URL");
        ToggleShot(false);
        client.TestCodex=(role,input,picture,ct,update)=>Task.FromResult(input.Contains("直接上文")?"周五见。":CommandField.AskTag+"哪天见面？");
        Box("Keys").Text="<帮我约个时间>";
        Assert(await Result()=="哪天见面？"&&(string)panel.Get<Button>("Confirm").Content=="回答问题","Panel prompts for clarification");
        Click("Confirm");
        Assert(Box("Keys").Text=="<"&&List.Items.Count==0,"Panel confirm enters reply mode without inserting a question");
        Box("Keys").Text="<周五>";
        Assert(await Result()=="周五见。"&&(string)panel.Get<Button>("Confirm").Content!="回答问题","Panel reply reaches final preview");
        Box("Keys").Clear();
        client.TestCodex=(role,input,picture,ct,update)=>Task.FromResult("正常回答");
        Assert((await panel.TestFollow("msedge.exe","这里是网页里的对话吗",field:FieldKind.Chat)).EndsWith("\t正常回答"),"Field: same browser chat stays conversational");
      }finally{client.TestCodex=old;ToggleShot(false);}
    }
  }
  internal partial class PanelApp {
    internal Task<string> TestAddress(string prompt,WindowShot shot,Discussion chat=null,System.Threading.CancellationToken ct=default(System.Threading.CancellationToken),FieldKind field=FieldKind.Address,string parent="",string fieldKey=null)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",ct,shot,appName:"msedge.exe",owner:"test-address",field:field,chat:chat,parent:parent,fieldKey:fieldKey,allowSites:true,nativeText:chat?.PageSelection!=null);
    internal SiteMemory TestSites=>sites;
  }
}
#endif
