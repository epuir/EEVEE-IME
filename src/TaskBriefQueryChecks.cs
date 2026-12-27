#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskBriefQueries(){
      const string app="dingtalk.exe";
      using(var book=new TaskBook(Path.Combine(folder,"brief-queries"),null)){
        string project=book.CreateProject("演示团队");
        book.CreateProjectTask(project,"春日活动");
        string task=book.Snapshot().Items.Single().Id;
        book.BindTaskWebsite(project,task,"活动单","https://inside.example.test/item");
        TaskMaterial Site()=>book.Snapshot().Items.Single().Materials.Single();
        string site=Site().Id;
        var brief=new TaskBrief{Goal="完成花园入口",Progress="界面已交付",Risks="尚未核对联调时间",
          Next="建议联系顾云核对",Created=DateTime.UtcNow.Ticks,ImageCount=0,
          People=new[]{new TaskBriefPerson{Name="林小雨",Note="创建了活动单"}}};
        Assert(book.SaveTaskSnapshot(project,task,site,"内部原文标记\n创建者 林小雨\n参与者 顾云")&&
          book.SetBriefAllowed(project,task,true)&&book.SaveBrief(project,task,site,Site().Captured,brief)&&
          !book.AutoReadAllowed(project,task),"Brief tools: generation permission is independent of command access");
        ProjectContext.Agent Agent(bool allow)=>new ProjectContext.Agent(
          book.CommandMaterials(app,(p,t,current,ct)=>allow&&current()),null);
        ProjectContext.Agent.Output Read(ProjectContext.Agent agent,string key="w1")=>
          agent.Call("read_task_brief",new Dictionary<string,object>{{"page",key}},CancellationToken.None);
        var denied=Agent(false);
        string rules="",menu="";
        denied.AttachProjects(ref rules,ref menu);
        Assert(rules.Contains("read_task_brief")&&!menu.Contains("hasBrief")&&!menu.Contains("活动单")&&
          !menu.Contains(brief.Goal)&&!Read(denied).Ok&&!denied.Call("project_sources",null,CancellationToken.None).Ok&&
          !Read(denied).Ok&&denied.SelectedProject==null,"Brief tools: no page, summary or permission bypass on denial");
        var agent=Agent(true);
        string listing=Invoke(agent,"project_sources");
        Assert(listing.Contains("\"hasBrief\":true")&&!listing.Contains(brief.Goal)&&!listing.Contains("林小雨")&&
          !listing.Contains("内部原文标记")&&!Read(agent,"w2").Ok,"Brief tools: list availability only, reject unknown pages");
        var result=Read(agent);
        Assert(result.Ok&&result.Picture==null&&result.Text.Contains(brief.Goal)&&result.Text.Contains(brief.Progress)&&
          result.Text.Contains(brief.Risks)&&result.Text.Contains(brief.Next)&&result.Text.Contains("林小雨")&&
          !result.Text.Contains("内部原文标记")&&!result.Text.Contains("inside.example")&&agent.Evidence.Contains("快照摘要")&&
          !agent.Trace.Contains("read_task_page")&&!agent.Trace.Contains("read_task_image"),
          "Brief tools: reuse structured summary without resending the original or images");
        string[] names={"林小雨","小雨","顾云"};
        Assert(agent.PersonChoices(names).Single().Value=="林小雨"&&
          Invoke(agent,"read_task_page","page","w1").Contains("内部原文标记")&&
          agent.PersonChoices(names).Any(r=>r.Value=="顾云"),
          "Brief tools: only exact roster names count before a separate original-text check");
        Assert(book.SetAutoRead(project,task,false)&&!agent.Available&&book.BriefAllowed(project,task),
          "Brief tools: revocation invalidates access while auto summary stays enabled");
        book.SaveTaskSnapshot(project,task,site,"替换后的原文");
        var fresh=Agent(true);
        Assert(Invoke(fresh,"project_sources").Contains("\"hasBrief\":false")&&!Read(fresh).Ok&&
          Invoke(fresh,"read_task_page","page","w1").Contains("替换后的原文"),
          "Brief tools: missing or replaced summary falls back to the current page");
      }
    }
  }
}
#endif
