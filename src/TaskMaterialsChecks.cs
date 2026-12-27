#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskMaterials(){
      const string app="code.exe",url="https://intranet.example/board#plan",text="任务甲的只读网页内容";
      var dir=Directory.CreateDirectory(Path.Combine(folder,"task-materials")).FullName;
      var docs=Directory.CreateDirectory(Path.Combine(dir,"docs")).FullName;
      var file=Path.Combine(docs,"design.md");
      File.WriteAllText(file,"demo");
      string a,b,task,site,other;
      using(var book=new TaskBook(dir,null)){
        a=book.CreateProject("项目甲");
        b=book.CreateProject("项目乙",new[]{file},false);
        Assert(book.CreateProjectTask(a,"整理活动配置"),"Task materials: create linked task");
        task=book.Snapshot().Items.Single().Id;
        Assert(book.Snapshot().LibraryVersion==1&&!book.BindTaskWebsite(b,task,null,url)&&!book.OpenProjectTask(b,task)&&
          !book.BindTaskFiles(b,task,new[]{file},false)&&!book.BindTaskWebsite(a,task,null,url+"?token=abc")&&
          !book.BindTaskFiles(a,task,new[]{file,Path.Combine(docs,"missing.md")},false)&&
          book.Snapshot().Items.Single().Materials.Count==0,"Task materials: reject stale pairs, credentials and partial file batches");
        Assert(book.BindTaskFiles(a,task,new[]{file,file},false)&&book.BindTaskFiles(a,task,new[]{docs},true)&&
          book.BindTaskWebsite(a,task,"策划案",url)&&book.BindTaskWebsite(a,task,null,"https://INTRANET.example:443/board#plan")&&
          book.EnableProject(a,false)&&book.OpenProjectTask(a,task),"Task materials: deduplicate local paths and normalized URLs");
        var s=book.Snapshot();
        var sources=s.Items.Single().Materials;
        site=sources.Single(m=>m.Website).Id;
        Assert(sources.Count==3&&sources.Single(m=>m.Folder).Path==docs&&sources.Single(m=>m.Path==file).Label=="design.md"&&
          !s.Enabled&&s.Pinned&&s.PinnedProject==a&&s.Active==task&&s.Projects.Single(p=>p.Id==a).Files.Count==0&&
          !s.Projects.Single(p=>p.Id==a).AvailableForCommands,"Task materials: open without enabling project or memory permissions");
        Assert(book.Enable(true)&&book.SetCommandProject(task,b,true)&&book.BindTaskWebsite(b,task,null,url)&&
          book.CreateProjectTask(a,"设计检查"),"Task materials: attach the same task and URL to another project");
        other=book.Snapshot().Items.Single(t=>t.Id!=task).Id;
        var earlier=book.Hint(app);
        Assert(book.BindTaskWebsite(a,other,"策划案",url)&&earlier!=null&&!earlier.Current()&&
          !book.SaveTaskSnapshot(b,task,site,text)&&!book.SaveTaskSnapshot(a,other,site,text)&&
          !book.SaveTaskSnapshot(a,task,sources.Single(m=>m.Folder).Id,text)&&!book.RemoveTaskMaterial(b,task,site)&&
          !book.RemoveTaskMaterial(a,other,site),"Task materials: edits invalidate requests and enforce the full triple of IDs");
        Assert(book.SaveTaskSnapshot(a,task,site,text)&&!book.SaveTaskSnapshot(a,task,site,new string('字',20001))&&
          !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir,TaskBook.FileName))).Contains("intranet.example"),
          "Task materials: reject oversized captures and protect stored bookmarks");
      }
      using(var book=new TaskBook(dir,null)){
        var s=book.Snapshot();
        var all=s.Items.SelectMany(t=>t.Materials).ToArray();
        var saved=all.Single(m=>m.Id==site);
        Assert(s.LibraryVersion==2&&s.Active==task&&s.PinnedProject==a&&saved.Captured>0&&saved.Snapshot==text&&saved.Label=="策划案"&&
          all.Where(m=>m.Id!=site).All(m=>m.Captured==0&&m.Snapshot=="")&&
          all.Single(m=>m.ProjectId==b).Label=="intranet.example","Task materials: reopen and isolate identical URLs across tasks and projects");
        Assert(book.SaveTaskSnapshot(a,task,site,"")&&book.Snapshot().Items.SelectMany(t=>t.Materials).Single(m=>m.Id==site).Captured==0&&
          book.RemoveTaskMaterial(a,task,site)&&!book.SaveTaskSnapshot(a,task,site,text)&&
          book.SetCommandProject(task,a,false),"Task materials: clear snapshot and reject late save after removal");
        s=book.Snapshot();
        Assert(s.PinnedProject==null&&s.Active==task&&s.Items.Single(t=>t.Id==task).Materials.Single().ProjectId==b&&
          s.Items.Single(t=>t.Id==other).Materials.Single().ProjectId==a&&File.Exists(file),
          "Task materials: unlink only one pair and preserve original files");
        Assert(book.OpenProjectTask(b,task)&&book.Select(task)&&book.Snapshot().PinnedProject==null&&
          book.OpenProjectTask(b,task)&&book.ManageTopic(task,"archive")&&book.Snapshot().PinnedProject==null&&
          book.OpenProjectTask(b,task)&&book.Create("新工作")&&book.Snapshot().PinnedProject==null,
          "Task materials: ordinary selection, archive and creation reset the project pin");
        var learned=book.Hint(app);
        book.LearnProjects(app,learned,book.ProjectsForCommand(app));
        Assert(book.OpenProjectTask(b,learned.Id)&&book.BindTaskFiles(b,learned.Id,new[]{file},false)&&book.Unbind(b,file)&&
          book.Snapshot().PinnedProject==b&&book.SetCommandProject(learned.Id,b,true)&&
          book.Snapshot().Items.Single(t=>t.Id==learned.Id).Materials.Single().Path==file,
          "Task materials: preserve bindings on an inferred link after removing the last shared source and confirming the link");
        Assert(book.DeleteProject(b)&&book.Snapshot().PinnedProject==null&&
          book.Snapshot().Items.SelectMany(t=>t.Materials).Single().ProjectId==a&&
          book.OpenProjectTask(a,other)&&book.Delete(other)&&book.Snapshot().PinnedProject==null&&File.Exists(file),
          "Task materials: deleting projects or tasks removes only the corresponding bindings");
      }
      CheckTaskMaterialCapacity(Path.Combine(dir,"limits"));
      CheckTaskPictureStore(Path.Combine(dir,"pictures"));
      CheckAutoReadGrants(Path.Combine(dir,"grants"),file);
    }
    static void CheckAutoReadGrants(string dir,string file){
      const string app="dingtalk.exe";
      string a,b,id,other,page;
      using(var book=new TaskBook(dir,null)){
        a=book.CreateProject("甲",new[]{file},false);
        b=book.CreateProject("乙");
        book.CreateProjectTask(a,"核对跳转");
        id=book.Snapshot().Items.Single().Id;
        book.SetCommandProject(id,b,true);
        book.CreateProjectTask(a,"核对入口");
        other=book.Snapshot().Items.First().Id;
        Assert(book.BindTaskWebsite(a,id,"任务单","https://tasks.example.org/issue")&&
          !book.SetAutoRead(a,id,true)&&book.BindTaskFiles(b,id,new[]{file},false)&&
          book.BindTaskFiles(a,other,new[]{file},false),"Auto read: a bookmark alone cannot be authorized");
        page=book.Snapshot().Items.Single(t=>t.Id==id).Materials.Single(m=>m.Website).Id;
        book.SaveTaskSnapshot(a,id,page,"参与者");
        var original=book.ProjectsForCommand(app).Single();
        Assert(!book.AutoReadAllowed(a,id)&&!book.SetAutoRead(a,id,true,()=>false)&&
          !book.AutoReadAllowed(a,id)&&book.SetAutoRead(a,id,true,()=>original.Current())&&original.Current()&&
          !book.Snapshot().Pinned&&!book.AutoReadAllowed(b,id)&&!book.AutoReadAllowed(a,other),
          "Auto read: refuse stale confirmation, isolate both IDs and preserve the active command without pinning");
      }
      using(var book=new TaskBook(dir,null)){
        Assert(book.AutoReadAllowed(a,id)&&book.EnableProject(a,false)&&!book.AutoReadAllowed(a,id)&&
          !book.SetAutoRead(a,other,true)&&book.EnableProject(a,true)&&book.EnableProjectAccess(false)&&
          !book.AutoReadAllowed(a,id)&&book.EnableProjectAccess(true)&&book.AutoReadAllowed(a,id),
          "Auto read: encrypted grants survive restart but do not override disabled project access");
        book.OpenProjectTask(a,id);
        var hint=book.PinnedMaterials(app);
        var thread=book.ProjectResult(app,null,new[]{hint});
        Assert(book.SetAutoRead(a,id,false)&&!book.AutoReadAllowed(a,id)&&!hint.Current()&&!thread.Current()&&
          !book.SetAutoRead(a,id,true,()=>hint.Current())&&book.Snapshot().PinnedProject==a,
          "Auto read: revocation cancels outstanding scopes and temporary conversations without changing manual pin");
        Assert(book.SetAutoRead(a,id,true)&&book.SaveTaskSnapshot(a,id,page,"")&&
          book.SaveTaskSnapshot(a,id,page,"新的参与者")&&!book.AutoReadAllowed(a,id),
          "Auto read: clearing the last snapshot cannot transfer an old grant to new content");
        Assert(book.SetAutoRead(b,id,true)&&book.SetAutoRead(a,other,true)&&
          book.SetCommandProject(id,b,false)&&book.SetCommandProject(id,b,true)&&
          book.BindTaskFiles(b,id,new[]{file},false)&&!book.AutoReadAllowed(b,id)&&book.AutoReadAllowed(a,other)&&
          book.DeleteProject(a)&&book.Snapshot().Items.All(t=>t.AutoReadProjects.Length==0),
          "Auto read: unlink and project deletion remove only their own grants");
      }
    }
    static void CheckTaskMaterialCapacity(string dir){
      const string home="https://example.org/page/";
      string project;
      using(var book=new TaskBook(dir,null)){
        project=book.CreateProject("资料配额");
        book.CreateProjectTask(project,"整理资料");
        var task=book.Snapshot().Items.Single().Id;
        for(int i=0;i<TaskBook.MaxLinks;i++)
          if(!book.BindTaskWebsite(project,task,null,home+i))throw new Exception("Task material limit reached too soon");
        Assert(!book.BindTaskWebsite(project,task,null,home+"extra")&&book.CreateProjectTask(project,"更多资料")&&
          book.BindTaskWebsite(project,book.Snapshot().Items.First().Id,null,home+"extra"),"Task materials: independent binding caps per pair");
        var large=new string('文',TaskMaterial.MaxSnapshot);
        var items=book.Snapshot().Items;
        foreach(var m in items.Single(t=>t.Id==task).Materials)
          if(!book.SaveTaskSnapshot(project,task,m.Id,large))throw new Exception("Task material snapshot budget reached too soon");
        var extra=items.First(t=>t.Id!=task);
        Assert(!book.SaveTaskSnapshot(project,extra.Id,extra.Materials.Single().Id,large)&&book.RenameProject(project,"已整理"),
          "Task materials: full snapshot allowance does not block normal task edits");
      }
      using(var book=new TaskBook(dir,null)){
        var s=book.Snapshot();
        Assert(s.Projects.Single().Title=="已整理"&&s.Items.SelectMany(t=>t.Materials).Count(m=>m.Captured>0)==TaskBook.MaxLinks,
          "Task materials: near-limit database reopens after failed addition");
      }
    }
  }
}
#endif
