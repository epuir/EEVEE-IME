#if CHECK
using System;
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
    sealed class GenerationFixture:HttpMessageHandler {
      internal readonly List<string> Bodies=new List<string>();
      internal readonly Queue<(string Text,string Finish)> Answers=new Queue<(string,string)>();
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        Bodies.Add(await req.Content.ReadAsStringAsync());
        var json=new JavaScriptSerializer();
        var next=Answers.Dequeue();
        string Event(object row)=>"data: "+json.Serialize(row)+"\n\n";
        bool responses=req.RequestUri.AbsolutePath.EndsWith("/responses",StringComparison.Ordinal);
        string data;
        if(responses){
          data=Event(new{type="response.output_text.delta",delta=next.Text});
          if(next.Finish=="length")data+=Event(new{type="response.incomplete",response=new{incomplete_details=new{reason="max_output_tokens"}}});
          if(next.Finish=="stop")data+="data: [DONE]\n\n";
          if(next.Finish=="blocked")data+=Event(new{type="response.refusal.done"});
        }else{
          data=Event(new{choices=new[]{new{delta=new{content=next.Text,reasoning_content="private reasoning"},finish_reason=next.Finish}}});
          if(next.Finish!=null)data+="data: [DONE]\n\n";
        }
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(data,Encoding.UTF8,"text/event-stream")};
      }
    }
    static async Task SharedGenerationTests(){
      foreach(int id in ModelProfile.Providers.Where(n=>!ModelProfile.Preset(n).Has(ModelFeatures.DesktopAccount))){
        var p=ModelProfile.Preset(id);
        p.Secret="fixture-only";
        if(id==2)p.Model="test";
        if(id==1)p.Model="deepseek-v4-pro";
        if(p.Aioa){p.AioaModelId="fixture-chat";p.AioaExpertId="private-expert";p.AioaConnectorIds=new[]{"ga"};}
        var mock=new GenerationFixture();
        using var client=new ModelService(mock);
        var updates=new List<string>();
        bool allowed=true;
        const string source="private-original-request",first="第一段没有重复。";
        Task<string> Ask(Action<string> publish=null)=>client.Chat(p,"聊天",source,80,CancellationToken.None,
          streamText:publish??updates.Add,canSend:()=>allowed,business:true);
        mock.Answers.Enqueue((first+"\n[[EEVEE_CONTINUE]]","stop"));
        mock.Answers.Enqueue((first+"第二段。","stop"));
        Assert(await Ask()==first+"第二段。"&&updates.Last()==first+"第二段。"&&updates.All(x=>!x.Contains("[[EEVEE_"))&&
          mock.Bodies.Count==2&&!mock.Bodies[1].Contains(source)&&!mock.Bodies[1].Contains("private-expert")&&
          !mock.Bodies[1].Contains("private reasoning")&&(!p.Aioa||mock.Bodies[0].Contains("private-expert")&&
          mock.Bodies[1].Contains("\"connectors\":[]")&&mock.Bodies[1].Contains("fixture-chat")),
          p.Name()+" chat continues only answer context, with exact overlap removed and no business replay");
        mock.Answers.Enqueue(("上半","length"));
        mock.Answers.Enqueue(("部分","stop"));
        Assert(await Ask()=="上半部分",p.Name()+" explicit output limit continues mid-line");
        mock.Answers.Enqueue(("未完成的段落",null));
        string saved=await Ask();
        Assert(saved.Contains("未完成的段落")&&saved.Contains("已保留"),p.Name()+" interrupted chat preserves a visible incomplete draft");
        mock.Answers.Enqueue(("部分脚本",null));
        bool safe=false;
        try{await client.Chat(p,"脚本","测试",100,CancellationToken.None,teamProgress:n=>{});}
        catch(ModelFailure f){safe=f.Interrupted&&f.Partial=="部分脚本"&&!f.Message.Contains(f.Partial);}
        Assert(safe&&!mock.Bodies.Last().Contains("private-expert"),p.Name()+" unfinished script is never a command or diagnostic");
        mock.Answers.Enqueue(("绝不可展示","blocked"));
        bool blocked=false;
        try{await Ask();}catch(InvalidOperationException e){blocked=ModelFailure.Unfinished(e)==null;}
        Assert(blocked,p.Name()+" refusal is not recoverable as a draft");
        const string tool="[[EEVEE_TOOL]]{\"name\":\"eevee_read_text\",\"arguments\":{\"document\":1,\"offset\":60000}}";
        int start=mock.Bodies.Count;
        updates.Clear();
        mock.Answers.Enqueue((tool,null));
        bool interrupted=false;
        try{await Ask();}catch(ModelFailure e){interrupted=e.Interrupted&&e.Partial==null;}
        Assert(interrupted&&mock.Bodies.Count==start+1&&updates.Count==0,p.Name()+" interrupted tool packets cannot be shown, resumed or replayed");
        mock.Answers.Enqueue((tool,"stop"));
        mock.Answers.Enqueue(("已读取文档。\n[[EEVEE_CONTINUE]]","stop"));
        mock.Answers.Enqueue((tool,"stop"));
        var doc=new LongText(new string('甲',60000)+"private-doc-marker");
        start=mock.Bodies.Count;
        string guarded=await client.Chat(p,"聊天",source,80,CancellationToken.None,documents:doc,streamText:updates.Add,
          canSend:()=>allowed,business:true);
        Assert(mock.Bodies.Count==start+3&&mock.Bodies[start+1].Contains("private-doc-marker")&&
          !mock.Bodies[start+1].Contains("private-expert")&&!mock.Bodies.Last().Contains("private-doc-marker")&&
          !mock.Bodies.Last().Contains("eevee_read_text")&&guarded.Contains("已保留")&&!guarded.Contains("[[EEVEE_")&&
          updates.All(v=>!v.Contains("eevee_read_text")),p.Name()+" private continuation drops tool context, permissions and subsequent tool requests");
        start=mock.Bodies.Count;
        for(int i=1;i<=4;i++)mock.Answers.Enqueue(("段落"+i+"\n[[EEVEE_CONTINUE]]","stop"));
        Assert((await Ask()).Contains("已保留")&&mock.Bodies.Count==start+4,p.Name()+" chat continuation is bounded");
        mock.Answers.Enqueue(("残缺正文\n[[EEVEE_CONTINUE]]","stop"));
        int count=mock.Bodies.Count;
        bool revoked=false;
        try{await Ask(_=>allowed=false);}catch(InvalidOperationException e){revoked=e.Message==ModelFailure.Changed;}
        Assert(revoked&&mock.Bodies.Count==count+1,p.Name()+" a revoked recipient cannot resume");
      }
      using(var source=new CancellationTokenSource())
      using(var clock=new GenerationClock(source.Token,2000,100)){
        clock.Renew();
        await Task.Delay(250).ConfigureAwait(false);
        Assert(clock.AtCap&&clock.IsCancellationRequested&&clock.Timeout().Timeout,
          "Generation activity cannot extend the hard cap");
      }
      using(var source=new CancellationTokenSource())
      using(var clock=new GenerationClock(source.Token)){
        source.Cancel();
        bool stopped=false;
        try{clock.Renew();}catch(OperationCanceledException){stopped=true;}
        Assert(stopped&&!clock.AtCap,"Generation activity cannot revive a cancelled request");
      }
    }
  }
}
#endif
