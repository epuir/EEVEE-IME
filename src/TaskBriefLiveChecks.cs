#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    // Explicit opt-in only. Resolve the exact capture again before sending.
    // No browser, clipboard, screenshot, task selection or persistent grants.
    static int TaskBriefLive(System.Windows.Application app){
      string project=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_PROJECT");
      string task=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TASK");
      string page=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_PAGE");
      if(Environment.GetEnvironmentVariable("EEVEE_UI")!="task-brief-live"||
        Environment.GetEnvironmentVariable("EEVEE_REAL")!="1"||
        new[]{project,task,page}.Any(s=>string.IsNullOrWhiteSpace(s)||s.Any(char.IsControl))||
        !long.TryParse(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TIME"),out long captured)||captured<1||
        !int.TryParse(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGES"),out int count)||count<0)return 4;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        var watch=Stopwatch.StartNew();
        string stage="source";
        try{
          string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
          // This opt-in fixture was authorized only for the Codex workspace.
          bool CodexActive()=>Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\EEVEE-IME","UseCodex",0) is int value&&value==1;
          if(!CodexActive())return;
          var writer=ModelProfile.Preset(ModelProfile.CodexId);
          using(var book=new TaskBook(path,writer)){
            var state=book.Snapshot();
            var p=state.Projects.Single(x=>x.Title==project&&x.AvailableForCommands);
            var t=state.Items.Single(x=>x.Title==task&&!x.Archived);
            var m=t.Materials.Single(x=>x.ProjectId==p.Id&&x.Website&&x.Captured==captured&&x.Label==page);
            if(m.Pictures.Length!=count||!book.BriefCurrent(p.Id,t.Id,m.Id,captured))return;
            var before=book.BriefAllowed(p.Id,t.Id);
            var commands=book.AutoReadAllowed(p.Id,t.Id);
            var saved=book.ReadBrief(p.Id,t.Id,m.Id,captured);
            if(saved==null){
              stage="generate";
              using(var client=new ModelService())
              using(var limit=new CancellationTokenSource(TimeSpan.FromMinutes(3))){
                book.Service=p=>p==writer&&CodexActive()?client:null;
                client.UseCodex(true);
                saved=await TaskBrief.Generate(book,p.Id,t.Id,m.Id,captured,true,client,writer,book.ModelEpoch,limit.Token);
              }
            }
            stage="reopen";
            using(var reader=new TaskBook(path,writer)){
              var result=reader.ReadBrief(p.Id,t.Id,m.Id,captured);
              if(result==null||!result.Valid()||result.Created!=saved.Created||result.ImageCount!=count||
                reader.BriefAllowed(p.Id,t.Id)!=before||reader.AutoReadAllowed(p.Id,t.Id)!=commands||
                reader.Snapshot().Pinned!=state.Pinned)return;
              Console.WriteLine("Saved and reopened: {0} chars, {1} images, {2} people. Permissions and pin unchanged.",
                m.Snapshot.Length,count,result.People.Length);
              Console.WriteLine(result.Goal+"\n"+result.Progress);
              foreach(var person in result.People)Console.WriteLine(person.Name+" "+person.Note);
              Console.WriteLine(result.Risks+"\n"+result.Next);
              exit=0;stage="ok";
            }
          }
        }catch(TaskBrief.Failure e){Console.WriteLine(e.Message);}
         catch(Exception e){stage+="/"+e.GetType().Name;}
         finally{
           Console.WriteLine("task-brief-live stage="+stage+" elapsedMs="+watch.ElapsedMilliseconds+" exit="+exit);
           app.Shutdown(exit);
         }
      }));
      return app.Run();
    }
  }
}
#endif
