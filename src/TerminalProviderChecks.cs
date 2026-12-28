#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ProbeProviderCells(ModelProfile writer){
      const string request="把选区改为大写";
      var sheet=SheetCommand.Intent("excel.exe",FieldKind.Text,request);
      var source=WindowShot.ForTest("excel.exe",()=>true,()=>throw new Exception("Unexpected capture"));
      return WriteSheet(sheet,source,false,null,request,writer,1,CancellationToken.None);
    }
    internal Task<BlenderPreview.Draft> ProbeProviderBlender(ModelProfile writer){
      var draft=new BlenderPreview.Draft{Code="import bpy\noriginal_marker",Error="synthetic_error"};
      // No interpreter is provided. Only the response text is checked.
      return FixBlenderDraft(null,writer,1,draft,"请修复",()=>profile==writer&&writer.ContextEnabled,CancellationToken.None);
    }
  }

  internal static partial class Checks {
    static async Task CheckTerminalProviders(){
      var ct=CancellationToken.None;
      async Task Refused(Func<Task> perform,string label){
        bool refused=false;
        try{await perform();}
        catch(InvalidOperationException){refused=true;}
        Assert(refused,"Provider guard: "+label);
      }
      foreach(int id in new[]{0,1,2}){
        var writer=ModelProfile.Preset(id);
        writer.Secret="synthetic-credential";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="local-test";writer.Base="https://example.invalid/v1";}
        var api=new SimulatedAPI{forced="仅解释，不生成脚本。"};
        bool selected=true;
        var basis=EffectRecord.Program("Windows PowerShell","Write-Output 123","讨论样本");
        basis.DirectoryPath=@"C:\private-folder";
        using(var service=new ModelService(api))
        using(var client=new RevisionClient(service,writer,()=>selected,TerminalCommand.Limit,0)){
          service.TestCodex=(r,t,b,c,p)=>throw new Exception("Unexpected Codex request");
          writer.ShareContext=true;
          Task<(string Text,EffectRecord Proposal)> Ask()=>client.Reply(basis,"","测试历史","解释选中的任务",1,s=>{},ct);
          var reply=await Ask();
          Assert(client.Provider==writer.Name()&&reply.Text==api.forced&&reply.Proposal==null&&api.calls==1&&
            api.url==writer.Endpoint()&&api.key==writer.Secret&&api.body.Contains(writer.Model)&&
            api.body.Contains("测试历史")&&api.body.Contains("Write-Output 123")&&!api.body.Contains("private-folder")&&
            !api.body.Contains(writer.Secret)&&!api.body.Contains("image_url"),"Discussion uses selected "+writer.Name());
          api.onBody=body=>selected=false;
          await Refused(()=>Ask(),"discard stale discussion reply");
          await Refused(()=>Ask(),"never resend old task to a changed provider");
          Assert(api.calls==2,"No discussion call after profile switch");
        }
      }

      var chosen=ModelProfile.Preset(1);
      chosen.Secret="synthetic-credential";chosen.Model="deepseek-v4-pro";
      var endpoint=new SimulatedAPI();
      using(var service=new ModelService(endpoint))
      using(var book=new TaskBook(Path.Combine(folder,"terminal-provider"),chosen)){
        service.TestCodex=(r,t,b,c,p)=>throw new Exception("Unexpected Codex request");
        await panel.WithWritingModel(chosen,service,book,async ()=>{
          int reads=0,cells=0;
          var origin=WindowShot.ForTest("powershell.exe",()=>true,()=>throw new Exception("Unexpected screenshot"));
          origin.TestTerminal=token=>{
            reads++;return Task.FromResult("PS C:\\test> Get-Item demo\r\npublic_value\r\nPS C:\\test>");
          };
          bool teamAllowed=true;
          Task Team()=>TerminalTeam.Generate(chosen,TeamSample,"生成统计脚本",32000,1,()=>teamAllowed,s=>{},ct,service);
          await Refused(Team,"collaboration requires context permission");
          Assert((await panel.ProbeTerminalPreview(origin)).StartsWith("!\t")&&reads==0,"No terminal read before consent");
          var previous=panel.TestSheetSelection;
          var result=panel.TestSheetResult;
          bool consent=panel.TestShareSheet;
          try{
            SheetGrid preview=null;
            panel.TestSheetSelection=edit=>{
              cells++;
              return new SheetSession.Selection{Row=1,Column=1,Rows=2,Columns=1,
                Name="private-tab",Cells=new string[,]{{"alpha"},{"beta"}}};
            };
            panel.TestSheetResult=value=>preview=value;
            Assert((await panel.ProbeProviderCells(chosen)).StartsWith("!\t")&&cells==0,"No cell read before context permission");
            chosen.ShareContext=true;
            var text=await panel.ProbeTerminalPreview(origin);
            Assert(reads==1&&text.StartsWith("+\t")&&text.Contains("public_value")&&endpoint.calls==0,
              "Terminal preview is local under an authorized API profile");
            panel.TestShareSheet=false;
            Assert((await panel.ProbeProviderCells(chosen)).StartsWith("!\t")&&cells==1&&endpoint.calls==0,
              "Cell values still require explicit approval");
            panel.TestShareSheet=true;
            endpoint.forced="ALPHA\nBETA";
            Assert(await panel.ProbeProviderCells(chosen)==SheetCommand.Previewed&&preview?.Rows==2&&endpoint.calls==1&&
              endpoint.body.Contains("alpha")&&endpoint.body.Contains(chosen.Model)&&!endpoint.body.Contains("private-tab"),
              "Sheet preview sends approved cells to the selected API");
          }finally{
            panel.TestSheetSelection=previous;panel.TestSheetResult=result;panel.TestShareSheet=consent;
          }
          endpoint.forced="import bpy\nfixed_marker";
          Assert((await panel.ProbeProviderBlender(chosen)).Code==endpoint.forced&&endpoint.body.Contains(chosen.Model)&&
            endpoint.body.Contains("original_marker")&&endpoint.body.Contains("synthetic_error"),
            "Blender repairs stay with the selected model");
          endpoint.forced="[[EEVEE_REPLACEMENT]]\nWrite-Output 42";
          var broken=TerminalOption.Failed("Windows PowerShell","Write-Output (1 + )","示例","synthetic_diagnostic");
          Assert((await panel.RepairPreviewProbe(broken)).Ready&&endpoint.body.Contains("synthetic_diagnostic")&&
            endpoint.body.Contains(chosen.Model),"Terminal repair is checked without running a shell");
          int before=endpoint.calls;
          endpoint.onBody=body=>teamAllowed=false;
          await Refused(Team,"revoked permission stops the next team worker");
          // Both workers can enter SendAsync before the first response revokes consent.
          // Neither may proceed to the next round.
          Assert(endpoint.calls>before&&endpoint.calls<=before+2&&endpoint.body.Contains(chosen.Model)&&endpoint.body.Contains("发一条")&&
            !endpoint.body.Contains(chosen.Secret),"Team uses the selected endpoint and never forwards credentials in the prompt");
        });
      }
    }
  }
}
#endif
