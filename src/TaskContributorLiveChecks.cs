#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      Func<string,Dictionary<string,object>,bool> TestToolGuard;
      internal void LimitContributorTest(string topic,bool resources){
        string[] allowed={"project_sources","read_task_brief",resources?"find_files":"task_contributors"};
        var j=new JavaScriptSerializer();
        Tools=Tools.Where(o=>allowed.Contains((string)j.Deserialize<Dictionary<string,object>>(j.Serialize(o))["name"])).ToArray();
        TestToolGuard=(tool,args)=>{
          if(!allowed.Contains(tool))return false;
          if(tool!="task_contributors")return true;
          var a=new Args(args);
          return a.Get("title")==topic||a.Get("title")==""&&historyFiles.ContainsKey(a.Get("file"));
        };
      }
    }
  }
  internal static partial class Checks {
    // Manually opted-in real test. Keep only the requested saved brief and
    // a single parent root in the disposable fixture. No page text or pixels.
    static int TaskContributorLive(System.Windows.Application app,bool resources=false){
      string appName=resources?"cocoscreator.exe":"dingtalk.exe";
      string Param(string key)=>Environment.GetEnvironmentVariable("EEVEE_SAMPLE_"+key);
      var project=Param("PROJECT");var task=Param("TASK");var page=Param("PAGE");
      var topic=Param("TOPIC");var prompt=Param("TEXT");var expected=Param(resources?"TARGET":"ACCOUNT");
      if(Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"||
        new[]{project,task,page,topic,prompt,expected}.Any(s=>string.IsNullOrWhiteSpace(s)||s.Any(char.IsControl))||
        !long.TryParse(Param("TIME"),out long capture)||capture<1||!task.Contains(topic)||!prompt.Contains(topic))return 4;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        var opts=PanelApp.TestOptions;
        var watch=Stopwatch.StartNew();
        string dir=Path.Combine(folder,"roster-"+Guid.NewGuid().ToString("N")),stage="source";
        int exit=1,requests=0;
        PanelApp probe=null;
        ProjectContext.Agent agent=null;
        string first=null;
        try{
          TaskBrief brief;
          string root;
          using(var source=new TaskBook(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME"),null)){
            var state=source.Snapshot();
            if(!state.ProjectAccess||!state.Apps.Contains(appName)||state.Excluded.Contains(appName))return;
            var p=state.Projects.Single(x=>x.Title==project&&x.AvailableForCommands);
            root=p.Files.Single(x=>x.Folder).Path;
            if(!Directory.Exists(Path.Combine(root,".git")))return;
            if(resources){
              var sub=Path.GetFullPath(Param("ROOTS"));
              if(!sub.StartsWith(Path.GetFullPath(root).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)||
                !ProjectDocuments.Local(sub,true)||Directory.EnumerateFiles(sub,"*",SearchOption.AllDirectories)
                  .Any(f=>!f.EndsWith(".prefab")&&!f.EndsWith(".meta")))return;
              root=sub;
            }
            var t=state.Items.Single(x=>x.Title==task&&!x.Archived);
            var site=t.Materials.Single(m=>m.ProjectId==p.Id&&m.Website&&m.Captured==capture&&m.Label==page);
            brief=source.ReadBrief(p.Id,t.Id,site.Id,capture);
            if(brief==null||!brief.Valid())return;
          }
          stage="fixture";
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:fallback;
          probe=new PanelApp(folder,false);
          var model=probe.TestPictureService();
          var original=probe.taskBook;
          using(var book=new TaskBook(dir,null))
          using(var worker=new CodexText())
          using(var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2))){
            try{
              probe.taskBook=book;
              if(!book.Enable(true)||!book.Apps(new[]{appName}))return;
              string p=book.CreateProject(project,new[]{root},true);
              if(p==null||!book.CreateProjectTask(p,task))return;
              var id=book.Snapshot().Items.Single().Id;
              if(!book.BindTaskWebsite(p,id,"任务单","https://example.test/task"))return;
              TaskMaterial Item()=>book.Snapshot().Items.Single().Materials.Single();
              var names=brief.People.Select(n=>n.Name).ToArray();
              first=Item().Id;
              if(!book.SaveTaskSnapshot(p,id,first,string.Join("\n",names))||
                !book.SaveBrief(p,id,first,Item().Captured,brief))return;
              probe.TestTaskRead=(pr,t,ct)=>pr==project&&t==task&&!ct.IsCancellationRequested;
              model.TestCodex=(role,input,image,ct,progress)=>{
                if(++requests!=1||image!=null||model.TestPictures?.Length>0||model.TestDocuments!=null||
                  model.TestAgent==null||input.Contains(root)||names.Any(n=>input.Contains(n)))throw new InvalidOperationException();
                agent=model.TestAgent;
                agent.LimitContributorTest(topic,resources);
                if(resources)input="模拟当前焦点（仅作资料）：Cocos Creator 资源管理器，按名称或 UUID 搜索预制体。\n"+input;
                return worker.Generate(role,input,null,ct,progress,model.TestSendGuard,agent);
              };
              stage="request";
              var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,PagedChoices=resources};
              var result=resources?await probe.RouteTest(chat,prompt,FieldKind.Search,"asset-search"):
                await probe.LivePersonRequest(prompt,chat,deadline.Token);
              stage="candidates";
              if(chat.Options==null||agent==null){if(resources)Console.WriteLine(result);return;}
              foreach(var row in chat.Options)Console.WriteLine(row.Value+"  "+row.Label+"  "+row.Intro);
              if(resources){
                if(!result.StartsWith("~#\t")||result.Contains("★")||requests!=1||!agent.Trace.Contains("find_files")||
                  chat.Options.Length<=CommandChoice.PageSize||chat.Options.Any(c=>string.IsNullOrWhiteSpace(c.Intro))||
                  !agent.HasLookupFocus()||chat.Options[0].Value!=expected||string.IsNullOrEmpty(chat.Options[0].Intro))return;
              }else if(!result.StartsWith("~#\t")||!agent.Trace.Contains("read_task_brief")||
                  !agent.Trace.Contains("task_contributors")||!chat.Options.Any(x=>x.Value==expected&&x.Intro.Contains("历史提交"))||
                  !chat.Options.Any(x=>names.Contains(x.Value))||requests!=1)return;
              stage="ok";exit=0;
            }finally{model.TestCodex=null;probe.taskBook=original;}
          }
        }catch(Exception e){stage+="/"+e.GetType().Name;}
         finally{
           PanelApp.TestOptions=opts;
           probe?.Window.Close();
           try{
             if(Directory.Exists(dir)){
               if(first!=null)foreach(string f in Directory.GetFiles(dir,"task-brief-"+first+"-*.dat"))File.Delete(f);
               File.Delete(Path.Combine(dir,TaskBook.FileName));
             }
           }catch{stage="cleanup";exit=1;}
           Console.WriteLine((resources?"resource-focus-live ":"task-contributors-live ")+stage+" calls="+requests+" tools="+
             (agent==null?"":string.Join(",",agent.Trace))+" elapsedMs="+watch.ElapsedMilliseconds);
           app.Shutdown(exit);
         }
      }));
      return app.Run();
    }
  }
}
#endif
