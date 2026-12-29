#if CHECK
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    // Opt-in, local fixtures only. Never execute model output or saved records.
    static async Task CheckTerminalJobs(){
      string directory=Environment.SystemDirectory;
      async Task Verify(string shell,string command,int expected){
        using(var job=TerminalJob.Start(shell,command,directory)){
          for(int i=0;i<200&&job.Running;i++)await Task.Delay(50);
          Assert(!job.Running&&job.ExitCode==expected&&job.OutputComplete&&job.OutputText==""&&job.ErrorText=="",
            "Jobs: "+shell+" preserves quotes and exit code "+expected+" without capturing by default");
        }
      }
      async Task VerifyCapture(string shell,string command,Func<TerminalJob,bool> check,string label){
        using(var job=TerminalJob.Start(shell,command,directory,capture:true)){
          for(int i=0;i<250&&(job.Running||!job.OutputComplete);i++)await Task.Delay(50);
          Assert(!job.Running&&job.OutputComplete&&check(job),"Jobs: "+shell+" "+label);
        }
      }
      await Verify("CMD","if \"中文 a\"==\"中文 a\" exit /b 23",23);
      await VerifyCapture("CMD","echo one&echo two 1>&2&exit /b 14",
        j=>j.ExitCode==14&&j.OutputText.Trim()=="one"&&j.ErrorText.Trim()=="two","separates output and diagnostics");
      const string script="$s='测试 \\ \"quoted\" ' + \"  测试\"\r\n"+
        "if($s -ceq '测试 \\ \"quoted\"   测试'){exit 27}\r\nexit 10";
      const string prefix="$s='",suffix="中\ud83d\ude00'; if($s.Length -eq $n -and [int]$s[-3] -eq 20013 -and "+
        "[int]$s[-2] -eq 55357 -and [int]$s[-1] -eq 56832){exit 43};exit 9";
      const string lead="$n=000000;";
      int padding=TerminalCommand.Limit-lead.Length-prefix.Length-suffix.Length;
      string full=lead.Replace("000000",(padding+3).ToString("D6"))+prefix+new string('测',padding)+suffix;
      Assert(full.Length==200000,"Jobs: maximum UTF-16 fixture includes its complete final statement");
      async Task VerifyPowerShell(string shell){
        await Verify(shell,script,27);
        await Verify(shell,full,43);
        // Escaping the quotes takes this below-limit input over the Windows
        // command-line ceiling. The script must arrive with all quotes intact.
        await Verify(shell,prefix+new string('"',30000)+"';if($s.Length -eq 30000){exit 29};exit 8",29);
        await VerifyCapture(shell,"'你好';throw '图层创建失败'",
          j=>j.ExitCode!=0&&j.OutputText.Trim()=="你好"&&j.ErrorText.Contains("图层创建失败"),
          "keeps Chinese output and terminating errors separate");
        await VerifyCapture(shell,"'first'\r\nthrow 'second'",
          j=>j.ExitCode!=0&&j.OutputText.Trim()=="first"&&j.ErrorText.Contains("second")&&j.ErrorText.Contains("2"),
          "reports the second line of a multiline command");
        await VerifyCapture(shell,prefix+new string('测',50000)+"';Write-Error '非终止错误';'完成\ud83d\ude00';exit 0",
          j=>j.ExitCode==0&&j.OutputText.Trim()=="完成\ud83d\ude00"&&j.ErrorText.Contains("非终止错误"),
          "reports stderr even when a long UTF-8 command exits successfully");
        await VerifyCapture(shell,"[Console]::Write('begin'+('x'*131072)+'end');"+
          "[Console]::Error.Write('start'+('y'*131072)+'finish');exit 19",
          j=>j.ExitCode==19&&j.OutputText.Length<=8192&&j.ErrorText.Length<=8192&&
            j.OutputText.StartsWith("begin")&&j.OutputText.EndsWith("end")&&j.OutputText.Contains("省略")&&
            j.ErrorText.StartsWith("start")&&j.ErrorText.EndsWith("finish")&&j.ErrorText.Contains("省略"),
          "drains both pipes without newlines and bounds the excerpts");
      }
      await VerifyPowerShell("Windows PowerShell");
      try{await VerifyPowerShell("PowerShell 7");}
      catch(InvalidOperationException e)when(e.Message.StartsWith("未找到 PowerShell 7",StringComparison.Ordinal)){
        Console.WriteLine("SKIP Jobs: optional PowerShell 7 not installed");
      }
      await Verify("Windows PowerShell","exit 88 #"+new string('x',31991),88);
      bool Rejected(string shell,string text){
        try{using(TerminalJob.Start(shell,text,directory))return false;}
        catch(InvalidOperationException){return true;}
      }
      Assert(Rejected("Windows PowerShell",full+" ")&&Rejected("Windows PowerShell",full.Substring(1)+"\n")&&
        Rejected("CMD","exit /b 0 & rem "+new string('x',8192)),
        "Jobs: reject over-limit inputs and multiline stdin before starting a process");

      string name=@"Local\EEVEE.Check.Job."+Guid.NewGuid().ToString("N");
      string sleep=prefix+new string('测',40000)+"';$e=[Threading.EventWaitHandle]::OpenExisting('"+name+
        "');$null=$e.Set();Start-Sleep -Seconds 20";
      using(var started=new EventWaitHandle(false,EventResetMode.ManualReset,name))
      using(var longJob=TerminalJob.Start("Windows PowerShell",sleep,directory)){
        Assert(await Task.Run(()=>started.WaitOne(8000))&&longJob.Running,
          "Jobs: long PowerShell task reached its final statement");
        using(var root=Process.GetProcessById(longJob.ProcessId)){
          Assert(root.Handle!=IntPtr.Zero&&!root.HasExited,"Jobs: long task is still running before closure");
          longJob.Dispose();
          Assert(await Task.Run(()=>root.WaitForExit(4000))&&!longJob.Running,
            "Jobs: manual close releases the long PowerShell job");
        }
      }
      using(var captured=TerminalJob.Start("Windows PowerShell","[Console]::Write('ready');Start-Sleep -Seconds 20",directory,capture:true)){
        for(int i=0;i<200&&captured.OutputText!="ready";i++)await Task.Delay(50);
        Assert(captured.Running&&!captured.OutputComplete&&captured.OutputText=="ready",
          "Jobs: captured task reports partial output before exit");
        captured.Dispose();
        for(int i=0;i<80&&!captured.OutputComplete;i++)await Task.Delay(50);
        Assert(!captured.Running&&captured.OutputComplete,"Jobs: stopping the process tree also drains both streams");
      }

      // Return our own child's PID as the parent's exit code so we can wait
      // on that specific process handle without scanning for other shells.
      const string spawn="$p=Start-Process -FilePath \"$PSHOME\\powershell.exe\" -WindowStyle Hidden "+
        "-ArgumentList '-NoProfile -Command \"Start-Sleep -Seconds 20\"' -PassThru; exit $p.Id";
      using(var tree=TerminalJob.Start("Windows PowerShell",spawn,directory))
      using(var sibling=TerminalJob.Start("Windows PowerShell","Start-Sleep -Seconds 20",directory)){
        for(int i=0;i<200&&tree.ExitCode==null;i++)await Task.Delay(50);
        Assert(tree.ExitCode>0&&tree.Running,"Jobs: shell exits and its child keeps the job alive");
        using(var child=Process.GetProcessById(tree.ExitCode.Value)){
          Assert(child.Handle!=IntPtr.Zero&&!child.HasExited&&sibling.Running,"Jobs: child and sibling both running");
          tree.Dispose();
          Assert(await Task.Run(()=>child.WaitForExit(4000))&&!tree.Running&&sibling.Running&&sibling.ExitCode==null,
            "Jobs: closing one job terminates its surviving child and preserves the sibling");
        }
      }
    }
  }
}
#endif
