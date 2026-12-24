#if CHECK
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task WarmTestNavigation()=>service.WarmTestNavigation();
    internal Task<Discussion> TestNavigationReply(Discussion chat,string text)=>Discuss(chat,text,System.Threading.CancellationToken.None);
    internal void SimulateUnverifiedFirstPage(bool both=false){
      service.TestCodex=(role,input,image,token,progress)=>{
        if(!both||service.TestSearch.Retrying)service.TestCodex=null;
        if(service.TestSearch.Retrying)return Task.FromResult(CommandField.AskTag+"你喜欢玩哪一类游戏？");
        service.TestSearch.NavigationSources(new System.Collections.Generic.Dictionary<string,object>{{"type","search"},{"query","在线小游戏"}},Array.Empty<object>());
        return Task.FromResult("https://unverified.invalid/");
      };
    }
  }
  internal static partial class Checks {
    // Real Codex and live search, with synthetic field metadata and no window capture.
    static int IntentDemo(Application app,bool timing=false){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          async Task<string[]> Run(string prompt,string parent="",FieldKind field=FieldKind.Address){
            var timer=Stopwatch.StartNew();
            CodexText.TestTiming=s=>Console.WriteLine(timer.ElapsedMilliseconds+"ms "+s);
            var result=await panel.TestFollow("msedge.exe",prompt,parent,field:field);
            Console.WriteLine(field+" "+prompt+" "+timer.ElapsedMilliseconds+"ms -> "+result);
            Console.WriteLine("Public lookups: "+(panel.LastLookup?.LiveLookups>0?panel.LastLookup.LiveLookups:panel.LastLookup?.Queries.Length??0));
            var parts=result.Split('\t');
            Assert(parts.Length==4&&!parts[3].Contains("[[EEVEE_"),"Clean command preview");
            return parts;
          }
          void Link(string[] result){
            Assert(result[0]=="+@"&&result[2].Contains("网址 · 已联网")&&PublicSearch.PublicUrl(result[3]),"One verified URL");
          }
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="navigation-demo"){
            var sample=Environment.GetEnvironmentVariable("EEVEE_NAV_SAMPLE");
            if(!string.IsNullOrEmpty(sample)){
              var watch=Stopwatch.StartNew();
              if(Environment.GetEnvironmentVariable("EEVEE_NAV_WARM")=="1"){
                await panel.WarmTestNavigation();
                Console.WriteLine("Worker startup before command "+watch.ElapsedMilliseconds+"ms");
                watch.Restart();
              }
              CodexText.TestTiming=phase=>Console.WriteLine(watch.ElapsedMilliseconds+"ms "+phase);
              var probe=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
              string firstUrl=null;long firstTime=-1;
              probe.Progress=(packet,rows)=>{
                if(firstUrl==null){firstUrl=rows[0].Value;firstTime=watch.ElapsedMilliseconds;}
                Console.WriteLine("Selectable "+watch.ElapsedMilliseconds+"ms count="+rows.Length+" "+rows[rows.Length-1].Display);
              };
              const string key="test-address-key";
              if(Environment.GetEnvironmentVariable("EEVEE_PRIOR_NAV")=="1"){
                var log=panel.taskBook.Dialogues;
                log.Complete(null,"msedge.exe","test-address","","找个交互特效","https://example.com/effect",null,
                  System.Threading.CancellationToken.None,visit:log.BeginField(null,"test-address",key));
              }
              var wire=await panel.TestAddress(sample,null,probe,fieldKey:key);
              var evidence=panel.LastNavigation;
              Console.WriteLine("Primary "+watch.ElapsedMilliseconds+" ms retry="+evidence?.Retrying+" "+wire+" "+probe.Answer);
              if(probe.Refill!=null)await probe.MoreChoices(System.Threading.CancellationToken.None);
              Console.WriteLine("First "+firstTime+"ms complete "+watch.ElapsedMilliseconds+"ms");
              Assert(firstUrl!=null&&firstUrl==probe.Options[0].Value,"First selectable URL keeps its position");
              var home=SiteNavigation.Direct(sample);
              if(home!=null)Assert(firstUrl==home.Value&&wire.Contains("官网直达"),"Official homepage before search results");
              var expected=Environment.GetEnvironmentVariable("EEVEE_NAV_EXPECTED");
              if(!string.IsNullOrEmpty(expected))Assert(firstUrl==expected,"Requested homepage is the first result");
              int minimum=home==null&&string.IsNullOrEmpty(expected)?2:1;
              Assert(!probe.Open&&probe.ChoosingLink&&probe.Options?.Length>=minimum,"Verified destinations precede clarification");
              foreach(var row in probe.Options)Assert(row.Value==home?.Value||evidence.VerifiedLink(row.Value)==row.Value,"Verified "+row.Display);
              var again=Environment.GetEnvironmentVariable("EEVEE_NAV_RECALL");
              if(!string.IsNullOrEmpty(again)){
                Assert(panel.TestSites.Receipt("test-address","ic\t"+wire.Split('\t')[1]+"\t0"),"Simulated successful site commit");
                Assert(new SiteMemory(folder).Begin(again,"new-process")?.Recall==firstUrl,"Persisted homepage");
                watch.Restart();
                var repeat=await panel.TestAddress(again,null,new Discussion{CanChoose=true},fieldKey:key);
                Console.WriteLine("Recall "+watch.ElapsedMilliseconds+"ms -> "+repeat);
                Assert(repeat.EndsWith(firstUrl)&&repeat.Contains("官网记忆")&&!repeat.Contains("已联网")&&panel.LastNavigation==evidence,
                  "No second search or model call");
              }
              code=0;return;
            }
            const string text="我想玩游戏了";
            if(Environment.GetEnvironmentVariable("EEVEE_PICK_DEMO")=="1"){
              foreach(string prompt in new[]{"帮我给武器展示预制体起个英文名","42加58等于多少，只要数字","想试试新爱好，有什么方向？"}){
                var chat=new Discussion{CanChoose=true,Force=prompt.Contains("爱好")};
                var result=await panel.RouteTest(chat,prompt,prompt.Contains("数字")?FieldKind.Number:FieldKind.Text);
                Console.WriteLine(prompt+" -> "+result+" "+chat.Answer+" candidates="+(chat.Options?.Length??0));
                if(chat.Open){
                  var room=panel.Present(chat,false);
                  await Task.Delay(180);
                  ChatSnap(room.View,"LiveChoices");room.View.Close();
                }
                Assert(!result.Contains("[[EEVEE_")&&!result.StartsWith("!"),"Choice markers stay internal");
              }
              code=0;return;
            }
            if(Environment.GetEnvironmentVariable("EEVEE_NAV_FOLLOW")=="1"){
              var clarify=new Discussion();
              panel.SimulateUnverifiedFirstPage(true);
              Assert(await panel.TestAddress(text,null,clarify)==Discussion.Opened&&clarify.Navigation,"Two misses start a chat");
              var watch=Stopwatch.StartNew();
              CodexText.TestTiming=phase=>Console.WriteLine(watch.ElapsedMilliseconds+"ms "+phase);
              var reply=await panel.TestNavigationReply(clarify,"能直接在网页里玩的益智游戏");
              Console.WriteLine("Chat follow-up "+watch.ElapsedMilliseconds+"ms -> "+reply.Answer);
              Assert(reply.Open&&panel.LastLookup.VerifiedLink(reply.Answer)==reply.Answer,"Chat follow-up shows only a live verified link");
              code=0;return;
            }
            foreach(bool retry in new[]{false,true}){
              if(retry)panel.SimulateUnverifiedFirstPage();
              var timer=Stopwatch.StartNew();
              var chat=new Discussion{CanChoose=true};
              var result=await panel.TestAddress(text,null,chat);
              Console.WriteLine(text+" simulatedMiss="+retry+" elapsed="+timer.ElapsedMilliseconds+"ms retry="+panel.LastLookup?.Retrying+
                " lookups="+panel.LastLookup?.LiveLookups+" result="+(chat.Open?chat.Answer:result));
              Assert(!retry||panel.LastLookup.Retrying,"Failed candidate triggers real alternative search");
              if(chat.Open)Assert(result==Discussion.Opened&&chat.Navigation&&chat.Id.Length>0,"Question in independent room");
              else if(chat.Options!=null){
                Assert(chat.Options.Length>=2&&chat.Options.Length<=5&&chat.ChoosingLink&&result.StartsWith("~@\t"),"Navigation lists multiple verified pages");
                foreach(var row in chat.Options)Assert(panel.LastLookup.VerifiedLink(row.Value)==row.Value,"Verified "+row.Display);
              }else Link(result.Split('\t'));
            }
            code=0;return;
          }
          const string request="带我去好玩的地方";
          var first=await Run(request);
          if(first[0]=="?@")first=await Run("就在浏览器里，给我一个可以直接玩的互动网站，随你挑",first[1]);
          Link(first);
          if(timing){
            for(int i=0;i<2;i++)Link(await Run(request));
            code=0;return;
          }
          var ask=await Run("帮我找到那家店的官网");
          Assert(ask[0]=="?@"&&ask[1].Length==32,"Missing identity triggers a non-insertable clarification");
          var next=await Run("宜家中国",ask[1]);
          Link(next);
          Assert(next[2].Contains("参考 1 轮"),"Reply preserves the original task");
          var keywords=await Run(request,field:FieldKind.Search);
          Assert(keywords[0]=="+@"&&keywords[2].StartsWith("搜索词")&&!keywords[3].Contains("://"),"Search field gets keywords");
          code=0;
        }catch(Exception e){Console.WriteLine(e);}
        finally{CodexText.TestTiming=null;panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
