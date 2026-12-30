#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckSceneGeneration(){
      const string clock=SceneGeneration.Example,snow=SceneGeneration.Snow;
      const string bad=clock+";Write-Output 99";
      const string choices="无效\t"+bad+"\n"+clock+"\r\n飞雪\t"+snow+"\n重复\t"+snow;
      await CheckSceneProviders(false,choices,clock,"倒计时","飞雪");
      await panel.CheckSceneComposer(Assert,bad);
    }
    static async Task CheckSceneProviders(bool free,string choices,string first,string firstName,string secondName){
      int limit=free?SceneProgram.FreeLimit:SceneProgram.Limit;
      string signature=free?"EeveeJS/1":"EeveeScene/1";
      string language=free?FreeGeneration.Language:SceneGeneration.Language;
      var none=CancellationToken.None;
      async Task Reject(Task<TerminalOption[]> task){
        try{await task;throw new Exception("Expected scene request rejection");}
        catch(InvalidOperationException){}
      }
      foreach(var invalid in new[]{null,"","UNSUPPORTED","Write-Output 99","[[TERMINAL]]\nGet-Process"}){
        try{SceneGeneration.Parse(invalid,limit,none,free);throw new Exception("Accepted non-scene answer");}
        catch(InvalidOperationException){}
      }
      Assert(!SceneGeneration.Inspect(first,"超限",first.Length-1,free).Ready,
        "Scenes: configured length cap blocks partial programs");
      var mock=new GenerationFixture();
      using var service=new ModelService(mock);
      int count=0;
      int Requests()=>mock.Bodies.Count+count;
      const string prompt="offline-scene-request";
      ModelProfile active=null;
      foreach(int id in ModelProfile.Providers){
        var p=active=ModelProfile.Preset(id);
        if(!p.Codex())p.Secret="offline-key-only";
        if(id==1)p.Model="deepseek-v4-pro";
        if(id==2)p.Model="offline-model";
        if(p.Aioa){p.AioaModelId="scene-selected";p.AioaExpertId="private-expert";p.AioaConnectorIds=new[]{"private-ga"};}
        p.WritingScreenshot=p.ShareContext=p.Recall=true;
        p.ReviewRoute=p.VisionRoute=p.TeamRoute="private-partner";
        var request=new IndependentTextRequest(service,()=>active,p);
        Task<TerminalOption[]> Get(string input,CancellationToken token)=>free?
          SceneGeneration.Generate(request,input,limit,token):SceneGeneration.Repair(request,input,limit,token,false);
        int before=Requests();
        service.TestCodex=(rules,body,image,ct,lines)=>{
          count++;
          Assert(rules.Contains(language)&&rules.Contains("修复一份")==!free&&body==prompt&&image==null&&service.TestDocuments==null&&
            service.TestSearch==null&&service.TestLinked==null&&service.TestAgent==null&&service.TestPictures==null,
            "Scenes: one isolated text turn without extra context");
          return Task.FromResult(choices);
        };
        await Reject(Get("$password='example-secret'",none));
        try{await Get(prompt,new CancellationToken(true));throw new Exception("Scene cancellation ignored");}
        catch(OperationCanceledException){}
        Assert(Requests()==before,"Scenes: private and cancelled input stays local · "+p.Name());
        if(!p.Codex())mock.Answers.Enqueue((choices,"stop"));
        var rows=await Get(prompt,none);
        Assert(rows.Length==3&&rows[0].Text==first&&rows[0].Name==firstName&&rows[1].Name==secondName&&
          rows.Take(2).All(item=>item.Host==SceneProgram.Host&&DesktopCommands.CanRun(item,limit))&&
          !rows[2].Ready&&rows[2].Record==null&&!DesktopCommands.CanRun(rows[2],limit),
          signature+": named and unnamed choices survive one failed row · "+p.Name());
        Assert(Requests()==before+1&&p.WritingScreenshot&&p.ReviewRoute=="private-partner",
          "Scenes: no fallback or second request · "+p.Name());
        if(!p.Codex()){
          var body=mock.Bodies.Last();
          Assert(body.Contains("\"model\":\""+p.Adapter.ModelId(p)+"\"")&&body.Contains(prompt)&&
            body.Contains(signature)&&!body.Contains("private-")&&!body.Contains(p.Secret)&&
            !body.Contains("image_url")&&(!p.Aioa||body.Contains("\"connectors\":[]")&&p.AioaExpertId=="private-expert"),
            "Scenes: only selected model receives the prompt · "+p.Name());
          mock.Answers.Enqueue((choices,"length"));
          await Reject(Get(prompt,none));
          Assert(Requests()==before+2,"Scenes: truncated stream is not retried · "+p.Name());
        }
        p.Adapter.UseModel(p,"other-scene");
        before=Requests();
        await Reject(Get(prompt,none));
        Assert(Requests()==before,"Scenes: stale selection blocked before send · "+p.Name());
      }
      var wait=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      active=ModelProfile.Preset(ModelProfile.CodexId);
      service.TestCodex=(rules,body,image,ct,lines)=>wait.Task;
      var probe=new IndependentTextRequest(service,()=>active,active);
      var pending=free?SceneGeneration.Generate(probe,prompt,limit,none):SceneGeneration.Repair(probe,prompt,limit,none,false);
      active=active.Copy();wait.SetResult(first);
      await Reject(pending);
      Assert(true,signature+": switched connection discards pending answer");
    }
  }
  internal partial class PanelApp {
    internal async Task CheckSceneComposer(Action<bool,string> check,string reply){
      var saved=profile;
      var previous=service.TestCodex;
      try{
        profile=ModelProfile.Preset(ModelProfile.CodexId);
        await OpenTestDesktop().CheckScenes(check,reply);
      }finally{
        profile=saved;
        service.TestCodex=previous;
        CloseDesktopCommand();
      }
    }
    sealed partial class DesktopCommandView {
      internal async Task CheckScenes(Action<bool,string> check,string reply){
        async Task Done(){
          for(int i=0;Busy&&i<200;i++)await Task.Delay(20);
          if(Busy)throw new Exception("Scene tab request timed out");
          owner.Window.UpdateLayout();
        }
        int calls=0;
        string sent=null,language=null;
        owner.service.TestCodex=(rules,content,image,token,lines)=>{
          calls++;sent=content;language=rules;
          return Task.FromResult(calls==1?reply:SceneGeneration.Snow);
        };
        check(Mode==Engine.Auto&&!engine.IsVisible&&editMore.IsVisible&&engine.IsEnabled&&input.MaxLength==SceneProgram.FreeLimit,
          "Scenes: each new composer starts in automatic mode");
        input.Text=SceneGeneration.Example;
        owner.Window.UpdateLayout();
        check(LegacySource&&!engine.IsVisible&&legacyLabel.IsVisible&&generate.Content.ToString()=="检查脚本"&&
          hint.Text.Contains("本机检查"),"Scenes: old scripts show a read-only compatibility label, not a third option");
        await Snapshot("scene-compose");
        Generate();await Done();
        check(calls==0&&Current?.Option.Text==SceneGeneration.Example&&
          run.IsVisible&&star.IsVisible&&debug.Visibility==Visibility.Collapsed&&export.Visibility==Visibility.Visible&&
          !engine.IsVisible&&Current.Result==null,"Scenes: options ready for review, no shell action or automatic execution");
        await Snapshot("scene-options");
        var captured=Checks.CaptureTaskExport(owner.Window,()=>export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        check(captured.Record.Origin==SceneProgram.Host&&captured.Record.Command==Current.Option.Text&&calls==0,
          "Scenes: export uses only reviewed data");
        string approved=null;
        TestReview=source=>{approved=source;return true;};
        Repair(true);await Done();
        check(calls==1&&sent==approved&&language.Contains(SceneGeneration.Language)&&!language.Contains(FreeGeneration.Language)&&
          !run.IsVisible&&!star.IsVisible&&fix.IsVisible&&export.Visibility==Visibility.Collapsed,
          "Scenes: failed legacy repairs cannot be exported, saved or run");
        Repair(false);await Done();
        check(calls==2&&sent==approved&&sent.Contains("旧版 EeveeScene/1")&&!sent.Contains("Windows PowerShell")&&
          Current.Option.Ready&&Current.Option.Host==SceneProgram.Host&&Current.Option.Text==SceneGeneration.Snow&&
          choices.Items.Count==3&&legacyLabel.IsVisible,"Scenes: reviewed repair keeps the original variants and scene engine");
        owner.NewDesktopCommand();
        var other=owner.desktopCommand;
        check(other!=this&&other.Mode==Engine.Auto&&!other.LegacySource&&LegacySource,"Scenes: compatibility is specific to the original document");
        other.Mode=Engine.Free;
        owner.service.TestCodex=(rules,content,image,token,lines)=>{calls++;language=rules;return Task.FromResult("UNSUPPORTED");};
        other.input.Text="查看磁盘使用情况";
        other.Generate();
        for(int i=0;other.Busy&&i<200;i++)await Task.Delay(20);
        check(!other.Busy&&other.engine.IsEnabled&&other.Free&&other.Current==null&&language.Contains(FreeGeneration.Language)&&
          other.notice.Text.Contains("PowerShell")&&calls==3,"Scenes: unsupported request offers manual switch only");
        var gate=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.service.TestCodex=async(rules,content,image,token,lines)=>{
          Interlocked.Increment(ref calls);
          using(token.Register(()=>gate.TrySetCanceled()))return await gate.Task.ConfigureAwait(false);
        };
        other.input.Text="桌面飘雪";
        other.Generate();
        for(int i=0;calls<4&&i<200;i++)await Task.Delay(20);
        other.CancelRequest();
        for(int i=0;other.Busy&&i<200;i++)await Task.Delay(20);
        check(!other.Busy&&gate.Task.IsCanceled&&other.Current==null&&other.Free&&calls==4&&
          Current.Option.Text==SceneGeneration.Snow,"Scenes: cancellation preserves the other tab and never retries");
        other.Clear();other.SelectPowerShell();
        owner.profile=ModelProfile.Unconfigured();
        bool PasteLegacy(string text){
          var paste=new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText,text),false,DataFormats.UnicodeText);
          other.input.SelectAll();
          other.input.RaiseEvent(paste);
          if(!paste.CommandCancelled)other.input.Text=text;
          return !paste.CommandCancelled;
        }
        check(!PasteLegacy(SceneGeneration.Example+new string(' ',SceneProgram.Limit))&&other.Mode==Engine.PowerShell&&
          other.input.Text=="","Scenes: oversized legacy paste cannot truncate or switch engines");
        check(PasteLegacy(SceneGeneration.Example)&&other.Free&&other.LegacySource,"Scenes: paste from PowerShell detects old format");
        other.Generate();await Done();
        check(other.legacyLabel.IsVisible&&!other.engine.IsVisible&&other.Current?.Option.Text==SceneGeneration.Example&&other.run.IsVisible&&
          other.body.IsVisible&&other.Current.Result==null&&other.export.Visibility==Visibility.Visible&&calls==4,
          "Scenes: paste a complete program without a model, network or execution");
        other.Clear();
        check(other.Free&&!other.LegacySource&&other.editMore.IsVisible&&!other.legacyLabel.IsVisible&&
          other.input.MaxLength==SceneProgram.FreeLimit&&other.hint.Text.Contains("自由编程"),"Scenes: clearing legacy input restores free authoring");
        other.input.Text=SceneGeneration.Snow+";Get-Process";other.Generate();
        check(other.Current==null&&other.notice.IsVisible&&calls==4,"Scenes: invalid pasted data stays local");
      }
    }
  }
}
#endif
