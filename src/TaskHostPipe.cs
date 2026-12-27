using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace EeveeIme {
  // One request and one reply per connection. A script must never be
  // resubmitted if the first host accepted it but its reply was lost.
  internal sealed class TaskHostPipe : IDisposable {
    const int Slots=4,MaxBytes=12*1024*1024;
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    readonly CancellationTokenSource stopping=new CancellationTokenSource();
    readonly Func<string,CancellationToken,Task<string>> handle;
    readonly PipeSecurity acl=new PipeSecurity();
    readonly string name;
    readonly Task[] listeners=new Task[Slots];
    int active,closed;
    internal bool Busy=>Volatile.Read(ref active)!=0;

    internal static string InstanceName {
      get{
        using(var identity=WindowsIdentity.GetCurrent())
        using(var process=Process.GetCurrentProcess()){
          string prefix="EEVEE.TerminalHost.v1.";
#if CHECK
          var key=Environment.GetEnvironmentVariable("EEVEE_TEST_INSTANCE")??"default";
          if(key.Length>80||key.IndexOfAny(new[]{'\\','/','\0'})>=0)throw new InvalidOperationException();
          prefix+="Check."+key+".";
#endif
          return prefix+identity.User.Value+"."+process.SessionId;
        }
      }
    }
    internal TaskHostPipe(Func<string,CancellationToken,Task<string>> handle){
      this.handle=handle??throw new ArgumentNullException(nameof(handle));
      name=InstanceName;
      acl.SetAccessRuleProtection(true,false);
      acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
        PipeAccessRights.FullControl,AccessControlType.Deny));
      using(var me=WindowsIdentity.GetCurrent())
        acl.AddAccessRule(new PipeAccessRule(me.User,PipeAccessRights.FullControl,AccessControlType.Allow));
      // Open before returning so no "ready" indication races the first listener.
      var first=new NamedPipeServerStream[Slots];
      try{for(int i=0;i<Slots;i++)first[i]=Create();}
      catch{foreach(var pipe in first)pipe?.Dispose();stopping.Dispose();throw;}
      for(int i=0;i<Slots;i++){
        var pipe=first[i];
        var token=stopping.Token;
        listeners[i]=Task.Run(()=>Listen(pipe,token));
      }
    }
    NamedPipeServerStream Create()=>new NamedPipeServerStream(name,PipeDirection.InOut,Slots,
      PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,65536,acl);
    async Task Listen(NamedPipeServerStream pipe,CancellationToken stop){
      try{
        while(!stop.IsCancellationRequested){
          try{
            if(pipe==null)pipe=Create();
            using(var abort=InterruptOnCancel(pipe,stop))
              await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
            Interlocked.Increment(ref active);
            try{await Serve(pipe,stop).ConfigureAwait(false);}
            finally{Interlocked.Decrement(ref active);}
          }catch(Exception){
            // Fail this connection closed. Never serialize handler exceptions,
            // which can include command text or a local path, to the peer.
            if(stop.IsCancellationRequested)return;
            if(pipe==null)await Task.Delay(100).ConfigureAwait(false);
          }finally{pipe?.Dispose();pipe=null;}
        }
      }finally{pipe?.Dispose();}
    }
    async Task Serve(NamedPipeServerStream pipe,CancellationToken stop){
      using(var pending=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        pending.CancelAfter(120000);
        var token=pending.Token;
        Verify(AppScope.CallerId(pipe));
        using(var abort=InterruptOnCancel(pipe,token)){
          string request=await Receive(pipe,token).ConfigureAwait(false);
          // A closed client or unexpected second request cancels work still
          // queued on the dispatcher. It does not terminate an accepted job.
          _=WatchClient(pipe,pending);
          token.ThrowIfCancellationRequested();
          string reply=await handle(request,token).ConfigureAwait(false);
          await Send(pipe,reply,token).ConfigureAwait(false);
        }
      }
    }
    static async Task WatchClient(NamedPipeServerStream pipe,CancellationTokenSource pending){
      try{await pipe.ReadAsync(new byte[1],0,1,pending.Token).ConfigureAwait(false);}catch{}
      try{pending.Cancel();}catch(ObjectDisposedException){}
    }
    // Desktop .NET can leave an overlapped read pending after the token
    // changes. Interrupt that connection only, never the task it created.
    [DllImport("kernel32.dll")]
    static extern bool CancelIoEx(SafePipeHandle handle,IntPtr overlapped);
    static CancellationTokenRegistration InterruptOnCancel(PipeStream pipe,CancellationToken token){
      var handle=pipe.SafePipeHandle;
      return token.Register(()=>{
        try{CancelIoEx(handle,IntPtr.Zero);}catch(ObjectDisposedException){}
      });
    }
    internal static async Task<string> Call(string request,int connectMs,int timeoutMs,CancellationToken token){
      token.ThrowIfCancellationRequested();
      using(var pipe=new NamedPipeClientStream(".",InstanceName,PipeDirection.InOut,PipeOptions.Asynchronous,
        TokenImpersonationLevel.Identification)){
        // This is the only timeout for which starting a host and connecting
        // again is safe. No payload bytes have been sent yet.
        await pipe.ConnectAsync(connectMs,token).ConfigureAwait(false);
        if(!AppScope.GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint pid))throw new UnauthorizedAccessException();
        Verify(pid);
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
          timeout.CancelAfter(timeoutMs);
          using(var abort=InterruptOnCancel(pipe,timeout.Token))
          try{
            await Send(pipe,request,timeout.Token).ConfigureAwait(false);
            return await Receive(pipe,timeout.Token).ConfigureAwait(false);
          }catch(Exception)when(token.IsCancellationRequested){
            throw new OperationCanceledException(token);
          }catch(Exception)when(timeout.IsCancellationRequested){
            throw new IOException("任务中心响应超时，请查看当前任务。");
          }catch(TimeoutException e){throw new IOException("任务中心通信超时。",e);}
        }
      }
    }
    static async Task Send(Stream pipe,string value,CancellationToken token){
      token.ThrowIfCancellationRequested();
      if(value==null||value.Length>MaxBytes||Utf8.GetByteCount(value)>MaxBytes)throw new InvalidDataException();
      var data=Utf8.GetBytes(value);
      await pipe.WriteAsync(BitConverter.GetBytes(data.Length),0,4,token).ConfigureAwait(false);
      if(data.Length>0)await pipe.WriteAsync(data,0,data.Length,token).ConfigureAwait(false);
    }
    static async Task<byte[]> Read(Stream pipe,int length,CancellationToken token){
      if(length<0||length>MaxBytes)throw new InvalidDataException();
      var bytes=new byte[length];
      for(int i=0;i<length;){
        int got=await pipe.ReadAsync(bytes,i,length-i,token).ConfigureAwait(false);
        if(got==0)throw new EndOfStreamException();
        i+=got;
      }
      return bytes;
    }
    static async Task<string> Receive(Stream pipe,CancellationToken token){
      int length=BitConverter.ToInt32(await Read(pipe,4,token).ConfigureAwait(false),0);
      return Utf8.GetString(await Read(pipe,length,token).ConfigureAwait(false));
    }
    public void Dispose(){
      if(Interlocked.Exchange(ref closed,1)!=0)return;
      stopping.Cancel();
      // Never wait for a WPF callback on its own dispatcher.
      _=Task.WhenAll(listeners).ContinueWith(t=>stopping.Dispose(),TaskScheduler.Default);
    }

    // Upgrades may rename a running image in the protected install folder.
    // Only that exact installer backup pattern is accepted across versions.
    internal static bool TrustedImage(string peer){
      string self=typeof(TaskHostPipe).Assembly.Location;
      if(string.IsNullOrEmpty(peer)||self.Length<3||self[1]!=':'||
          new DriveInfo(self.Substring(0,3)).DriveType!=DriveType.Fixed)return false;
      if(string.Equals(self,peer,StringComparison.OrdinalIgnoreCase))return true;
#if CHECK
      if(Environment.GetEnvironmentVariable("EEVEE_HOST_UPGRADE")!="1")return false;
      string installed=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,AppDomain.CurrentDomain.FriendlyName);
