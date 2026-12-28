#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal static class ExternalMcpChecks {
    const string Endpoint="https://tasks.example.invalid/mcp",Key="fake-readonly-token",Private="private-test-data";
    static void Check(bool ok,string test){
      if(!ok)throw new Exception("External MCP: "+test);
    }
    static async Task Reject(Func<Task> run){
      try{await run();}
      catch(ExternalMcp.Failure error){
        Check(error.InnerException==null&&!new[]{Key,Endpoint,Private}.Any(error.Message.Contains),"redact errors");
        return;
      }
      throw new Exception("External MCP: expected refusal");
    }
    internal static object Tool(string name,object hints=null,object properties=null)=>new{
      name,description="演示",annotations=hints,inputSchema=new{type="object",properties=properties??new{}}
    };
    static HttpResponseMessage Text(string body,string type="application/json")=>
      new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,type)};
    internal sealed class Handler:HttpMessageHandler {
      internal readonly List<string> calls=new List<string>();
      internal int handshakes;
      internal bool valid=true,stateful=true;
      internal string version="2025-06-18";
      internal Func<string,Map,int,object> respond;
      internal TaskCompletionSource<bool> waiting;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        var json=new JavaScriptSerializer();
        var body=(Map)json.DeserializeObject(await request.Content.ReadAsStringAsync());
        var method=(string)body["method"];
        var p=body.ContainsKey("params")?(Map)body["params"]:null;
        calls.Add(method);
        var h=request.Headers;
        valid&=request.Method==HttpMethod.Post&&request.RequestUri.AbsoluteUri==Endpoint&&
          h.Authorization?.Scheme=="Bearer"&&h.Authorization.Parameter==Key&&!h.Contains("Cookie")&&
          h.Accept.Any(x=>x.MediaType=="application/json")&&h.Accept.Any(x=>x.MediaType=="text/event-stream")&&
          (string)body["jsonrpc"]=="2.0";
        if(method=="initialize"){
          handshakes++;
          valid&=!h.Contains("MCP-Session-Id")&&!h.Contains("MCP-Protocol-Version")&&
            (string)p["protocolVersion"]=="2025-11-25"&&((Map)p["capabilities"]).Count==0;
          var result=new{protocolVersion=version,capabilities=new{tools=new{}}};
          var init=Text(json.Serialize(new{jsonrpc="2.0",id=body["id"],result}));
          if(stateful)init.Headers.Add("MCP-Session-Id","test-"+handshakes);
          return init;
        }
        valid&=h.GetValues("MCP-Protocol-Version").Single()==version&&
          (stateful?h.GetValues("MCP-Session-Id").Single()=="test-"+handshakes:!h.Contains("MCP-Session-Id"));
        if(method=="notifications/initialized"){
          valid&=!body.ContainsKey("id");
          return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
        if(waiting!=null){waiting.TrySetResult(true);await Task.Delay(Timeout.Infinite,ct);}
        int id=(int)body["id"];
        var response=respond(method,p,id);
        return response as HttpResponseMessage??Text(json.Serialize(new{jsonrpc="2.0",id,result=response}));
      }
    }
    internal static ExternalMcp Client(Handler handler)=>new ExternalMcp(Endpoint,Key,handler);
    internal static async Task Run(){
      foreach(string endpoint in new[]{"http://example.invalid/","https://user@example.invalid/","https://example.invalid/?x","https://example.invalid/#x","relative"}){
        try{ExternalMcp.Validate(endpoint,Key);throw new Exception("External MCP: invalid endpoint");}catch(ArgumentException){}
      }
      foreach(string secret in new[]{"","Bearer abc","abc\r\nxyz","abc:def"}){
        try{ExternalMcp.Validate(Endpoint,secret);throw new Exception("External MCP: invalid bearer");}catch(ArgumentException){}
      }
      var ct=CancellationToken.None;
      var positive=new{readOnlyHint=true};
      var mock=new Handler();
      int queries=0;
      mock.respond=(method,p,id)=>{
        if(method=="tools/list"){
          if(p==null)return new{tools=new[]{Tool("list_tasks"),Tool("current_user"),Tool("getIssue",positive)},nextCursor="next"};
          mock.valid&=(string)p["cursor"]=="next";
          return new{tools=new object[]{
            Tool("update_task",positive),Tool("getOrCreateIssue",positive),Tool("executeSql",positive),
            Tool("read_project",new{readOnlyHint=false}),Tool("list_issues",new{readOnlyHint=true,destructiveHint=true}),
            Tool("get_task",positive,new{action=new{type="string"}}),Tool("fetch_url",positive),
            Tool("tasks!list",positive),Tool("unknown",positive),Tool("tasks.query",positive,new{filter=new{properties=new{sql=new{}}}}),
            Tool("open_task",positive),Tool("comment_task",positive),Tool("list_users",positive,new{webhookUrl=new{}})}};
        }
        mock.valid&=method=="tools/call"&&(string)p["name"]=="list_tasks"&&(string)((Map)p["arguments"])["query"]=="搜索";
        queries++;
        if(queries==1)return new{structuredContent=new{title="结果"},content=new[]{new{type="text",text="ignored"}}};
        if(queries==2)return Text("id: 0\r\ndata:\r\n\r\n: keepalive\r\ndata: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/message\"}\r\n\r\n"+
          "event: message\r\ndata: {\"jsonrpc\":\"2.0\",\"id\":"+id+",\r\ndata: \"result\":{\"content\":[{\"type\":\"text\",\"text\":\"[1,2]\"}]}}\r\n\r\n","text/event-stream");
        if(queries==3)return new{content=new[]{new{type="text",text="纯文本"}}};
        if(queries==4)return new{content=new[]{new{type="text",text="{\"id\":1}"},new{type="text",text="{\"id\":2}"}}};
        return new{isError=true,content=new[]{new{type="text",text=Key+Private}}};
      };
      using(var client=Client(mock)){
        var tools=await client.Discover(ct);
        Check(mock.valid&&mock.calls.SequenceEqual(new[]{"initialize","notifications/initialized","tools/list","tools/list"}),"session and pagination");
        Check(tools.Count==16&&tools.Take(3).All(t=>t.ReadOnly)&&tools.Skip(3).All(t=>!t.ReadOnly),"read-only allowlist");
        var args=new Map{{"query","搜索"}};
        Check((string)((Map)await client.Read(tools[0],args,ct))["title"]=="结果","structured result");
        Check(((object[])await client.Read(tools[0],args,ct)).Length==2,"SSE JSON text");
        Check((string)await client.Read(tools[0],args,ct)=="纯文本","text fallback");
        Check(((object[])await client.Read(tools[0],args,ct)).OfType<Map>().Count()==2,"separate JSON records");
        await Reject(()=>client.Read(tools[0],args,ct));
        tools[3].ReadOnly=true;
        await Reject(()=>client.Read(tools[3],args,ct));
        await Reject(()=>client.Read(tools[0],new Map{{"filter",new[]{new{operation="write"}}}},ct));
        Check(mock.valid&&queries==5,"no forged or unsafe call");
      }
      var retry=new Handler{version="2025-11-25"};
      retry.respond=(m,p,id)=>{
        if(m=="tools/list")return new{tools=new[]{Tool("list_tasks",new{readOnlyHint=retry.handshakes==1})}};
        return new HttpResponseMessage(HttpStatusCode.NotFound);
      };
      using(var client=Client(retry)){
        await Reject(()=>client.Read(new ExternalTool{Name="list_tasks",ReadOnly=true},new Map(),ct));
        Check(retry.valid&&retry.handshakes==2&&retry.calls.Count(x=>x=="tools/call")==1,"session expiry rechecks permissions");
      }
      foreach(var fail in new Func<int,object>[]{
        id=>new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=new Uri("https://other.example.invalid")}},
        id=>new HttpResponseMessage(HttpStatusCode.Forbidden){Content=new StringContent(Key+Private)},
        id=>new HttpResponseMessage(HttpStatusCode.NotFound),
        id=>Text("{\"jsonrpc\":\"2.0\",\"id\":"+id+",\"error\":{\"message\":\""+Private+"\"}}"),
        id=>Text("{\"jsonrpc\":\"2.0\",\"id\":-8,\"result\":{}}"),
        id=>Text(new string('a',2*1024*1024+1)),
        id=>Text("data: x\n","text/event-stream"),
        id=>new{tools=new[]{Tool("list_tasks"),Tool("list_tasks")}},
        id=>throw new IOException(Endpoint+Key+Private)
      }){
        var bad=new Handler{stateful=false,respond=(m,p,id)=>fail(id)};
        using(var client=Client(bad))await Reject(()=>client.Discover(ct));
        Check(bad.valid&&bad.calls.Count==3,"stateless failures never retried");
      }
      var slow=new Handler{waiting=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)};
      using(var stop=new CancellationTokenSource(4000))
      using(var client=Client(slow)){
        var pending=client.Discover(stop.Token);
        await Task.WhenAny(slow.waiting.Task,pending);
        stop.Cancel();
        try{await pending;throw new Exception("External MCP: cancellation failed");}catch(OperationCanceledException){}
      }
    }
  }
}
#endif
