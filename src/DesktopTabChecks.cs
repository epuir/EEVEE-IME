#if CHECK
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class DesktopCommandView {
      internal async Task CheckTabs(Action<bool,string> check){
        var tabs=owner.desktopTabs;
        var initial=SkinUI.Current;
        var original=owner.profile;
        var mock=owner.service.TestCodex;
        var gates=new ConcurrentDictionary<string,TaskCompletionSource<string>>();
        int inFlight=0,maximum=0,sent=0;
        string approved=null;
        var gateLock=new object();
        owner.service.TestCodex=async(role,text,preview,token,lines)=>{
          if(preview!=null)throw new Exception("unexpected screenshot");
          var answer=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
          string key=text==approved?"repair":text;
          lock(gateLock){
            maximum=Math.Max(maximum,++inFlight);sent++;
            gates[key]=answer;
          }
          try{
            using(token.Register(()=>answer.TrySetCanceled()))return await answer.Task.ConfigureAwait(false);
          }finally{Interlocked.Decrement(ref inFlight);}
        };
        void Press(Button b){
          if(b==null||!b.IsVisible||!b.IsEnabled)throw new Exception("Desktop tab button unavailable: "+b?.Content);
          b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));owner.Window.UpdateLayout();
        }
        async Task Until(Func<bool> condition,string step){
          for(int n=0;n<400&&!condition();n++)await Task.Delay(15);
          if(!condition())throw new Exception("Desktop tab timeout: "+step+" · "+owner.desktopCommand.notice.Text);
          owner.Window.UpdateLayout();
        }
        DesktopCommandView Start(string task,Engine engine=Engine.PowerShell){
          Press(tabs.NewTab);
          var card=owner.desktopCommand;
          card.Mode=engine;
          card.input.Text=task;
          Press(card.generate);
          return card;
        }
        void Finish(DesktopCommandView card,int value){
          gates[card.prompt].SetResult("[[TERMINAL]]\n[[SHELL:ps]]\n"+CommandChoice.Tag+"\nWrite-Output "+value+
            CommandChoice.InfoTag+"返回 "+value);
        }
        try{
          const string first="让桌面飘雪，可以调节速度";
          SkinUI.Apply(5,true);
          input.Text=first;Press(generate);
          var b=Start("查看磁盘可用空间");
          var c=Start("显示系统时间");
          await Until(()=>gates.Count==3,"first three");
          var d=Start("列出下载文件夹");
          var e=Start("生成桌面倒计时 10 秒");
          check(!Waiting&&!b.Waiting&&!c.Waiting&&d.queuePosition==1&&e.queuePosition==2&&
            sent==3&&maximum==3&&tabs.NewTab.IsVisible&&e.cancel.Content.ToString()=="取消排队",
            "Desktop tabs: submit five from real controls, three active, two waiting");
          check(tabs.Previous.IsEnabled&&!tabs.Next.IsEnabled&&tabs.TabButton(e).ActualWidth>86&&
            tabs.NewTab.ActualWidth>75&&e.notice.Text.Contains("第 2 位"),"Desktop tabs: overflow and queue position visible");
          await Snapshot("desktop-queue-night");
          Press(tabs.Previous);
          check(owner.desktopCommand==b&&b.Busy&&b.cancel.IsEnabled,"Desktop tabs: earlier command reachable while busy");
          Press(tabs.Previous);
          await Snapshot("desktop-parallel-night");
          Press(tabs.Next);Press(tabs.Next);
          check(owner.desktopCommand==e&&e.input.Text==e.prompt,"Desktop tabs: later commands preserve their contents");
          Press(e.cancel);
          await Until(()=>!e.Busy,"queued cancellation");
          check(e.notice.Text.Contains("未发送")&&!gates.ContainsKey(e.prompt)&&d.queuePosition==1,
            "Desktop tabs: cancelling queued work contacts no provider");
          Press(e.generate);
          check(e.queuePosition==2,"Desktop tabs: resubmission returns to the tail");
          e.TestClose=_=>false;Press(tabs.TabButton(e,true));
          check(e.Waiting&&owner.desktopCards.Count==5,"Desktop tabs: declining close retains pending request");
          e.TestClose=message=>message.Contains("取消排队");Press(tabs.TabButton(e,true));
          check(!owner.desktopCards.Contains(e)&&d.IsVisible&&owner.desktopCommand==d,"Desktop tabs: close waiting tab selects its neighbor");
          owner.GoHub("HomePage");
          Finish(c,303);
          await Until(()=>!c.Busy&&gates.ContainsKey(d.prompt),"automatic admission");
          check(d.Generating&&!d.Waiting&&c.Current?.Option.Text=="Write-Output 303"&&
            owner.currentPage=="HomePage"&&owner.desktopCommand==d&&sent==4,
            "Desktop tabs: hidden completion admits oldest request without opening the window");
          owner.OpenDesktopCommand();owner.Window.UpdateLayout();
          Press(tabs.TabButton(c));
          c.TestReview=text=>{approved=text;return true;};
          Press(c.more);
          await Until(()=>c.extra.IsOpen&&c.repairMore.IsVisible,"open repair action");
          check(!c.fix.IsVisible&&c.debug.IsVisible&&c.reset.IsVisible,"healthy scripts offer repair and debug only in the extra menu");
          Press(c.repairMore);
          check(c.Waiting&&c.repairing&&c.Current.Option.Text=="Write-Output 303"&&sent==4,
            "Desktop tabs: approved repair shares the same queue and keeps the original");
          string refill="用户的特效需求如下。\n"+first;
          gates[first].SetResult("NONE");
          await Until(()=>gates.ContainsKey(refill),"refill in existing slot");
          check(Busy&&!Waiting&&c.Waiting&&maximum==3&&sent==5&&inFlight==3,
            "Desktop tabs: background refill keeps its slot without deadlock or premature admission");
          Press(tabs.TabButton(b));Press(b.cancel);
          await Until(()=>!b.Busy&&gates.ContainsKey("repair"),"active cancellation frees slot");
          check(b.requestError=="已取消"&&Busy&&d.Busy&&c.Generating&&!c.Waiting&&maximum==3,
            "Desktop tabs: only the selected active request was cancelled");
          gates["repair"].SetResult(ReplacementTag+"\nWrite-Output 304");
          Finish(d,404);
          await Until(()=>!d.Busy&&!c.Busy,"repair and normal result");
          check(c.choices.Items.Count==2&&c.Current.Option.Text=="Write-Output 304"&&
            d.Current?.Option.Text=="Write-Output 404"&&b.Current==null&&owner.desktopCommand==b,
            "Desktop tabs: reverse completion keeps independent versions and selection");
          Press(tabs.Previous);
          TestClose=message=>message.Contains("取消本次请求");
          Press(tabs.TabButton(this,true));
          await Until(()=>!Busy,"closing active command");
          check(gates[refill].Task.IsCanceled&&!owner.desktopCards.Contains(this)&&c.Current.Result==null&&
            d.Current.Result==null,"Desktop tabs: close cancels only its own request, no automatic execution");
          SkinUI.Apply(initial.Id,initial.Dark);
          await b.Snapshot("desktop-tabs-results");
          var a1=Start("桌面飘雪测试模型切换一",Engine.Auto);
          var a2=Start("查看磁盘空间测试模型切换二",Engine.Auto);
          var a3=Start("测试模型切换三",Engine.Free);
          var later=Start("跨平台星空不应转发给新连接",Engine.Auto);
          await Until(()=>inFlight==3&&later.Waiting,"second batch");
          check(a1.Free&&a2.ActiveEngine==Engine.PowerShell&&a3.Free&&later.Free&&
            a1.Mode==Engine.Auto&&a2.Mode==Engine.Auto&&a3.Mode==Engine.Free&&later.Mode==Engine.Auto&&
            !a1.engine.IsEnabled&&!a2.engine.IsEnabled&&!a3.engine.IsEnabled&&!later.engine.IsEnabled,
            "Desktop tabs: free and PowerShell share a queue with independent locked selections");
          int oldCount=sent;
          owner.profile=ModelProfile.Preset(ModelProfile.CodexId);
          Finish(a2,20);
          await Until(()=>!a2.Busy&&!later.Busy,"changed recipient rejected");
          check(sent==oldCount&&!gates.ContainsKey(later.prompt)&&later.notice.Text.Contains("已更改")&&
            later.Current==null&&a2.Current==null,"Desktop tabs: changing connection invalidates queued work and stale replies");
          a1.CancelRequest();a3.CancelRequest();
          await Until(()=>!a1.Busy&&!a3.Busy,"dispose active requests");
          owner.profile=original;
          Press(tabs.NewTab);
          var blank=owner.desktopCommand;
          Press(tabs.TabButton(blank,true));
          check(!owner.desktopCards.Contains(blank)&&owner.desktopCommand==later&&maximum==3&&inFlight==0,
            "Desktop tabs: empty tab closes directly; concurrency never exceeds three");
          foreach(var card in owner.desktopCards.ToArray()){
            card.TestClose=_=>true;card.RequestClose();
          }
          check(owner.desktopCards.Count==1&&owner.desktopCommand.Empty&&owner.desktopCommand.IsVisible,
            "Desktop tabs: closing the last tab leaves a usable editor");
        }finally{
          owner.profile=original;owner.service.TestCodex=mock;
          SkinUI.Apply(initial.Id,initial.Dark);
        }
      }
    }
  }
}
#endif
