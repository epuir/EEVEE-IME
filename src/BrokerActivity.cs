using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // Window visibility is independent of incoming TSF work. Close and admission
  // have to be decided together, including the time spent writing the final frame.
  internal sealed class BrokerActivity {
    readonly object gate=new object();
    int pending;
    bool retiring;
    internal bool Busy{get{lock(gate)return pending!=0;}}
    internal IDisposable Enter(){
      lock(gate){
        if(retiring)return null;
        pending++;
        return new Lease(this);
      }
    }
    sealed class Lease:IDisposable {
      BrokerActivity owner;
      internal Lease(BrokerActivity activity){owner=activity;}
      public void Dispose(){
        var activity=Interlocked.Exchange(ref owner,null);
        if(activity!=null)lock(activity.gate)activity.pending--;
      }
    }
    internal bool Retire(bool explicitExit){
      lock(gate){
        if(pending!=0&&!explicitExit)return false;
        retiring=true;
        return true;
      }
    }
  }

  // Store only bounded, application-owned stage codes and exception types.
  // Never serialize a request, exception message, stack trace, image, URL or key.
  internal static class BrokerLog {
    static string file;
    static readonly object gate=new object();
    static readonly int pid=Process.GetCurrentProcess().Id;
    internal static void Open(string directory){
      file=Path.Combine(directory,"broker.log");
      Write("start-"+typeof(BrokerLog).Assembly.GetName().Version);
    }
    internal static void Write(string stage,Exception error=null){
      if(file==null)return;
      try{
        if(string.IsNullOrEmpty(stage)||stage.Length>80||stage.Any(c=>!(c>='a'&&c<='z'||c>='0'&&c<='9'||c=='-'||c=='.')))return;
        string detail="";
        if(error!=null){
          var cause=error.GetBaseException();
          string type=cause.GetType().Name;
          if(type.Length>70||!type.All(c=>char.IsLetterOrDigit(c)))type="Exception";
          detail=" "+type+" 0x"+cause.HResult.ToString("X8");
          var site=new StackTrace(cause,false).GetFrames()?.Select(f=>f.GetMethod())
            .FirstOrDefault(m=>m?.DeclaringType?.Assembly==typeof(BrokerLog).Assembly);
          if(site!=null)detail+=" "+site.DeclaringType.Name+"."+site.Name;
        }
        var entry=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ")+" "+pid+" "+stage+detail+Environment.NewLine;
        lock(gate){
          if(File.Exists(file)&&new FileInfo(file).Length>=256*1024){
            if(File.Exists(file+".1"))File.Delete(file+".1");
            File.Move(file,file+".1");
          }
          File.AppendAllText(file,entry,Encoding.UTF8);
        }
      }catch{/* An unavailable diagnostics folder cannot break an IME request. */}
    }
#if CHECK
    internal static void Reset(){file=null;}
#endif
  }

  internal static class BrokerFailure {
    internal enum Stage { Request,Target,Capture,Generate,Preview,Reply }
    internal static string Label(Stage stage){
      switch(stage){
        case Stage.Target:return "核对原输入框";
        case Stage.Capture:return "读取原窗口";
        case Stage.Generate:return "生成结果";
        case Stage.Preview:return "准备预览";
        case Stage.Reply:return "传送结果";
        default:return "接收指令";
      }
    }
    internal static string Describe(Stage stage,Exception error,bool timeout=false){
      string label=Label(stage);
      if(timeout||error is TimeoutException||error is OperationCanceledException)
        return label+"超时，请重试";
      var cause=error.GetBaseException();
      if(cause is UnauthorizedAccessException)return label+"时访问被拒绝，请检查权限";
      if(cause is FileNotFoundException||cause is FileLoadException||cause is DllNotFoundException||cause is BadImageFormatException)
        return label+"时组件加载失败，请检查安装";
      if(error is HttpRequestException||cause is WebException)return Network(error);
      if(cause is IOException)return label+"时读写失败，请检查本机存储和连接";
      if(cause is FormatException||cause is ArgumentException)return label+"时数据格式无效，请重试";
      return label+"时后台异常，错误码 0x"+cause.HResult.ToString("X8");
    }
    internal static string Network(Exception error){
      for(Exception e=error;e!=null;e=e.InnerException){
        if(e is WebException web){
          switch(web.Status){
            case WebExceptionStatus.NameResolutionFailure:return "无法解析模型服务地址，请检查网络或域名";
            case WebExceptionStatus.ProxyNameResolutionFailure:return "无法解析代理服务器地址";
            case WebExceptionStatus.TrustFailure:
            case WebExceptionStatus.SecureChannelFailure:return "与模型服务建立安全连接失败";
            case WebExceptionStatus.Timeout:return "连接模型服务超时，请重试";
            case WebExceptionStatus.ConnectionClosed:
            case WebExceptionStatus.ReceiveFailure:return "模型服务连接中断，未收到完整结果";
          }
        }
      }
      return "连接失败，请检查网络和 API 地址。";
    }
    internal static string Notice(string message){
      if(string.IsNullOrWhiteSpace(message))return "后台未返回有效结果，请重试";
      var text=new string(message.Take(300).Select(c=>char.IsControl(c)?' ':c).ToArray()).Trim();
      if(text.Length!=0&&char.IsHighSurrogate(text[text.Length-1]))text=text.Substring(0,text.Length-1);
      if(text.Length==0||text.Contains("://")||text.Contains("[[EEVEE_")||text.Contains(" --task ")||
         text.IndexOf("Bearer ",StringComparison.OrdinalIgnoreCase)>=0||DialogueBook.IsSensitive(text.Replace("密钥无效或已过期。","")))
        return "后台处理失败，详细内容可能包含隐私，未显示";
      return text;
    }
  }
}
