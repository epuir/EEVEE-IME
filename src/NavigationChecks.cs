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

          // Simulate the native 0-key flow, starting with two nonadjacent
          // choices from the streamed list, in the user's click order.
          {
            string id=done.Split('\t')[1],refs=id+"2"+id+"0";
            var malformed=id+"#0:"+id+"5";
            var replace=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
            var parent=id+"#0:"+refs;
            Assert(!Discussion.ReadParent(ref malformed,replace)&&Discussion.ReadParent(ref parent,replace)&&
              parent==id&&replace.PageSelection==refs&&replace.ParentChoice<0,"Address: 0-key carries exact checked row handles");
            const string next="https://example.com/next",last="https://example.com/last";
            var batches=new List<string>();
            replace.Progress=(packet,rows)=>batches.Add(packet);
            client.TestCodex=(role,body,image,token,update)=>{
              var web=client.TestSearch;
              web.NavigationSources(null,new[]{Page(old),Page(extra),Page(next),Page(last)});
              Assert(role.Contains(PublicSearch.NextBatch)&&image==null&&web.VerifiedLink(old)==null&&
                web.VerifiedLink(extra)==null,"Address: previous checked and unchecked URLs excluded from new evidence");
              update(CommandChoice.Tag+"\n重复 | "+old+"\n新网页 | "+next+"\n");
              return Task.FromResult(CommandChoice.Tag+"\n重复 | "+extra+"\n新网页 | "+next+"\n补充 | "+last);
            };
            string changed=await panel.TestAddress("找网站",null,replace,parent:id);
            var second=changed.Split('\t')[1];
            Assert(batches.Count==2&&batches[0].Contains(next)&&!batches[0].Contains(last)&&
              batches[1]==changed&&replace.Options.Select(o=>o.Value).SequenceEqual(new[]{extra,fresh,next,last})&&
              replace.Options[1].Intro=="用途"&&!replace.Open,"Address: checked pages stay first as new matches stream in");
            var log=book.Dialogues;
            Assert(log.ChosenPages(second,"msedge.exe","test-address",second+"1"+second+"2")
              .Select(o=>o.Url).SequenceEqual(new[]{fresh,next})&&log.PageQuestion(second,"msedge.exe","test-address")=="找网站",
              "Address: a pinned original and a fresh streamed item can be joined from the new list");
            int attempts=0;
            client.TestCodex=(role,body,image,token,update)=>{
              attempts++;
              client.TestSearch.NavigationSources(null,new[]{Page(old),Page(last)});
              return Task.FromResult(old);
            };
            var empty=new Discussion{CanChoose=true,StreamChoices=true};
            parent=second+"#0:";
            Assert(Discussion.ReadParent(ref parent,empty)&&empty.PageSelection==""&&
              (await panel.TestAddress("找网站",null,empty,parent:parent)).StartsWith("!\t暂无其他网址")&&attempts==2&&!empty.Open,
              "Address: 0 without checks excludes all earlier batches on retry and restores the card on exhaustion");
            empty.PageSelection=second+"4";
            Assert((await panel.TestAddress("找网站",null,empty,parent:second)).StartsWith("!\t")&&attempts==2,
              "Address: no search if a page handle was never offered");
          }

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

          // Simulate a stale continuation and an article that outranks the
          // destination in search. The first packet is already selectable.
          const string home="https://www.bilibili.com/",article="https://news.example.com/bilibili";
          foreach(bool streamArticle in new[]{true,false}){
            var key="named-site-"+streamArticle;
            book.Dialogues.Complete(null,"msedge.exe","test-address","","找游戏攻略","游戏资讯",null,
              CancellationToken.None,visit:book.Dialogues.BeginField(null,"test-address",key));
            var packets=new List<string[]>();
            var named=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=streamArticle,
              Progress=(packet,rows)=>packets.Add(rows.Select(row=>row.Value).ToArray())};
            client.TestCodex=(role,body,image,token,update)=>{
              if(client.TestSearch==null)return Task.FromResult("NONE");
              Assert(!body.Contains("找游戏攻略")&&!role.Contains(DialogueBook.ReopenRules)&&image==null,
                "Address: standalone site skips unrelated history and does not send an image");
              if(!streamArticle){
                client.TestSearch.NavigationSources(ActionFor("B站"),new[]{Hit(article,"B站功能介绍")});
                return Task.FromResult(article);
              }
              if(packets.Count!=1||packets[0].Single()!=home)throw new Exception("Home blocked on web search");
              client.TestSearch.NavigationSources(ActionFor("B站"),new[]{Hit(article,"B站功能介绍"),Hit(home,"哔哩哔哩")});
              string partial=CommandChoice.Tag+"\n功能介绍 | "+article+"\n";
              update(partial);
              return Task.FromResult(partial+"哔哩哔哩 | "+home);
            };
            var wire=await panel.TestAddress("我想看b站了",null,named,fieldKey:key);
            Assert(!named.Open&&wire.Contains(home)&&(!wire.Contains(article)||wire.IndexOf(home,StringComparison.Ordinal)<wire.IndexOf(article,StringComparison.Ordinal)),
              "Address: named website outranks third-party news even after a prior turn, streaming="+streamArticle);
            if(streamArticle)Assert(packets.Count>0&&packets.All(urls=>urls.First()==home&&urls.Count(u=>u==home)==1)&&
              named.Options.Select(row=>row.Value).SequenceEqual(new[]{home,article})&&named.Options[1].Label=="news.example.com",
              "Address: first packet offers the homepage, related coverage stays available second, no duplicate homepage");
          }
          const string video=home+"video/BV1abc123456/";
          client.TestCodex=(role,body,image,token,update)=>{
            if(client.TestSearch==null)return Task.FromResult("NONE");
            client.TestSearch.NavigationSources(ActionFor("B站 摄影入门"),new[]{Hit(home,"哔哩哔哩"),Hit(video,"摄影入门教学视频")});
            return Task.FromResult(video);
          };
          var specific=await panel.TestAddress("我想看B站上的摄影入门教学视频",null,new Discussion{CanChoose=true});
          Assert(specific.Contains(video)&&specific.IndexOf(home,StringComparison.Ordinal)==specific.IndexOf(video,StringComparison.Ordinal),
            "Address: keep a requested on-site video ahead of the generic homepage");

          string prior=book.Dialogues.Complete(null,"msedge.exe","test-address","","去视频网站学摄影","推荐首页",null,CancellationToken.None);
          var rejectedSite=new Discussion{CanChoose=true,ParentChoice=-1};
          client.TestCodex=(role,body,image,token,update)=>{
            if(client.TestSearch==null)return Task.FromResult("NONE");
            if(!role.Contains(CommandChoice.Different)||!body.Contains("去视频网站学摄影"))throw new Exception("Lost prior request");
            client.TestSearch.NavigationSources(ActionFor(home),new[]{Hit(home,"哔哩哔哩"),Hit(video,"另一门摄影课")});
            return Task.FromResult(video);
          };
          var adjusted=await panel.TestAddress("B站",null,rejectedSite,parent:prior);
          Assert(adjusted.EndsWith(video)&&!adjusted.Contains("官网直达"),"Address: explicit rejection uses the platform as a refinement");
          var memory=panel.TestSites;
          string receipt=null;
          var fast=new Discussion{CanChoose=true,StreamChoices=true,Progress=(packet,rows)=>{
            if(receipt==null)receipt="ic\t"+packet.Split('\t')[1]+"\t0";
          }};
          client.TestCodex=(role,body,image,token,update)=>{
            Assert(receipt!=null&&memory.Snapshot().Length==0,"Site: preview and highlight cannot train");
            Assert(!memory.Receipt("wrong-process",receipt)&&!memory.Receipt("test-address",receipt+"0"),
              "Site: wrong owner and malformed receipt ignored");
            Assert(memory.Receipt("test-address",receipt)&&!memory.Receipt("test-address",receipt),
              "Site: commit during first packet is accepted exactly once, before ranking completes");
            return Task.FromResult("NONE");
          };
          await panel.TestAddress("我想看b站了",null,fast);
          Assert(memory.Snapshot().Single().Value==home,"Site: Bilibili selection stored");
          int lookupsBeforeRecall=0;
          client.TestCodex=(role,body,image,token,update)=>{lookupsBeforeRecall++;throw new Exception("Cache miss");};
          var hit=await panel.TestAddress("打开哔哩哔哩官网",null,new Discussion{CanChoose=true},fieldKey:"named-site-True");
          Assert(hit.Contains("官网记忆")&&!hit.Contains("已联网")&&hit.EndsWith(home)&&lookupsBeforeRecall==0,
            "Site: recall across aliases without a planner, topic request, search or refill");
          Assert(new SiteMemory(folder).Begin("去B站","new-process")?.Recall==home&&
            !System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"sites.v1"))).Contains("bilibili"),
            "Site: encrypted address survives process restart");
          Assert(memory.Begin("看B站的摄影教程","test-address")?.Recall==null,"Site: specific content is not a shortcut");
          memory.Enabled=false;
          Assert(new SiteMemory(folder).Begin("去B站","test-address")==null,"Site: paused after restart");
          memory.Enabled=true;
          Click("ManageSites");
          var siteList=panel.Get<ListBox>("SiteRows");
          siteList.SelectedIndex=0;
          Assert(siteList.Items.Count==1&&siteList.SelectedValue is string&&panel.Get<Button>("ForgetSite").IsEnabled,
            "Site: settings list offers only the confirmed entry");
          Click("ForgetSite");Click("ManageSites");
          Assert(new SiteMemory(folder).Snapshot().Length==0&&memory.Begin("打开B站","a")?.Recall==null,"Site: forget one site");
          const string douban="https://www.douban.com/";
          client.TestCodex=(role,body,image,token,update)=>{
            if(client.TestSearch==null)return Task.FromResult("NONE");
            client.TestSearch.NavigationSources(ActionFor("豆瓣"),new[]{Hit(article,"豆瓣新闻"),Hit(douban,"豆瓣")});
            return Task.FromResult(CommandChoice.Tag+"\n新闻 | "+article+"\n官网 | "+douban);
          };
          async Task<string> OfferSite(){
            var result=await panel.TestAddress("打开豆瓣",null,new Discussion{CanChoose=true,StreamChoices=true});
            return "ic\t"+result.Split('\t')[1]+"\t";
          }
          string news=await OfferSite();
          Assert(!memory.Receipt("test-address",news+"0")&&!memory.Receipt("test-address",news+"1")&&memory.Snapshot().Length==0,
            "Site: article cannot train or be replayed as another selection");
          string stale=await OfferSite();
          memory.Clear();
          Assert(!memory.Receipt("test-address",stale+"1"),"Site: clear revokes old cards");
          string other=await OfferSite();
          Assert(memory.Receipt("test-address",other+"1")&&memory.Begin("我想去豆瓣","later")?.Recall==douban,
            "Site: learn a non-built-in homepage from the second choice");
          foreach(var invalid in new[]{douban+"?id=1",douban+"#/page",article,"https://www.douban.com.example.org/","https://login.example.org/"}){
            var lookup=PublicSearch.For("打开豆瓣");lookup.CanChoose=true;lookup.AddressBar("chrome.exe");
            lookup.NavigationSources(ActionFor("豆瓣"),new[]{Hit(invalid,"豆瓣新闻")});
            Assert(!lookup.SiteMatch("豆瓣",invalid),"Site: avoid unrelated or non-home link "+invalid);
          }
          Click("ManageSites");Click("ClearSites");Click("CancelClearSites");
          Assert(memory.Snapshot().Length==1,"Site: cancel clear keeps the address");
          Click("ClearSites");Click("ConfirmClearSites");Click("ManageSites");
          Assert(new SiteMemory(folder).Snapshot().Length==0,"Site: clear from settings removes persisted addresses");
          {
            var pages=Enumerable.Range(1,10).Select(i=>"https://example.org/lesson/"+i).Concat(new[]{douban}).ToArray();
            string ListPages(int n)=>CommandChoice.Tag+"\n"+string.Join("\n",pages.Take(n)
              .Select((u,i)=>"页面"+(i+1)+" | "+u+CommandChoice.InfoTag+"已核对的入口"))+"\n";
            var counts=new List<int>();
            var many=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,PagedChoices=true,
              Progress=(packet,rows)=>counts.Add(rows.Length)};
            client.TestCodex=(role,input,image,token,update)=>{
              client.TestSearch.NavigationSources(ActionFor("豆瓣"),pages.Select(u=>Hit(u,u==douban?"豆瓣":"教程")).ToArray());
              update(ListPages(5));update(ListPages(6));update(ListPages(11));
              return Task.FromResult(ListPages(11));
            };
            string wire=await panel.TestAddress("打开豆瓣",null,many);
            string turn=wire.Split('\t')[1];
            Assert(counts.SequenceEqual(new[]{5,6,11})&&many.Options.Select(r=>r.Value).SequenceEqual(pages)&&
              book.Dialogues.PageOptions(turn,"msedge.exe","test-address").Select(p=>p.Url).SequenceEqual(pages)&&
              SiteNavigation.Prioritize(new CommandChoice(douban),many.Options,true).Length==pages.Length,
              "Address: streamed additions and homepage prioritization preserve later pages");
            string prefix="ic\t"+turn+"\t";
            Assert(new[]{"","00","010","+10","１０","10 ","2730","99999"}.All(bad=>!memory.Receipt("test-address",prefix+bad))&&
              memory.Receipt("test-address",prefix+"10")&&memory.Begin("打开豆瓣","later")?.Recall==douban,
              "Site: confirm the global homepage index on page three, reject malformed receipts");
            memory.Clear();
            string kept="@"+turn+"0010"+turn+"0005",parent=turn+"#0:"+kept;
            var replace=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,PagedChoices=true};
            Assert(Discussion.ReadParent(ref parent,replace)&&parent==turn&&replace.PageSelection==kept&&replace.ParentChoice<0,
              "Address: accept checked handles beyond page one on a 0-key refresh");
            client.TestCodex=(role,input,image,token,update)=>{
              client.TestSearch.NavigationSources(null,new[]{Page(fresh),Page(old)});
              return Task.FromResult(CommandChoice.Tag+"\n新网址 | "+fresh+"\n另一项 | "+old);
            };
            var changed=await panel.TestAddress("打开豆瓣",null,replace,parent:parent);
            Assert(changed.Contains(douban)&&replace.Options.Select(p=>p.Value).SequenceEqual(new[]{douban,pages[5],fresh,old}),
              "Address: retain exact checked URLs from pages three and two in click order");
          }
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
