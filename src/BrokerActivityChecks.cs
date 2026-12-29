#if CHECK
using System;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal WindowShot TestPipeOrigin;
    internal async Task<string> CheckPipe(string message,Func<Task> active=null){
      var pipe="EeveeIme.Check."+Guid.NewGuid().ToString("N");
      using(var timeout=new CancellationTokenSource(6500))
      using(var server=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Message,PipeOptions.Asynchronous))
      using(var client=new NamedPipeClientStream(".",pipe,PipeDirection.InOut,PipeOptions.Asynchronous)){
        var token=timeout.Token;
        var wait=server.WaitForConnectionAsync(token);
        await client.ConnectAsync(1000,token);
        await wait;
        await clients.WaitAsync(token);
        var receive=Task.Run(()=>Answer(server,token));
        var bytes=Encoding.Unicode.GetBytes(message);
        await client.WriteAsync(bytes,0,bytes.Length,token);
        if(active!=null)await active();
        client.ReadMode=PipeTransmissionMode.Message;
        var buffer=new byte[TerminalSubmission.MaxPacket*sizeof(char)];
        string result;
        do{
          int n=0;
          do{
            int count=await client.ReadAsync(buffer,n,buffer.Length-n,token);
            if(count==0)throw new IOException("Missing broker reply");
            n+=count;
          }while(!client.IsMessageComplete);
          result=Encoding.Unicode.GetString(buffer,0,n);
        // Native clients drain all progress frames, including a partially
        // ranked URL menu, before the final reply. Otherwise a pending write
        // can block the server while the fixture waits for it to finish.
        }while(result.StartsWith("~\t",StringComparison.Ordinal));
        await receive;
        return result;
      }
    }
  }

  internal static partial class Checks {
    static async Task CheckBrokerActivity(){
      var operations=new BrokerActivity();
      var a=operations.Enter();var b=operations.Enter();
      Assert(operations.Busy&&!operations.Retire(false),"Background: updates wait for active cards");
      a.Dispose();a.Dispose();
      Assert(operations.Busy&&!operations.Retire(false),"Background: independent requests each retain the broker");
      b.Dispose();
      Assert(!operations.Busy&&operations.Retire(false)&&operations.Enter()==null,"Background: retire only after last reply");
      Assert(BrokerFailure.Describe(BrokerFailure.Stage.Generate,new OperationCanceledException(),true).Contains("生成结果超时")&&
        BrokerFailure.Describe(BrokerFailure.Stage.Preview,new UnauthorizedAccessException()).Contains("访问被拒绝")&&
        BrokerFailure.Describe(BrokerFailure.Stage.Reply,new IOException()).Contains("传送结果"),
        "Background: failure names deadline, access or delivery stage");
      const string secret="secret-never-include";
      Assert(BrokerFailure.Network(new HttpRequestException(secret,new WebException(secret,WebExceptionStatus.NameResolutionFailure))).Contains("解析")&&
        !BrokerFailure.Notice("Bearer "+secret).Contains(secret)&&
        !BrokerFailure.Describe(BrokerFailure.Stage.Request,new Exception(secret)).Contains(secret),
        "Background: preserve actionable network causes without arbitrary exception messages");
      var mock=panel.TestWriter;
      BrokerLog.Open(folder);
      try{
        const string hello="i\t你好\t\ts";
        var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.TestWriter=async (q,tail,ct)=>{
          entered.TrySetResult(true);
          await resume.Task.ConfigureAwait(false);
          return "离线生成已完成";
        };
        var result=await panel.CheckPipe(hello,async ()=>{
          if(await Task.WhenAny(entered.Task,Task.Delay(2000))!=entered.Task)throw new Exception("did not submit");
          Assert(panel.Commands.Busy,"Background: actual submitted message holds a lease");
          try{
            panel.Window.Close();
            await Task.Delay(60);
            Assert(panel.Commands.Busy&&!panel.Commands.Retire(false),"Background: main window close cannot end generation");
          }finally{resume.TrySetResult(true);}
        });
        Assert(result.Contains("离线生成已完成")&&!panel.Commands.Busy,"Background: hidden panel delivers original response and releases transport "+result);
        panel.TestWriter=(q,t,ct)=>throw new InvalidOperationException("模型服务暂时不可用，请稍后重试");
        result=await panel.CheckPipe(hello);
        Assert(result.StartsWith("!\t模型服务暂时不可用")&&!panel.Commands.Busy,"Background: reason survives a real message pipe");
        panel.TestWriter=(q,t,ct)=>throw new TimeoutException(secret);
        result=await panel.CheckPipe(hello);
        Assert(result.StartsWith("!\t生成结果超时")&&!result.Contains(secret)&&!panel.Commands.Busy,
          "Background: model timeout is a visible failure, not a lost connection");
        panel.TestWriter=(q,t,ct)=>throw new InvalidOperationException("Bearer "+secret);
        result=await panel.CheckPipe(hello);
        Assert(result.StartsWith("!\t")&&!result.Contains(secret),"Background: mask sensitive detail on the wire");
        result=await panel.CheckPipe("i~F\ti3\t123");
        Assert(result.StartsWith("!\t")&&result.Contains("缺少模型信息")&&!panel.Commands.Busy,"Background: missing model binding is explicit");
        result=await panel.CheckPipe("i~E0\ti~Q\ti~Fextra\ti3\t123");
        Assert(result.StartsWith("!\t候选格式")&&!panel.Commands.Busy,"Background: unsupported choice format names the failed layer");
        var saved=panel.SwapTestProfile(ModelProfile.Preset(ModelProfile.CodexId));
        try{result=await panel.CheckPipe("i~E0\ti~Q\ti~G\ti3\t123\tL");}
        finally{panel.SwapTestProfile(saved);}
        Assert(result.StartsWith("!\t待编辑的原文")&&!panel.Commands.Busy,"Background: incomplete edit snapshot has its own reason");
        panel.TestWriter=(q,t,ct)=>Task.FromResult("后台仍然可用");
        Assert((await panel.CheckPipe(hello)).Contains("后台仍然可用"),"Background: broker serves next command after error");
        string journal=File.ReadAllText(Path.Combine(folder,"broker.log"));
        Assert(journal.Contains("rejected-request-binding")&&journal.Contains("rejected-request-choices")&&journal.Contains("rejected-request-edit")&&journal.Contains("InvalidOperationException")&&
          !journal.Contains(secret)&&!journal.Contains("你好")&&!journal.Contains("模型服务暂时不可用"),"Background: local diagnostics exclude user input and error text");
      }finally{panel.TestWriter=mock;BrokerLog.Reset();}
    }
  }
}
#endif
