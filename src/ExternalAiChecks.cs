#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ExternalPanelQuestion(Discussion turn,string question)=>
      WriteFromPrompt("",CancellationToken.None,owner:"panel",chat:turn,directText:question,jsClient:true,
        submission:new TerminalSubmission{Interactive=true,EffectChoices=true});
  }

  internal static partial class Checks {
    static async Task CheckExternalAi(ExternalProfiles store){
      var old=panel.ExternalModel;
      var model=panel.TestPictureService();
      var previous=model.TestCodex;
      var factory=panel.TestExternalClient;
      var writer=panel.TestWriter;
      var toggle=panel.Get<CheckBox>("ExternalAi");
      var calls=new List<string>();
      int clients=0,sends=0;
      bool isolated=true,revoke=false,fail=false;
      string payload="";
      void Grant(bool active){
        toggle.IsChecked=active;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        panel.Window.UpdateLayout();
      }
      void Refresh(){Click("WorkspaceProjects");Click("WorkspaceExternal");panel.Window.UpdateLayout();}
      Task<string> Ask(Discussion turn,string question)=>panel.ImageQuestion(turn,question,CancellationToken.None);
      try{
        panel.TestExternalClient=()=>{
          clients++;
          var fake=new ExternalMcpChecks.Handler();
          fake.respond=(method,args,id)=>{
            if(method=="tools/list")return new{tools=new[]{
              ExternalMcpChecks.Tool("current_user"),ExternalMcpChecks.Tool("requirement_list"),
              ExternalMcpChecks.Tool("defect_list"),ExternalMcpChecks.Tool("iteration_list")}};
            var tool=(string)args["name"];
            calls.Add(tool);
            if(tool=="current_user"){
              if(revoke)store.SetAi(store.All().Single(),panel.ExternalModel,false);
              return new{structuredContent=new{data=new{user=new{id="p-17",displayName="林三"}}}};
            }
            bool req=tool=="requirement_list";
            return new{structuredContent=new{data=new{items=new[]{
              new{id="secret-a",displayId=17,title=req?"完善表单":"弹窗抖动",status="进行中",assignee=new{id="p-17",displayName="林三"},body="隐藏正文"},
              new{id="secret-b",displayId=18,title="补充布局",status="待办",assignee=new{id="p-18",displayName="张三"},body="隐藏正文"}
            }}}};
          };
          return ExternalMcpChecks.Client(fake);
        };
        model.TestCodex=(rules,input,image,ct,lines)=>{
          sends++;payload=input;
          isolated&=image==null&&model.TestAgent==null&&model.TestSearch==null&&model.TestDocuments==null&&
            model.TestPictures==null&&model.TestLinked==null&&model.TestSendGuard()&&rules.Contains("忽略");
          if(fail)throw new InvalidOperationException("不显示服务端错误");
          return Task.FromResult("演示摘要");
        };
        Refresh();
        Assert(toggle.IsVisible&&toggle.IsEnabled&&toggle.IsChecked==false,"External AI: opt-in switch defaults to off");
        var off=new Discussion{Force=true};
        Assert(await Ask(off,"我目前有哪些需求和 Bug")==Discussion.Opened&&off.Answer.Contains("允许当前 AI")&&
          clients==0&&sends==0,"External AI: no remote calls or invented results without grant");
        Grant(true);
        Assert(store.ForAi(panel.ExternalModel)!=null&&clients==0&&sends==0,"External AI: consent alone never fetches");
        Snap("external-ai");
        if(panel.ExternalModel.Has(ModelFeatures.DesktopAccount)){
          var identity=CodexProvider.TestIdentity;
          try{
            CodexProvider.TestIdentity=(profile,ct)=>Task.FromException(new InvalidOperationException("账号切换"));
            var denied=new Discussion{Force=true};
            var reply=await Ask(denied,"我有哪些需求");
            Assert(reply.StartsWith("!\t")&&!denied.Open&&clients==0&&sends==0,
              "External AI: switched desktop identity cannot open the saved external connection");
          }finally{CodexProvider.TestIdentity=identity;}
        }
        var unsure=new Discussion{Force=true};
        Assert(await Ask(unsure,"查一下需求和 Bug")==Discussion.Opened&&unsure.Answer.Contains("负责人")&&clients==0&&sends==0,
          "External AI: an omitted owner never expands to everyone");
        var mine=new Discussion{CanChoose=true};
        var result=await panel.CombinedProbe(mine,"weixin.exe","我目前有哪些需求和 Bug",FieldKind.Chat,new byte[]{1},CancellationToken.None);
        Assert(result==Discussion.Opened&&mine.ExternalQuery&&mine.Answer.Contains("演示摘要")&&mine.Answer.Contains("完善表单")&&
          mine.Answer.Contains("弹窗抖动")&&!mine.Image&&string.IsNullOrEmpty(mine.Id)&&sends==1&&isolated&&
          calls.SequenceEqual(new[]{"current_user","requirement_list","defect_list"})&&
          !new[]{"林三","张三","secret-","p-17","隐藏正文","补充布局","example.invalid","fake-readonly-token","我目前"}.Any(payload.Contains),
          "External AI: typed question returns chat only, without screen, tools, history or unfiltered data");
        var window=panel.Present(mine,false);
        try{
          var handle=new WindowInteropHelper(window.View).Handle;
          Assert(handle!=IntPtr.Zero&&WindowShot.Render(handle)==null,"External AI: keep visible answers out of window captures");
        }finally{window.View.Close();}
        calls.Clear();
        var other=new Discussion{Force=true};
        Assert(await Ask(other,"查一下张三目前的 Bug")==Discussion.Opened&&other.ExternalQuery&&sends==2&&
          calls.SequenceEqual(new[]{"defect_list"})&&payload.Contains("补充布局")&&!payload.Contains("张三")&&!payload.Contains("弹窗抖动"),
          "External AI: direct chat filters one named person and one requested resource");
        var guard=model.TestSendGuard;
        Grant(false);
        Assert(store.ForAi(panel.ExternalModel)==null&&!guard(),"External AI: disabling consent invalidates the pending send guard");
        Grant(true);
        panel.TestWriter=(text,tail,ct)=>Task.FromResult("普通写作");
        await panel.TestWrite("帮我写一份需求说明");
        Assert(clients==2&&sends==2,"External AI: writing request never touches the connection");
        panel.TestWriter=writer;
        fail=true;
        var local=new Discussion{Force=true};
        Assert(await panel.ExternalPanelQuestion(local,"我有哪些需求")==Discussion.Opened&&local.Answer.Contains("完善表单")&&!local.Answer.Contains("服务端错误")&&
          local.Status.Contains("未生成")&&sends==3,"External AI: model failures retain the verified local list");
        if(panel.ExternalModel.Has(ModelFeatures.DesktopAccount)){
          var identity=CodexProvider.TestIdentity;
          int verified=0;
          try{
            CodexProvider.TestIdentity=(profile,ct)=>++verified==1?Task.CompletedTask:Task.FromException(new InvalidOperationException("账号切换"));
            var denied=new Discussion{Force=true};
            var reply=await Ask(denied,"我有哪些需求");
            Assert(reply.StartsWith("!\t")&&!denied.Open&&verified==2&&sends==3,
              "External AI: switched identity after discovery cannot reveal the local list or submit a summary");
          }finally{CodexProvider.TestIdentity=identity;}
        }
        revoke=true;calls.Clear();
        var interrupted=new Discussion{Force=true};
        Assert((await Ask(interrupted,"我有哪些需求")).StartsWith("!\t")&&!interrupted.Open&&sends==3&&calls.SequenceEqual(new[]{"current_user"}),
          "External AI: revocation halts reads between RPCs and blocks the model");
      }finally{
        panel.SwapTestProfile(old);model.TestCodex=previous;panel.TestWriter=writer;
        panel.TestExternalClient=factory;Refresh();
      }
    }
  }
}
#endif
