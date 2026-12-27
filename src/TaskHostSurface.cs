using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Forms=System.Windows.Forms;

namespace EeveeIme {
  // A fallback tray click may arrive while the input process is restarting.
  // Only request navigation. The task host never creates a management window.
  internal static class TerminalLink {
    internal const string Argument="--terminal-center";
    internal static string SignalName=>@"Local\"+TaskHostPipe.InstanceName+".ShowCenter";
    internal static string Request(){
      const string unavailable="无法打开控制中心，请重新打开 EEVEE";
      try{
        if(EventWaitHandle.TryOpenExisting(SignalName,out var signal)){
          using(signal)return signal.Set()?null:unavailable;
        }
#if CHECK
        return unavailable;
#else
        var exe=Assembly.GetExecutingAssembly().Location;
        using(var start=Process.Start(new ProcessStartInfo(exe,Argument){
          WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,CreateNoWindow=true
        }))return start==null?unavailable:null;
#endif
      }catch(Exception e)when(e is UnauthorizedAccessException||e is IOException||
          e is System.ComponentModel.Win32Exception||e is InvalidOperationException){return unavailable;}
    }
  }

  internal sealed class TaskHostSurface : IDisposable {
    readonly EffectHub hub;
    readonly Forms.NotifyIcon tray;
    readonly System.Drawing.Icon icon;
    bool online=true,disposed;
    DateTime noticeUntil;

    internal TaskHostSurface(EffectHub hub){
      this.hub=hub;
#if !CHECK
      try{icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);}
      catch(ArgumentException){}catch(IOException){}
      tray=new Forms.NotifyIcon{Icon=icon??System.Drawing.SystemIcons.Application,Text="EEVEE · 终端任务中心"};
      tray.MouseClick+=(s,e)=>Open();
      tray.BalloonTipClicked+=(s,e)=>Open();
#else
      icon=null;tray=null;
#endif
      hub.Changed+=Refresh;
      hub.Error+=Notify;
    }
    void Open(){
      if(!disposed)Notify(TerminalLink.Request());
    }
    internal void Update(bool imeOnline){
      online=imeOnline;
      Refresh();
    }
    void Refresh(){
      if(disposed||tray==null)return;
      tray.Visible=(!online&&hub.HasTasks)||DateTime.UtcNow<noticeUntil;
    }
    void Notify(string message){
      if(disposed||tray==null||string.IsNullOrWhiteSpace(message))return;
      noticeUntil=DateTime.UtcNow.AddSeconds(6);
      Refresh();
      tray.ShowBalloonTip(3500,"EEVEE · 终端任务中心",message,Forms.ToolTipIcon.Warning);
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      hub.Changed-=Refresh;
      hub.Error-=Notify;
      tray?.Dispose();
      icon?.Dispose();
    }
  }
}
