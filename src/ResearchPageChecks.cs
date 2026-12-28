#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckResearchPage(ModelService client){
      var saved=panel.taskBook;
      var fake=client.TestCodex;
      var priorRead=client.TestPageText;
      const string app="msedge.exe",owner="test-address",topic="最近3个月 GPT 和 Token 的价格变化";
      const string other="https://www.example.com/excluded",announcement="https://www.example.com/changes";
      string[] links={ExamplePageUrl,other,announcement};
      string[] picked=Array.Empty<string>();
      string jsonReply=ExamplePageJson;
      string pages=Path.Combine(folder,"WebPages");
      int calls=0;
      var json=new JavaScriptSerializer();
      using(var book=new TaskBook(Path.Combine(folder,"pages"),null,(r,t,c)=>Task.FromResult("1|测试|摘要"))){
        panel.taskBook=book;
        var log=book.Dialogues;
        Window chat=null;
        ResearchWindow window=null;
        try{
          panel.PageTestTransport=(wire,notify)=>{
            var row=json.Deserialize<Dictionary<string,object>>(wire);
            string method=(string)row["method"];
            if(method=="initialized")return;
            object id=row["id"];
            void Send(object result)=>notify(json.Serialize(new{id,result}));
            const string threadId="page",turnId="one";
            switch(method){
              case "initialize":Send(new{});break;
              case "account/read":Send(new{account=new{type="chatgpt"}});break;
              case "config/read":Send(new{config=new{web_search="live"}});break;
              case "thread/start":
                Assert(wire.Contains("JSON")&&wire.Contains("web_search")&&!wire.Contains("800 字")&&!wire.Contains(PublicSearch.Name),
                  "Page: dedicated live worker with JSON schema and no project tools");
                Send(new{thread=new{id=threadId,ephemeral=true},model=CodexText.Model,modelProvider="openai",
                  isolatedDynamicTools=false,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
              case "turn/start":
                Interlocked.Increment(ref calls);
                Assert(wire.Contains(topic)&&!wire.Contains("image")&&!wire.Contains("追问内容")&&!wire.Contains("private"),
                  "Page: explicit address-bar topic only, no screenshot, answer or project context");
                Assert(links.Where(wire.Contains).SequenceEqual(picked)&&!wire.Contains("候选简介"),
                  "Page: only chosen addresses enter the new worker, never candidate prose or unchecked links");
                Send(new{turn=new{id=turnId}});
                var search=new{type="webSearch",status="completed",results=links.Select(url=>new{type="text_result",url}).ToArray()};
                notify(json.Serialize(new{method="item/completed",@params=new{threadId,turnId,item=search}}));
                var item=new{type="agentMessage",phase="final_answer",text=jsonReply};
                notify(json.Serialize(new{method="item/completed",@params=new{threadId,turnId,item}}));
                notify(json.Serialize(new{method="turn/completed",@params=new{threadId,turn=new{id=turnId,status="completed"}}}));
                break;
              case "turn/interrupt":case "thread/unsubscribe":Send(new{});break;
              default:throw new Exception("Unexpected page method");
            }
          };
          string ordinary=log.Complete(null,app,owner,"",topic,"private",null,CancellationToken.None);
          string blocked=log.Complete(null,app,owner,"","仅用本地不要联网","private",null,CancellationToken.None,page:true);
          Assert(!panel.CanBuildPage(ordinary,app,owner)&&!panel.CanBuildPage(blocked,app,owner)&&
            panel.StartPage("file:///C:/local",app,owner).StartsWith("!\t"),"Page: no ordinary, private, opted-out or forged requests");
          client.TestCodex=(role,input,image,ct,update)=>{
            var search=client.TestSearch;
            search.NavigationSources(null,new[]{new Dictionary<string,object>{{"type","text_result"},{"url",ExamplePageUrl}}});
            return Task.FromResult(ExamplePageUrl);
          };
          var response=await panel.TestAddress(topic,null,new Discussion());
          string id=response.Split('\t')[1];
          Assert(response.StartsWith("+@\t")&&panel.CanBuildPage(id,app,owner)&&!panel.CanBuildPage(id,app,"wrong")&&
            !panel.CanBuildPage(id,"chrome.exe",owner)&&log.Transfer(null,owner,app,id)?.Navigation==true,
            "Page: even a single verified URL is eligible only in the original browser and process");
          string follow=log.Complete(null,app,owner,id,"只比较输入","private",null,CancellationToken.None,page:true,linkPageParent:true);
          Assert(log.PageQuestion(follow,app,owner)==topic+"\n后续要求：只比较输入",
            "Page: explicit follow-up receives only same-chain user questions");
          client.TestCodex=(role,input,image,ct,update)=>{
            var search=client.TestSearch;
            search.NavigationSources(null,new object[0]);
            return Task.FromResult(search.Retrying?CommandField.AskTag+"追问内容是什么？":"NONE");
          };
          var miss=new Discussion();
          Assert(await panel.TestAddress(topic,null,miss)==Discussion.Opened&&miss.Navigation,"Page: search miss remains a navigation turn");
          chat=panel.Present(miss,false).View;
          chat.UpdateLayout();
          var action=ButtonIn(chat,"BuildPage");
          var stitch=ButtonIn(chat,"StitchPages");
          Assert(stitch!=null&&stitch.IsEnabled&&stitch.Content.ToString()=="拼接原网页"&&action?.Content.ToString()=="AI 生成网页",
            "Stitch: separate original-site and AI actions in navigation chat");
          stitch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          var blank=panel.TestStitchWindow(miss.Id);
          Assert(blank?.Content is StitchPicker&&blank.Topmost&&calls==0&&panel.TestPageWindow(miss.Id)==null,
            "Stitch: manual URL picker after a miss without invoking the page model");
          blank.Close();
          Assert(action!=null&&action.IsEnabled&&calls==0&&!Directory.Exists(pages),"Page: visible after a miss, no research or file until clicked");
          action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          window=panel.TestPageWindow(miss.Id);
          Assert(window!=null&&panel.StartPage(miss.Id,app,owner)=="ok"&&panel.TestPageWindow(miss.Id)==window,"Page: repeated click reuses a single window");
          for(int i=0;i<160&&window.Result==null;i++)await Task.Delay(25);
          var page=window.Result;
          Assert(page!=null&&calls==1&&page.Intact()&&Path.GetDirectoryName(page.FileName)==Path.GetFullPath(pages)&&
            File.ReadAllText(page.FileName).Contains(ExamplePageUrl)&&Directory.GetFiles(pages).Length==1,
            "Page: click builds one local report with real search-event evidence, ready for manual open");
          File.AppendAllText(page.FileName,"changed");
          Assert(!page.Intact(),"Page: refuse to launch a modified file");
          int checks=0;
          try{ResearchPage.Save(folder,page.Document,()=>++checks==1,CancellationToken.None);}catch(InvalidOperationException){}
          Assert(checks==2&&Directory.GetFiles(pages).Length==1,"Page: remove an interrupted save, keep earlier file");
          window.Close();
          chat.Close();chat=null;
          client.TestCodex=(role,input,image,ct,update)=>{
            client.TestSearch.NavigationSources(null,links.Select(u=>new Dictionary<string,object>{{"type","text_result"},{"url",u}}).ToArray());
            return Task.FromResult(CommandChoice.Tag+"\n模型定价表 | "+links[0]+CommandChoice.InfoTag+"对比不同模型的输入和输出价格。"+
              "\n开发者资讯 | "+links[1]+CommandChoice.InfoTag+"候选简介，仅用于显示。"+
              "\n历史调价公告 | "+links[2]+CommandChoice.InfoTag+"查看价格调整日期和适用范围。");
          };
          var choices=new Discussion{CanChoose=true,CanDescribe=true};
          var reply=await panel.TestAddress(topic,null,choices);
          string turn=reply.Split('\t')[1];
          Assert(panel.StartStitch(turn,app,"999").StartsWith("!\t")&&panel.OpenPageRequest("iZ\t"+turn,app,owner)=="ok",
            "Stitch: only the original browser and process can recover the picker");
          var original=panel.TestStitchWindow(turn);
          try{
            Assert(original.Topmost&&panel.OpenPageRequest("iZ\t"+turn,app,owner)=="ok"&&
              panel.TestStitchWindow(turn)==original,"Stitch: address bar opens and restores a single raised window");
            Assert(original.Content is StitchPicker picker&&picker.FindName("PickSite3") is CheckBox&&
              panel.TestPageWindow(turn)==null&&calls==1,"Stitch: three choices arrive without creating an AI page");
          }finally{original.Close();}
          Assert(log.PageOptions(turn,app,owner).Select(c=>c.Url).SequenceEqual(links)&&
            panel.OpenPageRequest("iw\t"+turn,app,owner)=="ok","Page: legacy requests preserve all displayed choices in display order");
          window=panel.TestPageWindow(turn);
          window.UpdateLayout();
          CheckBox Pick(int n)=>(CheckBox)window.FindName("PagePick"+n);
          Button Action(string name)=>(Button)window.FindName(name);
          void Press(string name)=>Action(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          Assert(Enumerable.Range(1,3).All(n=>Pick(n).IsChecked==true)&&calls==1,"Page: no automatic merge on open");
          Press("ClearPages");
          Assert(!Action("MergePages").IsEnabled&&calls==1,"Page: empty selection disables merge");
          Press("SelectAllPages");
          Pick(2).IsChecked=false;
          Assert(Pick(1).IsChecked==true&&Pick(3).IsChecked==true&&Action("MergePages").IsEnabled&&calls==1,
            "Page: checkbox selection happens entirely on the device");
          if(Environment.GetEnvironmentVariable("EEVEE_MERGE_PREVIEW")=="1")ChatSnap(window,"-merge");
          picked=new[]{links[0],links[2]};
          client.TestPageText=(url,token)=>{
            Assert(picked.Contains(url),"Page: only checked pages are fetched");
            return Task.FromResult("已读原文 "+url);
          };
          client.TestCodex=(role,input,image,token,update)=>{
            Interlocked.Increment(ref calls);
            Assert(input.Contains(topic)&&input.Contains("已读原文")&&links.Where(input.Contains).SequenceEqual(picked)&&
              !input.Contains("候选简介")&&image==null&&client.TestSearch==null&&client.TestAgent==null&&role.Contains("JSON"),
              "Page: selected documents use isolated Codex text synthesis without a second search or extra context");
            return Task.FromResult(jsonReply);
          };
          jsonReply=json.Serialize(new{title="模型价格对比（模拟数据）",summary=new[]{
            new{text="样例价格表",urls=new[]{links[0]}},new{text="未经选择的内容",urls=new[]{links[1]}},
            new{text="样例公告",urls=new[]{links[2]}}}});
          Press("MergePages");
          for(int i=0;i<160&&window.Result==null;i++)await Task.Delay(25);
          var merged=window.Result?.Document;
          Assert(calls==2&&merged?.SelectedCount==2&&merged.UsedCount==2&&merged.SourceCount==2&&
            merged.Html.Contains("样例价格表")&&merged.Html.Contains("样例公告")&&!merged.Html.Contains(other)&&!merged.Html.Contains("未经选择的内容"),
            "Page: select first and third, reject an unselected result even when the search and model include it");
          if(Environment.GetEnvironmentVariable("EEVEE_MERGE_PREVIEW")=="1")ChatSnap(window,"-merged");
          Press("ReselectPages");
          Assert(Action("MergePages").IsVisible&&calls==2,"Page: reselect without starting another request");
          window.Close();window=null;
          Assert(Directory.GetFiles(pages).Length==2&&!panel.InDiscussion,"Page: closing picker keeps both saved reports and releases the update lock");

          // A checked row from before 0 need not be on the latest card.
          var laterRows=log.PageOptions(turn,app,owner).Skip(1).ToArray();
          string Batch(string parent)=>log.Complete(null,app,owner,parent,"只看价格变动","preview",null,CancellationToken.None,
            page:true,linkPageParent:true,pageRows:laterRows,pageBatch:true);
          string batch=Batch(Batch(Batch(turn)));
          Assert(log.PageQuestion(batch,app,owner)==topic+"\n后续要求：只看价格变动",
            "Page: changing batches never crowds the original question out of the topic");
          string ai="iw\t"+batch+"\t",join="iZ\t"+batch+"\t";
          string one=turn+"0",pair=one+batch+"2",reverse=batch+"2"+one;
          string Request(string wire)=>panel.OpenPageRequest(wire,app,owner);
          Assert(new[]{ai,join,ai+turn,join+one,ai+one+one,ai+one+"\t"+batch+"2",ai+"A"+turn.Substring(1)+"0",
            ai+batch+"0",ai+turn+"5",join+turn+"0"+id+"0",ai+ExamplePageUrl,join+pair+pair+pair,
            "iw\t"+ExamplePageUrl,"iz\t"+batch+"\t"+pair}.All(w=>Request(w).StartsWith("!\t"))&&
            panel.OpenPageRequest(ai+pair,app,"bad-owner").StartsWith("!\t")&&
            panel.OpenPageRequest(join+pair,"chrome.exe",owner).StartsWith("!\t")&&!panel.InDiscussion&&calls==2,
            "Page: reject invalid handles, bare URLs, single-site joins and foreign turns without opening a picker");
          bool Checked(FrameworkElement view,string prefix,params string[] expected)=>
            expected.Select((url,index)=>view.FindName(prefix+(index+1)) is CheckBox box&&box.IsChecked==true&&
              box.Tag is PageCandidate row&&row.Url==url).All(ok=>ok)&&view.FindName(prefix+(expected.Length+1))==null;
          try{
            Assert(Request(ai+one)=="ok"&&Request(ai+pair)=="ok"&&Request(join+pair)=="ok"&&Request(join+reverse)=="ok",
              "Page: accept one AI source and checked combinations spanning multiple batches");
            window=panel.TestPageWindow(batch,pair);
            var joined=panel.TestStitchWindow(batch,pair);
            var picker=(StitchPicker)joined.Content;
            Assert(Checked(panel.TestPageWindow(batch,one),"PagePick",links[0])&&Checked(window,"PagePick",links[0],links[2])&&
              Checked(picker,"PickSite",links[0],links[2])&&
              Checked((StitchPicker)panel.TestStitchWindow(batch,reverse).Content,"PickSite",links[2],links[0])&&
              panel.TestPageWindow(batch)==null&&panel.TestStitchWindow(batch)==null&&calls==2,
              "Page: independent confirmation windows show precisely the checked rows in selection order");
            Press("MergePages");
            for(int i=0;i<160&&window.Result==null;i++)await Task.Delay(25);
            Assert(calls==3&&window.Result?.Document.UsedCount==2&&!window.Result.Document.Html.Contains(other),
              "Page: generation revalidates earlier checked handles without sending unchecked URLs");
            Press("ReselectPages");
            log.ClearFields();
            Press("MergePages");
            ((Button)picker.FindName("JoinPages")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(Request(ai+pair).StartsWith("!\t")&&Request(join+pair).StartsWith("!\t")&&window.Result==null&&
              joined.FilePage==null&&calls==3&&Directory.GetFiles(pages).Length==3,
              "Page: cleared handles cannot reuse, submit or save an open selection");
          }finally{
            panel.TestPageWindow(batch,one)?.Close();
            panel.TestPageWindow(batch,pair)?.Close();
            panel.TestStitchWindow(batch,pair)?.Close();
            panel.TestStitchWindow(batch,reverse)?.Close();
            window=null;
          }
          Assert(!panel.InDiscussion,"Page: closing each checked combination releases its own window");
          {
            string[] many=Enumerable.Range(1,11).Select(i=>"https://example.org/price/"+i).ToArray();
            var search=PublicSearch.For(topic);
            search.AddressBar(app);
            search.NavigationSources(null,many.Select(u=>new Dictionary<string,object>{{"type","text_result"},{"url",u}}));
            var rows=PageCandidate.Capture(many.Select(u=>new CommandChoice(u)).ToArray(),search);
            string card=log.Complete(null,app,owner,"",topic,"preview",null,CancellationToken.None,page:true,pageRows:rows);
            string selected="@"+card+"0010"+card+"0005";
            string create="iw\t"+card,combine="iZ\t"+card;
            try{
              Assert(Request(create+"\t"+selected)=="ok"&&Request(combine+"\t"+selected)=="ok"&&
                Checked(panel.TestPageWindow(card,selected),"PagePick",many[10],many[5])&&
                Checked((StitchPicker)panel.TestStitchWindow(card,selected).Content,"PickSite",many[10],many[5])&&calls==3,
                "Page: both actions resolve checked rows on later pages in the exact selected order");
              Assert(Request(create)=="ok"&&Request(combine)=="ok","Page: open complete URL lists before choosing");
              window=panel.TestPageWindow(card);
              var expandedPicker=(StitchPicker)panel.TestStitchWindow(card).Content;
              CheckBox Site(int n)=>(CheckBox)expandedPicker.FindName("PickSite"+n);
              Assert(Pick(11).IsChecked==false&&Site(11).IsChecked==false,
                "Page: unfiltered lists show every option, without implicitly picking an arbitrary subset");
              Pick(11).IsChecked=Site(11).IsChecked=true;
              for(int i=1;i<=4;i++)Pick(i).IsChecked=Site(i).IsChecked=true;
              Site(5).IsChecked=true;
              Assert(!Pick(5).IsEnabled&&Site(5).IsChecked==false&&Site(11).IsChecked==true&&
                Pick(11).IsChecked==true&&Action("MergePages").IsEnabled&&calls==3,
                "Page: later rows remain usable while the five-site simultaneous selection limit is enforced");
            }finally{
              panel.TestPageWindow(card)?.Close();
              panel.TestPageWindow(card,selected)?.Close();
              panel.TestStitchWindow(card)?.Close();
              panel.TestStitchWindow(card,selected)?.Close();
              window=null;
            }
          }
        }finally{
          window?.Close();
          chat?.Close();
          panel.PageTestTransport=null;
          client.TestCodex=fake;
          client.TestPageText=priorRead;
          panel.taskBook=saved;
        }
      }
    }
  }
}
#endif
