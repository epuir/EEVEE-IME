#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    const string ControlHeader="<#EeveePanel:range|灵敏度|0|255|1|100;toggle|彩虹|1;color|描边色|#00CCFF;choice|模式|0|柔和|清晰#>";
    const string ReadControls="$m=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($env:EEVEE_PANEL,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read);"+
      "$v=$m.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read);";
    static async Task CheckPanelJob(){
      // These fixtures are fixed local readers. They never evaluate any
      // command returned by the model or taken from the user's history.
      string existing=Environment.GetEnvironmentVariable("EEVEE_PANEL");
      async Task CheckProcess(string host,bool piped){
        string signal=@"Local\EEVEE.Test.Panel."+Guid.NewGuid().ToString("N");
        string script=ControlHeader+"$ErrorActionPreference='Stop';"+
          (piped?"$pad='"+new string('测',38000)+"';":"")+ReadControls+
          "if($v.ReadDouble(0) -ne 100 -or $v.ReadDouble(8) -ne 1 -or $v.ReadDouble(16) -ne 0x00ccff -or $v.ReadDouble(24) -ne 0){exit 9};"+
          "$e=[Threading.EventWaitHandle]::OpenExisting('"+signal+"');$null=$e.Set();"+
          "for($i=0;$i -lt 500;$i++){if($v.ReadDouble(0) -eq 41 -and $v.ReadDouble(8) -eq 0 -and $v.ReadDouble(16) -eq 0xf123ab -and $v.ReadDouble(24) -eq 1){exit 37};Start-Sleep -Milliseconds 20};exit 11";
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,signal))
        using(var active=TerminalJob.Start(host,script,Environment.SystemDirectory)){
          bool reached=await Task.Run(()=>ready.WaitOne(9500));
          Assert(reached&&active.Panel!=null&&active.Running&&Environment.GetEnvironmentVariable("EEVEE_PANEL")==existing,
            "Panel jobs: "+host+" receives only its own defaults and private map, long="+piped+" exit="+active.ExitCode);
          active.Panel.Set(0,41);active.Panel.Set(1,0);active.Panel.Set(2,0xf123ab);active.Panel.Set(3,1);
          for(int i=0;i<150&&active.Running;i++)await Task.Delay(40);
          Assert(!active.Running&&active.ExitCode==37,"Panel jobs: "+host+" responds to all four live controls, long="+piped+" exit="+active.ExitCode);
        }
      }
      await CheckProcess("Windows PowerShell",false);
      await CheckProcess("Windows PowerShell",true);
      try{await CheckProcess("PowerShell 7",false);}
      catch(InvalidOperationException e)when(e.Message.StartsWith("未找到 PowerShell 7",StringComparison.Ordinal)){
        Console.WriteLine("SKIP Panel jobs: optional PowerShell 7 not installed");
      }
    }
    static async Task CheckPanelRouting(){
      const string window="Add-Type -AssemblyName System.Windows.Forms,System.Drawing;$f=New-Object Windows.Forms.Form;"+
        "$f.FormBorderStyle='None';$f.TopMost=$true;$f.BackColor=[Drawing.Color]::Magenta;$f.TransparencyKey=$f.BackColor;"+
        "$l=New-Object Windows.Forms.Label;$l.Text='描边';$l.ForeColor=[Drawing.Color]::Cyan;$l.BackColor=$f.BackColor;$f.Controls.Add($l);";
      const string show="[void]$f.ShowDialog()";
      string command=ControlHeader+ReadControls+"$x=$v.ReadDouble(0);$y=$v.ReadDouble(8);$c=$v.ReadDouble(16);$z=$v.ReadDouble(24);"+
        window+"$l.Left=[int]$x;"+show;
      const string form=window+"$s=New-Object Windows.Forms.TrackBar;$f.Controls.Add($s);"+show;
      Assert(ScriptPanelPolicy.NeedsConversion("实时桌面描边效果",form)&&
        !ScriptPanelPolicy.NeedsConversion("描边效果，单独弹出设置窗",form)&&
        !ScriptPanelPolicy.NeedsConversion("设计一个数据库表单",form)&&
        !ScriptPanelPolicy.NeedsConversion("描边特效",command),
        "Panel jobs: legacy visual controls detected, explicit separate window and ordinary applications excluded");
      Assert(TerminalValidation.Check("Windows PowerShell",command,CancellationToken.None,out var scope)==null&&scope!=null&&
        TerminalValidation.Check("Windows PowerShell",ControlHeader+"Write-Output 1",CancellationToken.None,out _)!=null&&
        TerminalValidation.Check("Windows PowerShell","<#EeveePanel:range|滑块|1|5|0|2#>"+ReadControls,CancellationToken.None,out _)!=null,
        "Panel jobs: validate PowerShell and reject malformed or disconnected controls");
      var service=panel.TestPictureService();
      var prior=service.TestCodex;
      int calls=0;
      bool receivedRules=false;
      try{
        service.TestCodex=(role,text,img,ct,progress)=>{
          ++calls;
          if(role==ScriptPanelPolicy.Convert)return Task.FromResult(command);
          receivedRules=role.Contains(ScriptPanelPolicy.Rules);
          return Task.FromResult(TerminalReply(role,form));
        };
        var launch=new TerminalSubmission();
        var reply=await panel.TerminalTurn("powershell.exe","实时桌面描边效果","",launch,new Discussion(),CancellationToken.None);
        Assert(calls==2&&receivedRules&&reply.Contains(command)&&launch.Launchers?.Length==1&&reply.Contains("任务中心可调")&&
          !panel.TestHub.HasTasks,"Panel jobs: legacy settings converted once, full visual preview remains unexecuted: "+reply.Substring(0,Math.Min(reply.Length,110)));
        var record=panel.TestHub.Recent().First();
        Assert(record.Command==command&&panel.TestHub.ToggleStar(record)==null&&panel.TestHub.Favorites().Any(r=>r.Command==command),
          "Panel jobs: recent and favorite preserve the panel and original command");
        launch=new TerminalSubmission();
        reply=await panel.TerminalTurn("powershell.exe","描边特效，使用独立设置窗","",launch,new Discussion(),CancellationToken.None);
        Assert(calls==3&&reply.Contains(form)&&launch.Launchers?.Length==1,"Panel jobs: explicit pop-out stays unmodified");
        var desktop=await panel.GenerateDesktop("只给一个实时桌面描边效果",CancellationToken.None);
        Assert(calls==5&&receivedRules&&desktop.Items.Length==1&&desktop.Items[0].Ready&&desktop.Items[0].Text==command&&
          !panel.TestHub.HasTasks,"Panel jobs: desktop uses the same single conversion and no launch");
        foreach(string host in new[]{"cmd.exe","WindowsTerminal.exe","pwsh.exe"}){
          var delivery=new TerminalSubmission();
          var wire=await panel.ScriptProbe(host,"给我一个有参数的视觉效果",
            (host=="cmd.exe"?TerminalCommand.ScriptTag:"")+command,delivery);
          Assert(wire.Contains(command)&&delivery.Launchers?.Length==1&&!panel.TestHub.HasTasks,
            "Panel jobs: "+host+" keeps original panel in preview without launching");
        }
      }finally{service.TestCodex=prior;}
    }
  }
}
#endif