#else
      string installed=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"EEVEE-IME","EEVEE-IME.exe");
#endif
      bool Installed(string path)=>string.Equals(path,installed,StringComparison.OrdinalIgnoreCase)||
        path.Length==installed.Length+37&&path.StartsWith(installed+".",StringComparison.OrdinalIgnoreCase)&&
        path.EndsWith(".old",StringComparison.OrdinalIgnoreCase)&&Guid.TryParseExact(path.Substring(installed.Length+1,32),"N",out _);
      return Installed(self)&&Installed(peer);
    }
    [DllImport("kernel32.dll")]
    static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder file,ref int size);
    [DllImport("advapi32.dll")]
    static extern bool OpenProcessToken(SafeProcessHandle process,uint access,out SafeFileHandle token);
    [DllImport("advapi32.dll")]
    static extern bool GetTokenInformation(IntPtr token,int kind,out int value,int size,out int used);
    [DllImport("advapi32.dll",EntryPoint="GetTokenInformation")]
    static extern bool GetStatistics(IntPtr token,int kind,out Statistics value,int size,out int used);
    [StructLayout(LayoutKind.Sequential)]
    struct Statistics {
      public long TokenId,AuthenticationId,Expiration;
      public int Type,Level,Charged,Available,Groups,Privileges;
      public long ModifiedId;
    }
    static bool SameToken(WindowsIdentity me,WindowsIdentity peer){
      const int Session=12,Elevation=20,TokenStatistics=10;
      bool Same(int kind)=>GetTokenInformation(me.Token,kind,out int a,4,out _)&&
        GetTokenInformation(peer.Token,kind,out int b,4,out _)&&a==b;
      int size=Marshal.SizeOf<Statistics>();
      return me.User.Equals(peer.User)&&Same(Session)&&Same(Elevation)&&
        GetStatistics(me.Token,TokenStatistics,out var left,size,out _)&&
        GetStatistics(peer.Token,TokenStatistics,out var right,size,out _)&&left.AuthenticationId==right.AuthenticationId;
    }
    static void Verify(uint pid){
      if(pid==0)throw new UnauthorizedAccessException();
      using(var process=OpenProcess(0x1000,false,pid)){
        int size=32768;
        var path=new StringBuilder(size);
        if(process.IsInvalid||!QueryFullProcessImageName(process,0,path,ref size)||!TrustedImage(path.ToString())||
           !OpenProcessToken(process,8,out var token))throw new UnauthorizedAccessException();
        using(token)
        using(var peer=new WindowsIdentity(token.DangerousGetHandle()))
        using(var me=WindowsIdentity.GetCurrent())
          if(!SameToken(me,peer))throw new UnauthorizedAccessException();
      }
    }
