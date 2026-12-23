using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal partial class PanelApp {
    // Desktop chat shares the loaded weights. It has no access to the IME
    // context, saved words, external provider, credentials or HTTP endpoint.
    async Task AnswerChat(NamedPipeServerStream pipe,CancellationToken stop,SemaphoreSlim capacity){
      using(pipe)
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        try{
          timeout.CancelAfter(3000);
          var buf=new byte[32768];
          int count=await pipe.ReadAsync(buf,0,buf.Length,timeout.Token).ConfigureAwait(false);
          if(count<2||!pipe.IsMessageComplete)return;
          var json=new JavaScriptSerializer{MaxJsonLength=32768,RecursionLimit=8};
          var input=json.Deserialize<ModelService.LocalRequest>(Encoding.UTF8.GetString(buf,0,count));
          if(input==null||!input.Valid())return;
          timeout.CancelAfter(TimeSpan.FromMinutes(5));
          _=ObserveClose(pipe,timeout);
          try{
            await service.StreamLocal(input,pipe,timeout.Token).ConfigureAwait(false);
          }catch(OperationCanceledException){}
          catch(Exception e){
            var error=Encoding.UTF8.GetBytes("!"+ModelService.Error(e)+"\n");
            await pipe.WriteAsync(error,0,error.Length,timeout.Token).ConfigureAwait(false);
          }
        }catch{}finally{capacity.Release();}
      }
    }
  }

  internal sealed partial class ModelService {
    public class ChatLine {public string role{get;set;} public string content{get;set;}}
    public class LocalRequest {
      public ChatLine[] messages{get;set;}
      public bool deep{get;set;}
      public bool Valid(){
        if(messages==null||messages.Length<2||messages.Length>26||messages.Length%2!=0)return false;
        for(int i=0;i<messages.Length;i++){
          var m=messages[i];
          if(m==null||m.role!=(i==0?"system":i%2==1?"user":"assistant")||string.IsNullOrWhiteSpace(m.content))return false;
        }
        return messages.Sum(m=>Encoding.UTF8.GetByteCount(m.content))<=8500;
      }
    }
    public class EventChunk {public DeltaChoice[] choices{get;set;}}
    public class DeltaChoice {public Message delta{get;set;} public string finish_reason{get;set;}}
    public async Task StreamLocal(LocalRequest input,Stream pipe,CancellationToken ct){
      if(!input.Valid())throw new ArgumentException("请精简问题或开始新对话。");
      lock(sync){activeChats++;LastUse=DateTime.UtcNow;}
      try{
        var url=await Ready(ct).ConfigureAwait(false);
        var json=new JavaScriptSerializer();
        var body=new {
          model=LocalName,input.messages,stream=true,max_tokens=input.deep?2180:1280,
          temperature=input.deep?0.45:0.25,top_p=0.9,seed=42,
          chat_template_kwargs=new{enable_thinking=input.deep,reasoning_effort=input.deep?"high":"off",preserve_thinking=false}
        };
        using(var req=new HttpRequestMessage(HttpMethod.Post,url)){
          req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
          req.Content=new StringContent(json.Serialize(body),Encoding.UTF8,"application/json");
          using(var response=await local.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false)){
            if(!response.IsSuccessStatusCode)throw new InvalidOperationException(Problem(response.StatusCode));
            using(ct.Register(()=>response.Dispose()))
            using(var reader=new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false),Encoding.UTF8)){
              while(true){
                ct.ThrowIfCancellationRequested();
                var line=await reader.ReadLineAsync().ConfigureAwait(false);
                if(line==null)throw new InvalidOperationException("本机回答中断，请重试。");
                if(!line.StartsWith("data: "))continue;
                if(line=="data: [DONE]"){
                  await pipe.WriteAsync(new byte[]{46,10},0,2,ct).ConfigureAwait(false);
                  return;
                }
                var choice=json.Deserialize<EventChunk>(line.Substring(6))?.choices?.FirstOrDefault();
                string text=choice?.delta?.content;
                if(choice?.finish_reason=="length")text+="\n\n（已达单次回答长度上限，可输入“继续”。）";
                if(string.IsNullOrEmpty(text))continue;
                var bytes=Encoding.UTF8.GetBytes("+"+json.Serialize(text)+"\n");
                await pipe.WriteAsync(bytes,0,bytes.Length,ct).ConfigureAwait(false);
              }
            }
          }
        }
      }finally{lock(sync){activeChats--;LastUse=DateTime.UtcNow;}}
    }
  }
}
