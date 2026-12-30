using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace EeveeIme {
  // One admission queue per desktop command center. A slot covers one generation
  // or repair, not the lifetime of the resulting script.
  internal sealed class DesktopGenerationQueue {
    internal const int Limit=3;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly List<Waiter> waiting=new List<Waiter>();
    int active;
    bool updating;

    sealed class Waiter {
      internal CancellationToken Token;
      internal Action<int> Notify;
      internal int Position;
      internal readonly TaskCompletionSource<bool> Ready=
        new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    sealed class Slot:IDisposable {
      DesktopGenerationQueue owner;
      internal Slot(DesktopGenerationQueue owner){this.owner=owner;}
      public void Dispose(){
        var queue=Interlocked.Exchange(ref owner,null);
        if(queue==null)return;
        if(queue.ui.CheckAccess())queue.Release();
        else queue.ui.BeginInvoke(new Action(queue.Release));
      }
    }

    internal async Task<IDisposable> EnterAsync(CancellationToken ct,Action<int> position){
      ui.VerifyAccess();
      ct.ThrowIfCancellationRequested();
      var waiter=new Waiter{Token=ct,Notify=position};
      using(ct.Register(()=>ui.BeginInvoke(new Action(Update)))){
        waiting.Add(waiter);
        Update();
        await waiter.Ready.Task;
      }
      // The token can be cancelled after admission but before the UI resumes.
      if(ct.IsCancellationRequested){
        Release();
        ct.ThrowIfCancellationRequested();
      }
      return new Slot(this);
    }
    void Release(){
      active--;
      Update();
    }
    void Update(){
      if(updating)return;
      updating=true;
      try{
        for(int i=0;i<waiting.Count;){
          var item=waiting[i];
          if(item.Token.IsCancellationRequested){
            waiting.RemoveAt(i);
            item.Ready.SetCanceled();
          }else if(active<Limit){
            waiting.RemoveAt(i);
            active++;
            item.Ready.SetResult(true);
          }else if(item.Position==i+1)i++;
          else{
            item.Position=i+1;
            try{item.Notify?.Invoke(item.Position);}
            catch(Exception ex){
              waiting.RemoveAt(i);
              item.Ready.SetException(ex);
            }
            // A progress callback can itself release a slot.
            if(active<Limit)i=0;
          }
        }
      }finally{updating=false;}
    }
  }
}
