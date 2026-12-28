using System;
using System.Threading;
using Microsoft.Win32;

namespace EeveeIme {
  internal sealed class RecentPage {
    internal readonly string Title,Url,Excerpt;
    internal RecentPage(string title,string url,string excerpt){
      Title=title;Url=url;Excerpt=excerpt;
    }
  }

  // Only two distinct visits. Use monotonic elapsed time, including sleep.
  internal sealed class PageHistory {
    internal const int Lifetime=10*60*1000;
    RecentPage latest,previous;
    int lastTime,priorTime;
    bool unavailable;
    internal void Observe(RecentPage page,int now){
      Expire(now);
      // Don't silently share an older page after a restricted or unreadable one.
      unavailable=page==null;
      if(page==null)return;
      if(latest?.Url!=page.Url){previous=latest;priorTime=lastTime;}
      latest=page;lastTime=now;
    }
    internal void Expire(int now){
      if(unchecked((uint)(now-lastTime))>=Lifetime)latest=null;
      if(unchecked((uint)(now-priorTime))>=Lifetime)previous=null;
    }
    internal RecentPage Get(bool prior,int now){
      Expire(now);
      return unavailable?null:prior?previous:latest;
    }
    internal void Clear(){latest=previous=null;unavailable=false;}
  }

  internal static class RecentPages {
    const string Key=@"Software\EEVEE-IME";
    static readonly object sync=new object();
    static readonly PageHistory history=new PageHistory();
    static bool enabled,contextAllowed;
    static string excluded="";
    static int generation,reading,refreshed;
    static Timer clock;
    static RecentPages(){
#if !CHECK
      try{
        using(var key=Registry.CurrentUser.OpenSubKey(Key)){
          excluded=key?.GetValue("RecentPageExcludedHosts") as string??"";
          enabled=key?.GetValue("RecentPageMemory") is int value&&value==1;
        }
      }catch{enabled=false;}
#endif
    }
    static void Save(string name,object value){
#if !CHECK
      using(var key=Registry.CurrentUser.CreateSubKey(Key))key.SetValue(name,value);
#endif
    }
    internal static bool Enabled{
      get{lock(sync)return enabled;}
      set{lock(sync){
        Save("RecentPageMemory",value?1:0);
        enabled=value;
        Reset();
      }}
    }
    internal static string ExcludedHosts{
      get{lock(sync)return excluded;}
      set{lock(sync){
        Save("RecentPageExcludedHosts",value??"");
        excluded=value??"";
        Reset();
      }}
    }
    internal static void SetContextAllowed(bool active){
      lock(sync){contextAllowed=active;Reset();}
    }
    static void Reset(){
      clock?.Dispose();clock=null;
      Clear();
#if !CHECK
      if(enabled&&contextAllowed)clock=new Timer(Sample,null,0,700);
#endif
    }
    internal static void Clear(){
      lock(sync){generation++;history.Clear();}
    }
    internal static RecentPage Get(bool prior){
      lock(sync)return enabled&&contextAllowed?history.Get(prior,Environment.TickCount):null;
    }
    internal static bool Valid(RecentPage page,bool prior){
      return page!=null&&Get(prior)==page;
    }
#if CHECK
    internal static void Seed(RecentPage page){
      lock(sync)history.Observe(page,Environment.TickCount);
    }
#endif
    // UI Automation runs on a worker. Never queue additional probes if the
    // browser is hung. Privacy/settings changes invalidate outstanding reads.
    static void Sample(object unused){
      int serial;string deny;RecentPage reuse;
      lock(sync){
        history.Expire(Environment.TickCount);
        if(!enabled||!contextAllowed||Interlocked.Exchange(ref reading,1)!=0)return;
        serial=generation;deny=excluded;
        reuse=unchecked((uint)(Environment.TickCount-refreshed))<8000?history.Get(false,Environment.TickCount):null;
      }
      try{
        var window=Native.GetForegroundWindow();
        if(window==IntPtr.Zero||Native.GetWindowThreadProcessId(window,out var pid)==0||
           AppScope.FromProcess(pid)!="slbrowser.exe")return;
        bool Current()=>Native.GetForegroundWindow()==window&&Volatile.Read(ref generation)==serial;
        var page=LenovoPage.Read(window,pid,deny,Current,reuse);
        lock(sync){
          if(Current()){
            if(page!=reuse)refreshed=Environment.TickCount;
            history.Observe(page,Environment.TickCount);
          }
        }
      }catch{ /* A closed or unresponsive window must never stop the IME. */ }
      finally{Volatile.Write(ref reading,0);}
    }
  }
}
