using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed class ExternalTool {
    public string Name,Description;
    public Map Schema;
    public bool ReadOnly;
    public override string ToString()=>Name;
  }

  // A user-selected server and its own read-only bearer token. No model,
  // browser session, local files, logging, server prompts or callback tools.
  internal sealed class ExternalMcp:IDisposable {
    const int MaxBytes=2*1024*1024,MaxCatalog=512;
    const string Version="2025-11-25",SessionHeader="MCP-Session-Id";
    const string TooLarge="MCP 响应过大，请缩小查询范围。",Invalid="MCP 响应格式不正确，请核对服务地址。";
    readonly HttpClient web;
    readonly Uri address;
    readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=48};
    string version,session;
    int sequence;
    HashSet<string> readable;
    // AI queries can lose their grant even between two result pages.
    internal Func<bool> CanRead;

    // Only these messages may be shown. Never propagate server error text,
    // a transport exception (which can contain the URL) or request data.
    internal sealed class Failure:InvalidOperationException {
      internal Failure(string message):base(message){}
    }
    sealed class Expired:Exception{}

    internal static void Validate(string endpoint,string secret){
      if(string.IsNullOrEmpty(endpoint)||endpoint.Length>4096||endpoint.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||c=='\\'||c=='@')||
         !Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsWellFormedOriginalString()||
         string.IsNullOrEmpty(uri.Host)||uri.Port<=0||uri.Query!=""||uri.Fragment!=""||uri.UserInfo!="")
        throw new ArgumentException("请输入完整的 HTTPS MCP 地址，不含用户名、查询参数或片段。");
      if(string.IsNullOrEmpty(secret)||secret.Length>16384||!Regex.IsMatch(secret,@"\A[A-Za-z0-9._~+/-]+=*\z"))
        throw new ArgumentException("请填写只读访问令牌，不含 Bearer 前缀或空白字符。");
    }
    internal ExternalMcp(string endpoint,string secret):this(endpoint,secret,null){}
#if CHECK
    internal
