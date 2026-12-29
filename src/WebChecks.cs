#if CHECK
using System;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckNavigation(){
      const string url="https://www.example.com/destination";
      PublicSearch Address(bool guarded=false){
        var request=PublicSearch.For("找个线上展览",guarded);
        request.AddressBar("msedge.exe");
        return request;
      }
      object ActionFor(string keyword)=>new Dictionary<string,object>{{"type","search"},{"query",keyword}};
      object Row(string link)=>new Dictionary<string,object>{{"type","text_result"},{"url",link}};
      Assert(Address().NavigationQuery=="找个线上展览"&&Address(true).NavigationQuery==null&&
        PublicSearch.For("查下时间").NavigationQuery==null,"Navigation requires a standalone public address request");
      var prior=Address();prior.IncludePrior("前文");
      Assert(prior.NavigationQuery==null,"Never use direct navigation with history");
      Assert(Address().NavigationSources(ActionFor(url),new[]{Row(url+"x"),Row(url)})==null&&
        Address().NavigationSources(ActionFor(url),new[]{Row(url+"x")})==null&&
        Address().NavigationSources(ActionFor("搜展览"),new[]{Row(url)})==null,
        "No shortcut on non-first, prefix or keyword matches");
      const string root="https://www.example.com/";
      var named=Address();
      CommandChoice shown=null;
      named.InitialLink=c=>shown=c;
      named.NavigationSources(ActionFor(root),new[]{Row(root+"article"),Row(root.TrimEnd('/'))});
      Assert(named.Home==shown&&shown?.Value==root.TrimEnd('/')&&named.VerifiedLink(shown.Value)==shown.Value,
        "Address: exact nominated homepage may rank below an article, retain the actual URL from this lookup");
      var related=SiteNavigation.Prioritize(named.Home,new[]{new CommandChoice(root),new CommandChoice(root+"?id=32"),new CommandChoice(root+"#/watch")});
      Assert(related.Length==3&&related[0]==shown,"Address: deduplicate homepage, preserve distinct query and fragment destinations");
      var follow=Address(true);
      follow.IncludePrior("上一个问题");
      follow.InitialLink=c=>throw new Exception("Unrequested new topic");
      follow.NavigationSources(ActionFor(root),new[]{Row(root)});
      Assert(follow.Home==null,"Address: a worker search cannot reset a guarded follow-up");
      var imitation=Address();
      imitation.NavigationSources(ActionFor(root),new[]{Row("https://www.example.com.example.org/"),Row(root+"news"),Row(root+"?url="+root)});
      Assert(imitation.Home==null,"Address: reject lookalikes, paths and embedded URL strings for a nominated homepage");
      Assert(new[]{"我想看 B 站了","BILIBILI","帮我打开哔哩哔哩官网","我想看一下B站."}.All(q=>SiteNavigation.Direct(q)?.Value=="https://www.bilibili.com/")&&
        SiteNavigation.Direct("去 GitHub")?.Value=="https://github.com/","Address: separate platform aliases and requests");
      Assert(new[]{"不想看B站了","B站是干嘛的","B站和油管哪个好","看B站的新闻","B站上的摄影视频","我想学英语","B站.com.example.org"}.All(q=>SiteNavigation.Direct(q)==null),
        "Address: open goals, comparison, specific content and negations keep their search intent");
      var late=Address();
      late.NavigationSources(ActionFor("first"),new[]{Row(url)});
      Assert(late.NavigationSources(ActionFor(url),new[]{Row(url)})==null,"No early selection after external content");
      var nested=Address(true);
      var terms=new Dictionary<string,object>{{"query","线上展览"}};
      nested.Call(terms,q=>{nested.NavigationSources(ActionFor("展览"),new[]{Row(url)});return "NONE";});
      var blocked=nested.Call(new Dictionary<string,object>{{"query","展览"}},q=>throw new Exception("nested lookup"));
      var fresh=nested.RetryNavigation("msedge.exe",true);
      Assert(!blocked.Ok&&fresh.NavigationQuery==null&&fresh.Retrying&&!fresh.Used&&fresh.WebInput("线上展览").Contains("展览")&&
        fresh.Call(terms,q=>{fresh.NavigationSources(ActionFor("展览官网"),new[]{Row(url)});return url;}).Text==url,
        "Navigation: no nested repeat loop, one independent retry retains guarded selection");
      var json=new JavaScriptSerializer();
      int starts=0,threads=0,interrupts=0,finishes=0;
      using(var worker=new CodexText()){
        worker.TestTransport=(wire,notify)=>{
          var row=json.Deserialize<Dictionary<string,object>>(wire);
          string method=(string)row["method"];
          if(method=="initialized")return;
          object id=row["id"];
          void Send(object result)=>notify(json.Serialize(new{id,result}));
          switch(method){
            case "initialize":starts++;Send(new{});break;
            case "account/read":Send(new{account=new{type="chatgpt"}});break;
            case "config/read":Send(new{config=new{web_search="live"}});break;
            case "thread/start":
              threads++;
              Assert(!wire.Contains("private")&&wire.Contains("Microsoft Edge")&&!wire.Contains(PublicSearch.Name),"Navigation uses browser context without private tools");
              Send(new{thread=new{id="navigation"+threads,ephemeral=true},model=CodexText.Model,modelProvider="openai",
                isolatedDynamicTools=false,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
            case "turn/start":
              string threadId="navigation"+threads,turnId="turn"+threads;
              Assert(wire.Contains("找个线上展览")&&!wire.Contains("private")&&!wire.Contains("image"),"Only validated public text enters the live worker");
              Send(new{turn=new{id=turnId}});
              if(threads==4){
                var item=new{type="webSearch",status="completed",action=ActionFor("intitle:线上展览"),
                  results=new[]{new{type="text_result",url,title="线上展览入口"}}};
                notify(json.Serialize(new{method="item/completed",@params=new{threadId,turnId,item}}));
                break; // No final model text. The app should already have the first candidate.
              }
              if(threads==1||threads==2){
                var item=new{type="webSearch",status="completed",action=ActionFor(url),results=new[]{Row(url)}};
                notify(json.Serialize(new{method="item/completed",@params=new{threadId=threads==1?threadId:"navigation1",turnId,item}}));
              }
              if(threads>1){
                var item=new{type="agentMessage",phase="final_answer",text=threads==2?CommandField.AskTag+"想看哪类展览？":url};
                notify(json.Serialize(new{method="item/completed",@params=new{threadId,turnId,item}}));
                notify(json.Serialize(new{method="turn/completed",@params=new{threadId,turn=new{id=turnId,status="completed"}}}));
              }
              break;
            case "turn/interrupt":interrupts++;Send(new{});break;
            case "thread/unsubscribe":finishes++;Send(new{});break;
            default:throw new Exception("Unknown RPC in direct search");
          }
        };
        Task<string> Run(PublicSearch request)=>worker.Generate("private role","private context",null,CancellationToken.None,search:request);
        var first=Address();
        Assert(await Run(first)==url&&first.VerifiedLink(url)==url&&interrupts==1,"First exact live hit returns without awaiting another generation");
        var second=Address();
        Assert((await Run(second)).StartsWith(CommandField.AskTag)&&!second.Used&&second.VerifiedLink(url)==null,
          "Ignore a previous search event and allow a clarification");
        bool rejected=false;
        try{await Run(Address());}catch(InvalidOperationException e){rejected=e.Message.Contains("联网查询");}
        Assert(rejected&&starts==1&&threads==3&&finishes==3,"Fresh evidence is required on every turn of a warm process");
        var direct=Address();direct.CanChoose=true;
        CommandChoice pick=null;
        direct.InitialLink=option=>pick=option;
        var result=await worker.Generate("private role","private context",null,CancellationToken.None,onLines:_=>{},search:direct);
        Assert(result=="NONE"&&direct.HasMenu&&pick?.Value==url&&interrupts==2&&finishes==4,
          "Address: admitted title match is sent at first completed search, before additional searches or model text");
        foreach(var term in new[]{"线上展览","intitle:其他活动","intitle:展览"}){
          var mismatch=Address();mismatch.CanChoose=true;pick=null;mismatch.InitialLink=option=>pick=option;
          mismatch.NavigationSources(ActionFor(term),new[]{new Dictionary<string,object>{{"type","text_result"},{"url",url},{"title","线上展览课程入口"}}});
          Assert(pick==null,"Address: no early recommendation without an explicit, specific title match");
        }
      }
    }
    static async Task CheckPublicSearch(){
      await CheckNavigation();
      PublicSearch Mode(string question)=>PublicSearch.For(question);
      foreach(var question in new[]{"不要联网，杭州天气如何","先别联网查","查最近的 git 提交记录",
            "仅用本地资料","查看内网天气","密码是测试数据","Bearer sample","查一下 C:\\work\\doc","查 192.168.1.10","查 12345678901 的归属地"})
        Assert(Mode(question)==null,"Web search excluded for "+question);
      Assert(Mode("杭州天气")!=null&&Mode("今天美元/人民币汇率")!=null&&Mode("比较 Python 和 Rust 的最新版本")!=null,"Search for terse or comparative public questions");
      Assert(Mode("请结合最新天气预报写一份周末出行通知")!=null,"Research may be requested as part of writing");
      var free=Mode("想换换心情，数字艺术，interactive music，线上展览，更多");
      Assert(!free.Accept("interactive digital art")&&!free.Accept("abc@corp.example")&&!free.Accept("127.0.0.1"),
        "Only literal public terms can leave the user conversation, even without a screenshot");
      int passes=0;
      bool Try(string term)=>free.Call(new Dictionary<string,object>{{"query",term}},q=>{passes++;return "ok";}).Ok;
      Assert(Try("数字艺术")&&!Try("数字艺术")&&Try("interactive music")&&Try("线上展览")&&!Try("更多")&&passes==3,
        "Independent queries can refine evidence within a bounded budget");
      var lookup=PublicSearch.For("杭州",guarded:true);
      lookup.IncludePrior("今天天气怎么样");
      lookup.IncludePrior("不要联网查苏州");
      Assert(lookup.Accept("杭州 今天 天气")&&!lookup.Accept("苏州 天气")&&!lookup.Accept("杭州 其他窗口")&&!lookup.Accept("杭州\n天气"),
        "Only literal terms in permitted questions from this chain");
      var blocked=lookup.Call(new Dictionary<string,object>{{"query","项目里的密文"}},q=>throw new Exception("unexpected web access"));
      Assert(!blocked.Ok&&!lookup.Used,"Reject invented search terms without reaching a public worker");
      Assert(CodexText.Options.Contains("web_search=disabled")&&CodexText.SearchOptions.Contains("web_search=live")&&
        CodexText.SearchOptions.Contains("--disable shell_tool"),"Only the dedicated public worker can use live search");

      foreach(string mode in new[]{"ok","follow","stale","no-event","cached"}){
        const string link="https://www.example.com/weather";
        bool enabled=false,privateSafe=true,current=true,published=false,started=false,failed=false;
        var json=new JavaScriptSerializer();
        var search=PublicSearch.For("杭州今天会下雨吗",guarded:true);
        if(mode=="follow")search.AddressBar("msedge.exe");
        using(var worker=new CodexText()){
          worker.TestTransport=(wire,notify)=>{
            var row=json.Deserialize<Dictionary<string,object>>(wire);
            void Emit(string thread,string type,string text){
              notify(json.Serialize(new{method="item/completed",@params=new{threadId=thread,turnId="answer",item=new{type,text,phase="final_answer"}}}));
            }
            void Complete(string thread){
              notify(json.Serialize(new{method="turn/completed",@params=new{threadId=thread,turn=new{id="answer",status="completed"}}}));
            }
            if(!row.ContainsKey("method")){
              published=wire.Contains(mode=="follow"?link:"查证结果");
              Emit("private","agentMessage","已核实");Complete("private");return;
            }
            if((string)row["method"]=="initialized")return;
            var args=(Dictionary<string,object>)row["params"];
            object id=row["id"];
            Action<object> reply=result=>notify(json.Serialize(new{id,result}));
            switch((string)row["method"]){
              case "initialize":reply(new{});break;
              case "account/read":reply(new{account=new{type="chatgpt"}});break;
              case "config/read":reply(new{config=new{web_search=mode=="cached"?"cached":"live"}});break;
              case "thread/start":
                bool main=(bool)args["isolatedDynamicTools"];
                if(main)enabled=wire.Contains(PublicSearch.Name);
                else privateSafe&=!wire.Contains("私有")&&!wire.Contains("git_diff")&&!wire.Contains(PublicSearch.Name)&&!(bool)args["useSearchMcp"];
                reply(new{thread=new{id=main?"private":"public",ephemeral=true},model=CodexText.Model,modelProvider="openai",
                  isolatedDynamicTools=main,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
              case "turn/start":
                reply(new{turn=new{id="answer"}});
                if((string)args["threadId"]=="private"){
                  current=mode!="stale";
                  notify(json.Serialize(new{id="t1",method="item/tool/call",@params=new{threadId="private",turnId="answer",
                    callId="call-1",tool=PublicSearch.Name,arguments=new{query="杭州 今天 下雨"}}}));
                }else{
                  started=true;privateSafe&=wire.Contains("杭州 今天 下雨")&&!wire.Contains("私有")&&!wire.Contains("image")&&!wire.Contains("上下文");
                  if(mode=="follow"){
                    var item=new{type="webSearch",action=new{type="search",query=link},results=new[]{new{type="text_result",url=link}}};
                    notify(json.Serialize(new{method="item/completed",@params=new{threadId="public",turnId="answer",item}}));
                    return;
                  }
                  Emit(mode=="no-event"?"other":"public","webSearch","");Emit("public","agentMessage","查证结果");Complete("public");
                }
                break;
              case "turn/interrupt":case "thread/unsubscribe":reply(new{});break;
              default:throw new Exception("unknown web transport request");
            }
          };
          try{
            await worker.Generate("私有指令","私有上下文",new byte[]{1,2},CancellationToken.None,canSend:()=>current,search:search);
          }catch(InvalidOperationException e){failed=mode=="stale"?e.Message==CodexText.Changed:e.Message.Contains("联网查询");}
        }
        bool ok=mode=="ok"||mode=="follow";
        Assert(enabled&&privateSafe&&started==(ok||mode=="no-event")&&published==ok&&search.Used==ok&&failed!=ok,
          "Web search isolation and completion proof "+mode);
      }
    }
    // Opt-in integration test uses a new profile, no screen, files or personal data.
    static int WebDemo(Application app,bool address=false){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          if(address){
            foreach(var test in new[]{FieldKind.Address,FieldKind.Search}){
              var watch=Stopwatch.StartNew();
              var result=await panel.TestFollow("msedge.exe","深圳今天天气怎么样",field:test);
              Console.WriteLine(test+" "+watch.ElapsedMilliseconds+"ms -> "+result);
              var parts=result.Split('\t');
              Assert(parts.Length==4,"Field command preview");
              if(test==FieldKind.Address)Assert(parts[2].Contains("网址 · 已联网")&&PublicSearch.PublicUrl(parts[3]),"Single real link");
              else Assert(parts[2].Contains("搜索词")&&!parts[2].Contains("已联网")&&parts[3].Contains("深圳")&&!parts[3].Contains("http"),"Search keywords only");
            }
            code=0;return;
          }
          string parent="";
          foreach(var question in new[]{"今天天气怎么样","杭州","一小时有多少分钟，只写数字","Python 最新稳定版是多少"}){
            var watch=Stopwatch.StartNew();
            var result=await panel.TestFollow("chatgpt.exe",question,question=="杭州"?parent:"");
            Console.WriteLine(question+" "+watch.ElapsedMilliseconds+"ms -> "+result);
            var parts=result.Split('\t');
            Assert(parts.Length==4&&parts[2].Contains("仅本框"),"Independent command");
            if(question=="今天天气怎么样")parent=parts[1];
            bool lookup=question=="杭州"||question.Contains("Python");
            Assert(lookup==parts[2].Contains("已联网"),"Actual search status");
            if(lookup)Assert(parts[3].Contains("http"),"Source included");
            if(question=="杭州")Assert(parts[3].Contains("杭州")&&parts[2].Contains("参考 1 轮"),"Follow-up knows the city and topic");
            if(question.StartsWith("一小时"))Assert(parts[3].TrimEnd('。','.')=="60","Answer without browsing");
          }
          code=0;
        }catch(Exception e){Console.WriteLine(e);}
        finally{panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
