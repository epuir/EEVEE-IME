#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTaskProviders(){
      string dir=Path.Combine(folder,"task-providers");
      var api=new SimulatedAPI();
      var codex=ModelProfile.Preset(ModelProfile.CodexId);
      var deep=ModelProfile.Preset(1);
      deep.Secret="fake-task-key";deep.Model="deepseek-v4-pro";deep.ShareContext=true;
      var denied=ModelProfile.Preset(1);
      denied.Secret=deep.Secret;denied.Model=deep.Model;
      var open=ModelProfile.Preset(0);
      open.Secret="fake-other-key";open.ShareContext=true;
      var custom=ModelProfile.Preset(2);
      custom.Model="example-model";custom.Base="https://private.example.test/first";custom.ShareContext=true;
      var other=ModelProfile.Preset(2);
      other.Model=custom.Model;other.Base="https://private.example.test/second";other.ShareContext=true;
      int codexCalls=0;
      using(var client=new ModelService(api))
      using(var book=new TaskBook(dir,codex){Service=p=>client}){
        client.TestCodex=(rules,input,image,ct,lines)=>{
          codexCalls++;
          return Task.FromResult("1|旧服务任务|仅供旧服务参考");
        };
        Assert(book.Enable(true)&&book.UseSummary(true)&&book.Create("旧服务任务"),
          "Task providers: encrypted Codex workspace and grants save successfully");
        book.Record("code.exe","整理旧服务的资料");
        await book.Update(true);
        var old=book.Hint("code.exe");
        var history=book.Dialogues;
        Assert(codexCalls==1&&api.calls==0&&old.Summary=="仅供旧服务参考"&&File.Exists(Path.Combine(dir,TaskBook.FileName)),
          "Task providers: Codex keeps its original encrypted library");
        long epoch=book.ModelEpoch;
        book.Record("code.exe","不应跨服务重发的内容");
        book.SetModel(denied);
        Assert(!old.Current()&&book.Dialogues!=history&&!book.NeedsUpdate&&!book.Snapshot().Enabled&&
          !book.Snapshot().CodexSummary&&book.Snapshot().Items.Count==0,
          "Task providers: a new provider has no previous grants, pending inputs, tasks or dialogue");
        Assert(book.Enable(true)&&book.Create("手动任务")&&book.ConfigureTopics(true,true,true),
          "Task providers: manual tasks are available without any API requests");
        book.Record("code.exe","尚未授权的选择");
        await book.ResolveCommand("code.exe","尚未授权的指令",CancellationToken.None);
        await book.Update(true);
        Assert(!book.ContextReady&&!book.ActiveTopics&&book.Hint("code.exe")==null&&api.calls==0&&codexCalls==1,
          "Task providers: configured API and enabled task options still require explicit workspace permission");
        book.SetModel(deep);
        Assert(book.ActiveTopics&&book.Snapshot().Items.Single().Title=="手动任务"&&!book.NeedsUpdate&&book.CodexTargets().Length==0,
          "Task providers: authorizing preserves local edits without replay or access to Codex links");
        book.ObserveCommand("code.exe","过时的指令",epoch);
        bool expired=false;
        try{await book.ResolveCommand("code.exe","过时的指令",CancellationToken.None,epoch:epoch);}
        catch(InvalidOperationException){expired=true;}
        Assert(expired&&!book.NeedsUpdate&&api.calls==0,"Task providers: stale commands are not classified after a switch");
        book.ConfigureTopics(false,false,false);
        book.Record("code.exe","旧浏览器异步完成的选择",epoch);
        Assert(!book.NeedsUpdate,"Task providers: stale browser learning cannot enter a newly selected workspace");
        api.forced="1|手动任务|安排跨部门评审";
        book.Record("code.exe","确认评审安排");
        await book.Update(true);
        Assert(api.calls==1&&api.url==deep.Endpoint()&&api.key==deep.Secret&&api.body.Contains(deep.Model)&&
          api.body.Contains("确认评审安排")&&!api.body.Contains("旧服务")&&!api.body.Contains("尚未授权")&&
          book.Hint("code.exe")?.Summary=="安排跨部门评审",
          "Task providers: an authorized summary uses the selected DeepSeek model and only its own data");
        book.ConfigureTopics(true,true,true);
        api.forced="[{\"inputs\":[1],\"task\":0,\"title\":\"旅行计划\",\"summary\":\"研究旅行路线\",\"related\":[]}]";
        var topic=await book.ResolveCommand("code.exe","研究下次旅行路线",CancellationToken.None);
        Assert(api.calls==2&&api.body.Contains("研究下次旅行路线")&&topic?.Title=="旅行计划",
          "Task providers: explicit command classification uses the same API");
        var file=Path.Combine(dir,"review.md");
        File.WriteAllText(file,"仅限项目查询的正文");
        string project=book.CreateProject("准备资料",new[]{file},false);
        Assert(book.CreateProjectTask(project,"审核任务"),"Task providers: create an API project");
        var task=book.Snapshot().Items.Single(t=>t.Title=="审核任务").Id;
        Assert(book.BindTaskWebsite(project,task,"审核页面","https://example.test/review"),"Task providers: reviewed website");
        var site=book.Snapshot().Items.Single(t=>t.Id==task).Materials.Single().Id;
        var images=Enumerable.Range(1,TaskMaterial.MaxPictures).Select(i=>SnapshotTestJpeg((byte)(i*25))).ToArray();
        Assert(book.SaveTaskSnapshot(project,task,site,"审核图片内容",images)&&book.SetAutoRead(project,task,true)&&
          book.SetBriefAllowed(project,task,true),"Task providers: separate project and automatic snapshot grants");
        var time=book.Snapshot().Items.Single(t=>t.Id==task).Materials.Single().Captured;
        Task<TaskBrief> Generate()=>TaskBrief.Generate(book,project,task,site,time,false,client,deep,book.ModelEpoch,CancellationToken.None);
        var material=book.CommandMaterials("code.exe",null).Single();
        var source=book.ProjectsForCommand("code.exe").Single();
        Assert(material.Current()&&source.Current()&&!book.CommandMaterials("other.exe",null).Any()&&!book.ProjectsForCommand("other.exe").Any(),
          "Task providers: all-app topic matching never gives another application access to project files");
        book.SetModel(denied);
        bool blocked=false;
        try{await Generate();}catch(TaskBrief.Failure){blocked=true;}
        Assert(blocked&&api.calls==2&&!material.Current()&&!source.Current()&&!book.CommandMaterials("code.exe",null).Any()&&
          !book.ProjectsForCommand("code.exe").Any(),
          "Task providers: disabling workspace access stops previous material handles and automatic summary consent");
        book.SetModel(deep);
        string sample=new JavaScriptSerializer().Serialize(new{Goal="审核图片",Progress="待审核",Risks="未说明",Next="确认图片",People=Array.Empty<object>()});
        bool picture=false,text=false;
        api.onBody=body=>{
          if(body.Contains("image_url")){
            picture=body.Contains("deepseek-flash")&&!body.Contains("仅限项目查询的正文")&&
              images.All(jpeg=>body.Contains(Convert.ToBase64String(jpeg)));
            api.forced="画面显示待审核的图片。";
          }else{
            text=body.Contains(deep.Model)&&body.Contains("审核图片内容")&&body.Contains("画面显示待审核的图片");
            api.forced=sample;
          }
        };
        var brief=await Generate();
        Assert(picture&&text&&api.calls==4&&brief.ImageCount==images.Length&&book.ReadBrief(project,task,site,time)?.Goal=="审核图片",
          "Task providers: approved snapshot reaches Flash then Pro without disclosing images to the text model");
        api.onBody=body=>{api.forced="画面显示待审核的图片。";book.SetModel(open);};
        blocked=false;
        try{await Generate();}catch(Exception e)when(e is TaskBrief.Failure||e is InvalidOperationException||e is OperationCanceledException){blocked=true;}
        Assert(blocked&&api.calls==5&&book.Snapshot().Projects.Count==0&&!book.BriefAllowed(project,task)&&!book.AutoReadAllowed(project,task),
          "Task providers: switching after image extraction prevents the second request and any grant transfer");
        api.onBody=null;
        Assert(book.Enable(true)&&book.UseSummary(true),"Task providers: enable OpenAI summary");
        api.forced="0|绘画入门|准备绘画工具";
        book.Record("code.exe","整理绘画用具清单");
        await book.Update(true);
        Assert(api.calls==6&&api.url==open.Endpoint()&&api.body.Contains(open.Model)&&!api.body.Contains("手动任务")&&
          book.Hint("code.exe")?.Title=="绘画入门","Task providers: OpenAI uses an independent workspace and the selected model");
        book.SetModel(custom);
        Assert(book.Enable(true)&&book.UseSummary(true)&&book.Create("定制接口"),"Task providers: enable compatible API summary");
        api.forced="1|定制接口|过时的整理结果";
        api.onBody=body=>book.SetModel(other);
        book.Record("code.exe","更换兼容接口前的请求");
        await book.Update(true);
        Assert(api.calls==7&&api.url==custom.Endpoint()&&api.body.Contains(custom.Model)&&book.Snapshot().Items.Count==0,
          "Task providers: different paths on the same compatible API host are separate recipients");
        book.SetModel(custom);
        Assert(book.Snapshot().Items.Single().Summary==""&&!book.NeedsUpdate,
          "Task providers: an in-flight summary cannot publish after switching endpoints");
        book.SetModel(deep);
        Assert(book.BriefAllowed(project,task)&&book.AutoReadAllowed(project,task)&&book.ReadBrief(project,task,site,time)?.Created==brief.Created,
          "Task providers: returning to DeepSeek restores only that workspace and its original snapshot");
        book.SetModel(codex);
        Assert(codexCalls==1&&book.Snapshot().Items.Single().Title=="旧服务任务"&&!book.NeedsUpdate,
          "Task providers: API requests never invoke a Codex fallback or replace its tasks");
      }
    }
  }
}
#endif
