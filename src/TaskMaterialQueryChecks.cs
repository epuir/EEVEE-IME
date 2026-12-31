#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskMaterialScope(){
      const string app="code.exe",url="https://inside.example.test/plan?id=913";
      var dir=Directory.CreateDirectory(Path.Combine(folder,"private-scope")).FullName;
      var source=Path.Combine(dir,"Design.md");
      File.WriteAllText(source,"烟花颜色是金色");
      using(var book=new TaskBook(dir,null)){
        string a=book.CreateProject("甲组"),b=book.CreateProject("乙组");
        book.Enable(true);
        book.CreateProjectTask(a,"节庆活动");
        string id=book.Snapshot().Items.Single().Id;
        book.SetCommandProject(id,b,true);
        book.BindTaskWebsite(a,id,"策划案",url);
        book.BindTaskWebsite(b,id,null,url);
        var data=book.Snapshot().Items.Single().Materials;
        string first=data.Single(m=>m.ProjectId==a).Id,second=data.Single(m=>m.ProjectId==b).Id;
        Assert(book.OpenProjectTask(a,id)&&book.PinnedMaterials(app)==null,
          "Material scope: a bookmark alone never becomes a source");
        Assert(book.SaveTaskSnapshot(a,id,first,"开幕时间是周六\n密码：隐藏字段\n"+new string('甲',11000)+"闭幕时间是周日")&&
          book.SaveTaskSnapshot(b,id,second,"乙组专用内容")&&book.BindTaskFiles(a,id,new[]{source},false)&&
          book.Select(id)&&book.PinnedMaterials(app)==null,"Material scope: generic task pin cannot grant access");
        book.OpenProjectTask(a,id);
        var extra=book.PinnedMaterials("unlisted.exe");
        Assert(extra!=null&&book.EnableProjectAllApps(false)&&!extra.Current(),
          "Material scope: restricting software immediately revokes the extra app's pinned material handle");
        var hint=book.PinnedMaterials(app);
        Assert(hint!=null&&book.TypingHint(app,"")?.Files==null&&book.ProjectsForCommand(app).Length==0&&
          book.PinnedMaterials("unlisted.exe")==null,"Material scope: explicit command only, no inherited catalog or typing");
        var agent=new ProjectContext.Agent(new[]{hint},null);
        string role="",input="";
        agent.AttachProjects(ref role,ref input);
        Assert(input.Contains("固定子任务")&&!input.Contains("Design.md")&&!input.Contains("inside.example")&&
          !input.Contains("开幕时间")&&!input.Contains("策划案"),"Material scope: no filenames, URLs or snapshot content in routing prompt");
        string meta=Invoke(agent,"project_sources"),page=Invoke(agent,"read_task_page","page","w1");
        Assert(meta.Contains("Design.md")&&meta.Contains("策划案")&&!meta.Contains("开幕时间")&&!meta.Contains("inside.example")&&
          page.Contains("周六")&&!page.Contains("隐藏字段")&&!page.Contains("周日")&&!page.Contains("乙组")&&
          Invoke(agent,"read_task_page","page","w1","text","闭幕").Contains("周日")&&
          Invoke(agent,"search_text","text","烟花").Contains("金色"),"Material scope: local file and paged, filtered snapshot under one pin");
        var transient=book.ProjectResult(app,book.Hint(app),agent.SelectedProjects);
        var turn=book.Dialogues.Complete(transient,app,"42","","任务单","周六开幕",null,CancellationToken.None);
        book.RememberTurn(turn,transient);
        Assert(book.ForTurn(app,turn)?.Id==transient.Id&&transient.Comparison!=null&&
          !book.Dialogues.Read(book.Hint(app),"42","","任务单").Contains("周六开幕"),
          "Material scope: evidence is kept out of the shared task conversation");
        book.OpenProjectTask(b,id);
        Assert(!agent.Available&&!transient.Current()&&book.ForTurn(app,turn)?.Id!=transient.Id,
          "Material scope: changing project revokes tools and volatile turns even on the same task");
        var next=new ProjectContext.Agent(new[]{book.PinnedMaterials(app)},null);
        string labels=Invoke(next,"project_sources");
        Assert(!labels.Contains("Design.md")&&!labels.Contains("inside.example")&&
          Invoke(next,"read_task_page","page","w1").Contains("乙组")&&
          !next.Call("read_task_page",new Dictionary<string,object>{{"page","w2"}},CancellationToken.None).Ok,
          "Material scope: same page under another project uses only its own snapshot");
        Assert(book.Exclude(app,true)&&book.PinnedMaterials(app)==null&&!next.Available&&book.Exclude(app,false)&&
          book.EnableProject(b,false)&&book.PinnedMaterials(app)==null&&book.EnableProject(b,true)&&
          book.EnableProjectAccess(false)&&book.PinnedMaterials(app)==null&&book.EnableProjectAccess(true)&&
          book.PinnedMaterials(app)!=null&&book.SaveTaskSnapshot(b,id,second,"")&&book.PinnedMaterials(app)==null,
          "Material scope: software, project, global revocation and snapshot clearing");
        var shared=Path.Combine(dir,"Shared.md");
        File.WriteAllText(shared,"公共资料");
        Assert(book.Bind(a,new[]{shared},false)&&book.OpenProjectTask(a,id),"Material scope: a project can also have shared sources");
        var choices=book.ProjectsForCommand(app).Concat(new[]{book.PinnedMaterials(app)}).ToArray();
        var combined=new ProjectContext.Agent(choices,null);
        Assert(Invoke(combined,"project_sources","project","p1").Contains("Shared.md")&&
          !combined.Call("read_task_page",new Dictionary<string,object>{{"page","w1p2"}},CancellationToken.None).Ok&&
          Invoke(combined,"project_sources","project","p2").Contains("w1p2")&&
          Invoke(combined,"read_task_page","page","w1p2").Contains("周六")&&
          book.ProjectResult(app,null,combined.SelectedProjects).Comparison.Length==2,
          "Material scope: switch between the parent and its private sources with separate handles and volatile history");
      }
    }

    static async Task CheckAutomaticMaterials(ModelService client){
      var original=panel.taskBook;
      var previous=client.TestCodex;
      var picker=panel.TestTaskRead;
      const string app="dingtalk.exe",request="帮我找夏日庆典相关的人";
      using(var book=new TaskBook(Path.Combine(folder,"auto-material-command"),null)){
        try{
          panel.taskBook=book;
          book.Enable(true);
          string a=book.CreateProject("演示项目甲"),b=book.CreateProject("演示项目乙");
          book.CreateProjectTask(a,"夏日庆典");
          string id=book.Snapshot().Items.Single().Id;
          book.SetCommandProject(id,b,true);
          foreach(var project in new[]{a,b}){
            book.BindTaskWebsite(project,id,"测试单","https://inside.example.test/brief");
            var site=book.Snapshot().Items.Single().Materials.Single(m=>m.ProjectId==project);
            book.SaveTaskSnapshot(project,id,site.Id,project==a?"参与者 2\n林小雨 方河\n创建者 林小雨":"参与者 叶兰");
          }
          int asked=0;
          bool Confirm(string p,string t,CancellationToken ct){asked++;return p=="演示项目甲"&&t=="夏日庆典";}
          panel.TestTaskRead=Confirm;
          var unlisted=book.CommandMaterials("unlisted.exe",null);
          Assert(unlisted.Length==2&&unlisted.All(t=>t.Files==null&&t.UnlockMaterial(CancellationToken.None)==null)&&
            book.EnableProjectAllApps(false)&&unlisted.All(t=>!t.Current()),
            "Automatic material: all-app access preserves first-read confirmation and revokes pending handles");
          var menu=book.CommandMaterials(app,null);
          string key="p"+(Array.FindIndex(menu,c=>c.MaterialParent==a)+1);
          string other=key=="p1"?"p2":"p1";
          bool clean=true,read=false;
          Assert(menu.Length==2&&menu.All(t=>t.Files==null)&&book.CommandMaterials("unlisted.exe",null).Length==0,
            "Automatic material: only eligible names before confirmation, no source objects or unlisted apps");
          client.TestCodex=(role,input,image,ct,progress)=>{
            var agent=client.TestAgent;
            clean&=role.Contains(CommandChoice.TaskPeople)&&input.Contains("夏日庆典")&&
              !input.Contains("林小雨")&&!input.Contains("叶兰")&&!input.Contains("测试单")&&!input.Contains("inside.example");
            string sources=Invoke(agent,"project_sources","project",key);
            string excerpt=Invoke(agent,"read_task_page","page","w1"+key);
            read=sources.Contains("测试单")&&excerpt.Contains("林小雨")&&!excerpt.Contains("叶兰");
            clean&=!agent.Call("project_sources",new Dictionary<string,object>{{"project",other},{"mode","compare"}},ct).Ok;
            return Task.FromResult(CommandChoice.PeopleTag+"\n"+CommandChoice.Tag+"\n林小雨"+CommandChoice.InfoTag+
              "任务单创建者，也是参与者\n叶兰"+CommandChoice.InfoTag+"其他项目的参与者\n方河"+CommandChoice.InfoTag+
              "任务单列为参与者\n方河\n顾某");
          };
          async Task<bool> Query(){
            var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
            string packet=await panel.LivePersonRequest(request,chat,CancellationToken.None);
            return packet.StartsWith("~#\t")&&chat.Options.Select(o=>o.Value).SequenceEqual(new[]{"林小雨","方河"})&&
              chat.Options.All(o=>o.Intro.Length>0)&&chat.Refill==null&&
              book.ForTurn(app,packet.Split('\t')[1])?.Comparison!=null;
          }
          Assert(await Query()&&read&&clean&&asked==1&&book.AutoReadAllowed(a,id)&&!book.AutoReadAllowed(b,id)&&!book.Snapshot().Pinned,
            "Automatic material: first read asks once, returns evidenced names and intros without pin or filler");
          Assert(await Query()&&clean&&asked==1,"Automatic material: remembered access without reusing private turns in the prompt");
          var old=client.TestAgent;
          Assert(book.SetAutoRead(a,id,false)&&!old.Available&&await Query()&&asked==2,
            "Automatic material: revoke invalidates old tool handles and the next read asks again");
          book.OpenProjectTask(b,id);
          var alongside=book.CommandMaterials(app,null);
          var probe=new ProjectContext.Agent(alongside,null);
          Assert(alongside[0].MaterialParent==b&&alongside[0].Files!=null&&
            Invoke(probe,"project_sources","project","p2").Contains("测试单")&&
            Invoke(probe,"read_task_page","page","w1p2").Contains("林小雨")&&book.Snapshot().PinnedProject==b&&
            !probe.Call("project_sources",new Dictionary<string,object>{{"project","p1"},{"mode","compare"}},CancellationToken.None).Ok,
            "Automatic material: another project remains discoverable without replacing the manual pin or mixing sources");
          book.Select(null);
          book.SetAutoRead(a,id,false);
          var stale=book.CommandMaterials(app,(p,t,still,ct)=>{book.EnableProjectAccess(false);return true;});
          var late=new ProjectContext.Agent(stale,null);
          bool blocked=false;
          try{Invoke(late,"project_sources","project",key);}catch(InvalidOperationException ex){blocked=ex.Message==CodexText.Changed;}
          Assert(blocked&&book.EnableProjectAccess(true)&&!book.AutoReadAllowed(a,id),
            "Automatic material: permission changes during confirmation block stale grants");
        }finally{panel.taskBook=original;panel.TestTaskRead=picker;client.TestCodex=previous;}
      }
    }

    static async Task CheckTaskMaterialRouting(ModelService client){
      const string app="code.exe",question="查一下这份策划案里的入场时间";
      string dir=Path.Combine(folder,"materials-command");
      var original=panel.taskBook;
      var previous=client.TestCodex;
      using(var book=new TaskBook(dir,null)){
        try{
          panel.taskBook=book;
          var project=book.CreateProject("演示项目");
          book.CreateProjectTask(project,"庆典");
          var task=book.Snapshot().Items.Single().Id;
          book.BindTaskWebsite(project,task,"策划案","https://corp.example.test/work/42");
          var site=book.Snapshot().Items.Single().Materials.Single().Id;
          book.SaveTaskSnapshot(project,task,site,"周六上午入场");
          book.Enable(true);
          book.OpenProjectTask(project,task);
          bool exposed=false;
          client.TestCodex=(role,input,image,ct,progress)=>{
            exposed|=input.Contains("周六上午入场")||input.Contains("corp.example")||input.Contains("/work/42");
            var a=client.TestAgent;
            if(a==null)return Task.FromResult("没有已授权资料");
            return Task.FromResult(Invoke(a,"project_sources").Contains("策划案")&&
              Invoke(a,"read_task_page","page","w1","text","入场").Contains("周六上午入场")?"周六上午入场":"未找到");
          };
          var answer=await panel.TestFollow(app,question);
          Assert(answer.EndsWith("周六上午入场")&&!exposed&&book.ForTurn(app,answer.Split('\t')[1])?.Comparison!=null,
            "Material command: only explicit tool invocation retrieves the confirmed plan");
          book.Select(task);
          int asked=0;
          panel.TestTaskRead=(p,t,ct)=>{asked++;return false;};
          client.TestCodex=(role,input,image,ct,progress)=>{
            exposed|=input.Contains("周六上午入场")||input.Contains("corp.example")||input.Contains("/work/42");
            var refused=client.TestAgent.Call("project_sources",null,ct);
            exposed|=refused.Ok||refused.Text.Contains("策划案");
            return Task.FromResult("没有已授权资料");
          };
          try{
            Assert((await panel.TestFollow(app,question)).Contains("未授权读取")&&asked==1&&!exposed,
              "Material command: unpinning cannot resurface the snapshot without approval");
          }finally{panel.TestTaskRead=null;}
        }finally{panel.taskBook=original;client.TestCodex=previous;}
      }
    }
  }
}
#endif
