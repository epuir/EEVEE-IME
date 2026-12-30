using System;
using System.Collections.Generic;
using System.Globalization;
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
  internal interface IStickerSource {
    string Provider {get;}
    Task<StickerImage[]> NextAsync(string keyword,int page,ISet<string> exclude,CancellationToken ct);
  }
  // A fresh search receives only the keyword. Keep the client separate from
  // model credentials, application context and browser cookies.
  internal sealed class StickerSearch:IStickerSource {
    internal const int PageSize=6;
    const int IndexLimit=128*1024;
    static readonly Lazy<HttpClient> shared=new Lazy<HttpClient>(()=>new HttpClient(
      new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false,
        AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate}){
      Timeout=Timeout.InfiniteTimeSpan
    });
    readonly HttpClient web;
    public string Provider {get;private set;}
    internal StickerSearch():this(shared.Value){}
    internal StickerSearch(HttpClient client){web=client;}

    static bool Unavailable(Exception e)=>e is HttpRequestException||e is IOException||
      e is InvalidDataException||e is OperationCanceledException||e is TimeoutException||
      e is InvalidOperationException||e is ArgumentException||e is FormatException||e is OverflowException;

    public async Task<StickerImage[]> NextAsync(string keyword,int page,ISet<string> exclude,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(page<1||string.IsNullOrWhiteSpace(keyword)||keyword.Length>80||keyword.Any(char.IsControl))
        throw new InvalidOperationException("请输入简短的表情关键词");
      string term=Uri.EscapeDataString(keyword.Trim()),number=page.ToString(CultureInfo.InvariantCulture);
      bool exhausted=false;
      for(int attempt=0;attempt<2;attempt++){
        ct.ThrowIfCancellationRequested();
        bool backup=attempt!=0;
        string url=backup?"https://itapi.top/api/EmoticonPack?keyword="+term+"&limit="+PageSize+"&page="+number:
          "https://xiaoapi.cn/v1/meme.php?msg="+term+"&num="+PageSize+"&page="+number;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(7500);
        try{
          var bytes=await Read(new Uri(url),IndexLimit,4500,budget.Token).ConfigureAwait(false);
          var sources=Sources(bytes,backup);
          var result=await Images(sources,exclude,budget.Token).ConfigureAwait(false);
          ct.ThrowIfCancellationRequested();
          if(result.Length>0){
            Provider=backup?"ITAPI":"慕名";
            return result;
          }
          exhausted=true;
        }catch(Exception e)when(Unavailable(e)){
          ct.ThrowIfCancellationRequested();
        }
      }
      if(exhausted)return Array.Empty<StickerImage>();
      throw new InvalidOperationException("暂时无法加载表情包，请检查网络后重试");
    }

    // Image URLs are untrusted even when the index itself was fetched over HTTPS.
    // Only the observed public image paths may be fetched, never arbitrary links.
    static Uri ImageUrl(string text){
      if(string.IsNullOrEmpty(text)||text.Length>2048||text.Any(c=>c<=' '||c=='\\')||
        !Uri.TryCreate(text,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps||
        !uri.IsDefaultPort||uri.UserInfo!=""||uri.Fragment!="")return null;
      if(uri.Host=="biaoqing.gtimg.com"&&uri.AbsolutePath.StartsWith("/product/",StringComparison.Ordinal))return uri;
      if(uri.Host=="tugelepic.mse.sogou.com"&&uri.AbsolutePath=="/api/img_util/god_illustrate_pic")return uri;
      return null;
    }
    static object Field(Map row,string key)=>row!=null&&row.TryGetValue(key,out var value)?value:null;
    static Uri[] Sources(byte[] bytes,bool backup){
      var root=new JavaScriptSerializer{MaxJsonLength=IndexLimit,RecursionLimit=12}
        .DeserializeObject(Encoding.UTF8.GetString(bytes)) as Map;
      string code=Field(root,"code")?.ToString();
      var data=Field(root,"data");
      // Empty last pages of these services use different envelopes.
      if(!backup&&code=="200"&&data==null&&Field(root,"page")!=null||
        backup&&code=="-2"&&Equals(Field(data as Map,"endFlag"),true))return Array.Empty<Uri>();
      if(backup&&data is Map wrapper)data=Field(wrapper,"items");
      if(code!=(backup?"1":"200")||!(data is object[] rows))throw new InvalidDataException();
      var sources=rows.OfType<Map>().Select(r=>ImageUrl(Field(r,backup?"url":"img_url") as string))
        .Where(url=>url!=null).Distinct().Take(PageSize*2).ToArray();
      if(sources.Length==0&&rows.Length!=0)throw new InvalidDataException();
      return sources;
    }

    async Task<byte[]> Read(Uri uri,int limit,int milliseconds,CancellationToken ct){
      using var timer=CancellationTokenSource.CreateLinkedTokenSource(ct);
      timer.CancelAfter(milliseconds);
      var token=timer.Token;
      token.ThrowIfCancellationRequested();
      using var request=new HttpRequestMessage(HttpMethod.Get,uri);
      request.Headers.UserAgent.ParseAdd("EEVEE-IME");
      using var response=await web.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
      using var cancel=token.Register(response.Dispose);
      response.EnsureSuccessStatusCode();
      if(response.Content==null||response.Content.Headers.ContentLength>limit)throw new InvalidDataException();
      await response.Content.LoadIntoBufferAsync(limit).ConfigureAwait(false);
      token.ThrowIfCancellationRequested();
      return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }
    async Task<StickerImage> Download(Uri url,CancellationToken ct){
      try{
        var bytes=await Read(url,StickerImage.MaxBytes,3000,ct).ConfigureAwait(false);
        return StickerImage.Decode(bytes);
      }catch(Exception e)when(Unavailable(e)){return null;}
    }
    async Task<StickerImage[]> Images(Uri[] sources,ISet<string> exclude,CancellationToken ct){
      var results=new List<StickerImage>();
      bool decoded=false;
      // Both services can append additional generated stickers. Use those only
      // to fill holes, preserving the ranked order regardless of response time.
      for(int i=0;i<sources.Length&&results.Count<PageSize&&!ct.IsCancellationRequested;){
        int count=Math.Min(PageSize-results.Count,sources.Length-i);
        var batch=await Task.WhenAll(sources.Skip(i).Take(count).Select(u=>Download(u,ct))).ConfigureAwait(false);
        i+=count;
        foreach(var item in batch){
          if(item==null)continue;
          decoded=true;
          if(exclude?.Contains(item.Id)!=true&&!results.Any(old=>old.Id==item.Id))results.Add(item);
        }
      }
      if(!decoded&&sources.Length>0)throw new InvalidDataException();
      return results.ToArray();
    }
  }
}
