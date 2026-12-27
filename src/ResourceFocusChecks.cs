#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckResourceFocus(ModelService client){
      const string app="cocoscreator.exe",purpose="预制体搜索",prompt="夏日庆典";
      var oldBook=panel.taskBook;var oldConfirm=panel.TestTaskRead;var oldModel=client.TestCodex;
      string dir=Path.Combine(folder,"task-assets");
      Directory.CreateDirectory(Path.Combine(dir,"Item"));
      foreach(var name in new[]{"FestivalPanel","FestivalPop","Item/PrizeRow"})
        File.WriteAllText(Path.Combine(dir,name+".prefab"),"{}");
      File.WriteAllText(Path.Combine(dir,"WrongType.ts"),"");
      using(var book=new TaskBook(Path.Combine(folder,"asset-focus"),null)){
        try{
          panel.taskBook=book;
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{app});
          var project=book.CreateProject("演示",new[]{dir},true);
          book.CreateProjectTask(project,prompt+"修改领奖入口");
          string task=book.Snapshot().Items.Single().Id;
          book.BindTaskWebsite(project,task,"内部单","https://example.test/item");
          TaskMaterial Page()=>book.Snapshot().Items.Single().Materials.Single();
          var brief=new TaskBrief{Goal="修复领取按钮",Progress="布局已改",Risks="需要联调",
            Next="联系顾云",Created=DateTime.UtcNow.Ticks,
            People=new[]{new TaskBriefPerson{Name="林小雨",Note="创建人"}}};
          Assert(book.SaveTaskSnapshot(project,task,Page().Id,"内网原文")&&
            book.SaveBrief(project,task,Page().Id,Page().Captured,brief),"Task ranking: saved sample brief");
          int asks=0;
          var ct=CancellationToken.None;
          string menu="";
          ProjectContext.Agent Agent(bool allow){
            var options=book.ProjectsForCommand(app).Concat(book.CommandMaterials(app,(a,b,f,c)=>{asks++;return allow;})).ToArray();
            var agent=new ProjectContext.Agent(options,null);
            string role="",input="";
            agent.AttachProjects(ref role,ref input);
            agent.EnableResourceFocus(ref role,ref input);
            menu=input;
            return agent;
          }
          bool Denied(ProjectContext.Agent a,string p,string sub)=>!a.Call("project_sources",
            new Dictionary<string,object>{{"project",p},{"focus",sub}},ct).Ok;
          var denied=Agent(false);
          Assert(Denied(denied,"p2","p1")&&asks==0&&Denied(denied,"p1","p2")&&asks==1&&
            denied.MaterialDeclined&&!denied.HasLookupFocus()&&!book.AutoReadAllowed(project,task),
            "Task ranking: validate both handles before consent and respect refusal");
          var lines=new[]{"主界面 | FestivalPanel","弹窗 | FestivalPop","★领奖行 | PrizeRow"+CommandChoice.InfoTag+"检查这里的领奖按钮。",
            "无效 | Missing","脚本 | WrongType"};
          var plain=Agent(true);
          Invoke(plain,"project_sources","project","p1");
          Assert(plain.LookupChoices(lines,purpose,prompt,false,ct).First().Value=="FestivalPanel"&&asks==1,
            "Task ranking: no implicit task access or promotion from unverified markers");
          panel.TestTaskRead=(p,t,c)=>{asks++;return true;};
          bool scoped=false;
          client.TestCodex=(role,input,image,token,update)=>{
            var agent=client.TestAgent;
            string data=Invoke(agent,"project_sources","project","p1","focus","p2");
            scoped=role.Contains("focus")&&input.Contains(prompt)&&!input.Contains(brief.Goal)&&image!=null&&
              data.Contains(brief.Goal)&&data.Contains(brief.Progress)&&!data.Contains("内网原文")&&
              !data.Contains("林小雨")&&!data.Contains("顾云")&&agent.HasLookupFocus()&&
              Invoke(agent,"find_files","name","PrizeRow").Contains("PrizeRow.prefab");
            return Task.FromResult("[[EEVEE_FIELD:"+purpose+"]]\n"+CommandChoice.Tag+"\n"+string.Join("\n",lines));
          };
          var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          string result=await panel.RouteTest(chat,prompt,FieldKind.Text,"test-focus",new byte[]{1,2,3});
          Assert(scoped&&asks==2&&result.StartsWith("~#\t")&&!result.Contains("★")&&
            chat.Options.Select(c=>c.Value).SequenceEqual(new[]{"PrizeRow","FestivalPanel","FestivalPop"})&&
            chat.Options[0].Intro.Contains("领奖按钮")&&chat.Options[0].Label=="领奖行",
            "Task ranking: screenshot routing prioritizes verified nested assets and keeps captions");
          var family=Enumerable.Range(1,14).Select(i=>"Shell"+i+"Panel").ToArray();
          foreach(string member in family)File.WriteAllText(Path.Combine(dir,member+".prefab"),"{}");
          var pagedAssets=Agent(true);
          Invoke(pagedAssets,"project_sources","project","p1","focus","p2");
          var grouped=family.Select((item,i)=>(i==11?"★":"")+"入口 | "+item+CommandChoice.InfoTag+"入口用途"+i).ToArray();
          var ordered=pagedAssets.LookupChoices(grouped,purpose,prompt,false,ct);
          Assert(ordered.Length==14&&ordered[0].Value==family[11]&&ordered[5].Value==family[4]&&
            ordered[13].Intro=="入口用途13"&&pagedAssets.LookupChoices(new[]{family[0]},purpose,prompt,false,ct).Length>5,
            "Task ranking: preserve verified resources across pages, including matching siblings and a late priority");
          var a=Agent(true);
          Invoke(a,"project_sources","project","p1");
          Invoke(a,"find_files","name","Festival");
          Invoke(a,"project_sources","project","p2");
          Invoke(a,"read_task_brief","page","w1p2");
          Assert(a.LookupChoices(lines,purpose,prompt,false,ct).First().Value=="PrizeRow"&&asks==2&&
            a.LookupChoices(lines,purpose,prompt+"主界面",true,ct).Single().Value=="FestivalPanel"&&
            a.LookupChoices(lines,purpose,prompt,false,ct,false).First().Value=="FestivalPanel",
            "Task ranking: restore same project after reading a brief last, keep exact and refill order");
          Assert(book.SetAutoRead(project,task,false)&&!a.Available&&a.LookupChoices(lines,purpose,prompt,false,ct).Length==0,
            "Task ranking: revocation invalidates the prior lookup");
          string other=book.CreateProject("另一项目",new[]{dir},true);
          var parents=book.ProjectsForCommand(app);
          string key="p"+(Array.FindIndex(parents,p=>p.Id==other)+1);
          Assert(parents.Length==2&&Denied(Agent(true),key,"p3")&&asks==2,
            "Task ranking: unrelated parent cannot trigger a private task read");
          Assert(book.OpenProjectTask(project,task),"Task ranking: pin sample in its project");
          var pinned=Agent(false);
          var owner="p"+(Array.FindIndex(book.ProjectsForCommand(app),p=>p.Id==project)+1);
          var pinnedData=Invoke(pinned,"project_sources","project",owner,"focus","p3");
          Assert(menu.Contains("已固定")&&pinnedData.Contains(brief.Goal)&&asks==2&&
            pinned.LookupChoices(new[]{"★假条目 | Missing","主界面 | FestivalPanel","弹窗 | FestivalPop"},
              purpose,prompt,false,ct).First().Value=="FestivalPanel",
            "Task ranking: pinned pair needs no repeat confirmation, missing priorities never become candidates");
        }finally{panel.taskBook=oldBook;panel.TestTaskRead=oldConfirm;client.TestCodex=oldModel;}
      }
    }
  }
}
#endif
