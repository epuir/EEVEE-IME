using System;
using System.Threading;

namespace EeveeIme {
  // The hard limit belongs to a complete generation, including tool turns and
  // continuations. Only actual model output or an authorized tool renews idle.
  internal sealed class GenerationClock : IDisposable {
    internal const int IdleMs=120000;
    internal const string Idle="连续 120 秒没有新进展，请重试";
    internal const string Cap="生成已满 30 分钟，请分批重试";
    readonly CancellationTokenSource limit,deadline;
    readonly int interval;
    internal GenerationClock(CancellationToken parent,int idle=IdleMs,int cap=ModelFailure.TerminalCapMs,CancellationToken lifetime=default){
      interval=idle;
      limit=new CancellationTokenSource(cap);
      deadline=CancellationTokenSource.CreateLinkedTokenSource(parent,lifetime,limit.Token);
      deadline.CancelAfter(idle);
    }
    internal CancellationToken Token=>deadline.Token;
    internal bool AtCap=>limit.IsCancellationRequested;
    internal bool IsCancellationRequested=>deadline.IsCancellationRequested;
    internal void Renew(){
      Token.ThrowIfCancellationRequested();
      deadline.CancelAfter(interval);
    }
    internal void CancelAfter(int milliseconds)=>deadline.CancelAfter(milliseconds);
    internal ModelFailure Timeout(string draft=null)=>new ModelFailure(AtCap?Cap:Idle,partial:draft,timedOut:true);
    public void Dispose(){deadline.Dispose();limit.Dispose();}
  }
}
