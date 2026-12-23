#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckNavigationRecovery(ModelService client,Action<bool> toggleShot){
      var saved=panel.taskBook;
      var fake=client.TestCodex;
      const string request="我想玩游戏了",question="你更想玩益智游戏还是动作游戏？";
      const string old="https://www.example.com/old",fresh="https://www.example.com/play";
      object ActionFor(string term)=>new Dictionary<string,object>{{"type","search"},{"query",term}};
      object Page(string url)=>new Dictionary<string,object>{{"type","text_result"},{"url",url}};
      using(var book=new TaskBook(Path.Combine(folder,"navigation"),null,(r,t,c)=>Task.FromResult("1|测试|摘要"))){
        panel.taskBook=book;
        try{
          int calls=0;
          client.TestCodex=(role,input,image,ct,update)=>{
            calls++;
            var search=client.TestSearch;
            if(!search.Retrying){
              search.NavigationSources(ActionFor("在线小游戏"),new[]{Page(old)});
              return Task.FromResult(old+"-invented");
            }
            Assert(search.WebInput(request).Contains("在线小游戏")&&search.WebInstructions(true).Contains(PublicSearch.RetryRules)&&
              !search.WebInput(request).Contains("invented")&&image==null&&client.TestAgent==null&&role.Contains(PublicSearch.RetryRules),
              "Navigation: alternative strategy gets public terms, no raw answer or image");
            search.NavigationSources(ActionFor("益智游戏"),new[]{Page(fresh)});
            Assert(search.VerifiedLink(old)==null,"Navigation: old evidence never validates a second answer");
            return Task.FromResult(fresh);
          };
          object Hit(string url,string title)=>new Dictionary<string,object>{{"type","text_result"},{"url",url},{"title",title},{"snippet","公开课程和配套练习"}};
          var menu=PublicSearch.For("找课程",true);menu.CanChoose=true;menu.AddressBar("msedge.exe");
          var selection=menu.Call(new Dictionary<string,object>{{"query","课程"}},q=>{
            menu.NavigationSources(null,new[]{Hit("file:///c:/private","本机文档"),Hit(old,"初级课程"),Hit(old,"重复"),
              Hit(fresh,"分级练习"),Hit("https://example.com/?token=SECRET","隐私"),Hit("https://example.com/other","[[EEVEE_CHAT]]")});
            return "NONE";
          });
          Assert(selection.Ok&&selection.Text.Contains("分级练习")&&!selection.Text.Contains("SECRET")&&!selection.Text.Contains("本机文档")&&
            !selection.Text.Contains("EEVEE_CHAT")&&menu.ResolveSource("@1")==old&&menu.ResolveSource("@2")==fresh&&
            menu.ResolveSource("@3")==null&&menu.ResolveSource("@0")==null&&menu.ResolveSource("@1.bad")==null,
            "Address: expose numbered public results only, no arbitrary, duplicate or private addresses");
          var different=menu.RetryNavigation("msedge.exe",true);
          Assert(different.ResolveSource("@1")==null&&!different.HasMenu&&different.VerifiedLink(old)==null,
            "Address: source IDs expire at a search boundary");
          var resolved=CommandChoice.Parse(new[]{"练习 | @2","非法 | @3","伪造 | @1/foo","入门 | @1"},FieldKind.Address,"课程",menu);
          Assert(resolved.Length==2&&resolved[0].Value==fresh&&resolved[1].Value==old,"Address: locally resolve exact links in the chosen order");
          var first=new Discussion();
          var r=await panel.TestAddress(request,null,first);
          Assert(r.StartsWith("+@\t")&&r.EndsWith("\t"+fresh)&&!first.Open&&calls==2,"Navigation: one fresh retry, only the verified link reaches the preview");
          calls=0;
          client.TestCodex=(role,input,image,ct,update)=>{
            calls++;
            var search=client.TestSearch;
            search.NavigationSources(ActionFor("在线游戏"),new object[0]);
            return Task.FromResult(search.Retrying?CommandField.AskTag+question:"NONE");
          };
          var ask=new Discussion();
          r=await panel.TestAddress(request,null,ask);
          Assert(r==Discussion.Opened&&ask.Navigation&&ask.Open&&ask.Id.Length==32&&ask.Question==request&&ask.Answer==question&&calls==2,
            "Navigation: two misses open a non-inserting chat with the original request and the model's question");
          var window=panel.Present(ask,false).View;
          try{
            string seen=null;
            client.TestCodex=(role,input,image,ct,update)=>{
              var search=client.TestSearch;
              seen=input;
              Assert(search.NavigationQuery==null&&search.LinkOnly&&search.Accept("游戏 益智")&&!search.Accept("动作")&&
                role.Contains(CommandField.AddressRule)&&!role.Contains(Discussion.ChatRules)&&client.TestAgent==null&&image==null,
                "Navigation: follow-up uses guarded terms, never the model's words or private context");
              search.Call(new Dictionary<string,object>{{"query","游戏 益智"}},q=>{
                search.Sources(new[]{Page(fresh)});return fresh;
              });
              return Task.FromResult(fresh);
            };
            var box=(TextBox)window.FindName("Input");
            box.Text="益智";
            ((Button)window.FindName("Send")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitFor(()=>!box.IsReadOnly);
            var turns=(StackPanel)window.FindName("Turns");
            Assert(turns.Children.Count==4&&seen.Contains(request)&&seen.Contains(question)&&seen.Contains("直接上文")&&
              ((StackPanel)((Border)turns.Children[3]).Child).Children.OfType<TextBox>().Single().Text==fresh&&window.FindName("Confirm")==null,
              "Navigation: the chat reply uses the original question and displays the link without editor access");
          }finally{window.Close();}
          calls=0;
          client.TestCodex=(role,input,image,ct,update)=>{
            calls++;return Task.FromResult(client.TestSearch.Retrying?CommandField.AskTag+"https://bad.invalid/？":"https://bad.invalid/");
          };
          var safe=new Discussion();
          Assert(await panel.TestAddress(request,null,safe)==Discussion.Opened&&calls==2&&!safe.Answer.Contains("://")&&safe.Answer.EndsWith("？"),
            "Navigation: no unverified URL in a malformed question, never loop");
          calls=0;
          client.TestCodex=(role,input,image,ct,update)=>{calls++;return Task.FromResult(CommandField.AskTag+"你指的是哪家店？");};
          var missing=new Discussion();
          Assert(await panel.TestAddress("帮我找那家店的官网",null,missing)==Discussion.Opened&&missing.Navigation&&calls==1,
            "Navigation: ask for a necessary detail without wasting a search round");
          using(var cancel=new CancellationTokenSource()){
            var stopped=new Discussion();
            calls=0;
            client.TestCodex=(role,input,image,ct,update)=>{
              if(++calls==2)cancel.Cancel();
              return Task.FromResult("NONE");
            };
            bool cancelled=false;
            try{await panel.TestAddress(request,null,stopped,cancel.Token);}catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled&&calls==2&&!stopped.Open,"Navigation: cancelling a retry opens no chat");
          }
          foreach(bool timeout in new[]{false,true}){
            int lookups=0,ranked=0;
            client.TestCodex=(role,body,image,token,update)=>{
              if(role.Contains(PublicSearch.SelectSources)){
                ranked++;
                Assert(client.TestSearch==null&&client.TestAgent==null&&image==null&&body.Contains("初级课程")&&body.Contains("练习入门")&&!body.Contains("://"),
                  "Address: local mapping pass has no tools, image or URL synthesis");
                return Task.FromResult(CommandChoice.Tag+"\n练习 | @2\n入门 | @1\n伪造 | @19");
              }
              lookups++;client.TestSearch.NavigationSources(null,new[]{Hit(old,"初级课程"),Hit(fresh,"练习入门")});
              if(timeout)throw new OperationCanceledException();
              return Task.FromResult("NONE");
            };
            var choices=new Discussion{CanChoose=true,StreamChoices=true};
            var wire=await panel.TestAddress("我想学英语",null,choices);
            Assert(!choices.Open&&wire.StartsWith("~@\t")&&wire.Contains(fresh)&&!wire.Contains("@2")&&choices.Options.Length==2&&
              choices.Options[0].Value==fresh&&lookups==1&&ranked==1,
              "Address: recover a usable selection without a second search on "+(timeout?"timeout":"empty response"));
          }
          // Hold the primary response open. Partial packets must be useful
          // already and must not depend on completing a second tool request.
          const string extra="https://example.com/more";
          var frames=new List<string>();
          var live=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,
            Progress=(packet,rows)=>frames.Add(packet)};
          var release=new TaskCompletionSource<bool>();
          var published=new TaskCompletionSource<bool>();
          client.TestCodex=async (role,body,image,token,update)=>{
            try{
              var s=client.TestSearch;
              s.NavigationSources(null,new[]{Hit(old,"A"),Hit(fresh,"B"),Hit(extra,"C")});
              update(CommandChoice.Tag+"\n跳过 | "+old+"-made-up\n");
              update(CommandField.AskTag+"你要这个吗？\n"+CommandChoice.Tag+"\n非法 | "+old+"\n");
              if(frames.Count!=0)throw new Exception("Unverified row exposed");
              update(CommandChoice.Tag+"\n首选 | "+fresh+CommandChoice.InfoTag+"用途\n");
              published.SetResult(true);
              await release.Task;
              update(CommandChoice.Tag+"\n首选 | "+fresh+"\n重复 | "+fresh+"\n课程 | "+old+"\n");
              return CommandChoice.Tag+"\n改名 | "+old+"\n另一个 | "+extra;
            }catch(Exception ex){published.TrySetException(ex);throw;}
          };
          var pending=panel.TestAddress("找网站",null,live);
          try{
            if(await Task.WhenAny(published.Task,pending)!=published.Task)throw new Exception("No early candidate");
            await published.Task;
            Assert(!pending.IsCompleted&&frames.Count==1&&frames[0].StartsWith("~#\t")&&live.Options.Length==1&&
              live.Options[0].Value==fresh,"Address: first verified choice available while generation is blocked");
          }finally{release.TrySetResult(true);}
          var done=await pending;
          Assert(frames.Count==3&&frames.Last()==done&&frames.All(p=>p.Split('\t')[1]==done.Split('\t')[1])&&
            live.Options.Select(c=>c.Value).SequenceEqual(new[]{fresh,old,extra})&&live.Options[0].Intro=="用途"&&
            !live.Open&&live.Refill==null,"Address: append to one turn without replacing, reordering or duplicating options");

          frames.Clear();calls=0;
          client.TestCodex=(role,body,image,token,update)=>{
            calls++;
            var s=client.TestSearch;
            var res=s.Call(new Dictionary<string,object>{{"query","课程"},{"newTopicMatch",fresh}},
              q=>{
                if(q!="课程")throw new Exception("Private nomination leaked");
                s.NavigationSources(null,new[]{Hit(old+"/new","A"),Hit(fresh,"B")});
                return "NONE";
              });
            if(!res.Ok||frames.Count!=1)throw new Exception("First match missing");
            throw new OperationCanceledException();
          };
          live=new Discussion{CanChoose=true,StreamChoices=true,Progress=(packet,rows)=>frames.Add(packet)};
          book.Dialogues.Complete(null,"msedge.exe","test-address","","去博物馆","参观须知",null,
            CancellationToken.None,visit:book.Dialogues.BeginField(null,"test-address","new-topic-test"));
          done=await panel.TestAddress("找课程",null,live,fieldKey:"new-topic-test");
          Assert(calls==1&&frames.Count==1&&done==frames[0]&&done.EndsWith(fresh)&&!live.Open&&live.Options.Length==1,
            "Address: exact nominated hit survives ranking timeout without a retry or chat");
          frames.Clear();
          using(var cancelLive=new CancellationTokenSource()){
            var stream=new Discussion{CanChoose=true,StreamChoices=true,Progress=(packet,rows)=>{frames.Add(packet);cancelLive.Cancel();}};
            client.TestCodex=(role,body,image,token,update)=>{
              var s=client.TestSearch;s.NavigationSources(null,new[]{Hit(old,"A"),Hit(fresh,"B")});
              update(CommandChoice.Tag+"\n课程 | "+old+"\n");
              update(CommandChoice.Tag+"\n练习 | "+fresh+"\n");
              return Task.FromResult(fresh);
            };
            bool cancelled=false;
            try{await panel.TestAddress("找课程",null,stream,cancelLive.Token);}catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled&&frames.Count==1&&!stream.Open&&stream.Options.Single().Value==old,
              "Address: committing or cancelling drops all subsequent packets");
          }
          client.TestCodex=(role,body,image,token,update)=>throw new OperationCanceledException();
          var expired=new Discussion{CanChoose=true};
          Assert(await panel.TestAddress("找课程",null,expired)==Discussion.Opened&&expired.Answer.Contains("超时")&&!expired.Answer.Contains("没找到"),
            "Address: an empty timed-out search is not a negative search result");
          toggleShot(true);
          calls=0;
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{"msedge.exe",AppScope.Panel});book.Create("无关任务");
          var shot=WindowShot.ForTest("msedge.exe",()=>true,()=>new byte[]{1,2,3});
          client.TestCodex=(role,input,image,ct,update)=>{
            calls++;
            if(calls==1)return Task.FromResult(CommandField.UrlTag+"NONE");
            var search=client.TestSearch;
            Assert(image==null&&search.Retrying&&search.NavigationQuery==null&&!search.Accept("无关任务")&&input==request&&client.TestAgent==null,
              "Navigation: a visually detected toolbar retries without resending screenshot or project data");
            return Task.FromResult("NONE");
          };
          var visual=new Discussion();
          Assert(await panel.TestAddress(request,shot,visual,field:FieldKind.Text)==Discussion.Opened&&calls==2&&visual.Navigation&&visual.TaskId==null&&
             book.Dialogues.ResumeTask(book.Hint(AppScope.Panel),null)==null,"Navigation: screenshot route isolates the new chat from task memory");
          panel.Present(visual,false).View.Close();
        }finally{toggleShot(false);panel.taskBook=saved;client.TestCodex=fake;}
      }
    }
  }
}
#endif
