#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckMacConversion(){
      const string head="#!/bin/zsh\n",script=head+"print '你好'\n";
      const string jxa=head+"/usr/bin/osascript -l JavaScript <<'JS'\nObjC.import('AppKit')\nJS\n";
      Assert(MacScriptConversion.Parse(script.Replace("\n","\r\n").TrimEnd())==script&&
        MacScriptConversion.Parse(jxa)==jxa,"Mac conversion preserves reviewable zsh and quoted JXA, LF only");
      foreach(string text in new[]{null,"","UNSUPPORTED","抱歉，不能转换。","~~~zsh\n"+script+"~~~",
          "#!/bin/bash\ntrue",head,head+"  # explanation only",head+"UNSUPPORTED",head+"echo \0",
          head+"Write-Output ok",head+"Get-Process",head+"[Console]::WriteLine('ok')",
          head+"Add-Type -AssemblyName System.Windows.Forms",head+@"C:\TOOLS\foo.exe",
          head+"@echo off",head+"echo $env:EEVEE_PANEL",head+"sudo true",head+"spctl --status",
          script+"[[EEVEE_TOOL]]",script+new string('a',TerminalCommand.Limit)}){
        try{MacScriptConversion.Parse(text);throw new Exception("Unexpected Mac conversion acceptance");}
        catch(InvalidOperationException){}
      }
      async Task Blocked(Task<string> request){
        try{await request;throw new Exception("Unexpected Mac request success");}
        catch(InvalidOperationException){}
      }
      const string shell="Windows PowerShell",source="Write-Output zsh-source-only";
      var none=CancellationToken.None;
      var owner=new Window();
      var mock=new GenerationFixture();
      using var client=new ModelService(mock);
      ModelProfile active=null;
      int desktopCalls=0;
      try{
        Assert(MacScriptConversion.For(null)==null&&MacScriptConversion.For(owner)==null,
          "Mac conversion cannot infer a recipient from an unrelated window");
        MacScriptConversion.Attach(owner,client,()=>active);
        active=ModelProfile.Unconfigured();
        Assert(!MacScriptConversion.For(owner).Available,"Mac conversion requires a configured recipient");
        foreach(int id in ModelProfile.Providers){
          var p=active=ModelProfile.Preset(id);
          if(!p.Codex())p.Secret="offline-mac-test";
          if(id==1)p.Model="deepseek-v4-pro";
          if(id==2)p.Model="custom-mac";
          if(p.Aioa){p.AioaModelId="chosen-mac";p.AioaExpertId="private-expert";p.AioaConnectorIds=new[]{"private-ga"};}
          p.WritingScreenshot=p.ShareContext=p.Recall=true;
          p.VisionRoute=p.TeamRoute=p.ReviewRoute="private-assistant";
          int before=mock.Bodies.Count+desktopCalls;
          var job=MacScriptConversion.For(owner);
          Assert(job.Available&&job.ModelName.Contains(p.Name())&&job.ModelName.Contains(p.DisplayModel),
            "Mac conversion names the selected service and model · "+p.Name());
          client.TestCodex=(rules,input,image,ct,lines)=>{
            desktopCalls++;
            Assert(rules.Contains(shell)&&rules.Contains(head.Trim())&&input==source&&image==null&&
              client.TestAgent==null&&client.TestLinked==null&&client.TestDocuments==null&&
              client.TestPictures==null&&client.TestSearch==null&&client.TestStream==null,
              "Mac conversion uses only a plain source turn");
            return Task.FromResult(script);
          };
          await Blocked(job.ConvertAsync("untrusted shell",source,none));
          await Blocked(job.ConvertAsync(shell,"$password='offline-secret'",none));
          await Blocked(job.ConvertAsync(shell,"",none));
          try{await job.ConvertAsync(shell,source,new CancellationToken(true));throw new Exception("Expected cancellation");}
          catch(OperationCanceledException){}
          if(!p.Codex())mock.Answers.Enqueue((script,"stop"));
          Assert(before==mock.Bodies.Count+desktopCalls&&await job.ConvertAsync(shell,source,none)==script&&
            mock.Bodies.Count+desktopCalls==before+1&&p.WritingScreenshot&&p.ReviewRoute=="private-assistant",
            "Mac conversion sends once, only after valid input, and never changes preferences · "+p.Name());
          if(!p.Codex()){
            var body=mock.Bodies.Last();
            Assert(body.Contains("\"model\":\""+p.Adapter.ModelId(p)+"\"")&&body.Contains(source)&&body.Contains(shell)&&
              !body.Contains("private-")&&!body.Contains("image_url")&&!body.Contains(p.Secret)&&
              (!p.Aioa||body.Contains("\"connectors\":[]")&&p.AioaExpertId=="private-expert"),
              "Mac conversion uses the requested ID without images, saved tools or credentials in text · "+p.Name());
            mock.Answers.Enqueue((script,"length"));
            await Blocked(job.ConvertAsync("CMD","echo ok",none));
            Assert(mock.Bodies.Count+desktopCalls==before+2,"Truncation triggers no retry · "+p.Name());
          }
          p.Adapter.UseModel(p,"different-mac");
          Assert(!job.Available,"A changed submodel requires a new confirmation · "+p.Name());
          await Blocked(job.ConvertAsync(shell,source,none));
        }
        active=ModelProfile.Preset(ModelProfile.CodexId);
        var pending=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TestCodex=(rules,input,image,ct,lines)=>pending.Task;
        var request=MacScriptConversion.For(owner).ConvertAsync("PowerShell 7",source,none);
        Assert(!request.IsCompleted,"Mac conversion stays pending during an independent request");
        active=active.Copy();
        pending.SetResult(script);
        await Blocked(request);
        active=null;
        Assert(MacScriptConversion.For(owner)==null,"Mac conversion discards stale results after switching and closing");
      }finally{owner.Close();}
    }
  }
}
#endif
