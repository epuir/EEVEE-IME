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
    // This handler owns every send. Requests never reach a socket.
    sealed class DirectoryFixture:HttpMessageHandler {
      internal const string Key="testKey123";
      internal List<Uri> Requests=new List<Uri>();
      internal Func<int,string> Page;
      internal HttpStatusCode Status=HttpStatusCode.OK;
      internal CancellationTokenSource Abort;
      internal bool Anonymous;
      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        var url=request.RequestUri;
        var auth=request.Headers.Authorization;
        Assert(request.Method==HttpMethod.Get&&request.Content==null&&url.Scheme=="https"&&
          url.Host=="catalog.invalid"&&url.AbsolutePath=="/gateway/v1/models"&&!url.AbsoluteUri.Contains(Key)&&
          request.Headers.Accept.Any(x=>x.MediaType=="application/json")&&
          (Anonymous?auth==null:auth?.Scheme=="Bearer"&&auth.Parameter==Key),
          "Directory: GET at the configured root, headers only, no prompt or secret in URL");
        Requests.Add(url);
        if(Abort!=null){Abort.Cancel();ct.ThrowIfCancellationRequested();}
        return Task.FromResult(new HttpResponseMessage(Status){
          Content=new StringContent(Page(Requests.Count),Encoding.UTF8,"application/json")
        });
      }
    }
    static async Task CheckModelDirectory(){
      const string key=DirectoryFixture.Key;
      var p=ModelProfile.Preset(2);
      p.Base="https://catalog.invalid/gateway/v1/chat/completions";p.Secret=key;p.Model="manual";
      var mock=new DirectoryFixture();
      using var api=new ModelService(mock);
      var token=CancellationToken.None;
      var json=new JavaScriptSerializer();
      mock.Page=n=>n==1?json.Serialize(new{
        has_more=true,last_id="one/b+c",data=new object[]{
          new{id="one/b+c",name="第一项",input_modalities=new[]{"text","image"},reasoning=new{supported_levels=new[]{"slow","fast"},default_level="fast"}},
          new{id="plain"},new{id=key},new{id="echo-"+key},new{id="bad id"},new{id=123},null
        }
      }):json.Serialize(new{
        has_more=false,data=new object[]{
          new{id="one/b+c",name="duplicate"},new{id="no-picture",input_modalities=new[]{"text"},reasoning_efforts=Array.Empty<string>()},
          new{id="other",name="leaked-"+key,capabilities=new{vision=true,reasoning_efforts=new[]{"normal",key}},default_reasoning_effort=key},
          new{id="broken",supported_reasoning_efforts=new[]{"ok","bad level"}},
          new{id="no-default",supports_vision=false,reasoning_efforts=new[]{"off","normal"},default_reasoning_effort="bad"}
        }
      });
      var rows=await p.Adapter.Catalog(api,p,token);
      Assert(mock.Requests.Count==2&&mock.Requests[0].Query==""&&mock.Requests[1].Query=="?after="+Uri.EscapeDataString("one/b+c")&&
        rows.Select(r=>r.Id).SequenceEqual(new[]{"one/b+c","plain","no-picture","other","broken","no-default"}),
        "Directory: paginate with an encoded cursor, remove duplicates, invalid and private IDs");
      Assert(rows[0].Name=="第一项"&&rows[0].Pictures==true&&rows[0].EffortLevels.SequenceEqual(new[]{"slow","fast"})&&
        rows[0].SuggestedEffort=="fast"&&rows[1].Pictures==null&&rows[1].EffortLevels==null&&
        rows[2].Pictures==false&&rows[2].EffortLevels.Length==0&&rows[3].Pictures==true&&rows[3].Name=="other"&&
        rows[3].EffortLevels==null&&rows[4].EffortLevels==null&&rows[5].Pictures==false&&rows[5].SuggestedEffort==null&&
        !json.Serialize(rows).Contains(key)&&p.Model=="manual",
        "Directory: distinguish absent metadata from negative capabilities, remove untrusted fields, keep selection");
      p.Base="https://catalog.invalid/gateway/v1/";p.Secret="";mock.Anonymous=true;
      mock.Page=n=>"{\"data\":[{\"id\":\"local\"}]}";
      Assert((await api.ListModels(p,token)).Single().Id=="local","Directory: compatible keyless endpoints");
      p.Secret=key;mock.Anonymous=false;
      async Task Reject(string payload,int calls=1,HttpStatusCode status=HttpStatusCode.OK){
        mock.Requests.Clear();mock.Status=status;mock.Page=n=>payload;
        bool failed=false;
        try{await api.ListModels(p,token);}
        catch(Exception e)when(e is ArgumentException||e is InvalidOperationException){
          failed=!e.Message.Contains(key);
        }
        Assert(failed&&mock.Requests.Count==calls&&p.Model=="manual","Directory: reject incomplete or invalid results without publishing partial data or a credential");
      }
      await Reject("{}",1,HttpStatusCode.Unauthorized);
      await Reject(key,1,HttpStatusCode.Redirect);
      await Reject("{");
      await Reject("invalid json "+key);
      await Reject(json.Serialize(new{has_more="true",data=new[]{new{id="partial"}}}));
      await Reject("{\"data\":\"not-an-array\"}");
      await Reject(json.Serialize(new{data=new[]{new{id=key}}}));
      await Reject(json.Serialize(new{error=key,data=new[]{new{id="ignored"}}}));
      await Reject(json.Serialize(new{has_more=true,last_id=key,data=new[]{new{id="ignored"}}}));
      await Reject(json.Serialize(new{has_more=true,last_id="loop",data=new[]{new{id="ignored"}}}),2);
      await Reject(new string('x',2*1024*1024+1));
      mock.Requests.Clear();
      bool cancelled=false;
      try{await api.ListModels(p,new CancellationToken(true));}
      catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled&&mock.Requests.Count==0,"Directory: cancelled refresh never starts");
      using var stop=new CancellationTokenSource();
      mock.Abort=stop;cancelled=false;
      try{await api.ListModels(p,stop.Token);}
      catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled&&mock.Requests.Count==1&&p.Model=="manual","Directory: cancellation during HTTP preserves manual choice");
    }
  }
}
#endif
