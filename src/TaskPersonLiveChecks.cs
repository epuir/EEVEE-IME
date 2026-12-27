#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    // Stop at the actual IME response. No foreground window, screenshot, clipboard,
    // discussion delivery or text insertion is involved in this test.
    internal Task<string> LivePersonRequest(string prompt,Discussion chat,CancellationToken ct)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",ct,appName:"dingtalk.exe",owner:"test-search",
        field:FieldKind.Search,fieldKey:"test-search",chat:chat,nativeText:true);
  }

  internal static partial class Checks {
    // Deliberately opt-in and not part of a regular run. Never check company
    // identifiers, a downloaded page, or a roster into the repository.
    static int TaskPersonLiveProbe(System.Windows.Application app){
      string project=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_PROJECT");
      string task=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TASK");
      string prompt=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
      if(Environment.GetEnvironmentVariable("EEVEE_UI")!="task-person-live"||
         Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"||
         new[]{project,task,prompt}.Any(s=>string.IsNullOrWhiteSpace(s)||s.Any(char.IsControl)))return 4;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        var options=PanelApp.TestOptions;
        int exit=1,confirmed=0,turns=0;
        var watch=new Stopwatch();
        PanelApp probe=null;
        string stage="source";
        string scratch=Path.Combine(folder,"person-"+Guid.NewGuid().ToString("N"));
        try{
          // Open the local task index read-only. Require one exact pair and
          // one saved web page. No access to the browser profile or pictures.
          string body;
          using(var source=new TaskBook(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME"),null)){
            var state=source.Snapshot();
            if(!state.ProjectAccess||!state.Apps.Contains("dingtalk.exe")||state.Excluded.Contains("dingtalk.exe"))return;
            var p=state.Projects.Single(x=>x.Title==project&&x.AvailableForCommands);
            var t=state.Items.Single(x=>x.Title==task&&!x.Archived);
            var page=t.Materials.Single(m=>m.ProjectId==p.Id&&m.Website&&m.Captured>0);
            body=string.Join("\n",page.Snapshot.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
              .Select(l=>l.Trim()).Where(l=>!ProjectDocuments.SensitivePageLine(l)&&!l.Contains("://")&&!l.Contains("@")));
          }
          if(string.IsNullOrWhiteSpace(body))return;
          // Confirm the test page has a participant roster before spending
          // a turn. WebView may put both the count and names on separate lines.
          stage="roster";
          var list=Regex.Match(body,@"参与者\s*[:：]?\s*(\d+)\s+");
          if(!list.Success||!int.TryParse(list.Groups[1].Value,out int count)||count<2||count>5)return;
          var expected=Regex.Split(body.Substring(list.Index+list.Length).Trim(),@"[\s、，,]+").Take(count).ToArray();
          if(expected.Distinct().Count()!=count)return;
          stage="fixture";
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:fallback;
          probe=new PanelApp(folder,false);
          var model=probe.TestPictureService();
          var original=probe.taskBook;
          using(var book=new TaskBook(scratch,null))
          using(var worker=new CodexText())
          using(var timeout=new CancellationTokenSource(120000)){
            try{
              probe.taskBook=book;
              if(!book.Enable(true)||!book.Apps(new[]{"dingtalk.exe"}))return;
              string Add(string title,string child,string text){
                string id=book.CreateProject(title);
                if(id==null||!book.CreateProjectTask(id,child))throw new InvalidOperationException();
                string sub=book.Snapshot().Items.Single(x=>x.Title==child).Id;
                if(!book.BindTaskWebsite(id,sub,"任务单","https://example.test/item"))throw new InvalidOperationException();
                string site=book.Snapshot().Items.Single(x=>x.Id==sub).Materials.Single().Id;
                if(!book.SaveTaskSnapshot(id,sub,site,text))throw new InvalidOperationException();
                return sub;
              }
              Add("测试项目","天气组件更新","无关资料");
              string target=Add(project,task,body);
              if(book.Snapshot().Pinned||book.Snapshot().Projects.Any(x=>x.Files.Count>0))return;
              probe.TestTaskRead=(p,t,ct)=>Interlocked.Increment(ref confirmed)==1&&
                p==project&&t==task&&!ct.IsCancellationRequested;
              ProjectContext.Agent agent=null;
              // A single real Codex turn, with no public-search provider,
              // image, extra document or automatic follow-up call.
              model.TestCodex=(role,input,image,ct,progress)=>{
                if(Interlocked.Increment(ref turns)!=1||image!=null||model.TestPictures?.Length>0||
                   model.TestDocuments!=null||model.TestAgent==null||input.Contains(body)||expected.Any(n=>input.Contains(n)))
                  throw new InvalidOperationException();
                agent=model.TestAgent;
                return worker.Generate(role,input,null,ct,progress,model.TestSendGuard,agent);
              };
              stage="command";
              var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
              watch.Start();
              var wire=await probe.LivePersonRequest(prompt,chat,timeout.Token);
              watch.Stop();
              stage="evidence";
              if(confirmed!=1||turns!=1||agent==null||agent.SelectedProjects.Length!=1||
                 agent.SelectedProject?.MaterialTask!=target||!agent.Trace.Contains("read_task_page")||
                 !agent.Evidence.Contains("网页快照")||book.Snapshot().Pinned)return;
              stage="choices";
              if(!wire.StartsWith("~#\t",StringComparison.Ordinal)||chat.Options==null||chat.Options.Length<2)return;
              var names=chat.Options.Select(r=>r.Value).Distinct().ToArray();
              if(names.Length!=chat.Options.Length||!names.All(n=>expected.Contains(n)))return;
              foreach(var row in chat.Options)Console.WriteLine(row.Value+"  "+row.Intro);
              if(names.Length!=count)return;
              stage="introductions";
              foreach(var row in chat.Options){
                if(string.IsNullOrWhiteSpace(row.Intro)||!wire.Contains("\t"+row.Value+"\t"+row.Intro)||
                   !Regex.IsMatch(row.Intro,"参与|成员|评论|创建|发起|提出|反馈|回复|跟进|讨论|任务单|记录|名单|提交|建议|提到|说明|确认|询问|提问"))return;
                if(row.Intro.Contains("创建者")&&!Regex.IsMatch(body,@"创建者\s*"+Regex.Escape(row.Value)))return;
              }
              stage="ok";exit=0;
            }finally{probe.taskBook=original;model.TestCodex=null;}
          }
        }catch(OperationCanceledException){stage="timeout";}
         catch(Exception e){stage+="/"+e.GetType().Name;}
         finally{
           PanelApp.TestOptions=options;
           probe?.Window.Close();
           // Delete only our encrypted scratch copy, never the source index.
           try{File.Delete(Path.Combine(scratch,TaskBook.FileName));}
           catch(DirectoryNotFoundException){}
           catch(Exception){stage="cleanup";exit=1;}
           Console.WriteLine("task-person-live stage="+stage+" confirmed="+confirmed+" turns="+turns+
             " elapsedMs="+watch.ElapsedMilliseconds+" exit="+exit);
           app.Shutdown(exit);
         }
      }));
      return app.Run();
    }
  }
}
#endif