#endif
    ExternalMcp(string endpoint,string secret,HttpMessageHandler handler){
      Validate(endpoint,secret);
      address=new Uri(endpoint);
      web=new HttpClient(handler??new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,UseProxy=false,UseDefaultCredentials=false,Credentials=null
      }){Timeout=Timeout.InfiniteTimeSpan};
      web.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",secret);
      web.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
    }
    public void Dispose()=>web.Dispose();
    static object Field(Map item,string key)=>item!=null&&item.TryGetValue(key,out var value)?value:null;

    // The server must enforce a read-only credential. Hints alone are not a
    // permission. Limit the vocabulary to identity, task and project queries,
    // including common camelCase, snake_case and resource.verb spellings.
    static readonly Regex SafeName=new Regex(@"\A[A-Za-z0-9_.-]{1,128}\z");
    static readonly Regex Verb=new Regex(@"\A(?:get|list|search|read|lookup|find|query|fetch|describe|show|count)\z");
    static readonly Regex Noun=new Regex(@"\A(?:accounts?|users?|members?|profiles?|identity|me|tasks?|issues?|tickets?|work|items?|workitems?|"+
      @"bugs?|defects?|requirements?|stories|story|cases?|projects?|sprints?|iterations?|milestones?|teams?|boards?|comments?|statuses|status|"+
      @"priorities|priority|categories|labels?|tags?|fields?|metadata|details?|activity|activities|history|progress|summary|summaries|overview|"+
      @"inbox|backlog|assignees?|assignments?|workspaces?|people)\z");
    static readonly Regex Modifier=new Regex(@"\A(?:my|mine|current|own|self|by|for|of|id|ids|number|key|name|title|info|all|active|open|"+
      @"closed|recent|assigned|to|due|overdue|today|pending|completed|related|parent|sub|batch|page|paginated|v[0-9]+)\z");
    static readonly Regex UnsafeKey=new Regex(@"\A(?:actions?|ops?|operator|operations?|mode|method|verb|write|update|delete|create|edit|remove|"+
      @"patch|send|submit|save|apply|mutate|mutation|close|archive|assign|transition|notify|sync|execute|exec|commands?|cmd|script|code|sql|graphql|"+
      @"shell|tools?|webhook|url|uri|endpoint|http|https|proxy|callback|request|headers|authorization|token|password|secret|redirect|mark)\z");
    static string[] Words(string key)=>Regex.Replace(key,@"([a-z0-9])([A-Z])","$1_$2").ToLowerInvariant()
      .Split(new[]{'_','-','.'},StringSplitOptions.RemoveEmptyEntries);
    static bool SafeKeys(object value){
      if(value is Map map){
        foreach(var entry in map){
          if(entry.Key.Length>128||entry.Key.StartsWith("__",StringComparison.Ordinal)||Words(entry.Key).Any(UnsafeKey.IsMatch)||
             !SafeKeys(entry.Value))return false;
        }
      }else if(value is object[] array)return array.All(SafeKeys);
      return true;
    }
    static bool MayRead(string name,Map schema,Map hints){
      if(!SafeName.IsMatch(name)||Field(schema,"type") as string!="object"||!SafeKeys(schema))return false;
      if(hints!=null&&(hints.ContainsKey("readOnlyHint")&&!true.Equals(Field(hints,"readOnlyHint"))||
          hints.ContainsKey("destructiveHint")&&!false.Equals(Field(hints,"destructiveHint"))))return false;
      var words=Words(name);
      string key=string.Join("_",words);
      if(key=="me"||key=="whoami"||key=="who_am_i"||key=="current_user"||key=="my_tasks")return true;
      if(!words.Any(Noun.IsMatch)||!words.All(w=>Noun.IsMatch(w)||Modifier.IsMatch(w)||Verb.IsMatch(w)))return false;
      if(words[0]=="open"||words[0]=="comment")return false;
      if(words.Any(Verb.IsMatch))return true;
      // Only unambiguous views can rely on the explicit read-only hint.
      return true.Equals(Field(hints,"readOnlyHint"))&&(words[0]=="current"||words[0]=="my"||
        words.Last()=="detail"||words.Last()=="details"||words.Last()=="overview"||words.Last()=="summary");
    }

    internal Task<List<ExternalTool>> Discover(CancellationToken token)=>Run(ListTools,token);
    async Task<List<ExternalTool>> ListTools(CancellationToken ct){
      var tools=new List<ExternalTool>();
      var names=new HashSet<string>(StringComparer.Ordinal);
      var cursors=new HashSet<string>(StringComparer.Ordinal);
      string cursor=null;
      int catalogBytes=0;
      do{
        var page=await Rpc("tools/list",cursor==null?null:new{cursor},ct).ConfigureAwait(false);
        if(!(Field(page,"tools") is object[] entries))throw new Failure(Invalid);
        catalogBytes+=json.Serialize(page).Length;
        if(entries.Length+tools.Count>MaxCatalog||catalogBytes>MaxBytes)throw new Failure("MCP 工具列表过大，请限制可用工具。");
        foreach(var entry in entries){
          var row=entry as Map;
          var name=Field(row,"name") as string;
          var schema=Field(row,"inputSchema") as Map;
          if(string.IsNullOrEmpty(name)||!names.Add(name))throw new Failure("MCP 工具名称缺失或重复。");
          var hints=Field(row,"annotations");
          tools.Add(new ExternalTool{Name=name,Description=Field(row,"description") as string??"",Schema=schema??new Map(),
            ReadOnly=(hints==null||hints is Map)&&MayRead(name,schema,hints as Map)});
        }
        var next=Field(page,"nextCursor");
        cursor=next as string;
        if(next!=null&&(string.IsNullOrEmpty(cursor)||cursor.Length>4096||!cursors.Add(cursor)||cursors.Count>=32))
          throw new Failure("MCP 工具分页异常，请检查服务。");
      }while(cursor!=null);
      // UI objects can be edited or restored from disk. The authorization
      // set is independent and scoped to this connection and session.
      readable=new HashSet<string>(tools.Where(t=>t.ReadOnly).Select(t=>t.Name),StringComparer.Ordinal);
      return tools;
    }

    internal Task<object> Read(ExternalTool tool,Map arguments,CancellationToken token){
      string name=tool?.ReadOnly==true?tool.Name:null;
      return Run(async ct=>{
        if(string.IsNullOrEmpty(name))throw new Failure("仅可使用已确认的只读查询工具。");
        if(readable==null)await ListTools(ct).ConfigureAwait(false);
        if(!readable.Contains(name))throw new Failure("该查询工具不可用，请重新测试连接。");
        // Check the same snapshot that will be sent, including nested fields.
        var input=json.Serialize(arguments??new Map());
        if(input.Length>32768||!(json.DeserializeObject(input) is Map snapshot)||!SafeKeys(snapshot))
          throw new Failure("查询参数超出只读范围或过长，请检查参数。");
        var result=await Rpc("tools/call",new{name,arguments=snapshot},ct).ConfigureAwait(false);
        if(result.ContainsKey("isError")&&!false.Equals(result["isError"]))throw new Failure("查询失败，请核对只读权限和参数。");
        var data=Field(result,"structuredContent");
        if(data!=null)return data;
        if(!(Field(result,"content") is object[] blocks))throw new Failure(Invalid);
        var texts=blocks.OfType<Map>().Where(b=>Field(b,"type") as string=="text")
          .Select(b=>Field(b,"text") as string).Where(s=>s!=null).ToArray();
        if(texts.Length==0)throw new Failure("该工具没有返回可读的文本或结构化数据。");
        if(texts.Length==1)return TextResult(texts[0]);
        // Some clients return one serialized record per content block.
        var rows=texts.Select(TextResult).ToArray();
        if(rows.All(row=>row is Map))return rows;
        return TextResult(string.Join("\n",texts));
      },token);
    }
    object TextResult(string value){
      string text=value.Trim();
      if(text.StartsWith("{",StringComparison.Ordinal)||text.StartsWith("[",StringComparison.Ordinal)){
        try{return json.DeserializeObject(text);}
        catch(ArgumentException){}catch(InvalidOperationException){}
      }
      return text;
    }

    void Reset(){session=version=null;readable=null;}
    async Task<T> Run<T>(Func<CancellationToken,Task<T>> operation,CancellationToken token){
      await gate.WaitAsync(token).ConfigureAwait(false);
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct=deadline.Token;
        try{
          for(int attempt=0;;attempt++){
            try{
              if(version==null){
                var init=await Rpc("initialize",new{protocolVersion=Version,capabilities=new Map(),
                  clientInfo=new{name="eevee-ime",version="1.0"}},ct).ConfigureAwait(false);
                version=Field(init,"protocolVersion") as string;
                if(version!=Version&&version!="2025-06-18")throw new Failure("此 MCP 协议版本暂不支持。");
                if(!(Field(Field(init,"capabilities") as Map,"tools") is Map))throw new Failure("此 MCP 服务没有提供工具。");
                await Rpc("notifications/initialized",null,ct).ConfigureAwait(false);
              }
              var result=await operation(ct).ConfigureAwait(false);
              ct.ThrowIfCancellationRequested();
              return result;
            }catch(Expired){
              // Only a stateful 404 permits one fresh handshake, including
              // fresh tool discovery. Never replay after a timeout or 5xx.
              Reset();
              if(attempt!=0)throw new Failure("MCP 会话已过期，请重新测试连接。");
            }
          }
        }catch(Exception error){
          Reset();
          token.ThrowIfCancellationRequested();
          if(ct.IsCancellationRequested)throw new Failure("连接超时，请稍后重试。");
          if(error is Failure)throw;
          if(error is ArgumentException||error is InvalidOperationException||error is FormatException)throw new Failure(Invalid);
          throw new Failure("无法连接 MCP 服务，请检查网络、地址和证书。");
        }finally{gate.Release();}
      }
    }

    async Task<Map> Rpc(string method,object args,CancellationToken ct){
      bool notify=method=="notifications/initialized";
      int id=++sequence;
      var request=new Map{{"jsonrpc","2.0"},{"method",method}};
      if(!notify)request.Add("id",id);
      if(args!=null)request.Add("params",args);
      using(var message=new HttpRequestMessage(HttpMethod.Post,address)){
        message.Content=new StringContent(json.Serialize(request),Encoding.UTF8,"application/json");
        if(version!=null)message.Headers.Add("MCP-Protocol-Version",version);
        if(session!=null)message.Headers.Add(SessionHeader,session);
        if(CanRead!=null&&!CanRead())throw new Failure("查询授权已变化，已停止读取。");
        using(var reply=await web.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
          int status=(int)reply.StatusCode;
          if(status==404&&session!=null)throw new Expired();
          if(status==401||status==403)throw new Failure("访问被拒绝，请核对只读令牌和有效期。");
          if(status>=300&&status<400)throw new Failure("已阻止重定向，请填写最终 HTTPS MCP 地址。");
          if(!reply.IsSuccessStatusCode)throw new Failure("MCP 请求失败，请核对服务地址和参数。");
          if(notify)return null;
          if(method=="initialize"&&reply.Headers.TryGetValues(SessionHeader,out var ids)){
            session=ids.Single();
            if(string.IsNullOrEmpty(session)||session.Length>2048||session.Any(c=>c<'!'||c>'~'))throw new Failure(Invalid);
          }
          var type=reply.Content?.Headers.ContentType?.MediaType;
          bool stream=string.Equals(type,"text/event-stream",StringComparison.OrdinalIgnoreCase);
          if(!stream&&!string.Equals(type,"application/json",StringComparison.OrdinalIgnoreCase))throw new Failure(Invalid);
          if(reply.Content.Headers.ContentLength>MaxBytes)throw new Failure(TooLarge);
          using(ct.Register(reply.Dispose))
          using(var source=await reply.Content.ReadAsStreamAsync().ConfigureAwait(false)){
            return await Response(source,stream,id,ct).ConfigureAwait(false);
          }
        }
      }
    }

    Map Envelope(string text,int id){
      if(!(json.DeserializeObject(text) is Map envelope)||Field(envelope,"jsonrpc") as string!="2.0")throw new Failure(Invalid);
      if(envelope.ContainsKey("method")){
        if(envelope["method"] as string=="notifications/tools/list_changed")readable=null;
        return null; // Never execute server requests.
      }
      if(!id.Equals(Field(envelope,"id")))throw new Failure(Invalid);
      if(envelope.ContainsKey("error"))throw new Failure("MCP 服务拒绝了请求，请检查权限和查询参数。");
      return Field(envelope,"result") as Map??throw new Failure(Invalid);
    }

    // Bound bytes even on a chunked response with no newlines. A stream may
    // stay open after the matching message, so don't wait for EOF on SSE.
    async Task<Map> Response(Stream source,bool stream,int id,CancellationToken ct){
      int total=0,read;
      var bytes=new byte[8192];
      var utf8=new UTF8Encoding(false,true);
      var line=new MemoryStream();
      var data=new StringBuilder();
      bool cr=false;
      while((read=await source.ReadAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false))>0){
        ct.ThrowIfCancellationRequested();
        if((total+=read)>MaxBytes)throw new Failure(TooLarge);
        if(!stream){line.Write(bytes,0,read);continue;}
        for(int i=0;i<read;i++){
          byte b=bytes[i];
          bool skip=cr&&b=='\n';
          cr=b=='\r';
          if(skip)continue;
          if(!cr&&b!='\n'){line.WriteByte(b);continue;}
          string row=utf8.GetString(line.GetBuffer(),0,(int)line.Length).TrimStart('\uFEFF');
          line.SetLength(0);
          if(row.StartsWith("data:",StringComparison.Ordinal))data.Append(row.Substring(5)).Append('\n');
          if(row.Length!=0||data.Length==0)continue;
          string packet=data.ToString().Trim();
          data.Clear();
          if(packet.Length==0)continue;
          var result=Envelope(packet,id);
          if(result!=null)return result;
        }
      }
      if(stream)throw new Failure("MCP 响应已中断，请重新查询。");
      return Envelope(utf8.GetString(line.GetBuffer(),0,(int)line.Length).TrimStart('\uFEFF'),id)??throw new Failure(Invalid);
    }
  }
}
