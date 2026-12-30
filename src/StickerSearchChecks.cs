#if CHECK
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static class StickerSearchChecks {
    const string Cdn="https://biaoqing.gtimg.com/product/";
    // Only used by the explicit EEVEE_REAL=1 sticker check.
    sealed class OfflinePrimary:DelegatingHandler {
      internal OfflinePrimary():base(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){}
      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>
        request.RequestUri.Host=="xiaoapi.cn"?Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)):
          base.SendAsync(request,token);
    }
    internal static async Task LiveBackup(){
      using var client=new HttpClient(new OfflinePrimary());
      var search=new StickerSearch(client);
      var images=await search.NextAsync("鼓掌",1,null,CancellationToken.None);
      Assert(images.Length>0&&search.Provider=="ITAPI","live secondary service");
      Console.WriteLine("OK ITAPI after simulated primary outage: "+images.Length);
    }
    sealed class Stub:HttpMessageHandler {
      internal Func<Uri,HttpResponseMessage> Reply;
      internal readonly List<Uri> Calls=new List<Uri>();
      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        token.ThrowIfCancellationRequested();
        Assert(request.Method==HttpMethod.Get&&request.Content==null&&request.Headers.Authorization==null&&
          !request.Headers.Contains("Cookie"),"public requests only");
        Calls.Add(request.RequestUri);
        return Task.FromResult(Reply(request.RequestUri));
      }
    }
    static void Assert(bool ok,string what){
      if(!ok)throw new Exception("Sticker search: "+what);
    }
    static HttpResponseMessage Json(object value)=>new HttpResponseMessage{
      Content=new StringContent(new JavaScriptSerializer().Serialize(value))
    };
    static HttpResponseMessage Image(byte[] data)=>new HttpResponseMessage{Content=new ByteArrayContent(data)};
    static byte[] Png(int index){
      using var bitmap=new Bitmap(2,2);
      bitmap.SetPixel(0,0,Color.FromArgb(index*20,50,200));
      using var stream=new MemoryStream();
      bitmap.Save(stream,ImageFormat.Png);
      return stream.ToArray();
    }
    internal static void Run(){
      var stub=new Stub();
      using var client=new HttpClient(stub);
      var search=new StickerSearch(client);
      var old=new HashSet<string>();
      StickerImage[] Find(int page=1,CancellationToken ct=default)=>
        search.NextAsync("收到 &+",page,old,ct).GetAwaiter().GetResult();
      byte[][] png=Enumerable.Range(0,9).Select(Png).ToArray();
      string Id(int i)=>StickerImage.Decode(png[i]).Id;
      old.Add(Id(0));
      var urls=new[]{"http://biaoqing.gtimg.com/product/a","https://other.example/",
        "https://u@biaoqing.gtimg.com/product/0","https://biaoqing.gtimg.com:8888/product/0",
        "https://biaoqing.gtimg.com/other","https://tugelepic.mse.sogou.com/other",
        Cdn+"0",Cdn+"1",Cdn+"1",Cdn+"copy",Cdn+"bad",Cdn+"2",Cdn+"3",Cdn+"4",Cdn+"5",Cdn+"6",Cdn+"7"};
      stub.Reply=u=>{
        if(u.Host=="xiaoapi.cn"){
          Assert(u.AbsoluteUri=="https://xiaoapi.cn/v1/meme.php?msg="+Uri.EscapeDataString("收到 &+")+"&num=6&page=2",
            "only the escaped keyword and pagination go to the service");
          return Json(new{code=200,data=urls.Select(img_url=>new{img_url})});
        }
        Assert(u.AbsoluteUri.StartsWith(Cdn,StringComparison.Ordinal),"rejected links never fetched");
        string name=u.Segments.Last();
        if(name=="bad")return Image(new byte[]{1,2,3});
        return Image(png[name=="copy"?1:int.Parse(name)]);
      };
      var page=Find(2);
      Assert(search.Provider=="慕名"&&page.Select(s=>s.Id).SequenceEqual(Enumerable.Range(1,6).Select(Id))&&
        old.SetEquals(new[]{Id(0)})&&stub.Calls.Count==10,"rank, cap, malformed image, duplicate URL/content and prior page");
      foreach(bool wrapped in new[]{false,true}){
        stub.Calls.Clear();
        stub.Reply=u=>{
          if(u.Host=="xiaoapi.cn")return wrapped?Json(new{code=200,data=new[]{new{img_url=Cdn+"0"}}}):
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
          if(u.Host=="itapi.top"){
            Assert(u.Query=="?keyword="+Uri.EscapeDataString("收到 &+")+"&limit=6&page=3","backup query preserves page");
            var items=new[]{new{url=Cdn+"8"}};
            return wrapped?Json(new{code=1,data=new{items}}):Json(new{code=1,data=items});
          }
          return Image(png[int.Parse(u.Segments.Last())]);
        };
        Assert(Find(3).Single().Id==Id(8)&&search.Provider=="ITAPI"&&stub.Calls.First().Host=="xiaoapi.cn",
          "both alternative payloads after outage or duplicate-only page");
      }
      stub.Reply=u=>u.Host=="xiaoapi.cn"?Json(new{code=200,page=99}):Json(new{code=-2,data=new{endFlag=true}});
      Assert(Find(99).Length==0,"empty final pages");
      stub.Reply=u=>u.Host=="xiaoapi.cn"?Image(new byte[128*1024+1]):
        u.Host=="itapi.top"?Json(new{code=1,data=new[]{new{url=Cdn+"large"}}}):Image(new byte[StickerImage.MaxBytes+1]);
      bool failed=false;
      try{Find();}catch(InvalidOperationException e){failed=!e.Message.Contains("https")&&!e.Message.Contains("收到");}
      Assert(failed,"bounded responses and redacted failure");
      using var stop=new CancellationTokenSource();
      stub.Calls.Clear();
      stub.Reply=u=>{stop.Cancel();throw new HttpRequestException();};
      bool cancelled=false;
      try{Find(1,stop.Token);}catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled&&stub.Calls.Count==1,"caller cancellation prevents failover");
      Console.WriteLine("OK sticker search, pagination, failover and cancellation");
    }
  }
}
#endif
