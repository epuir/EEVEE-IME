#if CHECK
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    // Hold real adapter turns open until all requests arrive. No network or Codex process.
    sealed class ParallelTransport:HttpMessageHandler {
      readonly ModelProfile recipient;
      internal readonly ConcurrentDictionary<string,Action> Finish=new ConcurrentDictionary<string,Action>();
      internal readonly HashSet<CodexText> Workers=new HashSet<CodexText>();
      internal int Interrupted,Released;
      internal ParallelTransport(ModelProfile p){recipient=p;}
      internal void Bind(CodexText worker){
        if(worker.Recipient!=recipient)throw new Exception("Independent worker changed model");
        lock(Workers){
          if(!Workers.Add(worker))return;
        }
        string thread=Guid.NewGuid().ToString("N");
        var json=new JavaScriptSerializer();
        worker.TestTransport=(payload,emit)=>{
          var row=json.Deserialize<Dictionary<string,object>>(payload);
          string method=(string)row["method"];
          if(method=="initialized")return;
          void Reply(object result)=>emit(json.Serialize(new{id=row["id"],result}));
          switch(method){
            case "initialize":Reply(new{});break;
            case "account/read":Reply(new{account=new{type="chatgpt"}});break;
            case "thread/start":
              Reply(new{thread=new{id=thread,ephemeral=true},model=recipient.Model,modelProvider="openai",
                isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});
              break;
            case "turn/start":
              string key=Key(payload);
              Reply(new{turn=new{id=key}});
              Finish[key]=()=>{
                emit(json.Serialize(new{method="item/completed",@params=new{threadId=thread,turnId=key,
                  item=new{type="agentMessage",text=key}}}));
                emit(json.Serialize(new{method="turn/completed",@params=new{threadId=thread,turn=new{id=key,status="completed"}}}));
              };
              break;
            case "turn/interrupt":Interlocked.Increment(ref Interrupted);Reply(new{});break;
            case "thread/unsubscribe":Interlocked.Increment(ref Released);Reply(new{status="unsubscribed"});break;
            default:throw new Exception("Unexpected offline transport method "+method);
          }
        };
      }
      static string Key(string body)=>new[]{"tab-alpha","tab-beta","tab-gamma","resident-probe"}.Single(body.Contains);
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken token){
        if(message.RequestUri.AbsoluteUri!=recipient.Endpoint()||message.Headers.Authorization?.Parameter!=recipient.Secret)
          throw new Exception("Independent HTTP request changed recipient");
        string key=Key(await message.Content.ReadAsStringAsync());
        var gate=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Finish[key]=()=>gate.TrySetResult(true);
        using(token.Register(()=>gate.TrySetCanceled()))await gate.Task.ConfigureAwait(false);
        var json=new JavaScriptSerializer();
        string reply=recipient.Aioa?
          "data: "+json.Serialize(new{type="response.output_text.delta",delta=key})+"\n\ndata: [DONE]\n\n":
          json.Serialize(new{choices=new[]{new{message=new{content=key},finish_reason="stop"}}});
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(reply,Encoding.UTF8,recipient.Aioa?"text/event-stream":"application/json")};
      }
    }
    static async Task CheckIndependentRequests(){
      foreach(int id in ModelProfile.Providers){
        var p=ModelProfile.Preset(id);
        if(!p.Codex())p.Secret="offline-tab-test";
        if(id==1)p.Model="deepseek-v4-pro";
        if(id==2){p.Model="offline-script";p.Base="https://example.invalid/v1";}
        if(p.Aioa)p.AioaModelId="offline-tab";
        var mock=new ParallelTransport(p);
        using var service=new ModelService(mock){TestCodexWorker=mock.Bind};
        service.Select(p); // Exercise the resident worker path as well as one-shot jobs.
        using var lifetime=new CancellationTokenSource(12000);
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        Task<string> Start(string key,bool independent=true)=>service.Chat(p,"offline",key,512,
          key=="tab-beta"?stop.Token:lifetime.Token,longCommand:true,independent:independent);
        try{
          var a=Start("tab-alpha");var b=Start("tab-beta");var c=Start("tab-gamma");
          var regular=p.Codex()?Start("resident-probe",false):null;
          await WaitFor(()=>mock.Finish.Count==(regular==null?3:4));
          Assert(!a.IsCompleted&&!b.IsCompleted&&!c.IsCompleted&&(regular==null||mock.Workers.Count==4),
            "Independent requests overlap on the selected transport · "+p.Name());
          stop.Cancel();
          try{await b;}catch(OperationCanceledException){}
          mock.Finish["tab-gamma"]();
          Assert(b.IsCanceled&&await c=="tab-gamma"&&!a.IsCompleted,
            "Cancellation leaves other in-flight jobs independent · "+p.Name());
          mock.Finish["tab-alpha"]();
          Assert(await a=="tab-alpha","Reverse completion delivers the original result · "+p.Name());
          if(regular!=null){
            mock.Finish["resident-probe"]();
            Assert(await regular=="resident-probe"&&mock.Interrupted==1&&mock.Released==4,
              "Independent commands leave the resident Codex transport intact and release all threads");
          }
        }finally{lifetime.Cancel();}
      }
    }
  }
}
#endif
