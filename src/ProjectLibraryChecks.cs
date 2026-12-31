#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckProjectTasks(){
      string dir=Path.Combine(folder,"project-tasks");
      string first,second,original,child;
      using(var book=new TaskBook(dir,null)){
        first=book.CreateProject("客户端");
        second=book.CreateProject("服务端");
        Assert(book.EnableProject(first,false)&&book.CreateProjectTask(first,"  整理资源  "),
          "Project tasks: create a linked task without enabling project access");
        var start=book.Snapshot();
        var row=start.Items.Single();
        child=row.Id;
        Assert(row.Title=="整理资源"&&row.CommandProjects.Single()==first&&!row.Files.Any()&&
          !start.Pinned&&start.Active==null&&!start.Enabled&&!start.Projects.First().AvailableForCommands,
          "Project tasks: preserve auto selection, memory and query permissions");
        Assert(!book.CreateProjectTask(null,"无项目")&&!book.CreateProjectTask(child,"无项目")&&
          !book.CreateProjectTask(first,"  ")&&!book.CreateProjectTask(second,"整理资源")&&
          !book.CreateProjectTask(first,new string('名',33))&&!book.CreateProjectTask(first,"验证码")&&
          book.Snapshot().Items.Count==1,"Project tasks: invalid names, duplicate titles and stale project IDs leave no orphans");
        Assert(book.Create("当前任务"),"Project tasks: pin a separate task");
        original=book.Snapshot().Active;
        Assert(book.CreateProjectTask(second,"核对接口")&&book.SetCommandProject(child,second,true)&&
          book.SetCommandProject(child,second,true)&&!book.Select(second),
          "Project tasks: share a task across projects without duplicate links or opening a project ID");
      }
      using(var book=new TaskBook(dir,null)){
        var state=book.Snapshot();
        Assert(state.Pinned&&state.Active==original&&state.Items.Count==3&&
          state.Items.Single(t=>t.Id==child).CommandProjects.SequenceEqual(new[]{first,second})&&
          state.Items.Single(t=>t.Id==original).CommandProjects.Length==0,
          "Project tasks: creating and associating survives restart without changing the pinned task");
        Assert(book.Select(child)&&book.SetCommandProject(child,first,false),"Project tasks: open and unlink from one project");
      }
      using(var book=new TaskBook(dir,null)){
        var state=book.Snapshot();
        var row=state.Items.Single(t=>t.Id==child);
        Assert(state.Pinned&&state.Active==child&&row.CommandProjects.Single()==second&&row.IgnoredProjects.Single()==first&&
          state.Items.Single(t=>t.Title=="核对接口").CommandProjects.Single()==second&&state.Projects.Count==2,
          "Project tasks: opening persists and unlinking keeps the task and other project links");
      }
    }
    static void CheckLibraryMigration(){
      CheckProjectTasks();
      CheckTaskWebsites();
      CheckTaskMaterials();
      CheckTaskMaterialScope();
      const string app="code.exe";
      string dir=Directory.CreateDirectory(Path.Combine(folder,"old-book")).FullName;
      string file=Path.Combine(dir,"original.ts");
      File.WriteAllText(file,"export const legacy=42;");
      var oldId=Guid.NewGuid().ToString("N");
      var inactive=Guid.NewGuid().ToString("N");
      var legacy=new{Enabled=true,Pinned=true,Active=oldId,Apps=new[]{app,"dingtalk.exe"},Excluded=new[]{"blocked.exe"},Items=new[]{
        new{Id=oldId,Title="旧项目",Summary="旧任务",Files=new[]{new{Path=file,Folder=false}},GitNames=new[]{GitBinding.From("陈星河","DemoAuthor")}},
        new{Id=inactive,Title="未选择",Summary="",Files=new[]{new{Path=dir,Folder=true}},GitNames=Array.Empty<GitBinding>()}}};
      var path=Path.Combine(dir,TaskBook.FileName);
      var raw=ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(legacy)),null,DataProtectionScope.CurrentUser);
      File.WriteAllBytes(path,raw);
      string id;
      using(var book=new TaskBook(dir,null)){
        var state=book.Snapshot();
        Assert(state.Items.Count==2&&state.Projects.Count==2&&state.Items.All(t=>t.Files.Count==0&&t.GitNames.Count==0)&&
          state.Active==oldId&&state.Items[0].Summary=="旧任务"&&File.ReadAllBytes(path).SequenceEqual(raw),
          "Library migration: original task, permissions and encrypted file preserved on open");
        var p=book.ProjectsForCommand(app).Single();
        id=p.Id;
        Assert(id!=oldId&&p.ProjectPreferred&&book.FindBinding(p,"陈星河",out _)?.Account=="DemoAuthor"&&
          state.ProjectAllApps&&book.ProjectsForCommand("excel.exe").Single().Id==id&&!state.Projects.Last().AvailableForCommands&&
          !book.ProjectsForCommand("blocked.exe").Any()&&!book.ProjectsForCommand(null).Any()&&!book.ProjectsForCommand("invalid").Any(),
          "Library migration: queries default on only for recognized, non-excluded apps and enabled projects");
        const string caller="explorer.exe";
        var source=book.ProjectsForCommand(caller).Single();
        var follow=book.ProjectResult(caller,null,new[]{source});
        var turn=book.Dialogues.Complete(follow,caller,"82","","查询配置","已找到文件",null,CancellationToken.None);
        book.RememberTurn(turn,follow);
        Assert(!book.CanRemember(caller)&&follow.Apps.SequenceEqual(new[]{caller})&&
          book.Dialogues.Read(book.ForTurn(caller,turn),"82",turn,"继续").Contains("已找到文件")&&
          !book.Dialogues.Read(book.ForTurn(app,turn),"82","","查询配置").Contains("已找到文件"),
          "Library: an unlisted app may follow its own temporary query without sharing project history");
        Assert(book.EnableProjectAllApps(false)&&!source.Current()&&!follow.Current()&&!book.ProjectsForCommand(caller).Any()&&
          book.ForTurn(caller,turn)==null&&book.ProjectUnavailable(caller).Contains("未获项目权限"),
          "Library: switching back to the allowlist revokes Explorer and its pending query");
      }
      using(var book=new TaskBook(dir,null)){
        Assert(!book.Snapshot().ProjectAllApps&&!book.ProjectsForCommand("explorer.exe").Any()&&book.EnableProjectAllApps(true)&&
          book.ProjectsForCommand("explorer.exe").Single().Id==id&&!book.ProjectsForCommand("blocked.exe").Any(),
          "Library: restricted scope survives restart and enabling all apps preserves exclusions");
        var current=book.ProjectsForCommand(app).Single();
        Assert(current.Id==id&&book.Select(null)&&!current.Current()&&book.ProjectsForCommand(app).Single().Id==id&&
          book.Delete(oldId)&&book.RenameProject(id,"资料库甲")&&File.Exists(file),"Library: unpin and delete task without deleting data");
        Assert(book.Enable(false)&&book.Hint(app)==null&&book.ProjectsForCommand(app).Single().Id==id&&
          book.Exclude(app,true)&&!book.ProjectsForCommand(app).Any()&&book.Exclude(app,false),
          "Library: master permission and app exclusions work independently of task memory");
      }
      using(var book=new TaskBook(dir,null)){
        var p=book.ProjectsForCommand(app).Single();
        Assert(p.Id==id&&p.Title=="资料库甲"&&book.FindBinding(p,"陈星河",out _)?.Account=="DemoAuthor"&&
          !Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("DemoAuthor"),
          "Library: stable encrypted migration and author binding after task removal and restart");
        var ephemeral=book.ProjectResult(app,null,new[]{p});
        var entry=book.Dialogues.Complete(ephemeral,app,"101","","查脚本","旧版样例",null,CancellationToken.None);
        book.RememberTurn(entry,ephemeral);
        Assert(ephemeral.Comparison.Length==1&&book.ForTurn(app,entry)?.Id==ephemeral.Id&&
          !Directory.GetFiles(dir,"dialogue-*.dat").Any(),"Library: no persistent project dialogue while task memory is off");
        Assert(book.Enable(true)&&book.Create("演示任务"),"Library: create unrelated task");
        var task=book.Hint(app);
        book.LearnProjects(app,task,book.ProjectsForCommand(app));
        Assert(book.ProjectsForCommand(app).Single().ProjectPreferred&&book.TypingHint(app,"")?.Files==null,
          "Library: inferred links only influence routing");
        Assert(book.SetCommandProject(task.Id,id,false),"Library: unlink suggested project");
        book.LearnProjects(app,book.Hint(app),book.ProjectsForCommand(app));
        Assert(!book.ProjectsForCommand(app).Single().ProjectPreferred&&book.SetCommandProject(task.Id,id,true)&&
          book.TypingHint(app,"").Files!=null,"Library: user decisions override suggestions");
        Assert(book.DeleteProject(id)&&book.Snapshot().Items.Any(t=>t.Id==task.Id&&!t.CommandProjects.Any())&&
          !book.ProjectsForCommand(app).Any()&&File.Exists(file),"Library: project removal leaves task and original file");
      }
    }
    static async Task CheckLibraryComparison(TaskBook book,ModelService client,string first,string second){
      const string app="dingtalk.exe";
      book.EnableProject(second,true);
      var options=book.ProjectsForCommand(app);
      Assert(options.Length==2&&options.First().Id==first,"Library: two independent projects available in auto mode");
      client.TestCodex=(role,input,image,ct,progress)=>{
        var a=client.TestAgent;
        Invoke(a,"project_sources","project","p1","mode","compare");
        var left=Invoke(a,"find_files","name","BadgeShop");
        Invoke(a,"project_sources","project","p2","mode","compare");
        var right=Invoke(a,"find_files","name","Orchard");
        return Task.FromResult(left.Contains("BadgeShop.ts")&&right.Contains("Orchard.ts")?"两套目录各有一份脚本":"资料不符");
      };
      var wire=await panel.TestFollow(app,"帮我对比这两个项目的商店和种植脚本");
      string parent=wire.Split('\t')[1];
      var scope=book.ForTurn(app,parent);
      Assert(wire.EndsWith("两套目录各有一份脚本")&&scope?.Comparison?.Length==2&&
        !options.Any(p=>book.Dialogues.Read(p,"101","","脚本").Contains("两套目录各有一份脚本")),
        "Library: comparison uses separate transient dialogue, not either project");
      client.TestCodex=(role,input,image,ct,progress)=>Task.FromResult(input.Contains("两套目录各有一份脚本")?"已衔接":"未衔接");
      Assert((await panel.TestFollow(app,"再解释一下",parent)).EndsWith("已衔接"),"Library: comparison follow-up retains context");
      book.EnableProject(first,false);
      Assert(!scope.Current()&&book.ForTurn(app,parent)==null&&!book.ProjectsForCommand(app).Any(p=>p.Id==first),
        "Library: revoking either project invalidates mixed history and running calls");
    }
  }
}
#endif
