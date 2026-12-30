#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ProbeTeam(TerminalSubmission delivery,CancellationToken ct,bool lan){
      // One synthetic, text-only request. No image, history, task bindings,
      // clipboard, user account data, shell execution or native insertion.
      if(!profile.Codex()||taskBook.Snapshot().Enabled||CommandLimit!=200000)throw new InvalidOperationException();
      const string example="在 Windows PowerShell 5.1 做一个微型机械宇宙的精简可运行原型，C# 5 WinForms 普通窗口。"+
        "有相互配合的三个子系统，窗口和时钟调度，城市能源和昼夜模拟，交通流和绘制。汽车随能源变化，颜色随昼夜变化。"+
        "只要能看出状态联动的最小演示，控制在 4000 字符内，不联网、不读写文件、不操作桌面，给我一条脚本预览。";
      return WriteFromPrompt("i\t"+(lan?"搭建局域网聊天室":example)+"\t\ts",ct,appName:"powershell.exe",owner:"527",field:FieldKind.Text,
        fieldKey:"team-test",chat:new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true},
        nativeText:true,terminalClient:true,submission:delivery);
    }
  }
  internal static partial class Checks {
    const string TeamSample=TerminalTeamPlan.Tag+"\n{\"kind\":\"ps\",\"goal\":\"显示两次结果\",\"contract\":\"使用表的 CountValue 字段\","+
      "\"parts\":[{\"id\":\"Render\",\"job\":\"入口\",\"api\":\"调用 CountItems\"},{\"id\":\"CountItems\",\"job\":\"统计\",\"api\":\"设置 CountValue\"}]}";
    const string TeamEntry="function Render { param([hashtable]$State) CountItems $State; Write-Output $State.CountValue }";
    const string TeamPart="function CountItems { param([hashtable]$State) $State.CountValue=2; $State.Note='Authorization: Bearer example' }";
    static async Task CheckTeamRounds(){
      CheckRequestPrivacy();
      await CheckPinnedTeamRoles();
      await CheckTeamRecovery();
      var plan=new TerminalTeamPlan(TeamSample);
      foreach(string raw in new[]{TeamSample.Replace("CountItems","render"),TeamSample.Replace("ps\"","cmd\""),
        TeamSample.Replace("CountItems","bad-id"),TeamSample.Replace("CountItems","apiKey=abc"),TeamSample+"; echo error"}){
        bool rejected=false;
        try{new TerminalTeamPlan(raw);}catch(InvalidOperationException){rejected=true;}
        Assert(rejected,"Team: reject invalid or ambiguous manifest");
      }
      foreach(string invalid in new[]{TeamEntry+";echo bad",TeamEntry.Replace("CountItems","Other"),
        TeamEntry.Replace("CountItems $State","CountItems @{}"),TeamEntry.Replace("hashtable","string")}){
        Assert(TeamPowerShell.Assemble(plan.Ids,new[]{invalid,TeamPart},200000,CancellationToken.None,out _,out int culprit)==null&&culprit==0,
          "Team: reject disconnected, extra or incompatible PS module");
      }
      int calls=0,rewrote=0;
      var barrier=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      async Task<string> Interop(int i,string role,string body,CancellationToken ct,Action<int> meter){
        Interlocked.Increment(ref calls);
        if(role.Contains("发一条")){
          if(i==0)await barrier.Task;else barrier.SetResult(true);
          return "offer-"+i+" name@example.test";
        }
        if(!body.Contains("offer-"+(1-i)))throw new Exception("Missing peer messages");
        if(role.Contains("审查员"))return "OK";
        if(body.Contains("本轮修复要求")){
          if(i!=0||!body.Contains(TeamPart))throw new Exception("Repair scope");
          rewrote++;
          return TeamEntry;
        }
        meter(21);
        return i==0?TeamEntry.Replace("CountItems $State","CountItems @{}"):TeamPart;
      }
      var messages=new List<string>();
      var team=new TerminalTeam(32000,()=>true,messages.Add,Interop);
      var result=(await team.Run(TeamSample.Replace("入口","入口常量 3.141592653589793"),"生成统计脚本",CancellationToken.None)).Command;
      Assert(calls==6&&rewrote==1&&messages.Any(s=>s.Contains("并行编写 2/2"))&&
        result.Contains(TeamEntry)&&result.Contains(TeamPart)&&
        TerminalValidation.Check("Windows PowerShell",result,CancellationToken.None,out var scope)==null&&scope!=null,
        "Team: peers start concurrently, exchange messages and repair only the mismatched caller");
      var other=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      bool stopped=false;
      async Task<string> Fail(int i,string role,string input,CancellationToken ct,Action<int> meter){
        if(i==0){await other.Task;throw new InvalidOperationException("test");}
        other.SetResult(true);
        try{await Task.Delay(-1,ct);}finally{stopped=ct.IsCancellationRequested;}
        return "never";
      }
      try{await new TerminalTeam(32000,()=>true,s=>{},Fail).Run(TeamSample,"生成统计脚本",CancellationToken.None);}
      catch(InvalidOperationException ex)when(ex.Message=="test"){}
      Assert(stopped,"Team: one failed worker cancels its siblings");
      using(var cts=new CancellationTokenSource()){
        int count=0;
        async Task<string> Cancel(int i,string role,string input,CancellationToken ct,Action<int> meter){
          if(++count==2)cts.Cancel();
          await Task.Delay(-1,ct);return "never";
        }
        bool canceled=false;
        try{await new TerminalTeam(32000,()=>true,s=>{},Cancel).Run(TeamSample,"生成统计脚本",cts.Token);}
        catch(OperationCanceledException){canceled=true;}
        Assert(canceled&&count==2,"Team: stop prevents any preview");
      }
    }

    static async Task CheckPinnedTeamRoles(){
      var writer=ModelProfile.Preset(0);
      writer.Secret="test-only";writer.ShareContext=true;writer.TeamRoute="revoked";
      var mock=new SimulatedAPI{forced="unexpected"};
      using(var service=new ModelService(mock)){
        foreach(var mode in new[]{"restricted","sensitive","revoked"}){
          bool rejected=false;
          try{
            await TerminalTeam.Generate(writer,TeamSample,mode=="sensitive"?"password=testValue":"生成统计脚本",
              32000,1,()=>true,_=>{},CancellationToken.None,service,mode!="restricted");
          }catch(InvalidOperationException e){
            rejected=e.Message.Contains(mode=="revoked"?"授权":"未交给协作模型");
          }
          Assert(rejected&&mock.calls==0,"Team: explicit role "+mode+" cannot silently switch to the main model");
        }
      }
    }

    static async Task CheckTeamRecovery(){
      const string request="搭建局域网聊天室",sentinel="mockPrivateValue";
      const string rejected="[[EEVEE_INVALID]]"+sentinel;
      foreach(string mode in new[]{"plan","sync","source","empty","large","review","solo","badSolo","stale","stopped"}){
        var messages=new List<string>();
        var generated=new int[2];
        int solo=0,planned=0,sync=0,review=0;
        bool current=true;
        using(var cancel=new CancellationTokenSource()){
          Task<string> Answer(int slot,string role,string input,CancellationToken ct,Action<int> meter){
            if((role+input).Contains(sentinel))throw new Exception("Rejected text reached another turn");
            if(role.Contains("独立开发者")){
              solo++;
              if(input.Contains("peer-note")||input.Contains(TeamEntry)||!input.Contains("显示两次结果"))
                throw new Exception("Solo should receive only the plan");
              return Task.FromResult(mode=="badSolo"?rejected:"Write-Output 2");
            }
            if(role.Contains("重新规划")){
              planned++;
              if(!input.Contains(request))throw new Exception("Missing plain request");
              return Task.FromResult(TeamSample);
            }
            if(role.Contains("发一条")){
              if(slot==0&&++sync==1&&mode=="sync")return Task.FromResult(rejected);
              return Task.FromResult("peer-note"+slot);
            }
            if(role.Contains("审查员"))return Task.FromResult(++review==1&&mode=="review"?"invalid":"OK");
            int pass=++generated[slot];
            if(slot==0)return Task.FromResult(TeamEntry);
            if(mode=="solo"||mode=="badSolo"||mode=="source"&&pass==1)return Task.FromResult(rejected);
            if(mode=="stale"){current=false;return Task.FromResult(rejected);}
            if(mode=="stopped"){cancel.Cancel();return Task.FromResult("");}
            if(mode=="empty"&&pass==1)return Task.FromResult(" ");
            if(mode=="large"&&pass==1)return Task.FromResult(new string('a',200001));
            return Task.FromResult(TeamPart);
          }
          var team=new TerminalTeam(32000,()=>current,messages.Add,Answer);
          string proposal=mode=="plan"?TeamSample.Replace("入口",rejected):TeamSample;
          string failure=null;
          (string Command,int Parts) result=default;
          try{result=await team.Run(proposal,request,cancel.Token);}
          catch(InvalidOperationException ex){failure=ex.Message;}
          catch(OperationCanceledException)when(cancel.IsCancellationRequested){failure="cancel";}
          Assert(messages.All(s=>PanelApp.TeamFrame(s)!=null&&!s.Contains(sentinel))&&failure?.Contains(sentinel)!=true,
            "Team: short, private diagnostics for "+mode);
          if(mode=="stale"||mode=="stopped"){
            Assert(solo==0&&generated[1]==1&&failure==(mode=="stale"?CodexText.Changed:"cancel"),
              "Team: never retry or fall back after "+mode);
          }else if(mode=="solo"||mode=="badSolo"){
            Assert(generated[0]==1&&generated[1]==2&&solo==1&&messages.Any(x=>x.Contains("模块2")&&x.Contains("无效标记"))&&
              (mode=="solo"?result.Parts==1&&result.Command=="Write-Output 2":failure!=null&&failure.Contains("单人生成")&&result.Command==null),
              "Team: one isolated, format-checked fallback for "+mode);
          }else{
            Assert(failure==null&&result.Parts==2&&result.Command.Contains(TeamPart)&&solo==0&&generated[0]==1&&
              generated[1]==(mode=="source"||mode=="empty"||mode=="large"?2:1)&&
              planned==(mode=="plan"?1:0)&&sync==(mode=="sync"?2:1)&&review==(mode=="review"?2:1),
              "Team: only the rejected contribution is repeated for "+mode);
          }
        }
      }
      int plans=0,singles=0;
      Task<string> PlanRecovery(int slot,string role,string input,CancellationToken ct,Action<int> meter){
        if(input.Contains(sentinel)||!input.Contains(request))throw new Exception("Unverified request forwarded");
        if(role.Contains("重新规划")){plans++;return Task.FromResult("invalid plan");}
        if(role.Contains("独立开发者")){singles++;return Task.FromResult("Write-Output 2");}
        throw new Exception("Unverified plan dispatched");
      }
      var invalid=TeamSample.Replace("入口",rejected);
      var recovered=await new TerminalTeam(32000,()=>true,s=>{},PlanRecovery).Run(invalid,request,CancellationToken.None);
      Assert(recovered.Parts==1&&plans==1&&singles==1,"Team: two bad plans use the safe standalone request once");
      bool blocked=false;
      try{await new TerminalTeam(32000,()=>true,s=>{},PlanRecovery).Run(invalid,request+" token="+sentinel,CancellationToken.None);}
      catch(InvalidOperationException e){blocked=e.Message.Contains("协作计划不完整")&&!e.Message.Contains(sentinel);}
      Assert(blocked&&plans==1&&singles==1,"Team: a private request is never replayed to recover a plan");
    }

    static async Task CheckTeamDelivery(){
      var hub=panel.TestHub;
      int calls=0;
      panel.TestTeamAsk=(slot,role,input,token,progress)=>{
        Interlocked.Increment(ref calls);
        if(role.Contains("发一条"))return Task.FromResult("来自 "+slot);
        if(role.Contains("审查员"))return Task.FromResult(input.Contains("CountValue=1")?"[{\"id\":\"CountItems\",\"fix\":\"应该是二，示例 password=example\"}]":"OK");
        return Task.FromResult(slot==0?TeamEntry:input.Contains("本轮修复要求")?TeamPart:TeamPart.Replace("=2","=1"));
      };
      var delivery=new TerminalSubmission{TeamProgress=s=>{}};
      var answer=await panel.ScriptProbe("cmd.exe","生成统计脚本",TeamSample,delivery);
      Assert(calls>=6&&delivery.Launchers?.Length==1&&hub.Recent().Length==1&&hub.Recent()[0].Origin=="Windows PowerShell"&&
        answer.Contains(TeamPart)&&!answer.Contains("=1")&&!hub.HasTasks&&!hub.Recent()[0].Executed,
        "Team: semantic feedback produces one validated task preview and no execution");
      int previous=calls;
      var simple=new TerminalSubmission{TeamProgress=s=>{}};
      var plain=await panel.ScriptProbe("cmd.exe","显示时间","echo time",simple);
      Assert(calls==previous&&simple.Launchers?.Length==1&&plain.Contains("echo time"),"Team: regular commands use no workers");
      var disabled=new TerminalSubmission{TeamProgress=s=>{}};
      var setting=panel.Get<CheckBox>("TerminalTeams");
      setting.IsChecked=false;setting.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      var off=await panel.ScriptProbe("cmd.exe","生成统计脚本",TeamSample,disabled);
      Assert(off.StartsWith("!\t")&&calls==previous&&disabled.Launchers==null&&hub.Recent().Length==2,"Team: opt-out rejects any leaked plan");
      setting.IsChecked=true;setting.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
      panel.TestTeamAsk=(i,role,input,token,progress)=>Task.FromResult("broken");
      var bad=await panel.ScriptProbe("cmd.exe","生成统计脚本",TeamSample,disabled);
      Assert(bad.StartsWith("!\t")&&disabled.Launchers==null&&hub.Recent().Length==2,"Team: no partial history on failure");
      foreach(string command in new[]{"Write-Output (","Write-Output 'password=example'","Write-Output 'name@example.test'",
          "Write-Output 'Authorization: Bearer example'","Write-Output 13800138000","Write-Output 42"}){
        int previousCount=hub.Recent().Length;
        var handoff=new TerminalSubmission{TeamProgress=s=>{}};
        int solos=0;
        panel.TestTeamAsk=(i,role,input,token,progress)=>{
          if(!role.Contains("独立开发者"))return Task.FromResult(" ");
          solos++;return Task.FromResult(command);
        };
        var preview=await panel.ScriptProbe("powershell.exe","生成示例",TeamSample,handoff);
        bool accepted=command!="Write-Output (";
        Assert(solos==1&&!hub.HasTasks&&hub.Recent().Length==previousCount+(accepted?1:0)&&
          (accepted?handoff.Launchers?.Length==1&&preview.EndsWith(command)&&!hub.Recent()[0].Executed:
            handoff.Launchers==null&&preview.StartsWith("!\t")),
          "Team: fallback checks syntax without rejecting any of the four generated value categories");
      }
      await CheckNumericFallback();
      panel.TestTeamAsk=null;
    }
    // Reproduce two rejected integration reviews, then a single PowerShell
    // solution containing a high-precision constant. No shell is started.
    static async Task CheckNumericFallback(){
      const string phase="$phase=3.141592653589793; Write-Output $phase";
      const string overlay="Add-Type -AssemblyName System.Windows.Forms,System.Drawing;$f=New-Object Windows.Forms.Form;"+
        "$f.FormBorderStyle='None';$f.TopMost=$true;$f.BackColor=[Drawing.Color]::Magenta;$f.TransparencyKey=$f.BackColor;"+
        "$l=New-Object Windows.Forms.Label;$l.Text='波纹';$l.ForeColor=[Drawing.Color]::Cyan;$l.BackColor=$f.BackColor;"+
        "$f.Controls.Add($l);$f.Add_MouseMove({$l.Location=$_.Location});[void]$f.ShowDialog()";
      string command=phase;
      string plan=TerminalTeamPlan.Tag+"\n"+new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new{
        kind="ps",goal="水下交互效果",contract="通过共享表传递参数",
        parts=new[]{new{id="Render",job="绘制",api="调用 Wave 和 Pointer"},
          new{id="Wave",job="波纹",api="更新相位"},new{id="Pointer",job="交互",api="更新坐标"}}
      });
      string[] modules={
        "function Render { param([hashtable]$State) Wave $State; Pointer $State }",
        "function Wave { param([hashtable]$State) $State.Phase=1 }",
        "function Pointer { param([hashtable]$State) $State.X=2 }"
      };
      int reviews=0,solos=0;
      panel.TestTeamAsk=(i,role,input,token,progress)=>{
        if(role.Contains("发一条"))return Task.FromResult("共享表");
        if(role.Contains("独立开发者")){++solos;return Task.FromResult(command);}
        if(role.Contains("审查员")){
          ++reviews;
          return Task.FromResult("[{\"id\":\"Render\",\"fix\":\"刷新\"},{\"id\":\"Wave\",\"fix\":\"更新\"},{\"id\":\"Pointer\",\"fix\":\"同步\"}]");
        }
        return Task.FromResult(modules[i]);
      };
      async Task Probe(string prompt,string body,bool accepted,string label){
        reviews=solos=0;command=body;
        var delivery=new TerminalSubmission{LargePreview=true,TeamProgress=s=>{}};
        int count=panel.TestHub.Recent().Length;
        var response=await panel.ScriptProbe("powershell.exe",prompt,plan,delivery);
        bool preview=accepted?delivery.Launchers?.Length==1&&response.EndsWith(command,StringComparison.Ordinal)&&
          !panel.TestHub.Recent()[0].Executed:delivery.Launchers==null&&response.StartsWith("!\t",StringComparison.Ordinal);
        Assert(reviews==2&&solos==1&&preview&&panel.TestHub.Recent().Length==count+(accepted?1:0)&&!panel.TestHub.HasTasks,
          "Team: "+label+" after two integration reviews and a single fallback");
      }
      const string effect="创建水下桌面特效，移动鼠标时产生波纹。";
      await Probe("在终端中输出高精度相位值",phase,true,"preserve high precision console output");
      await Probe(effect,phase,false,"reject console-only output for a desktop effect");
      await Probe(effect,phase+";"+overlay,true,"accept high precision code with a transparent surface");
    }
    static int TeamProbe(Application app,bool live){
      if(live&&Environment.GetEnvironmentVariable("EEVEE_REAL")!="1")return 4;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:name=="CommandLimit"?200000:fallback;
          panel=new PanelApp(folder,false);
          var teams=panel.Get<CheckBox>("TerminalTeams");
          Assert(teams.IsChecked==false,"Terminal: collaboration is opt-in on a fresh profile");
          if(!live)await CheckTerminalRecovery();
          teams.IsChecked=true;
          teams.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
          if(!live){
            await CheckTeamTransport();
            CheckTeamCSharp();
            await CheckTeamRounds();
            await CheckTeamDelivery();
          }else{
            var timer=Stopwatch.StartNew();
            int turns=0,active=0,peak=0;
            CodexText.TestTiming=phase=>{
              lock(timer){
                if(phase=="turn/start"){turns++;peak=Math.Max(peak,++active);}
                if(phase=="thread/unsubscribe"&&active>0)active--;
              }
            };
            string phaseName="";
            bool received=false,parallel=false,review=false;
            var delivery=new TerminalSubmission{TeamProgress=s=>{
              string next=s.Split(' ')[0];
              if(next!=phaseName){
                phaseName=next;
                Console.WriteLine(timer.ElapsedMilliseconds+"ms "+s);
              }
              received|=s.StartsWith("互发接口约定");parallel|=s.StartsWith("并行编写");review|=s.StartsWith("复核模块");
            }};
            using(var stop=new CancellationTokenSource(CodexText.TerminalCapMs+60000)){
              bool lan=Environment.GetEnvironmentVariable("EEVEE_TEAM_CASE")=="lan";
              var reply=await panel.ProbeTeam(delivery,stop.Token,lan);
              var rows=panel.TestHub.Recent();
              var command=rows.SingleOrDefault()?.Command;
              Console.WriteLine("ms="+timer.ElapsedMilliseconds+" turns="+turns+" peak="+peak+" units="+command?.Length+" previews="+rows.Length+
                (reply.StartsWith("!\t")?" "+reply.Substring(0,Math.Min(110,reply.Length)):""));
              Assert(delivery.Launchers?.Length==1&&rows.Length==1&&!rows[0].Executed&&
                !panel.TestHub.HasTasks&&reply.EndsWith(command,StringComparison.Ordinal),
                "Team live: one preview without execution");
              var diagnostic=TerminalValidation.Check("Windows PowerShell",command,stop.Token,out var scope);
              Assert(diagnostic==null&&scope!=null,"Team live: "+scope+" validated");
              Console.WriteLine("sync="+received+" parallel="+parallel+" review="+review);
              if(!lan)Assert(received&&parallel&&review&&peak>=2,"Team live: workers exchanged and merged");
              else{
                string lower=command.ToLowerInvariant();
                string[] signals={"tcplistener","tcpclient","udpclient","socket","httplistener","websocket","signalr","listen(","send(","receive(","broadcast","chat","消息","聊天","防火墙","netfirewallrule"};
                Console.WriteLine("Static markers: "+string.Join(",",signals.Where(k=>lower.Contains(k))));
              }
            }
          }
          exit=0;
        }catch(Exception e){Console.Error.WriteLine(e);}
        finally{CodexText.TestTiming=null;PanelApp.TestOptions=null;panel?.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }
  }
}
#endif
