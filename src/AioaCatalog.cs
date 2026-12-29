using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed class AioaOption:ModelEntry {}

  internal sealed partial class ModelService {
    internal static void ValidateAioaKey(string key){
      if(string.IsNullOrWhiteSpace(key))throw new ArgumentException("请在模型设置中填写 AIOA API 密钥。");
      if(key.Length>2048||key.Any(c=>c<'!'||c>'~')||key.StartsWith("$",StringComparison.Ordinal)||
         key.Equals("AIOA_API_KEY",StringComparison.OrdinalIgnoreCase)||key.StartsWith("%")&&key.EndsWith("%"))
        throw new ArgumentException("请只填写 AIOA API Key，不含 Bearer 前缀或变量名。");
    }

    // The shared client rejects redirects and cookies. Each request owns its
    // Authorization header, so refreshing a list never changes another provider.
    internal async Task<AioaOption[]> AioaList(string key,string kind,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      ValidateAioaKey(key);
      if(kind!="models"&&kind!="connectors"&&kind!="experts")throw new ArgumentException("未知的 AIOA 列表。");
      const int limit=1024*1024;
      using(var request=new HttpRequestMessage(HttpMethod.Get,"https://api-aioa.tuyoo.com/v1/"+kind))
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        var token=timeout.Token;
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try{
          using(var response=await web.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
          using(token.Register(response.Dispose)){
            token.ThrowIfCancellationRequested();
            if(response.StatusCode!=HttpStatusCode.OK){
              int code=(int)response.StatusCode;
              string hint=code==401?"请检查密钥是否正确或已过期。":code==403?"账号没有读取权限。":
                code==429?"请求过于频繁，请稍后刷新。":code>=300&&code<400?"已拒绝跳转。":"暂时无法读取，请稍后刷新。";
              throw new InvalidOperationException("AIOA HTTP "+code+" · "+hint);
            }
            if(response.Content==null)throw new InvalidOperationException("AIOA 列表为空响应，请重试。");
            if(response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("AIOA 列表过大，请联系服务管理员。");
            await response.Content.LoadIntoBufferAsync(limit).ConfigureAwait(false);
            string json=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            var options=ParseAioaList(json,kind,key);
            token.ThrowIfCancellationRequested();
            return options;
          }
        }catch(Exception)when(timeout.IsCancellationRequested){
          ct.ThrowIfCancellationRequested();
          throw new InvalidOperationException("读取 AIOA 列表超时，请刷新重试。");
        }catch(Exception e)when(e is HttpRequestException||e is IOException||e is WebException||e is OperationCanceledException){
          throw new InvalidOperationException("未能读取 AIOA 列表，请检查网络后刷新。");
        }
      }
    }

    static AioaOption[] ParseAioaList(string json,string kind,string key){
      InvalidOperationException Invalid()=>new InvalidOperationException("AIOA 列表格式有误，请刷新重试。");
      object parsed;
      try{parsed=new JavaScriptSerializer{MaxJsonLength=1024*1024,RecursionLimit=16}.DeserializeObject(json);}
      catch(Exception e)when(e is ArgumentException||e is InvalidOperationException||e is FormatException||e is OverflowException){
        throw Invalid();
      }
      if(!(parsed is Dictionary<string,object> root)||root.ContainsKey("error")||
         !root.TryGetValue("data",out var data)||!(data is object[] rows))throw Invalid();
      var ids=new HashSet<string>(StringComparer.Ordinal);
      var options=new List<AioaOption>();
      foreach(var row in rows){
        if(!(row is Dictionary<string,object> item))throw Invalid();
        string Field(string field){
          if(!item.TryGetValue(field,out var value)||value==null)return "";
          if(!(value is string s)||s==key||key.Length>=8&&s.Contains(key))throw Invalid();
          return s;
        }
        var id=Field("id");
        if(id.Length==0||id.Trim()!=id||id.Any(char.IsControl)||!ids.Add(id))throw Invalid();
        if(kind=="experts"&&!Regex.IsMatch(id,@"^expert_[0-9a-f]{32}$")||
           kind=="connectors"&&!Regex.IsMatch(id,@"^(?:[a-z][a-z0-9-]*|team-mcp:[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})$"))
          throw Invalid();
        var name=kind=="models"?id:Field("name").Trim();
        var title=kind=="experts"?Field("title").Trim():"";
        if(name.Length==0)name=title.Length>0?title:id;
        else if(title.Length>0&&title!=name)name+=" · "+title;
        if(item.TryGetValue("enabled",out var enabled)&&!(enabled is bool))throw Invalid();
        var option=new AioaOption{Id=id,Name=name,Description=Field("description").Trim(),Enabled=enabled is bool on&&on};
        if(kind=="models")ModelEntry.ReadFeatures(option,item);
        options.Add(option);
      }
      return options.ToArray();
    }
  }
}
