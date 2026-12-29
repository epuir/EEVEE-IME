using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class ModelService {
    // A partial event may update the display, never the clipboard or a task.
    // Require a complete, bounded stream before routing a command or tool.
    internal static async Task<(string Text,string Finish)> ReadEvents(HttpContent body,JavaScriptSerializer json,
        Func<bool> current,Action<string> lines,Action<string> stream,Action<int> progress,CancellationToken ct,bool maxThinking=false,
        Action<string> draft=null,GenerationClock clockBudget=null){
      const int limit=1024*1024;
      // Per-token SSE metadata and discarded reasoning also count on the
      // wire. Keep the visible answer and each event independently bounded.
      int wireLimit=limit*(maxThinking?32:8);
      string finish=null;
      int received=0;
      var text=new StringBuilder();
      var clock=Stopwatch.StartNew();
      try{
        using(var source=await body.ReadAsStreamAsync().ConfigureAwait(false))
        using(var reader=new StreamReader(source,new UTF8Encoding(false,true),false,4096))
        using(ct.Register(source.Dispose)){
          string row;
          while((row=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
            ct.ThrowIfCancellationRequested();
            if(current?.Invoke()==false)throw new InvalidOperationException(ModelFailure.Changed);
            received+=row.Length+1;
            if(received>wireLimit||row.Length>limit)throw new InvalidOperationException("模型响应过长，已停止");
            if(!row.StartsWith("data:",StringComparison.Ordinal))continue;
            string data=row.Substring(5).Trim();
            if(data.Length==0)continue;
            if(data=="[DONE]")break;
            Reply reply;
            try{reply=json.Deserialize<Reply>(data);}
            catch(ArgumentException){throw new InvalidOperationException("模型返回了无效的流式数据");}
            if(reply?.choices==null)throw new InvalidOperationException("模型流式响应中断，未采用部分结果");
            if(reply.choices.Length==0)continue;
            var part=reply.choices[0];
            string delta=part?.delta?.content;
            if(part?.delta?.Assistant==false||part?.finish_reason!=null&&part.finish_reason!="stop"&&part.finish_reason!="length")
              throw new InvalidOperationException("模型未正常结束，未采用不完整的回答。");
            if(!string.IsNullOrEmpty(delta)||!string.IsNullOrEmpty(part?.delta?.reasoning_content)||
              !string.IsNullOrEmpty(part?.delta?.reasoning as string))clockBudget?.Renew();
            if(part?.finish_reason!=null)finish=part.finish_reason;
            if(string.IsNullOrEmpty(delta))continue;
            if(text.Length+delta.Length>limit)throw new InvalidOperationException("模型输出超出容量，已停止");
            text.Append(delta);
            bool line=lines!=null&&delta.Contains("\n");
            if(!line&&clock.ElapsedMilliseconds<85)continue;
            clock.Restart();
            progress?.Invoke(text.Length);
            if(!line&&stream==null)continue;
            string snapshot=text.ToString().TrimStart();
            if(snapshot.Length==0||snapshot.StartsWith("[",StringComparison.Ordinal)||snapshot.Contains(ToolPrefix)||
               snapshot.StartsWith("<",StringComparison.Ordinal)||snapshot.Contains("<think>"))continue;
            if(line)lines(snapshot.Substring(0,snapshot.LastIndexOf('\n')));
            stream?.Invoke(snapshot);
          }
        }
        ct.ThrowIfCancellationRequested();
        if(string.IsNullOrEmpty(finish))throw new ModelFailure("模型响应中断，未采用部分结果",partial:SafeDraft(text.ToString()),interrupted:true);
        return (text.ToString(),finish);
      }catch(Exception e)when(ct.IsCancellationRequested||e is IOException||e is HttpRequestException||e is ObjectDisposedException){
        // Copy once on failure, including the last unthrottled token. The
        // separate reasoning field is never accumulated or passed to the UI.
        draft?.Invoke(SafeDraft(text.ToString()));
        throw;
      }
    }
  }
}