#if CHECK
    internal static async Task CheckTransport(){
      const string key="EEVEE_TEST_INSTANCE";
      var prior=Environment.GetEnvironmentVariable(key);
      try{
        Environment.SetEnvironmentVariable(key,Guid.NewGuid().ToString("N"));
        void Expect(bool ok,string note){
          if(!ok)throw new InvalidOperationException("Task host pipe: "+note);
          Console.WriteLine("OK Task host pipe: "+note);
        }
        var self=typeof(TaskHostPipe).Assembly.Location;
        Expect(TrustedImage(self)&&!TrustedImage(self+".old")&&!TrustedImage(Path.Combine(Path.GetTempPath(),"other.exe"))&&
          !TrustedImage(@"\\remote\EEVEE-IME.exe"),"accept only the same test executable");
        bool oversized=false;
        try{await Receive(new MemoryStream(BitConverter.GetBytes(MaxBytes+1)),CancellationToken.None);}
        catch(InvalidDataException){oversized=true;}
        Expect(oversized,"reject oversized frame before allocating the payload");
        var requests=0;
        var entered=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<string> Echo(string text,CancellationToken ct){
          Interlocked.Increment(ref requests);
          if(text=="cancel"){
            entered.TrySetResult(true);
            try{await Task.Delay(10000,ct);}
            catch(OperationCanceledException){cancelled.TrySetResult(true);throw;}
          }
          if(text=="lost")throw new InvalidOperationException("handler failed after delivery");
          return text;
        }
        Task<string> CallOnce(string text)=>Call(text,2500,5000,CancellationToken.None);
        using(var pipe=new TaskHostPipe(Echo)){
          string large=new string('x',1024*1024)+"汉字\n\0🌊";
          using(var stop=new CancellationTokenSource()){
            var waiting=Call("cancel",2500,10000,stop.Token);
            await Task.WhenAny(entered.Task,waiting);
            if(!entered.Task.IsCompleted)await waiting;
            Expect(entered.Task.IsCompleted&&pipe.Busy,"track accepted requests until delivery");
            var replies=await Task.WhenAll(CallOnce(large),CallOnce("small"));
            Expect(replies[0]==large&&replies[1]=="small","concurrent UTF-8 frames larger than pipe buffers");
            stop.Cancel();
            bool stopped=false;
            try{await waiting;}catch(OperationCanceledException){stopped=true;}
            await Task.WhenAny(cancelled.Task,Task.Delay(3000));
            Expect(stopped&&cancelled.Task.IsCompleted,"client cancellation reaches the pending handler");
          }
          bool disconnected=false;
          try{await CallOnce("lost");}catch(IOException){disconnected=true;}
          Expect(disconnected&&requests==4,"no resend on lost reply");
          Expect(await CallOnce("next")=="next","listener survives malformed or failed requests");
        }
      }finally{Environment.SetEnvironmentVariable(key,prior);}
    }
#endif
  }
}
