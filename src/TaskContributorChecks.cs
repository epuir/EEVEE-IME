#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTaskContributors(ModelService client){
      string root=null;
      DemoAgent(false,(r,c)=>root=r,secondAuthor:true);
      const string app="dingtalk.exe";
      string[] people={"林小雨","方河","卢梅","郑清","吴晓"};
      using(var book=new TaskBook(Path.Combine(folder,"contributor-tests"),null)){
        book.Enable(true);
        var p=book.CreateProject("演示工程",new[]{root},true);
        book.CreateProjectTask(p,"徽章商店 update");
        string task=book.Snapshot().Items.Single().Id;
        book.BindTaskWebsite(p,task,"需求","https://example.test/work");
        var site=book.Snapshot().Items.Single().Materials.Single().Id;
        book.SaveTaskSnapshot(p,task,site,"参与人 "+string.Join(" ",people));
        var ct=CancellationToken.None;
        ProjectContext.Agent Agent(bool allowed){
          var options=book.ProjectsForCommand(app).Concat(book.CommandMaterials(app,(a,b,test,token)=>allowed)).ToArray();
          var agent=new ProjectContext.Agent(options,null);
          agent.UseDingTalk(book,null,"找徽章商店相关人员");
          return agent;
        }
        bool Blocked(ProjectContext.Agent agent,string key,string value)=>
          !agent.Call("task_contributors",new Dictionary<string,object>{{key,value}},ct).Ok;
        var deny=Agent(false);
        Assert(!deny.Call("project_sources",new Dictionary<string,object>{{"project","p2"}},ct).Ok&&
          Blocked(deny,"title","update"),"Contributors: declined task cannot be used for history");
        var a=Agent(true);
        Invoke(a,"project_sources","project","p2");
        Assert(Blocked(a,"title","update")&&a.PersonChoices(new[]{"ExampleTester"}).Length==0,
          "Contributors: project menu is not name or task evidence");
        Invoke(a,"read_task_page","page","w1p2");
        Assert(Blocked(a,"file","BadgeShop.ts")&&Blocked(a,"file","h1")&&Blocked(a,"title",""),
          "Contributors: no arbitrary path, forged file handle or unrestricted roster");
        var first=Invoke(a,"task_contributors","title","update");
        Assert(first.Contains("ExampleTester")&&first.Contains("BadgeShop.ts")&&!first.Contains("SecondTester")&&
          !first.Contains(root)&&!first.Contains("@")&&a.SelectedProjects.Length==2&&
          book.ProjectResult(app,null,a.SelectedProjects).Comparison.Length==2,"Contributors: parent history scoped to authorized pair without exposing unrelated authors");
        var old=Invoke(a,"task_contributors","file","h1");
        var result=a.PersonChoices(new[]{"ExampleTester"+CommandChoice.InfoTag+"本单负责人","exampletester","SecondTester","虚构的人","林小雨"});
        Assert(old.Contains("initial")&&result.Length==2&&result[0].Value=="ExampleTester"&&
          result[0].Intro.Contains("历史提交")&&!result[0].Intro.Contains("负责人")&&result[1].Value=="林小雨",
          "Contributors: earlier title via exact path, verified account and local intro only");
        Invoke(a,"project_sources","project","p1");
        Invoke(a,"find_files","name","Island.ts");
        Assert(Invoke(a,"task_contributors","file","f1p1").Contains("SecondTester")&&
          a.PersonChoices(new[]{"SecondTester"}).Length==1,"Contributors: allow verified same-parent file for a different module");
        Assert(book.SetAutoRead(p,task,false)&&!a.Available&&a.PersonChoices(new[]{"ExampleTester"}).Length==0,
          "Contributors: revocation invalidates previous results");
        var original=panel.taskBook;
        var previous=client.TestCodex;
        var picker=panel.TestTaskRead;
        try{
          panel.taskBook=book;
          panel.TestTaskRead=(pr,t,token)=>true;
          client.TestCodex=(role,input,image,token,progress)=>{
            var active=client.TestAgent;
            Invoke(active,"project_sources","project","p2");
            Invoke(active,"read_task_page","page","w1p2");
            Invoke(active,"task_contributors","title","update");
            return Task.FromResult(CommandChoice.PeopleTag+"\n"+CommandChoice.Tag+"\n"+string.Join("\n",people)+"\nExampleTester");
          };
          var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          var packet=await panel.LivePersonRequest("帮我找徽章商店相关的人",chat,ct);
          Assert(packet.StartsWith("~#\t")&&chat.Options.Length==5&&chat.Options.Any(x=>x.Value=="ExampleTester")&&
            chat.Explanation?.Answer?.Contains("ExampleTester")==true&&
            chat.Explanation.Answer.Contains("历史提交")&&people.All(n=>chat.Explanation.Answer.Contains(n)),
            "Contributors: legacy client has five slots and full roster alongside");
          var pages=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,PagedChoices=true};
          var all=await panel.LivePersonRequest("帮我找徽章商店相关的人",pages,ct);
          Assert(all.StartsWith("~#\t")&&pages.Options.Length==people.Length+1&&
            pages.Options.Last().Value=="ExampleTester"&&pages.Options.Last().Intro.Contains("历史提交")&&pages.Explanation==null,
            "Contributors: paged popup keeps everyone selectable, no overflow window needed");
        }finally{panel.taskBook=original;panel.TestTaskRead=picker;client.TestCodex=previous;}
        Assert(book.EditBinding(p,null,GitBinding.From("林小雨","ExampleTester")),"Contributors: verified local binding fixture");
        var mapped=Agent(true);
        Invoke(mapped,"project_sources","project","p2");
        Invoke(mapped,"read_task_page","page","w1p2");
        var evidence=Invoke(mapped,"task_contributors","title","update");
        var person=mapped.PersonChoices(new[]{"林小雨","ExampleTester"}).Single();
        Assert(evidence.Contains("林小雨")&&person.Value=="林小雨"&&person.Label=="本单及历史"&&person.Intro.Contains("历史提交"),
          "Contributors: unique project binding merges an account with an existing participant");
        book.EditBinding(p,null,GitBinding.From("林同学","ExampleTester"));
        var ambiguous=Agent(true);
        Invoke(ambiguous,"project_sources","project","p2");
        Invoke(ambiguous,"read_task_page","page","w1p2");
        Assert(!Invoke(ambiguous,"task_contributors","title","update").Contains("林同学")&&
          ambiguous.PersonChoices(new[]{"林同学","ExampleTester"}).Single().Value=="ExampleTester",
          "Contributors: ambiguous reverse mapping stays an account, never a guessed name");
      }
    }
  }
}
#endif
