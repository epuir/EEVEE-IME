using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace EeveeIme {
  // Each confirmed launch owns a new, unnamed job. Windows puts the shell
  // into that job at creation, before it can start a child. No PID lookup,
  // attachment to the user's console or system-wide keyboard handling.
  internal sealed class TerminalJob : IDisposable {
    readonly SafeFileHandle job,process;
    readonly object gate=new object();
    internal int ProcessId{get;}
    TerminalJob(SafeFileHandle job,ProcessInfo info){
      this.job=job;
      process=new SafeFileHandle(info.Process,true);
      ProcessId=info.Id;
    }
    internal bool Running {
      get{
        lock(gate){
          if(job.IsClosed)return false;
          // On a transient query failure keep ownership. The original shell
          // can exit long before its animation window or other children.
          if(!QueryInformationJobObject(job,BasicAccounting,out var info,Marshal.SizeOf<Accounting>(),IntPtr.Zero))return true;
          return info.ActiveProcesses!=0;
        }
      }
    }
    internal int? ExitCode {
      get{
        lock(gate){
          if(process.IsClosed||WaitForSingleObject(process,0)!=0||!GetExitCodeProcess(process,out int code))return null;
          return code;
        }
      }
    }
    public void Dispose(){
      lock(gate){
        job.Dispose(); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE covers only this launch.
        process.Dispose();
      }
    }

    static string Executable(string shell){
      var system=Environment.SystemDirectory;
      switch(shell){
        case "CMD":return Path.Combine(system,"cmd.exe");
        case "Windows PowerShell":return Path.Combine(system,@"WindowsPowerShell\v1.0\powershell.exe");
        case "PowerShell 7":
          string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
          var standard=Path.Combine(programs,@"PowerShell\7\pwsh.exe");
          if(File.Exists(standard))return standard;
          // Support packaged PowerShell distributions under Program Files.
          // Never resolve a host from the command's working directory.
          foreach(string entry in (Environment.GetEnvironmentVariable("PATH")??"").Split(';')){
            string dir=entry.Trim().Trim('"');
            if(!dir.StartsWith(programs+"\\",StringComparison.OrdinalIgnoreCase))continue;
            try{
              var path=Path.GetFullPath(Path.Combine(dir,"pwsh.exe"));
              if(path.StartsWith(programs+"\\",StringComparison.OrdinalIgnoreCase)&&File.Exists(path))return path;
            }catch(ArgumentException){}catch(NotSupportedException){}catch(IOException){}
          }
          throw new InvalidOperationException("未找到 PowerShell 7，请检查安装位置");
        default:throw new InvalidOperationException("请先确认运行命令的终端类型");
      }
    }
    // One Windows argv argument preserves spaces, line breaks, embedded
    // quotes and the run of backslashes immediately before each quote.
    static string Quote(string value){
      var text=new StringBuilder("\"");
      int slashes=0;
      foreach(char ch in value){
        if(ch=='\\'){slashes++;continue;}
        text.Append('\\',ch=='"'?slashes*2+1:slashes).Append(ch);
        slashes=0;
      }
      return text.Append('\\',slashes*2).Append('"').ToString();
    }
    internal static TerminalJob Start(string shell,string command,string directory){
      if(string.IsNullOrWhiteSpace(command)||command.IndexOf('\0')>=0||command.Length>TerminalCommand.Limit)
        throw new InvalidOperationException("任务命令为空、过长或含有无效字符");
      if(shell=="CMD"&&(command.Length>TerminalCommand.CmdLine||command.IndexOfAny(new[]{'\r','\n'})>=0))
        throw new InvalidOperationException("CMD 任务需要 8191 字符以内的单行命令");
      string args=shell=="CMD"?" /D /S /C \""+command+"\"":" -NoProfile -Command "+Quote(command);
      return StartHost(shell,args,directory,shell=="CMD"?null:command);
    }
    // The caller has checked the managed destination and reviewed contents.
    // Keep -File semantics and the machine's PowerShell execution policy.
    internal static TerminalJob StartSaved(string fullPath,string directory){
      if(string.IsNullOrEmpty(fullPath)||fullPath.Length<4||fullPath[1]!=':'||fullPath[2]!='\\'||
         fullPath.IndexOf(':',2)>=0||!File.Exists(fullPath)||
         !string.Equals(Path.GetFullPath(fullPath),fullPath,StringComparison.OrdinalIgnoreCase)||
         !string.Equals(Path.GetFileName(Path.GetDirectoryName(fullPath)),"TerminalScripts",StringComparison.OrdinalIgnoreCase)||
         !Path.GetFileName(fullPath).StartsWith("EEVEE-",StringComparison.OrdinalIgnoreCase)||
         !fullPath.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase)||
         ((File.GetAttributes(fullPath)|File.GetAttributes(Path.GetDirectoryName(fullPath)))&FileAttributes.ReparsePoint)!=0)
        throw new InvalidOperationException("已保存的脚本路径不可用，请重新生成");
      return StartHost("Windows PowerShell"," -NoProfile -File "+Quote(fullPath),directory);
    }
    static TerminalJob StartHost(string shell,string args,string directory,string powerShellBody=null){
      if(string.IsNullOrWhiteSpace(directory)||!Directory.Exists(directory))
        throw new InvalidOperationException("任务工作目录不可用，请检查原文件夹");
      string exe=Executable(shell);
      var line=new StringBuilder(Quote(exe)+args);
      bool pipe=line.Length>=32767;
      if(pipe&&!TerminalCommand.SingleLine(powerShellBody))
        throw new InvalidOperationException("超长任务需要完整的单行 PowerShell 命令，多行脚本请明确要求保存为 .ps1");
      var owner=CreateJobObjectW(IntPtr.Zero,null);
      try{
        if(owner.IsInvalid)throw new Win32Exception();
        var limits=new Limits{LimitFlags=KillOnClose};
        if(!SetInformationJobObject(owner,ExtendedLimit,ref limits,Marshal.SizeOf<Limits>()))throw new Win32Exception();
        var info=pipe?LaunchPiped(owner,shell,exe,powerShellBody,directory):Launch(owner,shell,exe,line,directory);
        CloseHandle(info.Thread);
        var result=new TerminalJob(owner,info);
        owner=null;
        return result;
      }catch(Win32Exception e){
        throw new InvalidOperationException("无法启动独立终端任务（Windows "+e.NativeErrorCode+"）",e);
      }finally{owner?.Dispose();}
    }
    static ProcessInfo LaunchPiped(SafeFileHandle owner,string shell,string exe,string command,string directory){
      // -Command - reads the console's code page at startup. Set it only on
      // the new console. CMD sees a fixed launcher and never the script text.
      string cmd=Executable("CMD"),cp=Path.Combine(Environment.SystemDirectory,"chcp.com");
      if(exe.IndexOf('%')>=0||cp.IndexOf('%')>=0)
        throw new InvalidOperationException("终端路径包含 CMD 环境变量标记，未启动");
      var line=new StringBuilder(Quote(cmd)+" /D /V:OFF /Q /S /C \""+Quote(cp)+" 65001 >NUL && "+
        Quote(exe)+" -NoLogo -NoProfile -NonInteractive -Command - >CONOUT$ 2>&1\"");
      if(line.Length>TerminalCommand.CmdLine)throw new InvalidOperationException("终端安装路径过长，未启动");
      byte[] bytes;
      try{bytes=new UTF8Encoding(false,true).GetBytes(command+"\r\n");}
      catch(EncoderFallbackException){throw new InvalidOperationException("命令包含不完整的 Unicode 字符，未启动");}
      using(var pipe=new AnonymousPipeServerStream(PipeDirection.Out,HandleInheritability.None,bytes.Length))
      using(var output=CreateFileW("NUL",GenericWrite,ShareReadWrite,IntPtr.Zero,OpenExisting,0,IntPtr.Zero)){
        try{
          // Nonblocking single write. A smaller-than-requested kernel buffer
          // must fail before a reader exists, never run a truncated prefix.
          uint mode=PipeNowait;
          if(output.IsInvalid||!SetNamedPipeHandleState(pipe.SafePipeHandle,ref mode,IntPtr.Zero,IntPtr.Zero)||
             !WriteFile(pipe.SafePipeHandle,bytes,bytes.Length,out int written,IntPtr.Zero))throw new Win32Exception();
          if(written!=bytes.Length)throw new InvalidOperationException("无法完整传递 PowerShell 命令，未启动");
          return Launch(owner,shell,cmd,line,directory,pipe.ClientSafePipeHandle,output);
        }finally{
          pipe.DisposeLocalCopyOfClientHandle();
          Array.Clear(bytes,0,bytes.Length);
        }
      }
    }
    static ProcessInfo Launch(SafeFileHandle owner,string shell,string exe,StringBuilder line,string directory,
                              SafeHandle input=null,SafeHandle output=null){
      bool inherit=input!=null;
      int count=inherit?2:1;
      var size=IntPtr.Zero;
      InitializeProcThreadAttributeList(IntPtr.Zero,count,0,ref size);
      if(size==IntPtr.Zero)throw new Win32Exception();
      IntPtr list=Marshal.AllocHGlobal(size),slot=IntPtr.Zero,handles=IntPtr.Zero;
      bool ready=false;
      try{
        if(!InitializeProcThreadAttributeList(list,count,0,ref size))throw new Win32Exception();
        ready=true;
        slot=Marshal.AllocHGlobal(IntPtr.Size);
        Marshal.WriteIntPtr(slot,owner.DangerousGetHandle());
        if(!UpdateProcThreadAttribute(list,0,new IntPtr(JobList),slot,new IntPtr(IntPtr.Size),IntPtr.Zero,IntPtr.Zero))
          throw new Win32Exception();
        var startup=new Startup{Size=Marshal.SizeOf<Startup>(),Flags=UseShowWindow,Show=ShowNoActivate,
          Title="EEVEE · "+shell,Attributes=list};
        if(inherit){
          // Explicit allow-list. The parent writer, job and unrelated IME
          // handles must never be inherited by the command processor.
          startup.Flags|=UseStdHandles;
          startup.Input=input.DangerousGetHandle();
          startup.Output=startup.Error=output.DangerousGetHandle();
          handles=Marshal.AllocHGlobal(IntPtr.Size*2);
          Marshal.WriteIntPtr(handles,startup.Input);
          Marshal.WriteIntPtr(handles,IntPtr.Size,startup.Output);
          if(!SetHandleInformation(input,HandleInherit,HandleInherit)||!SetHandleInformation(output,HandleInherit,HandleInherit)||
             !UpdateProcThreadAttribute(list,0,new IntPtr(HandleList),handles,new IntPtr(IntPtr.Size*2),IntPtr.Zero,IntPtr.Zero))
            throw new Win32Exception();
        }
        uint flags=ExtendedStartup|NewConsole;
#if CHECK
        if(!inherit)flags=ExtendedStartup|NoWindow;
        startup.Show=0;
#endif
        if(!CreateProcessW(exe,line,IntPtr.Zero,IntPtr.Zero,inherit,flags,IntPtr.Zero,directory,ref startup,out var info))
          throw new Win32Exception();
        return info;
      }finally{
        if(ready)DeleteProcThreadAttributeList(list);
        Marshal.FreeHGlobal(handles);
        Marshal.FreeHGlobal(slot);
        Marshal.FreeHGlobal(list);
        GC.KeepAlive(owner);
      }
    }

    const int BasicAccounting=1,ExtendedLimit=9,JobList=0x2000D,KillOnClose=0x2000;
    const int UseShowWindow=1,ShowNoActivate=4,UseStdHandles=0x100,HandleList=0x20002;
    const uint PipeNowait=1,HandleInherit=1,GenericWrite=0x40000000,ShareReadWrite=3,OpenExisting=3;
    const uint NewConsole=0x10,ExtendedStartup=0x80000,NoWindow=0x08000000;
    [StructLayout(LayoutKind.Sequential)]struct Accounting {
      internal long User,Kernel,IntervalUser,IntervalKernel;
      internal uint Faults,TotalProcesses,ActiveProcesses,TerminatedProcesses;
    }
    [StructLayout(LayoutKind.Sequential)]struct Limits {
      internal long ProcessTime,JobTime;
      internal uint LimitFlags;
      internal UIntPtr MinWorkingSet,MaxWorkingSet;
      internal uint ActiveLimit;
      internal UIntPtr Affinity;
      internal uint Priority,Scheduling;
      internal ulong Reads,Writes,Other,ReadBytes,WriteBytes,OtherBytes;
      internal UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct Startup {
      internal int Size;
      internal IntPtr Reserved,Desktop;
      internal string Title;
      internal int X,Y,Width,Height,CharsX,CharsY,Fill,Flags;
      internal short Show,ReservedSize;
      internal IntPtr ReservedBytes,Input,Output,Error,Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]struct ProcessInfo {
      internal IntPtr Process,Thread;
      internal int Id,ThreadId;
    }
    const string Kernel="kernel32.dll";
    [DllImport(Kernel,ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool SetNamedPipeHandleState(SafeHandle pipe,ref uint mode,IntPtr maxCount,IntPtr timeout);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool WriteFile(SafeHandle handle,byte[] bytes,int length,out int written,IntPtr overlapped);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool SetHandleInformation(SafeHandle handle,uint mask,uint flags);
    [DllImport(Kernel,ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateJobObjectW(IntPtr security,string name);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool SetInformationJobObject(SafeFileHandle handle,int type,ref Limits value,int size);
    [DllImport(Kernel)]
    static extern bool QueryInformationJobObject(SafeFileHandle handle,int type,out Accounting info,int size,IntPtr returned);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list,int count,int flags,ref IntPtr size);
    [DllImport(Kernel,SetLastError=true)]
    static extern bool UpdateProcThreadAttribute(IntPtr list,int flags,IntPtr key,IntPtr data,IntPtr size,IntPtr previous,IntPtr returned);
    [DllImport(Kernel)]
    static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport(Kernel,ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string exe,StringBuilder line,IntPtr processAttributes,IntPtr threadAttributes,
      bool inherit,uint flags,IntPtr environment,string directory,ref Startup startup,out ProcessInfo info);
    [DllImport(Kernel)]static extern bool CloseHandle(IntPtr handle);
    [DllImport(Kernel)]static extern uint WaitForSingleObject(SafeFileHandle process,uint timeout);
    [DllImport(Kernel)]static extern bool GetExitCodeProcess(SafeFileHandle process,out int code);
  }
}
