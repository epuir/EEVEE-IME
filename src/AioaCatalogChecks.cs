#if CHECK
using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    sealed class AioaListMock:HttpMessageHandler {
      internal const string Key="catalog-synthetic-test";
      internal string Body;
      internal bool Valid=true,Wait;
      internal int Calls;
      internal HttpStatusCode Status=HttpStatusCode.OK;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        Calls++;
        string kind=request.RequestUri.Segments[2];
        Valid&=request.Method==HttpMethod.Get&&request.Content==null&&
          request.RequestUri.AbsoluteUri=="https://api-aioa.tuyoo.com/v1/"+kind&&
          request.Headers.Authorization?.Scheme=="Bearer"&&request.Headers.Authorization.Parameter==Key;
        if(Wait)await Task.Delay(10000,token);
        string rows=kind=="models"?"{\"id\":\"demo-model\",\"object\":\"model\"}":
          kind=="experts"?"{\"id\":\"expert_0b7e3f4a11114c2d9e8f000000000001\",\"name\":\"小智\",\"title\":\"分析师\",\"description\":\"数据分析\"}":
          "{\"id\":\"ga\",\"name\":\"GA\",\"enabled\":false},{\"id\":\"team-mcp:12345678-1234-1234-1234-123456789012\",\"name\":\"团队工具\",\"enabled\":true}";
        var response=new HttpResponseMessage(Status){Content=new StringContent(Body??"{\"object\":\"list\",\"data\":["+rows+"]}",Encoding.UTF8,"application/json")};
        if(Status==HttpStatusCode.Redirect)response.Headers.Location=new Uri("https://example.invalid/");
        return response;
      }
    }
    static async Task CheckAioaCatalog(){
      var mock=new AioaListMock();
      using(var api=new ModelService(mock)){
        Task<AioaOption[]> Load(string kind,string key=AioaListMock.Key)=>api.AioaList(key,kind,CancellationToken.None);
        var all=await Task.WhenAll(Load("models"),Load("connectors"),Load("experts"));
        Assert(mock.Valid&&mock.Calls==3&&all[0].Length==1&&all[0][0].Name=="demo-model",
          "AIOA authenticated catalog GETs and a key with only one model");
        Assert(all[1].Length==2&&all[1][0].Id=="ga"&&!all[1][0].Enabled&&all[1][1].Enabled&&
          all[1][1].Id=="team-mcp:12345678-1234-1234-1234-123456789012","AIOA disabled-but-ready and team connectors retain exact IDs");
        Assert(all[2][0].ToString()=="小智 · 分析师"&&all[2][0].Description=="数据分析","AIOA expert display and description");
        mock.Body="{\"data\":[{\"id\":\"text-only\",\"input_modalities\":[\"text\"]},{\"id\":\"visual\",\"supports_vision\":true}]}";
        var capabilities=await Load("models");
        Assert(!all[0][0].Pictures.HasValue&&capabilities[0].Pictures==false&&capabilities[1].Pictures==true,
          "AIOA distinguishes known text, image and unknown submodel capabilities");
        mock.Body="{\"data\":[]}";
        Assert((await Load("connectors")).Length==0,"AIOA empty list is a successful response");
        async Task<bool> Rejected(string kind,string key=AioaListMock.Key){
          try{await Load(kind,key);return false;}
          catch(Exception ex)when(ex is InvalidOperationException||ex is ArgumentException){
            return !ex.Message.Contains(AioaListMock.Key)&&!ex.Message.Contains("private-response");
          }
        }
        int count=mock.Calls;
        Assert(await Rejected("../keys")&&await Rejected("models","Bearer example")&&await Rejected("models","$AIOA_API_KEY")&&
          await Rejected("models","")&&mock.Calls==count,"AIOA rejects unrelated paths and placeholders before network access");
        foreach(string bad in new[]{"private-response","{}","{\"data\":[{}]}","{\"data\":[{\"id\":\"a\"},{\"id\":\"a\"}]}",
          "{\"data\":[{\"id\":\""+AioaListMock.Key+"\"}]}"}){
          mock.Body=bad;
          Assert(await Rejected("models"),"AIOA invalid catalog rejected without echoing remote text");
        }
        mock.Body=new string('x',1024*1024+1);
        Assert(await Rejected("models"),"AIOA rejects oversized catalog responses");
        mock.Body="private-response";
        foreach(var status in new[]{HttpStatusCode.Redirect,HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden,(HttpStatusCode)429}){
          mock.Status=status;count=mock.Calls;
          Assert(await Rejected("experts")&&mock.Calls==count+1,"AIOA sanitized catalog status, no retry or redirect "+(int)status);
        }
        mock.Wait=true;
        using(var cancel=new CancellationTokenSource()){
          var task=api.AioaList(AioaListMock.Key,"connectors",cancel.Token);
          cancel.Cancel();
          try{await task;}catch(OperationCanceledException){}
          Assert(task.IsCanceled,"AIOA outstanding catalog request cancelled on change");
        }
      }
    }
  }
}
#endif
