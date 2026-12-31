#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    internal ProjectContext.Agent RoutedAgent=>service.TestAgent;
    internal Task<string> TestDingCommand(Discussion chat,string prompt,byte[] image){
      writingShot=true;
      var frame=WindowShot.ForTest("dingtalk.exe",()=>true,()=>image);
      return WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,frame,appName:"dingtalk.exe",
        owner:"sample-ding",field:FieldKind.Chat,fieldKey:"sample-conversation",chat:chat);
    }
  }
  internal static partial class Checks {
    const string RoutingPrompt="我想看一下他的提交";
    const string PhotoTopic="[{\"inputs\":[1],\"task\":0,\"title\":\"摄影入门\",\"summary\":\"想练习夜景摄影。\"}]";
    static bool LinkSample(TaskBook book,string taskId,string[] paths,bool directory){
      string project=book.CreateProject(book.Snapshot().Items.Single(t=>t.Id==taskId).Title,paths,directory);
      return project!=null&&book.Select(taskId)&&book.SetCommandProject(taskId,project,true);
    }
    static async Task CheckCommandProjects(ModelService client){
      CheckProjectToolSelection();
      CheckLibraryMigration();
      await CheckTaskMaterialRouting(client);
      await CheckTaskImageCommands(client);
      await CheckAutomaticMaterials(client);
      CheckTaskBriefStore();
      CheckTaskBriefQueries();
      await CheckTaskBriefGeneration();
      await CheckTaskContributors(client);
      CheckTaskBriefView();
      const string app="dingtalk.exe";
      var original=panel.taskBook;
      var previous=client.TestCodex;
      string dir=Path.Combine(folder,"routing-tests"),classification=PhotoTopic;
      using(var book=new TaskBook(dir,null,(role,data,ct)=>Task.FromResult(classification))){
        try{
          panel.taskBook=book;
          book.ConfigureTopics(true,true,true);
          string pin=book.CreateProject("示例项目");
          string other=book.CreateProject("种植计划");
          string orchard=Directory.CreateDirectory(Path.Combine(dir,"orchard","client")).FullName;
          File.WriteAllText(Path.Combine(orchard,"Orchard.ts"),"export const trees = 35;");
          book.Bind(other,new[]{orchard},true);
          book.EnableProject(other,false);
          DemoAgent(false,(c,s)=>book.Bind(pin,new[]{c,s},true));
          book.ObserveCommand(app,"如何拍夜景");
          await book.Update(true);
          Assert(book.ProjectsForCommand("weixin.exe").Single().Id==pin,"Routing: project queries default to all apps");
          Assert(book.EnableProjectAllApps(false)&&book.CanRemember("weixin.exe")&&
            book.ProjectsForCommand("weixin.exe").Length==0&&book.EnableProjectAllApps(true),
            "Routing: ordinary topic and project app permission are independent");
          var photo=book.Hint(app);
          Assert(photo?.Title=="摄影入门"&&photo.Files==null&&book.ProjectsForCommand(app).Single().Id==pin,
            "Routing: changing project app permissions preserves topics and enabled projects");
          string sent="";
          client.TestCodex=(role,input,image,ct,progress)=>{
            sent=input;
            var a=client.TestAgent;
            string hits=Invoke(a,"git_log","author","ExampleTester");
            return Task.FromResult(hits.Contains("initial")&&hits.Contains("update")?"两次提交已核对":"未找到");
          };
          var answer=await panel.TestFollow(app,RoutingPrompt);
          Assert(answer.EndsWith("两次提交已核对")&&sent.Contains("摄影入门")&&!sent.Contains("种植计划")&&
            !sent.Contains("BadgeShop.ts")&&book.Hint(app).Id==photo.Id,"Routing: Git without a project name while discussing photography");
          var parent=answer.Split('\t')[1];
          Assert(book.ForTurn(app,parent)?.Id==pin&&!book.Dialogues.Read(photo,"101","","提交").Contains("两次提交已核对"),
            "Routing: project evidence stays out of hobby history");
          client.TestCodex=(role,input,image,ct,progress)=>{
            sent=input;
            string sheet=Invoke(client.TestAgent,"search_text","text","紫藤徽章","name",".xlsx");
            return Task.FromResult(sheet.Contains("B2 29")?"配置数值为29":"缺失");
          };
          Assert((await panel.TestFollow(app,"再看一下配表",parent)).EndsWith("配置数值为29")&&sent.Contains("两次提交已核对")&&!book.NeedsUpdate,
            "Routing: follow-up keeps the selected project without changing the topic");
          classification=PhotoTopic.Replace("摄影入门","音乐学习").Replace("夜景摄影","和声");
          Assert((await panel.TestFollow(app,"帮我查配表的徽章价格")).EndsWith("配置数值为29")&&
            book.Hint(app).Id==photo.Id&&!book.Snapshot().Items.Any(t=>t.Title=="音乐学习"),"Routing: no stray topic when the tool selected a project");
          client.TestCodex=(role,input,image,ct,progress)=>Task.FromResult("可以先练习音程");
          Assert((await panel.TestFollow(app,"我想学音乐")).EndsWith("可以先练习音程")&&client.TestAgent?.Trace.Count==0&&
            book.Hint(app)?.Title=="音乐学习"&&!book.Snapshot().Pinned,"Routing: no project IO on ordinary conversation, automatic topic still changes");
          book.EnableProject(other,true);
          var options=book.ProjectsForCommand(app);
          using(var restored=new TaskBook(dir,null))
            Assert(options.Length==2&&restored.ProjectsForCommand(app).Last().Id==other,"Routing: optional selection survives restart");
          var agent=new ProjectContext.Agent(options,null);
          Assert(!agent.Call("find_files",new Dictionary<string,object>{{"name","Orchard"}},CancellationToken.None).Ok&&
            !agent.Call("project_sources",new Dictionary<string,object>{{"project","p3"}},CancellationToken.None).Ok&&agent.SelectedProject==null,
            "Routing: several projects require an authorized selection");
          Assert(Invoke(agent,"project_sources","project","p2").Contains("orchard")&&
            Invoke(agent,"find_files","name","Orchard").Contains("Orchard.ts")&&
            !agent.Call("project_sources",new Dictionary<string,object>{{"project","p1"}},CancellationToken.None).Ok&&
            !Invoke(agent,"find_files","name","BadgeShop").Contains("BadgeShop.ts"),"Routing: cannot cross projects in one tool session");
          book.EnableProject(other,false);
          Assert(!agent.Available&&book.ProjectsForCommand(app).Length==1,"Routing: revoke optional access immediately");
          book.Exclude(app,true);
          Assert(book.ProjectsForCommand(app).Length==0&&(await panel.TestFollow(app,RoutingPrompt)).Contains("未获项目权限"),
            "Routing: excluded application cannot use the pin");
          book.Exclude(app,false);
          book.Select(null);
          Assert(book.ProjectsForCommand(app).Single().Id==pin,"Routing: command tools without a pinned task");
          await CheckLibraryComparison(book,client,pin,other);
        }finally{panel.taskBook=original;client.TestCodex=previous;}
      }
    }
    const string Evaluation="帮我对他的贡献做一个评价";
    static byte[] DirectChat(string name,string text){
      using(var doc=new SyntheticDocument()){
        doc.Text="单聊 - "+name;
        doc.Controls[0].Text=name+"    在线\r\n\r\n"+text+"\r\n\r\n\r\n请输入消息…";
        doc.Show();doc.Refresh();return WindowShot.Render(doc.Handle);
      }
    }
    static async Task ContactDemo(TaskBook book,string pin,TaskHint before){
      const string first="陈星河",second="林远舟";
      int picks=0;
      string active=first;
      panel.TestAuthor=(name,options,ct)=>{
        Console.WriteLine("选择作者 "+name);
        picks++;
        return options.Single(t=>t.Author==(active==first?"ExampleTester":"SecondTester")).Author;
      };
      async Task<string> Ask(string question,string text){
        var image=DirectChat(active,text);
        var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
        var timer=Stopwatch.StartNew();
        string wire=await panel.TestDingCommand(chat,question,image);
        var agent=panel.RoutedAgent;
        string answer=chat.Answer??chat.Explanation?.Answer??wire;
        Console.WriteLine(question+" -> "+answer);
        Console.WriteLine(timer.ElapsedMilliseconds+"ms tools="+string.Join(" ",agent.Trace)+" picks="+picks);
        Assert(!wire.StartsWith("!")&&agent.SelectedProject?.Id==pin,"Project selected for conversation");
        return answer;
      }
      string initial=await Ask(RoutingPrompt,"今天的改动已经提交了。");
      Assert(initial.Contains("17")&&picks==1,"Initial selection and change");
      if(Environment.GetEnvironmentVariable("EEVEE_BINDING_DEMO")=="1"){
        using(var reloaded=new TaskBook(folder,null)){
          panel.taskBook=reloaded;
          try{
            var repeated=await Ask(RoutingPrompt,"刚才提交过了。");
            Assert(picks==1&&repeated.Contains("ExampleTester")&&panel.RoutedAgent.Trace.Contains("git_log")&&
              !panel.RoutedAgent.Trace.Contains("recent_chat"),"Confirmed Git account reused after reopening the encrypted store with no active conversation");
          }finally{panel.taskBook=book;}
        }
        return;
      }
      string review=await Ask(Evaluation,"好的，知道了。");
      Assert(panel.RoutedAgent.Trace.Contains("recent_chat")&&picks==1&&
        (review.Contains("17")||review.Contains("徽章")||review.Contains("限购")||review.Contains("BadgeShop")),"New command continues the same DM without a second picker");
      active=second;
      string changed=await Ask(RoutingPrompt,"改好了，我刚才提交的。");
      Assert(picks==2&&changed.Contains("SecondTester")&&!changed.Contains("ExampleTester"),"Changed contact gets their own account in the same editor");
      Assert(book.Hint("dingtalk.exe").Id==before.Id,"Different chat does not replace the underlying topic");
    }
    static int RoutingDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          var book=panel.taskBook;
          book.ConfigureTopics(true,true,true);
          bool follow=Environment.GetEnvironmentVariable("EEVEE_CONTACT_DEMO")=="1";
          bool compare=Environment.GetEnvironmentVariable("EEVEE_MULTI_PROJECT")=="1";
          bool sheet=Environment.GetEnvironmentVariable("EEVEE_SHEET_PROJECT")=="1";
          string other=null;
          if(compare){
            other=book.CreateProject("小岛种植");
            var dir=Directory.CreateDirectory(Path.Combine(folder,"garden","client")).FullName;
            File.WriteAllText(Path.Combine(dir,"Orchard.ts"),"export const trees = 35;");
            Assert(book.Bind(other,new[]{dir},true),"Alternate isolated sample project");
          }
          var pin=book.CreateProject("春游4");
          DemoAgent(false,(client,config)=>{
            string[] dirs={client,config,Directory.CreateDirectory(Path.Combine(folder,"spare","client")).FullName,
              Directory.CreateDirectory(Path.Combine(folder,"spare","config")).FullName};
            Assert(book.Bind(pin,dirs,true),"Four authorized sample roots");
          },secondAuthor:follow);
          if(compare)Assert(book.ProjectsForCommand("dingtalk.exe").Length==2,"Second authorized project");
          book.ObserveCommand("dingtalk.exe","我在学习摄影，想先练习夜景构图");
          await book.Update(true);
          var before=book.Hint("dingtalk.exe");
          Assert(before!=null&&before.Files==null&&before.Id!=pin,"DingTalk starts on a different topic");
          if(follow){await ContactDemo(book,pin,before);code=0;return;}
          byte[] image;
          using(var doc=new SyntheticDocument()){
            doc.Text="ExampleTester - 单聊（模拟聊天）";
            doc.Controls[0].Text="ExampleTester    15:26\r\n\r\n"+(compare?"小岛种植的 Orchard.ts 果树数量调整好了。":sheet?"紫藤徽章这次的配表要再核对一下。":"改好了，代码已经提交了。")+"\r\n\r\n请输入消息…";
            doc.Show();doc.Refresh();image=WindowShot.Render(doc.Handle);
          }
          Assert(image!=null,"Synthetic chat only");
          bool picked=false;
          panel.TestAuthor=(name,options,ct)=>{picked=true;return options.Single(t=>t.Author=="ExampleTester").Author;};
          string query=compare?"帮我查一下他提到的果树数量，代码里到底是多少？":sheet?"帮我查一下配表里紫藤徽章的数值，给我单元格位置。":RoutingPrompt;
          var timer=Stopwatch.StartNew();
          var chat=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          string wire=await panel.TestDingCommand(chat,query,image);
          var agent=panel.RoutedAgent;
          string answer=chat.Answer??chat.Explanation?.Answer??wire;
          Console.WriteLine(query+" -> "+answer);
          Console.WriteLine(timer.ElapsedMilliseconds+"ms tools="+string.Join(" ",agent.Trace)+" picker="+picked);
          Assert(!wire.StartsWith("!")&&agent.SelectedProject?.Id==(compare?other:pin),"Chosen project from this command");
          if(compare)Assert(answer.Contains("35")&&agent.Trace.Any(t=>t=="read_file"||t=="search_text"),"Code read from the chosen alternative");
          else if(sheet)Assert(answer.Contains("29")&&answer.Contains("B2")&&answer.Contains("BadgePrices"),"Workbook value verified from selected project");
          else Assert(agent.Trace.Contains("git_log")&&answer.Contains("update")&&answer.Contains("initial"),"Both test commits found via git_log");
          Assert(!book.Snapshot().Pinned&&book.Hint("dingtalk.exe").Id==before.Id,"Project and conversation remain separate");
          code=0;
        }catch(Exception e){Console.WriteLine(e.ToString());}
        finally{panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
