using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class ModelService {
    // Responses takes one user message with ordered input_image parts.
    // Only this turn's normalized pixels are shared, never local file paths.
    static object AioaInput(string text,byte[] preview,byte[] detail,AttachedPicture[] pictures,
        IReadOnlyList<byte[]> toolImages,Action check){
      if(preview==null&&detail==null&&!(pictures?.Length>0)&&!(toolImages?.Count>0))return text;
      if(detail!=null&&preview==null||(preview?.Length??0)+(long)(detail?.Length??0)>2*1024*1024)
        throw new InvalidOperationException("AIOA 窗口截图无效，请重新截图。");
      bool snapshots=pictures?.Any(p=>p?.SnapshotOnly==true)==true;
      if(snapshots&&(preview!=null||detail!=null||toolImages?.Count>0||pictures.Any(p=>p?.SnapshotOnly!=true)))
        throw new InvalidOperationException("项目快照不能与其他图片混合发送。");
      if(snapshots?pictures.Length>TaskMaterial.MaxPictures:toolImages?.Count>TaskMaterial.MaxPictures)
        throw new InvalidOperationException("本轮已达图片读取上限，请缩小范围。");
      if(!snapshots&&pictures?.Length>AttachedPicture.MaxCount)throw new InvalidOperationException("一次最多添加 4 张图片。");
      var parts=new List<object>{new {type="input_text",text}};
      void Image(byte[] jpeg){
        check();
        if(jpeg==null||jpeg.Length<4||jpeg[0]!=255||jpeg[1]!=216||jpeg[jpeg.Length-2]!=255||jpeg[jpeg.Length-1]!=217)
          throw new InvalidOperationException("AIOA 图片无效，请重新添加。");
        parts.Add(new {type="input_image",image_url="data:image/jpeg;base64,"+Convert.ToBase64String(jpeg)});
      }
      if(preview!=null)Image(preview);
      if(detail!=null)Image(detail);
      if(pictures!=null)foreach(var picture in pictures){
        if(picture?.Jpeg==null||picture.Jpeg.Length>AttachedPicture.MaxBytes)
          throw new InvalidOperationException("AIOA 附件无效，请重新添加图片。");
        Image(picture.Jpeg);
      }
      if(toolImages!=null)foreach(var image in toolImages){
        if(image==null||image.Length>AttachedPicture.MaxBytes)
          throw new InvalidOperationException("任务图片已失效，请重新读取。");
        Image(image);
      }
      return new[]{new {role="user",content=parts}};
    }
    internal async Task<string> AioaQuery(ModelProfile writer,string input,CancellationToken cancellation,
        Func<bool> current=null,Action<string> stream=null,Action<string> summary=null,
        byte[] preview=null,byte[] detail=null,AttachedPicture[] pictures=null,string instruction=null,
        Action<string> lines=null,Action<int> progress=null,IReadOnlyList<byte[]> toolImages=null,bool confirmedVision=false,
        bool business=false,GenerationClock clock=null,Thinking effort=Thinking.Off){
      if(writer?.Aioa!=true)throw new InvalidOperationException("请在「AI 能力」中选择 AIOA。");
      writer.Validate();
      if(string.IsNullOrWhiteSpace(input)&&pictures?.Length>0)input="请描述所附图片的内容。";
      if(string.IsNullOrWhiteSpace(input))throw new InvalidOperationException("请输入 AIOA 查询内容。");
      // LongText already bounds direct excerpts and text retrieved through
      // read-only tools. Responses uses one message for the entire exchange.
      if(input.Length>LongText.StorageChars)throw new InvalidOperationException(ChatAttachment.TooLarge);
      bool taskImages=toolImages?.Count>0||pictures?.Any(p=>p?.SnapshotOnly==true)==true;
      void Check(){
        cancellation.ThrowIfCancellationRequested();
        if(preview!=null&&(current==null||!confirmedVision&&!writer.WritingScreenshot))
          throw new InvalidOperationException("AIOA 截图授权已变化，请重新提交指令。");
        if(taskImages&&(current==null||!writer.ContextEnabled))
          throw new InvalidOperationException("当前模型未授权读取任务图片。");
        if(current?.Invoke()==false)throw new InvalidOperationException(ModelFailure.Changed);
      }
      Check();
      // AIOA reads only the final user message. Include the common command
      // contract in that message for both text and multimodal requests.
      if(!string.IsNullOrEmpty(instruction))
        input="EEVEE 输入法处理规则（适用于本轮所有输出）\n"+instruction+"\n\n本轮输入（按上述规则处理）\n"+input;
      var content=AioaInput(input,preview,detail,pictures,toolImages,Check);
      // Only a deliberately submitted independent chat turn is allowed to
      // enable the saved business tools. A missing array can mean server
      // defaults, so other requests always send an explicit empty array.
      var body=new Dictionary<string,object>{
        {"input",content},{"stream",writer.AioaStreaming},{"connectors",business?writer.AioaSelection:Array.Empty<string>()}
      };
      if(writer.AioaModelId!=null)body.Add("model",writer.AioaModelId);
      if(ReasoningPolicy.Dynamic(writer)&&ReasoningPolicy.TextWire(writer,effort) is string selected)
        body["reasoning"]=new{effort=selected};
      if(business&&writer.AioaExpertId!=null)body.Add("expert",writer.AioaExpertId);
      if(writer.ShowSummary)body.Add("include_events",true);
      else summary=null;
      // Include the original attachments and the current task's tool images.
      var data=new JavaScriptSerializer{MaxJsonLength=24*1024*1024}.Serialize(body);
      Check();
      using(var request=new HttpRequestMessage(HttpMethod.Post,writer.Endpoint()))
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(clock?.Token??cancellation)){
        var token=timeout.Token;
        if(clock==null)timeout.CancelAfter(TimeSpan.FromMinutes(writer.AioaStreaming?5:10));
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",writer.Secret);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(writer.AioaStreaming?"text/event-stream":"application/json"));
        request.Content=new StringContent(data,Encoding.UTF8,"application/json");
        string partial=null;
        try{
          string pending=null;
          for(;;){
            Check();token.ThrowIfCancellationRequested();
            using var poll=pending==null?null:new HttpRequestMessage(HttpMethod.Get,writer.Endpoint()+"/"+pending);
            if(poll!=null)poll.Headers.Authorization=request.Headers.Authorization;
            using var response=await web.SendAsync(poll??request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            using var registration=token.Register(response.Dispose);
            Check();token.ThrowIfCancellationRequested();
            if(!response.IsSuccessStatusCode){
              string message=response.StatusCode==HttpStatusCode.Unauthorized?"HTTP 401 · 认证失败，请检查 AIOA API Key 是否正确或已过期。":
                response.StatusCode==HttpStatusCode.Forbidden?"HTTP 403 · 请检查账号的模型、专家和连接器权限。":
                !(content is string)&&(int)response.StatusCode==413?"HTTP 413 · 图片请求过大，请减少图片或缩小尺寸。":
                !(content is string)&&(response.StatusCode==HttpStatusCode.BadRequest||(int)response.StatusCode==415||(int)response.StatusCode==422)?
                  "HTTP "+(int)response.StatusCode+" · 带图请求被拒绝，请检查所选模型是否支持识图及图片格式。":
                response.StatusCode==HttpStatusCode.BadRequest?"HTTP 400 · 请刷新模型、连接器和专家列表，核对所选项。":
                Problem(response.StatusCode);
              if(pending==null&&!(content is string)&&!taskImages&&ImageRefused((int)response.StatusCode))
                throw new ModelImageRejected("AIOA · "+message);
              throw ModelFailure.Http((int)response.StatusCode,"AIOA · "+message);
            }
            if(response.Content==null)throw new InvalidOperationException("AIOA 未返回内容。");
            string type=response.Content.Headers.ContentType?.MediaType;
            if(string.Equals(type,"text/html",StringComparison.OrdinalIgnoreCase))
              throw new InvalidOperationException("AIOA 返回了网页，请检查网络和服务访问权限。");
            string next=null;
            bool json=string.Equals(type,"application/json",StringComparison.OrdinalIgnoreCase)||response.StatusCode==HttpStatusCode.Accepted;
            string answer=json?await ReadAioaJson(response.Content,current,summary,token,id=>next=id).ConfigureAwait(false):
              await ReadAioaEvents(response.Content,current,writer.AioaStreaming?lines:null,writer.AioaStreaming?stream:null,
                writer.AioaStreaming?progress:null,token,summary,value=>partial=value,clock).ConfigureAwait(false);
            Check();token.ThrowIfCancellationRequested();
            if(next!=null){
              // A 202 is a receipt. Never replay the original query or use
              // a location URL supplied by an intermediary.
              if(pending!=null&&pending!=next)throw new InvalidOperationException("AIOA 查询标识已变化，已停止。");
              pending=next;
              await Task.Delay(2000,token).ConfigureAwait(false);
              continue;
            }
            if(answer.Length>Writing.Limit||answer.Any(c=>char.IsControl(c)&&c!='\t'&&c!='\n'&&c!='\r'))
              throw new InvalidOperationException("AIOA 返回文字过长或包含控制字符，请缩小查询范围。");
            return answer;
          }
        }catch(Exception)when(token.IsCancellationRequested){
          cancellation.ThrowIfCancellationRequested();
          Check();
          if(clock!=null)throw clock.Timeout(partial);
          throw new ModelFailure("AIOA 查询等待超时，云端可能仍在运行。",partial:partial,timedOut:true);
        }catch(Exception e)when(e is IOException||partial!=null&&(e is HttpRequestException||e is ObjectDisposedException)){
          Check();
          throw new ModelFailure("AIOA 数据流读取中断，未采用部分结果。",partial:partial,interrupted:true);
        }
      }
    }
  }
}
