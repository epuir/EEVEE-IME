#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTopics(ModelService client,Action<bool> toggle){
      var original=panel.taskBook;
      var previous=client.TestCodex;
      string location=Path.Combine(folder,"topic-tests"),data="",reply="",sent="";
      var mock=new System.Web.Script.Serialization.JavaScriptSerializer();
      string Group(int task,string title,string summary,string preference="",params int[] related)=>
        mock.Serialize(new[]{new{inputs=new[]{1},task,title,summary,preference,related}});
      int calls=0;
      using(var book=new TaskBook(location,null,(r,d,c)=>{data=d;calls++;
        if(r.Contains("复核分组"))return Task.FromResult(Group(1,"入门微单","在考虑入门相机。","喜欢轻便的微单",2));
        return Task.FromResult(reply);})){
        try{
          panel.taskBook=book;
          var project=Directory.CreateDirectory(Path.Combine(folder,"topic-fixture"));
          book.ConfigureTopics(true,true,true);book.Create("图鉴重构");
          Assert(book.EnableProjectAllApps(false),"Topics: exercise all-app classification with a restricted project list");
          var pin=book.Snapshot().Active;
          Assert(LinkSample(book,pin,new[]{project.FullName},true),"Topics: preserve existing project");
          book.Record("weixin.exe","我的密码是");
          book.Record("chatgpt.exe","test.");
          book.Record("chatgpt.exe","xyz");
          book.ObserveCommand("weixin.exe","http://example.org/login");
          book.ObserveCommand("weixin.exe","验证码");
          await book.Update(true);
          Assert(!book.NeedsUpdate&&calls==0&&book.Hint("weixin.exe")==null,"Topics: drop sensitive text and split URLs");
          reply=Group(0,"摄影入门","了解相机和镜头。");
          int screenshots=0;
          string url="https://www.example.com/photo";
          client.TestCodex=(role,input,image,ct,progress)=>{
            sent=input;
            if(image!=null)screenshots++;
            var search=client.TestSearch;
            search.Sources(new object[]{new System.Collections.Generic.Dictionary<string,object>{{"type","text_result"},{"url",url}}});
            search.Call(new System.Collections.Generic.Dictionary<string,object>{{"query","摄影入门"}},q=>url);
            return Task.FromResult(url);
          };
          toggle(true);
          var frame=WindowShot.ForTest("msedge.exe",()=>true,()=>{screenshots++;return new byte[]{1};});
          var result=await panel.TestAddress("找摄影入门教程",frame);
          toggle(false);
          Assert(result.EndsWith(url)&&!sent.Contains("图鉴")&&screenshots==0&&book.NeedsUpdate,"Topics: address search receives no screenshot or project");
          await book.Update(true);
          var photo=book.Hint("weixin.exe");
          Assert(photo?.Title=="摄影入门"&&photo.Files==null&&data.Contains("找摄影入门教程")&&!data.Contains("图鉴")&&!data.Contains("example.com"),"Topics: only submitted address instruction enters classification");
          book.Record("dingtalk.exe","轻便的微单");
          reply=Group(0,"入门微单","在考虑入门相机。","喜欢轻便的微单",1);
          await book.Update(true);
          Assert(calls==3&&book.Snapshot().Items.Count==2,"Topics: review an ambiguous subtask before splitting its history");
          Assert(book.Hint("weixin.exe")?.Id==photo.Id&&book.Hint("weixin.exe").Summary.Contains("轻便")&&book.Hint("weixin.exe").Related=="","Topics: reuse across messaging apps without linking project");
          book.Record("weixin.exe","选购相机");
          reply=Group(0,"摄影 入门","选择相机和镜头。");
          await book.Update(true);
          Assert(book.Snapshot().Items.Count==2&&book.Hint("chatgpt.exe")?.Id==photo.Id&&book.Hint("chatgpt.exe").Files==null,"Topics: duplicate title merged and no project in other apps");
          Assert(book.TypingHint("cocoscreator.exe","")?.Files!=null&&book.Snapshot().Active==pin,"Topics: work editor still has its pinned project");
          int before=calls;
          await panel.TestIme('q',"xj",app:"weixin.exe");
          Assert(calls==before&&book.TypingHint("code.exe","摄影入门怎么学").Id==photo.Id,"Topics: typing matches locally");
          book.RememberTurn("first",photo);
          reply=Group(0,"旅行计划","计划去云南。"+new string('景',150));
          var travel=await book.ResolveCommand("weixin.exe","想找一个旅游目的地",CancellationToken.None);
          Assert(travel?.Id!=null&&travel.Id!=photo.Id&&book.ForTurn("weixin.exe","first")?.Id==photo.Id,"Topics: open card follows its own topic after switching");
          reply=Group(2,"器材购买","旅行拍照时的镜头选择。","",1);
          client.TestCodex=(role,input,image,ct,progress)=>{sent=input;return Task.FromResult("可以先用轻便的变焦镜头。");};
          await panel.TestFollow("weixin.exe","旅拍带什么镜头好");
          Assert(sent.Contains("喜欢轻便的微单")&&sent.Contains("计划去云南")&&!sent.Contains(new string('景',101))&&!sent.Contains("图鉴"),"Topics: command uses selected task plus only a short related summary");
          Click("TaskButton");Click("WorkspaceTopics");panel.Get<System.Windows.Controls.ScrollViewer>("WorkspaceBody").ScrollToTop();
          await Task.Delay(90);Snap("topics");
          Click("TopicCorrect");Box("TopicSummary").Text="专注风景摄影。";Click("TopicSave");
          Click("TopicKeep");Click("TopicArchive");
          Assert(book.Snapshot().Items.Any(t=>t.Id==photo.Id&&t.LongTerm&&t.Archived&&t.Summary=="专注风景摄影。"),"Topics: correct, keep and archive");
          Click("TopicUse");Click("WorkBack");
          Assert(book.Hint("code.exe")?.Id==photo.Id&&book.Snapshot().Active==pin,"Topics: manual selection preserves the pinned project");
          using(var restart=new TaskBook(location,null)){
            Assert(restart.Hint("weixin.exe")?.Summary.Contains("专注风景摄影")==true&&restart.Snapshot().AllApps,"Topics: settings and summary survive restart");
          }
          book.Exclude("weixin.exe",true);
          book.Record("weixin.exe","排除这个程序");
          Assert(!book.NeedsUpdate&&book.Hint("weixin.exe")==null&&!photo.Current(),"Topics: exclusion blocks recording and invalidates in-flight hints");
          book.ConfigureTopics(true,false,false);
          Assert(book.Hint("msedge.exe")==null&&book.Hint("dingtalk.exe")?.Related=="","Topics: turn off all-app access and related summaries");
          book.Enable(false);
          Click("TaskButton");
          var related=panel.Get<System.Windows.Controls.CheckBox>("TopicRelated");
          related.IsChecked=true;
          related.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
          Assert(book.Snapshot().ShareRelated&&!book.Snapshot().Enabled&&book.Hint("code.exe")==null,"Topics: changing sharing while paused cannot enable collection");
          Click("WorkBack");
          Assert(book.Delete(photo.Id)&&!book.Snapshot().Items.Any(t=>t.Id==photo.Id),"Topics: delete topic");
        }finally{panel.taskBook=original;client.TestCodex=previous;toggle(false);}
      }
      var gate=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      using(var book=new TaskBook(Path.Combine(folder,"topic-cancel"),null,(r,d,c)=>gate.Task)){
        book.ConfigureTopics(true,true,true);
        book.Record("weixin.exe","旅行计划");
        var running=book.Update(true);
        book.Exclude("weixin.exe",true);
        gate.SetResult(Group(0,"旅行计划","准备行程。"));await running;
        Assert(book.Snapshot().Items.Count==0,"Topics: revoked source cannot finish a queued update");
      }
    }
    static async Task<int> TopicDemo(){
      // Empty test profile, fabricated inputs and a dummy project only.
      using(var model=new CodexText())
      using(var book=new TaskBook(folder,null,async (rules,data,ct)=>{
        var clock=Stopwatch.StartNew();
        string response=await model.Generate(rules,data,null,ct).ConfigureAwait(false);
        Console.WriteLine(clock.ElapsedMilliseconds+"ms "+response);
        return response;
      })){
        try{
          var project=Directory.CreateDirectory(Path.Combine(folder,"sample-project"));
          book.ConfigureTopics(true,true,true);
          book.Create("春游4活动开发");
          var pin=book.Snapshot().Active;
          Assert(LinkSample(book,pin,new[]{project.FullName},true),"Topics: bind test project");
          book.ObserveCommand("msedge.exe","帮我找摄影入门教程");
          await book.Update(true);
          var photo=book.Hint("weixin.exe");
          Assert(photo!=null&&photo.Files==null&&photo.Id!=pin,"Topics: browser creates a topic visible in Weixin");
          book.Record("dingtalk.exe","我刚开始学摄影，准备先买一台相机");
          await book.Update(true);
          book.Record("weixin.exe","我喜欢轻便的微单，索尼和佳能的入门机哪个适合我");
          await book.Update(true);
          Assert(book.Hint("weixin.exe")?.Id==photo.Id&&book.Snapshot().Items.Count==2,"Topics: reuse across three apps");
          var work=await book.ResolveCommand("cocoscreator.exe","查一下春游4活动相关的预制体",CancellationToken.None);
          Assert(work?.Id==pin&&work.Files!=null,"Topics: project still available in Cocos");
          if(book.NeedsUpdate)await book.Update(true);
          book.Record("weixin.exe","继续看相机，我想先学会控制光圈和快门");
          await book.Update(true);
          Assert(book.Hint("dingtalk.exe")?.Id==photo.Id&&book.Snapshot().Pinned&&book.Snapshot().Active==pin,"Topics: return to photography without changing project");
          var travel=await book.ResolveCommand("weixin.exe","我在规划去云南旅游，帮我安排大理和丽江行程",CancellationToken.None);
          var mixed=await book.ResolveCommand("weixin.exe","去云南旅行时拍风景，带什么镜头适合我",CancellationToken.None);
          Console.WriteLine("Mixed "+" "+mixed?.Title+" -> "+mixed?.Related);
          Assert(travel!=null&&travel.Id!=pin&&travel.Id!=photo.Id&&mixed?.Related.Length>0&&mixed.Files==null,"Topics: link trip and photography by summary");
          return 0;
        }catch(Exception e){Console.WriteLine(e.Message+" "+book.Status);return 1;}
      }
    }
  }
}
#endif
