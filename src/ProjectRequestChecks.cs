#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ExplorerTest(Discussion chat,string text,FieldKind field)=>
      WriteFromPrompt("i\t"+text+"\t\ts",CancellationToken.None,appName:"explorer.exe",owner:"831",field:field,chat:chat);
  }
  internal static partial class Checks {
    static async Task CheckProjectProviders(){
      const string file="SpringRewards.csv";
      const string q="星河寻灯相关的表";
      const string result=CommandChoice.Tag+"\n不存在 | Fake.xlsx\n活动 | SpringRewards\nlonggong";
      foreach(int id in ModelProfile.Providers){
        var writer=ModelProfile.Preset(id);
        writer.ShareContext=writer.Codex();
        if(!writer.Codex())writer.Secret="mock-api-key";
        if(writer.Aioa)writer.AioaModelId="workspace-model";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="workspace-test";writer.Base="https://workspace.example.test/v1";}
        var root=Path.Combine(folder,"provider-lookup-"+id);
        var dir=Directory.CreateDirectory(Path.Combine(root,"Configs")).FullName;
        File.WriteAllText(Path.Combine(dir,file),"活动,奖励\n星河寻灯,5");
        var api=new SimulatedAPI();
        using(var client=new ModelService(api))
        using(var book=new TaskBook(root,writer)){
          bool hit=false;int calls=0;
          api.onBody=body=>{
            hit=body.Contains(file);
            api.forced=result;
          };
          client.TestCodex=(rules,input,image,ct,stream)=>{
            calls++;
            hit=input.Contains(file);
            return Task.FromResult(result);
          };
          book.CreateProject("测试配置",new[]{dir},true);
          await panel.WithWritingModel(writer,client,book,async ()=>{
            Discussion Card()=>new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,InteractiveApi=true};
            var wire=await panel.ExplorerTest(Card(),q,FieldKind.Search);
            Assert(hit&&wire.Contains("\t已查项目 · ")&&wire.EndsWith("\t"+file)&&!wire.Contains("Fake")&&
              (writer.Codex()?calls==1&&api.calls==0:calls==0&&api.calls==1&&api.body.Contains(writer.DisplayModel)),
              "Workspace: only the selected model returns a verified table for "+writer.Name()+" "+wire.Substring(0,Math.Min(84,wire.Length)));
            File.WriteAllText(Path.Combine(dir,file),"另一活动,7");
            var missed=await panel.ExplorerTest(Card(),q,FieldKind.Text);
            Assert(missed.StartsWith("!\t已查无匹配")&&!missed.Contains(file)&&!missed.Contains("longgong"),
              "Workspace: previous answer cannot stand in for a project read on "+writer.Name());
          });
        }
      }
    }

    static async Task CheckExplorerQueries(ModelService client){
      CheckProjectSpreadsheet();
      await CheckProjectIndex();
      var saved=panel.taskBook;
      var previous=client.TestCodex;
      const string prompt="查找项目里的活动配置表",file="EventPrize.xlsx",other="RewardList.csv";
      string store=Path.Combine(folder,"explorer-query");
      string root=Directory.CreateDirectory(Path.Combine(store,"Configs")).FullName;
      SampleTable(Path.Combine(root,file),"42");
      File.WriteAllText(Path.Combine(root,other),"id,活动\n1,星河寻灯");
      File.WriteAllText(Path.Combine(root,"Wrong.ts"),"export class Wrong {}");
      using(var book=new TaskBook(store,null)){
        try{
          panel.taskBook=book;
          var id=book.CreateProject("配置资料",new[]{root},true);
          Assert(id!=null&&book.ProjectsForCommand("explorer.exe").Length==1,"Explorer: default permission works without enabling memory");
          int calls=0;
          string action="skip";
          client.TestCodex=(role,body,image,ct,update)=>{
            calls++;
            var a=client.TestAgent;
            if(action=="write")return Task.FromResult("新的活动名");
            Assert(a!=null&&role.Contains(ProjectRequest.FileRules),"Explorer: shared file verification rules");
            if(action=="list")Invoke(a,"project_sources");
            if(action=="miss")Invoke(a,"find_files","name","NonexistentFile");
            if(action=="broken")a.Call("read_file",new Dictionary<string,object>{{"file","f999"}},ct);
            if(action=="hit"||action=="stale"||action=="invent"){
              Invoke(a,"find_files","name","EventPrize");
              Invoke(a,"search_text","text","星河寻灯");
              Invoke(a,"find_files","name","Wrong");
              if(action=="stale")book.EnableProjectAllApps(false);
              if(action!="invent")return Task.FromResult("[[EEVEE_FIELD:文件搜索]]\n"+CommandChoice.Tag+
                "\n表一 | eventprize\nWrong.ts\n猜测 | tanbao\nRewardList.csv"+CommandChoice.InfoTag+"推测内容\nMissing.xlsx");
            }
            return Task.FromResult(CommandChoice.Tag+"\ntanbao\nlonggong\nImaginary.xlsx");
          };
          foreach(string mode in new[]{"skip","list","miss","broken","invent"}){
            action=mode;
            var chat=new Discussion{CanChoose=true,StreamChoices=true};
            var reply=await panel.ExplorerTest(chat,prompt,FieldKind.Text);
            string status=mode=="skip"?"未查项目":mode=="list"?"仅查来源":mode=="broken"?"项目查询失败":mode=="miss"?"已查无匹配":"已查项目";
            Assert(reply.StartsWith("!\t"+status)&&!reply.Contains("tanbao")&&chat.Options==null&&chat.Refill==null,
              "Explorer: "+mode+" cannot offer guesses or start a refill");
          }
          action="hit";
          var menu=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          var wire=await panel.ExplorerTest(menu,prompt,FieldKind.Search);
          Assert(wire.Contains("\t已查项目 · ")&&menu.Options.Select(p=>p.Value).SequenceEqual(new[]{file,other})&&
            !wire.Contains("推测")&&menu.Refill==null&&calls==6,"Explorer: only actual table hits, no guessed labels or refill");
          action="write";
          Assert((await panel.ExplorerTest(new Discussion{CanChoose=true},"给新文件夹起名",FieldKind.Text)).Contains("\t未查项目 · "),
            "Explorer: creative requests stay available and indicate no read");
          action="stale";
          Assert((await panel.ExplorerTest(new Discussion{CanChoose=true},prompt,FieldKind.Search)).StartsWith("!\t"),
            "Explorer: revoke during query suppresses delivery");
          int previousCalls=calls;
          var denied=await panel.ExplorerTest(new Discussion{CanChoose=true},prompt,FieldKind.Text);
          Assert(denied.StartsWith("!\t未查项目")&&denied.Contains("未获项目权限")&&calls==previousCalls,
            "Explorer: restricted caller gets a reason without sending the question to the answer model");
          Assert(!ProjectRequest.Files("explorer.exe",FieldKind.Search,"kind:picture")&&
            !ProjectRequest.Files("explorer.exe",FieldKind.Search,"帮我给配置表起名")&&
            !ProjectRequest.Files("explorer.exe",FieldKind.Search,"春节相关的表情")&&
            !ProjectRequest.Files("explorer.exe",FieldKind.Search,"昨天修改的文档"),
            "Explorer: regular search syntax, emoji and new names do not require a project");
          book.EnableProjectAllApps(true);
          client.TestCodex=(role,input,image,ct,update)=>Task.FromResult("[[EEVEE_FIELD:文件搜索]]\n"+CommandChoice.Tag+"\nGhost.xlsx\nMissing.xlsx");
          Assert((await panel.ExplorerTest(new Discussion{CanChoose=true},"看看已有资料",FieldKind.Search)).StartsWith("!\t未查项目"),
            "Explorer: an ungrounded file field cannot fall back to keyword choices");
          bool consult=false;
          client.TestCodex=(role,input,image,ct,update)=>{
            if(consult)Invoke(client.TestAgent,"find_files","name","EventPrize");
            return Task.FromResult("项目里有 EventPrize.xlsx。");
          };
          var discussion=new Discussion{Force=true,CanChoose=true};
          Assert((await panel.ExplorerTest(discussion,"当前项目里有哪些配置表",FieldKind.Text)).StartsWith("!\t未查项目")&&
            !discussion.Open,"Workspace: explicit project fact request cannot return unsupported chat prose");
          consult=true;
          Assert(await panel.ExplorerTest(discussion,"当前项目里有哪些配置表",FieldKind.Text)==Discussion.Opened&&
            discussion.Status.StartsWith("已查项目")&&discussion.Answer.Contains(file),
            "Workspace: verified chat shows the current read state separately from the answer");
        }finally{panel.taskBook=saved;client.TestCodex=previous;}
      }
    }
  }
}
#endif
