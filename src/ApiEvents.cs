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
        Func<bool> current,Action<string> lines,Action<string> stream,Action<int> progress,CancellationToken ct,bool maxThinking=false){
      const int limit=1024*1024;
      // Per-token SSE metadata and discarded reasoning also count on the
      // wire. Keep the visible answer and each event independently bounded.
      int wireLimit=limit*(maxThinking?32:8);
      string finish=null;
      int received=0;
      var text=new StringBuilder();
      var clock=Stopwatch.StartNew();
      using(var source=await body.ReadAsStreamAsync().ConfigureAwait(false))
      using(var reader=new StreamReader(source,new UTF8Encoding(false,true),false,4096))
      using(ct.Register(source.Dispose)){
        string row;
        while((row=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
          ct.ThrowIfCancellationRequested();
          if(current?.Invoke()==false)throw new InvalidOperationException(CodexText.Changed);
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
          if(snapshot.Length==0||snapshot.StartsWith("[",StringComparison.Ordinal)||
             snapshot.StartsWith("<",StringComparison.Ordinal)||snapshot.Contains("<think>"))continue;
          if(line)lines(snapshot.Substring(0,snapshot.LastIndexOf('\n')));
          stream?.Invoke(snapshot);
        }
      }
      ct.ThrowIfCancellationRequested();
      if(string.IsNullOrEmpty(finish))throw new InvalidOperationException("模型响应中断，未采用部分结果");
      return (text.ToString(),finish);
    }
  }
}
