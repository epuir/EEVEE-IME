#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckContacts(ModelService client,Action<bool> toggle){
      const string app="dingtalk.exe",first="陈星河",title="陈星河|工作室甲",other="陈星河|工作室乙";
      var original=panel.taskBook;
      var previous=client.TestCodex;
      var picker=panel.TestAuthor;
      using(var book=new TaskBook(Path.Combine(folder,"dm-tests"),null,(r,d,c)=>Task.FromResult(PhotoTopic))){
        try{
          panel.taskBook=book;
          book.ConfigureTopics(true,true,true);
          var pin=book.CreateProject("测试项目");
          DemoAgent(false,(c,s)=>Assert(book.Bind(pin,new[]{c,s},true),"DM: bind a library project without creating a task"),true);
          Assert(!book.Snapshot().Pinned&&book.Snapshot().Items.Count==0,"DM: no pinned task required");
          book.ObserveCommand(app,"我在学习摄影");
          await book.Update(true);
          var log=book.Dialogues;
          DateTime now=DateTime.UtcNow;
          log.FieldClock=()=>now;
          int picks=0;
          string chosen="ExampleTester",body="",result="";
          panel.TestAuthor=(name,options,ct)=>{picks++;return options.Single(x=>x.Author==chosen).Author;};
          async Task<Discussion> Ask(string question,Func<ProjectContext.Agent,string> answer){
            var chat=new Discussion();
            client.TestCodex=(role,input,image,ct,update)=>{
              body=input;
              return Task.FromResult(answer(client.TestAgent));
            };
            result=await panel.TestDingCommand(chat,question,new byte[]{2,3,4});
            if(result!=Discussion.Opened)throw new Exception("DM response: "+result);
            return chat;
          }
          string Query(ProjectContext.Agent a,string label){
            var hits=Invoke(a,"git_log","author",first,"contact",label);
            return Discussion.Tag+(hits.Contains("ExampleTester")?"已查甲方的变更":hits.Contains("SecondTester")?"已查乙方的变更":"未查到");
          }
          var a1=await Ask(RoutingPrompt,a=>Query(a,title));
          Assert(a1.Answer=="已查甲方的变更"&&a1.TaskId==pin&&picks==1,"DM: first ambiguous author selected locally");
          var options=book.ProjectsForCommand(app);
          var project=options.Single();
          Assert(!log.Read(project,"sample-ding","","前面").Contains(a1.Answer)&&
            log.BeginField(project,"sample-ding","sample-conversation").Parent==null&&
            log.Read(project,"sample-ding",a1.Id,"前面").Contains(a1.Answer),"DM: project and editor do not expose another contact, explicit parent still works");
          string context="";
          var a2=await Ask(Evaluation,a=>{
            context=Invoke(a,"recent_chat","contact",title);
            return "[[EEVEE_CONTINUE]]"+Discussion.Tag+"按证据评价";
          });
          Assert(context.Contains(a1.Answer)&&!body.Contains(a1.Answer)&&!body.Contains("ExampleTester")&&
            a2.TaskId==pin&&a2.Answer=="按证据评价"&&picks==1,"DM: resume only after matching contact, no second picker");
          var a3=await Ask("再核对一次",a=>{
            context=Invoke(a,"recent_chat","contact",title);
            return "[[EEVEE_CONTINUE]]"+Query(a,title);
          });
          Assert(context.Contains(a1.Answer)&&context.Contains(a2.Answer)&&a3.Answer==a1.Answer&&picks==1,
            "DM: third turn sees the verified chain, repeat Git lookup reuses confirmed account");
          var unrelated=await Ask("这次我说的是夜景照片",a=>{
            Invoke(a,"recent_chat","contact",title);
            return "[[EEVEE_NEW]]"+Discussion.Tag+"可以先看构图";
          });
          Assert(unrelated.TaskId==book.Hint(app).Id&&unrelated.TaskId!=pin&&
            !log.Read(project,"sample-ding","","构图").Contains("可以先看构图"),"DM: an explicit topic change after checking prior context stays out of the project");
          var untouched=log.BeginContact(app,"sample-ding","other-window","",options);
          Assert(untouched.Previous==null,"DM: different window cannot see the last Git account");
          var explicitChat=log.BeginContact(app,"sample-ding",null,a3.Id,options);
          Assert(explicitChat.Reuse(first,new[]{"ExampleTester"})=="ExampleTester"&&explicitChat.Reuse(first,new[]{"SecondTester"})==null,
            "DM: chat follow-up uses matching account only if still in the repository");
          chosen="SecondTester";
          var a4=await Ask(RoutingPrompt,a=>{
            context=Invoke(a,"recent_chat","contact",other);
            return Query(a,other);
          });
          Assert(!context.Contains(a1.Answer)&&!context.Contains("ExampleTester")&&a4.Answer=="已查乙方的变更"&&picks==2,
            "DM: same visible name, different organization, identical editor requires new author");
          var a5=await Ask("看下本周的提交",a=>Query(a,other));
          Assert(a5.Answer==a4.Answer&&picks==2,"DM: verified person can re-query without using old text");
          now=now.AddMinutes(16);
          await Ask(RoutingPrompt,a=>Query(a,other));
          Assert(picks==2&&!body.Contains("已查乙方的变更"),"DM: the project binding survives expiry without retaining old chat context");
          var session=log.BeginContact(app,"sample-ding","0/0","",options);
          session.Identify("");
          Assert(!session.Matches&&session.Reuse(first,new[]{chosen})==null,"DM: no title or group cannot reuse");
          await Ask(RoutingPrompt,a=>Query(a,other));
          Assert(picks==2,"DM: a newly verified label can retrieve its saved project binding");
          var late=log.BeginContact(app,"sample-ding","0/0","",options);
          late.Identify(other);
          var current=log.BeginContact(app,"sample-ding","0/0","",options);
          current.Identify(other);
          Assert(!late.Matches&&current.Matches,"DM: late window responses cannot overwrite or fetch a newer association");
          book.Exclude(app,true);
          Assert(!current.Matches,"DM: revocation disables in-flight author reuse");
          book.Exclude(app,false);
          Assert(log.BeginContact(app,"sample-ding","0/0","",book.ProjectsForCommand(app)).Previous==null,"DM: re-enabling does not restore a revoked link");
          using(var restart=new TaskBook(Path.Combine(folder,"dm-tests"),null,(r,d,c)=>Task.FromResult(PhotoTopic))){
            panel.taskBook=restart;
            Assert((await Ask(RoutingPrompt,a=>Query(a,title))).Answer==a1.Answer&&
              (await Ask(RoutingPrompt,a=>Query(a,other))).Answer==a4.Answer&&picks==2,"Bindings: two same-name people resolve separately after restart");
            Assert(!body.Contains("ExampleTester")&&!body.Contains("工作室甲"),"Bindings: directory stays out of the initial prompt");
            var accounts=restart.Snapshot().Projects.Single(t=>t.Id==pin).GitNames;
            Assert(accounts.Count==2&&!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"dm-tests",TaskBook.FileName))).Contains("ExampleTester"),
              "Bindings: only manually chosen identities are in the encrypted project store");
            Click("TaskButton");LibraryClick("ProjectGit");
            var selector=panel.Get<ComboBox>("GitAccount");
            var rows=panel.Get<ListBox>("GitNameRows");
            for(int i=0;i<120&&!panel.Get<Button>("GitSave").IsEnabled;i++)await Task.Delay(50);
            Assert(selector.Items.Count==2&&rows.Items.Count==2,"Bindings: management loads local Git accounts and current project only");
            Box("GitFilter").Text="ExampleTester";
            Assert(rows.Items.Count==1,"Bindings: search by account");
            rows.SelectedIndex=0;
            Assert(Box("GitName").Text==first&&Box("GitQualifier").Text=="工作室甲","Bindings: edit selected person");
            Box("GitFilter").Clear();
            panel.Get<System.Windows.FrameworkElement>("GitNamesSection").BringIntoView();
            await Task.Delay(90);Snap("git-bindings");
            var editor=selector.Template.FindName("PART_EditableTextBox",selector) as TextBox;
            Assert(editor?.IsVisible==true&&editor.Text=="ExampleTester","Bindings: selected author is visible in the editable dropdown");
            selector.SelectedItem="SecondTester";Click("GitSave");
            Assert((await Ask(RoutingPrompt,a=>Query(a,title))).Answer==a4.Answer&&picks==2,
              "Bindings: correction supersedes the old session");
            Box("GitFilter").Text="工作室甲";rows.SelectedIndex=0;
            Click("GitRemove");Click("GitRemove");
            chosen="ExampleTester";
            Assert((await Ask(RoutingPrompt,a=>Query(a,title))).Answer==a1.Answer&&picks==3,
              "Bindings: deletion invalidates any temporary choice");
            Click("GitNew");Box("GitName").Text="林知夏";selector.SelectedItem="SecondTester";Click("GitSave");
            var fresh=restart.ProjectsForCommand(app).Single();
            Assert(restart.FindBinding(fresh,"林知夏",out _)?.Account=="SecondTester","Bindings: add a manual association");
            Click("GitManage");Click("WorkBack");
            var before=restart.Snapshot().Projects.Single(t=>t.Id==pin).GitNames.Count;
            await Ask(RoutingPrompt,a=>{
              var hits=Invoke(a,"git_log","author","ExampleTester","contact","ExampleTester");
              return Discussion.Tag+"姓名可直接匹配";
            });
            Assert(picks==3&&restart.Snapshot().Projects.Single(t=>t.Id==pin).GitNames.Count==before,"Bindings: direct match skips the picker and creates no mapping");
            var files=restart.Snapshot().Projects.Single(t=>t.Id==pin).Files;
            var second=restart.CreateProject("隔离项目");
            Assert(restart.EnableProject(pin,false)&&restart.Bind(second,files.Select(f=>f.Path),true),
              "Bindings: switch the only permitted project without changing the topic");
            chosen="SecondTester";
            Assert((await Ask(RoutingPrompt,a=>Query(a,title))).Answer==a4.Answer&&picks==4,
              "Bindings: same author label in another project needs its own confirmation");
            foreach(var file in files)restart.Unbind(second,file.Path);
            Assert(restart.Snapshot().Projects.Single(t=>t.Id==second).GitNames.Count==0&&
              restart.Snapshot().Projects.Single(t=>t.Id==pin).GitNames.Count==before,
              "Bindings: unbinding the last source drops only that project's directory");
          }
        }finally{panel.taskBook=original;client.TestCodex=previous;panel.TestAuthor=picker;toggle(false);}
      }
    }
  }
}
#endif
