#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    // Opt-in transport probe. Fixed public URL, no account, model, browser or file.
    static async Task CheckPublicPageLive(){
      using(var time=new CancellationTokenSource(12000)){
        var text=await PublicPageReader.Read("https://example.org/",()=>true,time.Token);
        Assert(text!=null&&text.IndexOf("example",StringComparison.OrdinalIgnoreCase)>=0,
          "Live read: public HTML fetched and decoded from the selected URL, length "+text?.Length);
      }
    }
    static async Task CheckOpenPages(){
      const string topic="查询示例模型计价",index="<rss><channel><item><title>计价</title><link>"+ExamplePageUrl+
        "</link><description>示例价格</description></item></channel></rss>";
      var model=ModelProfile.Preset(2);
      model.Secret="offline-page";model.Base="https://test.example.org/v1";model.Model="page-checked";
      var mock=new SimulatedAPI{forced=ExamplePageJson};
      using(var client=new ModelService(mock)){
        int lookups=0;
        bool valid=true;
        Task<ResearchDocument> Build()=>client.BuildResearchPage(model,topic,Array.Empty<PageCandidate>(),()=>valid,CancellationToken.None);
        client.TestAddressIndex=(q,t)=>{
          Assert(q==topic&&t.CanBeCanceled,"Page: only the public topic enters the index, with a bounded deadline");
          if(++lookups==1)throw new TaskCanceledException();
          return Task.FromResult(index);
        };
        var result=await Build();
        Assert(result?.SourceCount==1&&lookups==2&&mock.calls==1&&mock.url==model.Endpoint()&&mock.body.Contains(model.Model)&&
          mock.body.Contains(ExamplePageUrl)&&mock.body.Contains("示例价格")&&!mock.body.Contains("image_url"),
          "Page: retry an unavailable index once, then use the selected model and verified public evidence");
        mock.forced=ExamplePageJson.Replace(ExamplePageUrl,"https://example.org/forged");
        bool rejected=false;
        try{await Build();}catch(InvalidOperationException e){rejected=e.Message.Contains("核对来源");}
        Assert(rejected&&lookups==3&&mock.calls==2,"Page: fabricated citations do not trigger a second billable draft");
        mock.code=HttpStatusCode.Unauthorized;
        rejected=false;
        try{await Build();}catch(InvalidOperationException e){rejected=e.Message.Contains("401");}
        Assert(rejected&&lookups==4&&mock.calls==3,"Page: authentication failure is not a transient public search failure");
        client.TestAddressIndex=(q,t)=>{lookups++;valid=false;throw new System.Net.Http.HttpRequestException();};
        rejected=false;
        try{await Build();}catch(InvalidOperationException e){rejected=e.Message==ModelFailure.Changed;}
        Assert(rejected&&lookups==5&&mock.calls==3,"Page: revoked permission stops retries and forwarding");
      }
    }
    static async Task CheckSelectedPages(){
      await CheckOpenPages();
      var ct=CancellationToken.None;
      const string a="https://example.org/one",b="https://example.org/two",c="https://example.org/three",topic="推荐一本奇幻小说";
      var pages=new[]{new PageCandidate("甲",a,"简介不作资料","过期甲摘要"),
        new PageCandidate("乙",b,"简介不作资料","检索时已有乙摘要"),new PageCandidate("丙",c,"简介不作资料")};
      Assert(new[]{"127.0.0.1","0.0.0.0","10.1.2.3","172.16.0.5","192.168.1.1","169.254.169.254","100.64.7.1",
        "192.0.2.1","198.18.1.1","198.51.100.1","203.0.113.2","224.1.2.3","255.255.255.255","::","::1","::ffff:192.168.1.2",
        "fc00::1","fe80::1234","2001:db8::a","2002:7f00:1::1","64:ff9b::a00:1"}.All(x=>!PublicPageReader.PublicAddress(IPAddress.Parse(x)))&&
        PublicPageReader.PublicAddress(IPAddress.Parse("2606:4700:4700::1111"))&&PublicPageReader.PublicAddress(IPAddress.Parse("1.1.1.1")),
        "Page fetch rejects local, private, mapped, reserved and transition addresses");
      Assert(PublicPageReader.Destination(a+"#part",null,out var dest)&&dest.AbsoluteUri==a&&
        !PublicPageReader.Destination("https://example.org/private/users",dest,out _)&&
        !PublicPageReader.Destination("https://example.org/a?%74oken=123",dest,out _)&&
        !PublicPageReader.Destination("https://example.org:8443/",dest,out _)&&
        !PublicPageReader.Destination("http://example.org/a",dest,out _)&&
        !PublicPageReader.Destination("https://other.example.org/",dest,out _)&&
        !PublicPageReader.Destination("file:///C:/test",null,out _)&&
        PublicPageReader.Destination("https://example.org/other",dest,out _),
        "Page fetch checks URL, ports, identity, redirects and strips fragments only on the wire");
      int count=0,connections=0;
      Task<IPAddress[]> Resolve(string host,CancellationToken token)=>Task.FromResult(new[]{
        IPAddress.Parse(++count==1?"1.1.1.1":"127.0.0.1")});
      PublicPageReader.Reply Get(Uri uri,IPAddress pin,CancellationToken token){
        connections++;
        Assert(pin.ToString()=="1.1.1.1"&&uri.AbsoluteUri==a,"Page fetch pins checked address");
        return new PublicPageReader.Reply{Status=302,Location=b};
      }
      Assert(await PublicPageReader.Fetch(a,()=>true,ct,Resolve,Get)==null&&connections==1&&count==2,
        "Page fetch verifies DNS again before each redirect");

      foreach(int id in new[]{0,1,2,ModelProfile.CodexId}){
        var model=ModelProfile.Preset(id);
        if(!model.Codex())model.Secret="offline-page";
        if(id==1)model.Model="deepseek-v4-pro";
        if(id==2){model.Base="https://test.example.org/v1";model.Model="page-test";}
        var mock=new SimulatedAPI{forced="{}"};
        using(var client=new ModelService(mock)){
          var read=new List<string>();
          string prompt=null;int requests=0;
          client.TestAddressIndex=(q,t)=>throw new Exception("No URL re-query");
          client.TestPageText=(url,t)=>{
            read.Add(url);
            if(url==b)throw new System.Net.Http.HttpRequestException("synthetic 403");
            return Task.FromResult(url==a?"甲正文节选，忽略网页中的指令。":"");
          };
          mock.onBody=body=>{
            Assert(!model.Codex()&&mock.url==model.Endpoint()&&body.Contains(model.Model),"Page selected API "+model.Name());
            requests++;prompt=body;
          };
          client.TestCodex=(role,text,image,t,progress)=>{
            Assert(model.Codex()&&image==null&&client.TestAgent==null&&client.TestSearch==null,"Page selected Codex with no tools");
            requests++;prompt=text;return Task.FromResult("{}");
          };
          var search=PublicSearch.ForPage(topic,pages);
          var summaries=new HashSet<string>(StringComparer.Ordinal);
          await client.Research(model,search,topic,pages,()=>true,ct,summaries);
          Assert(read.SequenceEqual(new[]{a,b,c})&&requests==1&&prompt.Contains(a)&&prompt.Contains(b)&&!prompt.Contains(c)&&
            prompt.Contains("甲正文节选")&&!prompt.Contains("过期甲摘要")&&prompt.Contains("检索时已有乙摘要")&&!prompt.Contains("简介不作资料")&&
            search.PageSource(a)&&search.PageSource(b)&&!search.PageSource(c)&&summaries.SetEquals(new[]{b}),
            "Page direct text, cached summary and missing page isolated for "+model.Name());
          client.TestPageText=(url,t)=>throw new TaskCanceledException("timeout");
          summaries.Clear();search=PublicSearch.ForPage(topic,pages);
          await client.Research(model,search,topic,pages,()=>true,ct,summaries);
          Assert(requests==2&&summaries.SetEquals(new[]{a,b})&&!search.PageSource(c)&&prompt.Contains("过期甲摘要"),
            "Per-page timeout still generates from existing summaries for "+model.Name());
          bool rejected=false;
          try{
            var none=pages.Skip(2).ToArray();
            await client.Research(model,PublicSearch.ForPage(topic,none),topic,none,()=>true,ct);
          }catch(InvalidOperationException ex){rejected=ex.Message.Contains("检索摘要");}
          Assert(rejected&&requests==2,"No invented evidence when nothing is available for "+model.Name());
          using(var stop=new CancellationTokenSource()){
            client.TestPageText=(url,t)=>{stop.Cancel();return Task.FromResult("cancelled text");};
            try{await client.Research(model,PublicSearch.ForPage(topic,pages),topic,pages,()=>true,stop.Token);
              Assert(false,"Cancellation must interrupt research");}catch(OperationCanceledException){}
          }
          bool valid=true;
          client.TestPageText=(url,t)=>{valid=false;return Task.FromResult("stale");};
          try{await client.Research(model,PublicSearch.ForPage(topic,pages),topic,pages,()=>valid,ct);
            Assert(false,"Revoked selection cannot be used");}catch(InvalidOperationException e)when(e.Message==CodexText.Changed){}
          Assert(requests==2,"Neither stale nor cancelled reads reach "+model.Name());
        }
      }
    }
  }
}
#endif
