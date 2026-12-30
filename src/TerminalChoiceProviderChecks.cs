#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    // Use the native terminal route without a live window, shell or screenshot.
    // Compare ticket identities as well as the count, since the cache can be full.
    internal async Task<(string Reply,bool SameProvider,bool SameTickets)> ProbeTerminalChoiceProvider(
        ModelProfile writer,Discussion card,TerminalSubmission submission){
      var before=taskTickets.ToArray();
      var reply=await WriteFromPrompt("i\t给出不同的输出方案\t\ts",CancellationToken.None,
        appName:"powershell.exe",owner:"4567",field:FieldKind.Text,fieldKey:"terminal-choice-provider",
        chat:card,nativeText:true,terminalClient:true,submission:submission,terminalMode:false,
        expectedProvider:writer);
      return (reply,profile==writer&&card.Recipient==writer,taskTickets.SequenceEqual(before));
    }
  }

  internal static partial class Checks {
    static async Task CheckTerminalChoiceProviders(){
      const string info=CommandChoice.InfoTag;
      string LongScript(char fill,string tail)=>"Write-Output '"+new string(fill,TerminalOption.InlineLimit+100)+tail+"'";
      string[] scripts={
        "Write-Output '开头'",LongScript('甲',"原文尾一"),LongScript('乙',"原文尾二"),
        "Write-Output '未命名'", "Write-Output '结尾'"
      };
      var response=string.Join("\r\n",new[]{
        CommandChoice.Tag,
        scripts[0]+info+"首项",
        scripts[1],
        scripts[2]+info+"第二种长方案"+info+"多余说明",
        scripts[0]+info+"不同名称的重复命令",
        scripts[3]+info,
        scripts[1]+info+"重复的长命令",
        scripts[4]+info+"末项"
      });
      foreach(int id in ModelProfile.Providers){
        var writer=ModelProfile.Preset(id);
        if(!writer.Codex())writer.Secret="offline-choice-test";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="offline-script-model";writer.Base="https://example.invalid/v1";}
        if(writer.Aioa)writer.AioaModelId="offline-choice-model";
        string name=writer.Name(),model=writer.DisplayModel,endpoint=writer.Endpoint();
        // API terminal commands must opt in explicitly before the choice tag.
        var api=new SimulatedAPI{forced="[[TERMINAL]]\r\n"+response};
        using(var service=new ModelService(api))
        using(var book=new TaskBook(Path.Combine(folder,"terminal-choice-provider-"+id),writer)){
          int codexCalls=0;
          service.TestCodex=(role,input,image,token,progress)=>{
            codexCalls++;
            if(id!=ModelProfile.CodexId||image!=null||!role.Contains(TerminalCommand.ProgramChoices))
              throw new Exception("Unexpected Codex route for "+name);
            return Task.FromResult(TerminalReply(role,response));
          };
          await panel.WithWritingModel(writer,service,book,async ()=>{
            var previous=panel.TestTerminalOptions;
            var previousChoice=panel.TestScriptChoice;
            var previousLong=panel.TestLongResult;
            var previousResume=panel.TestResume;
            TerminalOption[] preview=null;
            int reviews=0;
            try{
              panel.TestTerminalOptions=items=>{reviews++;preview=items;};
              panel.TestScriptChoice=item=>throw new Exception("Unexpected script save dialog for "+name);
              panel.TestLongResult=(body,reason)=>throw new Exception("Unexpected text fallback for "+name);
              var card=new Discussion{Recipient=writer,CanChoose=true,CanDescribe=true,StreamChoices=true,
                PagedChoices=true,ScriptChoices=true,InteractiveApi=!writer.Codex()};
              var submission=new TerminalSubmission{Interactive=true,LargePreview=true};
              var history=panel.TestHub.Recent().Select(item=>item.Id).ToArray();
              var tasks=panel.TestHub.Snapshot().Select(item=>item.Id).ToArray();
              var probe=await panel.ProbeTerminalChoiceProvider(writer,card,submission);
              Assert(probe.SameProvider&&writer.Provider==id&&writer.DisplayModel==model&&
                (id==ModelProfile.CodexId?codexCalls==1&&api.calls==0:
                  codexCalls==0&&api.calls==1&&api.url==endpoint&&api.key==writer.Secret&&
                  api.body.Contains("\"model\":\""+model+"\"")&&api.body.Contains(CommandChoice.InfoTag)&&
                  !api.body.Contains("image_url")&&!api.body.Contains(writer.Secret)),
                "Terminal choices use only the selected model once for "+name);
              Assert(probe.Reply==TerminalOption.Previewed&&reviews==1&&preview?.Length==scripts.Length&&
                preview.Select(item=>item.Text).SequenceEqual(scripts)&&
                preview.All(item=>item.Ready&&item.Record?.Command==item.Text&&item.Host=="Windows PowerShell"),
                "Terminal choices preserve complete scripts in first-seen order and remove duplicate commands for "+name);
              Assert(preview[0].Name=="首项"&&preview.Last().Name=="末项"&&
                preview.All(item=>!string.IsNullOrWhiteSpace(item.Name)&&!item.Name.Contains(info)),
                "Terminal choices retain valid names and recover missing or repeated metadata for "+name);
              Assert(probe.SameTickets&&submission.Launchers==null&&
                await panel.DeliverChat(card,probe.Reply,CancellationToken.None)==Discussion.Opened&&
                panel.TestHub.Snapshot().Select(item=>item.Id).SequenceEqual(tasks)&&
                panel.TestHub.Recent().Select(item=>item.Id).SequenceEqual(history),
                "Terminal choices stay in preview without task registration or execution for "+name);
              var desktop=await panel.GenerateDesktop("给出不同的输出方案",CancellationToken.None);
              Assert(desktop.Items.Select(o=>(o.Text,o.Name,o.Ready)).SequenceEqual(preview.Select(o=>(o.Text,o.Name,o.Ready)))&&
                reviews==1,"Terminal choices: both surfaces preserve the same commands and labels for "+name);
              foreach(var unmarked in new[]{"Write-Output 'hello'","请按回车运行程序","[[TERMINAL]\nWrite-Output 1",
                "[[TERMINAL]]\n[[SHELL:cmd]]\necho mismatch","[[TERMINAL]]\n这段文字不是脚本"}){
                service.TestCodex=(role,text,image,token,progress)=>Task.FromResult(unmarked);
                api.forced=unmarked;
                var rejected=new TerminalSubmission{Interactive=true,LargePreview=true};
                var check=await panel.ProbeTerminalChoiceProvider(writer,new Discussion{CanChoose=true},rejected);
                Assert(check.SameTickets&&check.SameProvider&&check.Reply.StartsWith("!\t")&&rejected.Launchers==null&&reviews==1,
                  "Terminal choices: unmarked or partial envelopes never get an execution ticket for "+name);
                bool blocked=false;
                try{await panel.GenerateDesktop("给出不同的输出方案",CancellationToken.None);}
                catch(InvalidOperationException){blocked=true;}
                Assert(blocked&&reviews==1,"Terminal choices: same rejection in desktop preview for "+name);
              }
              // A syntax repair may see the faulty command and diagnostic only.
              // The middle option deliberately cannot be fixed.
              const string broken="Write-Output (19 + )",bad="Write-Output (37 + )";
              var partial=string.Join("\n",new[]{CommandChoice.Tag,scripts[1]+info+"先保留",
                broken+info+"能修复",bad+info+"待核对",scripts[4]+info+"末项"});
              int attempts=0;
              bool isolated=true;
              string Respond(string input,bool request){
                if(request)return partial;
                attempts++;
                isolated&=!input.Contains("原文尾一")&&!input.Contains("结尾")&&!input.Contains("给出不同的输出方案")&&
                  !input.Contains("image_url")&&(input.Contains(broken)^input.Contains(bad));
                return input.Contains(broken)?TerminalValidation.Patch+"\n19 + )\n19 + 2)":"NONE";
              }
              service.TestCodex=(role,text,image,token,progress)=>{
                isolated&=writer.Codex()&&image==null;
                return Task.FromResult(TerminalReply(role,Respond(text,role!=TerminalValidation.RepairRules)));
              };
              api.onBody=body=>{
                isolated&=!writer.Codex()&&api.url==endpoint&&api.key==writer.Secret&&body.Contains("\"model\":\""+model+"\"");
                bool original=!body.Contains(TerminalValidation.Patch);
                api.forced=(original?"[[TERMINAL]]\n":"")+Respond(body,original);
              };
              card=new Discussion{CanChoose=true,CanDescribe=true,InteractiveApi=!writer.Codex()};
              submission=new TerminalSubmission{Interactive=true};
              preview=null;
              probe=await panel.ProbeTerminalChoiceProvider(writer,card,submission);
              Assert(probe.SameProvider&&probe.SameTickets&&probe.Reply==TerminalOption.Previewed&&
                isolated&&attempts==2&&preview?.Length==4&&preview[0].Ready&&preview[0].Text==scripts[1]&&
                preview[1].Ready&&preview[1].Text=="Write-Output (19 + 2)"&&!preview[2].Ready&&
                preview[2].Text==bad&&preview[2].Record==null&&preview[3].Ready&&preview[3].Text==scripts[4]&&
                submission.Launchers==null,"Terminal choices repair separately and isolate an unfixable row for "+name+
                " attempts="+attempts+" isolated="+isolated+" result="+probe.Reply.Substring(0,Math.Min(30,probe.Reply.Length)));
              attempts=0;
              desktop=await panel.GenerateDesktop("给出不同的输出方案",CancellationToken.None);
              Assert(isolated&&attempts==2&&reviews==2&&desktop.Items.Select(o=>(o.Text,o.Ready,o.Error)).SequenceEqual(
                preview.OrderByDescending(o=>o.Ready).Select(o=>(o.Text,o.Ready,o.Error)))&&desktop.Items.Last().Record==null,
                "Terminal choices: desktop retains matching repaired and failed rows for "+name);
            }finally{
              panel.TestTerminalOptions=previous;
              panel.TestScriptChoice=previousChoice;
              panel.TestLongResult=previousLong;
              panel.TestResume=previousResume;
            }
          });
        }
      }
    }
  }
}
#endif
