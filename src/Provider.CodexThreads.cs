using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed partial class CodexText {
    // Separate, short-lived connection. Never attach these requests to the
    // generator's resident process, pending turns or private dynamic tools.
    internal static Task<T> ThreadRequest<T>(ModelProfile profile,Func<CodexThreadApi.Request,T> action,CancellationToken token)=>Task.Run(()=>{
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token)){
        deadline.CancelAfter(25000);
        try{
          deadline.Token.ThrowIfCancellationRequested();
#if CHECK
          var mock=CodexThreadApi.TestTransport;
          using(var worker=mock==null?new Server(threadAccess:true):new Server(mock,null,null))
#else
          using(var worker=new Server(threadAccess:true))
#endif
          using(deadline.Token.Register(worker.Dispose)){
            worker.ConnectThreadApi(profile);
            return action((method,args)=>worker.ThreadRpc(method,args,deadline.Token));
          }
        }catch(Exception)when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
         catch(Exception)when(deadline.IsCancellationRequested){throw new CodexFailure(TimedOut);}
         catch(CodexFailure){throw;}
         catch(InvalidOperationException e)when(e.Message==CodexThreadApi.Unavailable||e.Message==CodexThreadApi.Busy||e.Message==Changed){throw;}
         catch{throw new CodexFailure(CodexThreadApi.Unavailable);}
      }
    },token);

    sealed partial class Server {
      public void ConnectThreadApi(ModelProfile profile){
#if CHECK
        if(threadTestHome!=null){Initialize();return;}
#endif
        Connect(profile);
      }
      // A turn summary mixes text, reasoning and tool payloads with incompatible
      // content shapes. Read only the allowlisted fields in CodexThreadApi.
      public Json ThreadRpc(string method,object args,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        int id=++sequence;
        Send(new{id,method,@params=args});
        for(;;){
          if(!lines.TryTake(out var line,Timeout.Infinite,ct))throw new CodexFailure(Disconnected);
          var row=json.DeserializeObject(line) as Json;
          object key=CodexThreadApi.Get(row,"id");
          var name=CodexThreadApi.Get(row,"method") as string;
          if(name!=null){
            if(key!=null)throw new CodexFailure(Unsupported);
            if(name=="turn/started"||name=="thread/archived"||name=="thread/deleted"||
              name=="thread/status/changed"&&CodexThreadApi.Status(CodexThreadApi.Get(row,"params") as Json)=="active")
              throw new CodexFailure(CodexThreadApi.Busy);
            continue;
          }
          if(!Equals(key,id)||CodexThreadApi.Get(row,"error")!=null||
             !(CodexThreadApi.Get(row,"result") is Json result))throw new CodexFailure(CodexThreadApi.Unavailable);
          if(method=="thread/unsubscribe"&&child!=null){
            // Let app-server flush its own history writer before disposing the process.
            child.StandardInput.Close();
            child.WaitForExit(2000);
          }
          return result;
        }
      }
    }
  }
}
