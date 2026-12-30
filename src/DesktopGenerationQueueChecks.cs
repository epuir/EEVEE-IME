#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EeveeIme {
  internal static class DesktopGenerationQueueChecks {
    internal static async Task Run(Action<bool,string> check){
      var ui=Dispatcher.CurrentDispatcher;
      var queue=new DesktopGenerationQueue();
      async Task<IDisposable> Next(Task<IDisposable> task){
        if(await Task.WhenAny(task,Task.Delay(3000))!=task)throw new TimeoutException("Desktop generation queue stalled");
        return await task;
      }
      async Task<bool> Cancelled(Task<IDisposable> task){
        try{(await Next(task)).Dispose();return false;}
        catch(OperationCanceledException){return true;}
      }
      var active=new List<IDisposable>();
      int reports=0;
      for(int i=0;i<DesktopGenerationQueue.Limit;i++)
        active.Add(await Next(queue.EnterAsync(CancellationToken.None,p=>reports++)));
      check(active.Count==3&&reports==0,"Desktop queue admits three commands immediately without a queue position");
      check(await Cancelled(queue.EnterAsync(new CancellationToken(true),p=>reports++))&&reports==0,
        "Desktop queue ignores requests cancelled before admission");

      var positions=new List<int>();
      var second=new List<int>();
      var tail=new List<int>();
      bool onUI=true;
      using var cancel=new CancellationTokenSource();
      var first=queue.EnterAsync(CancellationToken.None,positions.Add);
      var removed=queue.EnterAsync(cancel.Token,second.Add);
      var last=queue.EnterAsync(CancellationToken.None,p=>{onUI&=ui.CheckAccess();tail.Add(p);});
      check(!first.IsCompleted&&!removed.IsCompleted&&!last.IsCompleted&&positions.SequenceEqual(new[]{1})&&
        second.SequenceEqual(new[]{2})&&tail.SequenceEqual(new[]{3}),"Desktop queue reports FIFO positions without repeated notifications");
      await Task.Run(()=>cancel.Cancel());
      check(await Cancelled(removed)&&onUI&&tail.SequenceEqual(new[]{3,2})&&!first.IsCompleted,
        "Desktop queue cancels from a worker and updates remaining positions on the UI thread");
      active[0].Dispose();active[0].Dispose();
      using var firstSlot=await Next(first);
      check(!last.IsCompleted&&tail.SequenceEqual(new[]{3,2,1}),"Desktop queue grants one waiting slot per release");
      await Task.Run(()=>active[1].Dispose());
      using var lastSlot=await Next(last);
      check(onUI&&tail.Count==3,"Desktop queue releases from a worker without notifying position zero");

      using var before=new CancellationTokenSource();
      using var after=new CancellationTokenSource();
      var cancelledBefore=queue.EnterAsync(before.Token,null);
      var cancelledAfter=queue.EnterAsync(after.Token,null);
      var successor=queue.EnterAsync(CancellationToken.None,null);
      before.Cancel();
      active[2].Dispose();
      // Cancel in the same dispatcher turn, before the granted waiter resumes.
      after.Cancel();
      check(await Cancelled(cancelledBefore)&&await Cancelled(cancelledAfter),
        "Desktop queue skips a cancelled head and reclaims a slot cancelled during handoff");
      using var replacement=await Next(successor);
      var final=queue.EnterAsync(CancellationToken.None,null);
      check(!final.IsCompleted,"Desktop queue keeps its limit after cancellation races");
      replacement.Dispose();
      using var finalSlot=await Next(final);
      check(finalSlot!=null,"Desktop queue continues admitting commands after cancelled requests");
    }
  }
}
#endif
