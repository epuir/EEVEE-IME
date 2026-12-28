#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckPageSummaries(){
      const string topic="公开课程",app="msedge.exe";
      const string page="https://example.org/course?part=1#intro",other="https://example.org/course?part=2#intro";
      const string missing="https://example.org/empty",privatePage="https://example.org/login";
      const string intro="模型生成的用途",title="候选标题",summary="原始检索摘要 第一章";
      Dictionary<string,object> Hit(string url,string snippet,string type="text_result")=>
        new Dictionary<string,object>{{"url",url},{"type",type},{"snippet",snippet}};
      var search=PublicSearch.For(topic);
      search.AddressBar(app);
      var empty=Hit(missing,"");
      empty["title"]=title;
      search.NavigationSources(null,new[]{
        Hit(page,"另一种结果","image_result"),Hit(page,"验证码不应进入摘要"),Hit(page,"  原始检索摘要\r\n\t\u200b第一章  "),
        Hit(other,"第二章的检索说明"),empty,Hit(privatePage,"不应保存")
      });
      search.Sources(new[]{Hit(page,"后来重复结果的描述")});
      var command=new CommandChoice(page,title,intro);
      var rows=PageCandidate.Capture(new[]{command,new CommandChoice(other),new CommandChoice(missing,title,intro)},search);
      Assert(rows.Length==3&&rows[0].Summary==summary&&rows[0].Intro==intro&&rows[1].Summary=="第二章的检索说明"&&
        rows[2].Summary==""&&search.PageSummary(privatePage)==""&&search.PageSummary(page.Replace("#intro",""))==""&&
        search.PageSummary(page.Replace("example","EXAMPLE"))==""&&search.PageSummary(null)=="",
        "Page summaries: only the first usable public snippet on the exact URL, independent of title, user input and model intro");
      var retry=search.RetryNavigation(app,false);
      Assert(retry.PageSummary(page)==""&&PageCandidate.Capture(new[]{command},retry).Length==0,
        "Page summaries: retries never reuse evidence from an earlier search");
      retry.NavigationSources(null,new[]{Hit(page,"新一批内容"),Hit(missing,"稍后才可用")});
      var kept=PageCandidate.Capture(new[]{command,new CommandChoice(missing)},retry,pinned:new[]{rows[0],rows[2]});
      Assert(kept.Length==2&&kept[0].Index==0&&kept[0].Summary==summary&&kept[1].Index==1&&kept[1].Summary==""&&
        PageCandidate.Capture(new[]{command},retry).Single().Summary=="新一批内容",
        "Page summaries: a pinned row keeps its own frozen snippet, including an originally missing snippet");
      var rss=AddressIndex.Read("<rss><channel><item><link>"+page+"</link><title>目录</title><description>"+
        new string('甲',120)+"菜单以外"+new string('乙',500)+"</description></item></channel></rss>");
      var api=PublicSearch.For(topic);api.CanChoose=true;api.AddressBar(app);
      api.NavigationSources(null,rss);
      var menu=api.SourceMenu();
      var item=PageCandidate.Capture(new[]{new CommandChoice(api.ResolveSource("@1"),title,intro)},api).Single();
      Assert(item.Url==page&&item.Summary.Length==600&&item.Summary.Contains("菜单以外")&&!menu.Contains("菜单以外")&&
        PublicSearch.CleanSummary(new string('甲',599)+"\U0001F600").Length==599,
        "Page summaries: RSS and model search share exact-source capture, with a short menu and a Unicode-safe 600-character summary");
      Assert(new[]{null," ","a@example.org","[[EEVEE_CHOICES]]","access_token=secret","https://example.org/secret",
        "密钥不可用","联系 13812345678"}.All(t=>new PageCandidate(title,page,intro,t).Summary=="")&&
        new PageCandidate(title,privatePage,intro,summary).Summary==""&&new PageCandidate(title,page,intro).Summary=="",
        "Page summaries: reject credentials, private content and source markup without falling back to display text");
      var merge=PublicSearch.ForPage(topic,rows.Take(2).ToArray());
      var general=PublicSearch.ForPage(topic);
      general.ConfirmPage(page);
      search.ConfirmPage("https://example.org/invented");
      foreach(string url in new[]{null,missing,privatePage,page.Replace("#intro",""),page.Replace("example","EXAMPLE")})
        merge.ConfirmPage(url);
      Assert(!general.PageSource(page)&&!merge.PageSource(page)&&!merge.PageSource(missing)&&!merge.PageSource(privatePage)&&
        !merge.PageSource(page.Replace("#intro",""))&&!merge.PageSource(page.Replace("example","EXAMPLE"))&&
        search.VerifiedLink("https://example.org/invented")==null,
        "Page confirmations: selection alone is not proof and unrelated, normalized or unscoped URLs cannot be confirmed");
      merge.ConfirmPage(page);
      Assert(merge.PageSource(page)&&!merge.PageSource(other)&&merge.PageSummary(page)==""&&merge.VerifiedLink(page)==null,
        "Page confirmations: successful reading confirms just one selected URL without authorizing navigation or inventing a snippet");
    }
    static void CheckPageCandidates(){
      CheckPageSummaries();
      const string app="msedge.exe",owner="test-address",topic="公开课程";
      const string a="https://example.org/token-pricing",b="https://example.org/read?id=2#intro";
      var search=PublicSearch.For(topic);
      search.AddressBar(app);
      var urls=new[]{a,b,"https://example.org/c","https://example.org/d","https://example.org/e","https://example.org/f"};
      search.NavigationSources(null,urls.Select((url,i)=>new Dictionary<string,object>{{"type","text_result"},{"url",url},{"snippet","原始摘要"+i}}));
      var first=new CommandChoice(a,"课程 A","按章节浏览");
      var second=new CommandChoice(b,"课程 B");
      var initial=PageCandidate.Capture(new[]{first},search);
      var more=PageCandidate.Capture(new[]{first,new CommandChoice(a+"/invented"),second,first},search);
      Assert(more.Length==2&&more[0].Label=="课程 A"&&more[0].Intro=="按章节浏览"&&more[1].Url==b&&
        PageCandidate.Capture(urls.Select(url=>new CommandChoice(url)).ToArray(),search).Length==urls.Length,
        "Page options: displayed and verified URLs only, exact order and unique rows across pages");
      var home=SiteNavigation.Direct("打开 B 站");
      var local=PageCandidate.Capture(new[]{home,first},null,home.Value).Single();
      Assert(local.Url==home.Value&&local.Summary==""&&
        PageCandidate.Capture(new[]{first},null,a).Length==0&&PageCandidate.Capture(new[]{home},search).Length==0,
        "Page options: local exception is limited to the supplied HTTPS homepage");
      Assert(new[]{null,"","file:///C:/local","https://a.local/news","https://127.0.0.1/a",
        a+"?%74oken=123",a+"?%2574oken=123",a+"#access_token=abc",a+"?sessionid=x",a+"/%6cogin",a+"%0A%0D"}
        .All(url=>!PageCandidate.Allowed(url)),"Page options: no private or encoded secret URLs");

      var log=new DialogueBook(folder);
      var ct=CancellationToken.None;
      string Save(bool page=true,bool asking=false,string question=topic,string parent="")=>
        log.Complete(null,app,owner,parent,question,"first",null,ct,asking,page:page,pageRows:initial);
      var id=Save();
      var snapshot=log.PageOptions(id,app,owner);
      Assert(snapshot.Single().Url==a&&snapshot[0].Summary=="原始摘要0"&&log.PageOptions(id,"chrome.exe",owner).Length==0&&
        log.PageOptions(id,app,"different").Length==0&&log.PageOptions("bad",app,owner).Length==0,
        "Page options: original address turn, browser and process only");
      Assert(new[]{Save(page:false),Save(asking:true),Save(question:"不要联网"),Save(question:"验证码"),
        log.Complete(null,app,owner,id,topic,b,null,ct,page:true,linkPageParent:true)}
        .All(key=>log.PageOptions(key,app,owner).Length==0),
        "Page options: no extraction from history, parent, private fields or clarifications");
      bool cancelled=false;
      try{log.ExtendChoices(null,id,"first","second",null,new CancellationToken(true),more);}
      catch(OperationCanceledException){cancelled=true;}
      const string filtered="https://example.org/login";
      search.NavigationSources(null,new[]{new Dictionary<string,object>{{"type","text_result"},{"url",filtered}}});
      var shifted=PageCandidate.Capture(new[]{new CommandChoice(filtered),first,second},search);
      var later=PublicSearch.For(topic);
      later.AddressBar(app);
      later.NavigationSources(null,new[]{new Dictionary<string,object>{{"type","text_result"},{"url",a},{"snippet","不得改写首条"}}});
      more[0]=PageCandidate.Capture(new[]{first},later).Single();
      Assert(cancelled&&log.PageOptions(id,app,owner).Single().Url==a&&
        !log.ExtendChoices(null,id,"first","second",null,ct,more.Reverse().ToArray())&&
        !log.ExtendChoices(null,id,"first","second",null,ct,shifted)&&
        log.ExtendChoices(null,id,"first","second",null,ct,more)&&snapshot.Single().Url==a,
        "Page options: cancelled, reordered and reindexed updates leave the prior snapshot intact");
      snapshot[0]=null;
      more[0]=null;
      var current=log.PageOptions(id,app,owner);
      current[0]=null;
      Assert(log.PageOptions(id,app,owner).Select(row=>row.Url).SequenceEqual(new[]{a,b})&&
        log.PageOptions(id,app,owner).Select(row=>row.Summary).SequenceEqual(new[]{"原始摘要0","原始摘要1"}),
        "Page options: neither an update buffer nor another picker can change the stored rows");

      string Batch(string prior,PageCandidate[] options,bool change=true,string browser=app,string process=owner)=>
        log.Complete(null,browser,process,prior,topic,"preview",null,ct,page:true,linkPageParent:true,pageRows:options,pageBatch:change);
      var batch=Batch(id,PageCandidate.Capture(new[]{new CommandChoice(filtered),new CommandChoice(urls[2]),first,
        new CommandChoice(urls[3]),new CommandChoice(urls[5])},search));
      var last=Batch(batch,PageCandidate.Capture(new[]{new CommandChoice(urls[4]),second},search));
      var picked=last+"0"+id+"2"+batch+"1"+batch+"3"+id+"0";
      var chosen=log.ChosenPages(last,app,owner,picked);
      Assert(chosen!=null&&chosen.Select(p=>p.Url).SequenceEqual(new[]{urls[4],b,urls[2],urls[3],a})&&
        chosen.Select(p=>p.Summary).SequenceEqual(new[]{"原始摘要4","原始摘要1","原始摘要2","原始摘要3","原始摘要0"})&&
        chosen.Select(p=>p.Index).SequenceEqual(new[]{0,2,1,3,0})&&
        log.ChosenPages(last,app,owner,id+"2").Single().Url==b&&log.ChosenPages(batch,app,owner,batch+"0")==null&&
        log.ChosenPages(last,app,owner,batch+"4").Single().Url==urls[5],
        "Page selection: preserve checked order and original indices through multiple explicit batch changes");
      Assert(log.PreviousPageUrls(last,app,owner).SequenceEqual(new[]{urls[4],b,urls[2],a,urls[3],urls[5]})&&
        log.PageOptions(last,app,owner).Length==2,
        "Page selection: prior URL exclusions stay distinct from the current card");
      var resources=Enumerable.Range(1,12).Select(i=>"https://example.org/course/"+i).ToArray();
      search.NavigationSources(null,resources.Select((u,i)=>new Dictionary<string,object>{{"type","text_result"},{"url",u},{"snippet","分页摘要"+i}}));
      var numbered=resources.Select(u=>new CommandChoice(u)).ToArray();
      numbered[1]=new CommandChoice(filtered);
      string wide=Batch(last,PageCandidate.Capture(numbered,search));
      string refs="@"+wide+"0010"+id+"0002"+wide+"0005"+wide+"0000";
      var list=log.ChosenPages(wide,app,owner,refs);
      Assert(PageCandidate.ValidSelection("",4)&&PageCandidate.ValidSelection(refs,4)&&
        !PageCandidate.ValidSelection(refs+wide+"0003",4)&&PageCandidate.ValidSelection(refs+wide+"0003",5)&&
        list!=null&&list.Select(p=>p.Url).SequenceEqual(new[]{resources[10],b,resources[5],resources[0]})&&
        list.Select(p=>p.Summary).SequenceEqual(new[]{"分页摘要10","原始摘要1","分页摘要5","分页摘要0"})&&
        list.Select(p=>p.Index).SequenceEqual(new[]{10,2,5,0})&&log.PageOptions(wide,app,owner).Length==11,
        "Page selection: preserve global indices and checked order across three pages, exclusions and prior batches");
      Assert(new[]{"@","@"+wide+"0000","@"+wide+"５000","@"+wide+"005","@"+wide+"0005"+wide+"0005",
        "@"+wide+"2730","@"+wide+"9999","@"+wide+"-001",refs+wide+"0003"+wide+"0004"}
        .All(s=>!PageCandidate.ValidSelection(s,5))&&log.ChosenPages(wide,app,owner,refs+wide+"0001")==null&&
        log.ChosenPages(wide,app,owner,"@"+wide+"0012")==null&&log.ChosenPages(last,app,owner,refs)==null&&
        log.ChosenPages(wide,app,"other",refs)==null,
        "Page selection: reject malformed, unissued, filtered or wrong-owner expanded handles");
      var other=Batch(id,initial);
      var follow=Batch(last,initial,change:false);
      var manual=Batch(last,new[]{new PageCandidate("导入",a)});
      Assert(new[]{null,"",id,id+"00",id+"5",id+"１","A"+id.Substring(1)+"0",id+"1",picked+batch+"4",
        last+"0"+last+"0",id+"0"+batch+"2",id+"2"+other+"0",id+"2"+follow+"0",manual+"0"}
        .All(raw=>log.ChosenPages(last,app,owner,raw)==null),
        "Page selection: reject the whole packet on malformed, filtered, duplicate or unrelated entries");
      Assert(log.ChosenPages(follow,app,owner,last+"0")==null&&log.ChosenPages(id,app,owner,batch+"1")==null&&
        log.ChosenPages(manual,app,owner,last+"0")==null&&log.PreviousPageUrls(follow,app,owner).SequenceEqual(new[]{a})&&
        log.PreviousPageUrls(last,app,"wrong").Length==0&&log.ChosenPages(last,app,"wrong",picked)==null&&
        log.ChosenPages(last,"chrome.exe",owner,picked)==null&&
        log.ChosenPages(Batch(last,initial,browser:"chrome.exe"),"chrome.exe",owner,last+"0")==null&&
        log.ChosenPages(Batch(last,initial,process:"other"),app,"other",last+"0")==null,
        "Page selection: no traversal via ordinary follow-ups, manual links, other browsers or other processes");
      log.ClearFields();
      Assert(!log.ExtendChoices(null,id,"second","third",null,ct,initial)&&log.PageOptions(id,app,owner).Length==0&&
        log.PreviousPageUrls(last,app,owner).Length==0&&log.ChosenPages(last,app,owner,picked)==null,
        "Page options: clearing the turn also clears sources and rejects late appends");
    }
  }
}
#endif
