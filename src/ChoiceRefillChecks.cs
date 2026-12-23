#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal static partial class Checks {
    static int RefillDemo(System.Windows.Application app){
      // Replay a previously obtained first response. Only the text-only refill
      // calls the real provider. No foreground window or project is accessed.
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          string prompt=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
          string value=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_ONE");
          string note=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_NOTE");
          using(var worker=new CodexText()){
            int sent=0;
            var client=new ModelService();
            panel.TestService(client);
            client.TestCodex=(r,t,img,c,p)=>{
              if(!r.StartsWith(ChoiceRefill.Instructions,StringComparison.Ordinal))
                return Task.FromResult("[[EEVEE_FIELD:工作簿查找]]\n"+CommandChoice.Tag+"\n"+value+"\n"+Discussion.ExplainTag+"\n"+note);
              sent++;
              return worker.Generate(r,t,null,c);
            };
            var request=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var first=await panel.CombinedProbe(request,"excel.exe",prompt,FieldKind.Search,null,CancellationToken.None);
            Console.WriteLine("Replayed first answer ready at "+timer.ElapsedMilliseconds+"ms, refill calls="+sent);
            Assert(first.EndsWith("\t"+value)&&sent==0&&request.Refill!=null,"First value available before the real refill");
            timer.Restart();
            var wire=await request.MoreChoices(CancellationToken.None);
            Console.WriteLine("Real text-only refill took "+timer.ElapsedMilliseconds+"ms, calls="+sent);
            if(wire!=null){
              foreach(var row in request.Options)Console.WriteLine(row.Value+" "+row.Intro);
              if(request.Options.Length>=3&&request.Options[0].Value==value&&sent==1)exit=0;
            }
          }
        }catch(Exception ex){Console.WriteLine(ex.GetBaseException().Message);}
        finally{panel.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }
    static async Task CheckRefill(ModelService model){
      var original=panel.taskBook;
      var fake=model.TestCodex;
      using(var book=new TaskBook(Path.Combine(folder,"refill"),null)){
        try{
          panel.taskBook=book;
          const string tag=CommandChoice.Tag+"\n",info=CommandChoice.InfoTag;
          const string prompt="给一个通用搜索入口起个名称";
          int calls=0,extras=0;
          string first="",more="",body=null;
          bool isolated=false;
          model.TestCodex=(r,t,img,c,p)=>{
            calls++;
            if(!r.StartsWith(ChoiceRefill.Instructions,StringComparison.Ordinal))return Task.FromResult(first);
            extras++;body=t;
            isolated=img==null&&model.TestAgent==null&&model.TestSearch==null;
            if(more=="FAIL")throw new InvalidOperationException("deliberate");
            return Task.FromResult(more);
          };
          Discussion New()=>new Discussion{CanChoose=true,CanDescribe=true};
          first="[[EEVEE_FIELD:资源命名]]QuickFind";
          more=tag+"QuickFind\nQUICKFIND\nSearchDock"+info+"独立面板入口\nGoToItem\nLocateBar\nAssetLens\nFindBox";
          var request=New();
          var wire=await panel.RouteTest(request,prompt,image:new byte[]{1,2,3});
          Assert(calls==2&&extras==1&&isolated&&body.Contains("QuickFind")&&body.Contains(prompt),
            "Refill: separate text-only request with original value and prompt");
          Assert(
            request.Options?.Length==5&&request.Options[0].Value=="QuickFind"&&request.Options[1].Intro=="独立面板入口"&&
            wire.StartsWith("~#\t")&&!wire.Contains("FindBox"),"Refill: short single extended once with no new picture, tools, or extra history");
          first=tag+"寻物"+info+"找出一个条目\n寻物\n寻物\n"+Discussion.ExplainTag+"\n提示保留在聊天。";
          more=tag+"定位\n检索";
          request=New();
          wire=await panel.RouteTest(request,"帮我取一个菜单名",FieldKind.Search);
          Assert(extras==2&&request.Options?.Length==3&&request.Options[0].Intro=="找出一个条目"&&
            request.Explanation.Answer=="提示保留在聊天。"&&!wire.Contains("提示保留")&&wire.Contains("检索"),
            "Refill: recover a collapsed list after filtering and preserve the companion explanation");
          first=tag+"A\nB";more=tag+"B\nC\nD";
          request=New();await panel.RouteTest(request,prompt,FieldKind.Search);
          Assert(extras==3&&request.Options.Select(o=>o.Value).SequenceEqual(new[]{"A","B","C","D"}),"Refill: retain both originals and append only new options");
          int before=extras;
          first=CommandChoice.Enough+"103";
          wire=await panel.RouteTest(New(),"唯一结果",FieldKind.Number);
          Assert(extras==before&&wire.EndsWith("\t103")&&!wire.Contains("[["),"Refill: confirmed unique result keeps one value without a second call");
          first=CommandChoice.Enough+tag+"X\nY";
          request=New();await panel.RouteTest(request,"只给两项");
          Assert(extras==before&&request.Options?.Length==2,"Refill: respect requested count");
          first=tag+"X\nY\nZ";
          await panel.RouteTest(New(),"给三个名字");
          Assert(extras==before,"Refill: no extra call on a full set");
          foreach(var fallback in new[]{"NONE","FAIL","随意的解释","[[EEVEE_CHAT]]不要输入",tag+"SearchDock"}){
            first="SearchDock";more=fallback;
            request=New();
            wire=await panel.RouteTest(request,prompt,FieldKind.Search);
            Assert(wire.EndsWith("\tSearchDock")&&request.Options==null&&extras==++before,"Refill: preserve original on declined or invalid supplement");
          }
          first="内容包含密码";more=tag+"foo\nbar";
          await panel.RouteTest(New(),"说明密码",FieldKind.Text);
          Assert(extras==before,"Refill: sensitive command not repeated");
          first=Discussion.Tag+"继续讨论即可。";
          await panel.RouteTest(New(),"先讨论一下");
          Assert(extras==before,"Refill: normal chat remains chat only");
          var input=new[]{new CommandChoice("first")};
          async Task<CommandChoice[]> Run(int ms,Func<string,string,CancellationToken,Task<string>> fn,CancellationToken t)
            =>await ChoiceRefill.Check(input,FieldKind.Text,"test.exe",null,"备选方案",null,null,false,null,false,ms,fn,t);
          int sent=0;
          var result=await Run(800,(r,t,c)=>{sent++;return Task.FromResult(more);},CancellationToken.None);
          Assert(result==input&&sent==0,"Refill: leave the original when native response budget is low");
          var pending=new TaskCompletionSource<string>();
          var check=Run(1210,(r,t,c)=>pending.Task,CancellationToken.None);
          Assert(await Task.WhenAny(check,Task.Delay(3400))==check&&await check==input,"Refill: a slow provider cannot block the first answer indefinitely");
          pending.SetResult(tag+"late item");
          using(var cancel=new CancellationTokenSource()){
            bool stopped=false;
            try{await Run(3200,(r,t,c)=>{cancel.Cancel();return Task.FromResult(more);},cancel.Token);}
            catch(OperationCanceledException){stopped=true;}
            Assert(stopped,"Refill: cancellation never commits a stale preview");
          }
          var project=DemoAgent();
          Invoke(project,"search_text","text","紫藤徽章","name","BadgePrices.xlsx");
          result=await ChoiceRefill.Check(new[]{new CommandChoice("紫藤徽章")},FieldKind.Search,"excel.exe","内容查找",
            "徽章配置","表中编号 5748",project,false,null,false,3000,
            (r,t,c)=>Task.FromResult(tag+"5748\n29\n574\n999\n不存在"),CancellationToken.None);
          Assert(result.Select(x=>x.Value).SequenceEqual(new[]{"紫藤徽章","5748","29"}),"Refill: support project terms with existing sheet evidence, exclude invented and partial IDs");
          var web=PublicSearch.For("想找个展览");
          web.AddressBar("msedge.exe");
          string u1="https://www.example.com/a",u2="https://www.example.com/b";
          web.NavigationSources(null,new[]{u1,u2}.Select(url=>new Dictionary<string,object>{{"type","text_result"},{"url",url}}));
          result=await ChoiceRefill.Check(new[]{new CommandChoice(u1)},FieldKind.Address,"msedge.exe",null,"找展览",null,null,false,web,false,
            3000,(r,t,c)=>Task.FromResult(tag+u2+"\n"+u2+"fake"),CancellationToken.None);
          Assert(result.Length==2&&result[1].Value==u2,"Refill: additional URLs require the original search evidence");

          // The transport must have an actionable turn before starting the optional call.
          first=tag+"FindDock"+info+"查找面板\n"+Discussion.ExplainTag+"\n用面板搜索。";
          more=tag+"FindBar\nFindTool";
          request=New();request.StreamChoices=true;
          before=extras;
          wire=await panel.RouteTest(request,prompt,FieldKind.Search);
          var id=wire.Split('\t')[1];
          Assert(wire.EndsWith("\tFindDock")&&extras==before&&request.Refill!=null&&request.Explanation.Id==id,
            "Refill: scalar and companion explanation available before optional call");
          var later=await request.MoreChoices(CancellationToken.None);
          var transfer=book.Dialogues.Transfer(null,"354","cocoscreator.exe",id);
          Assert(later?.Split('\t')[1]==id&&later.Contains("FindTool")&&transfer.Answer.Contains("FindBar")&&
            transfer.Answer.Contains("用面板搜索。")&&await request.MoreChoices(CancellationToken.None)==null&&extras==before+1,
            "Refill: update one turn once, preserving the original explanation");
          first=CommandChoice.Enough+"103";
          request=New();request.StreamChoices=true;
          wire=await panel.RouteTest(request,"唯一结果",FieldKind.Number);
          Assert(wire.EndsWith("\t103")&&request.Refill==null,"Refill: no stream for confirmed unique results");
          first="FindDock";more="FAIL";
          request=New();request.StreamChoices=true;
          wire=await panel.RouteTest(request,prompt,FieldKind.Search);
          Assert(request.Refill!=null&&await request.MoreChoices(CancellationToken.None)==null&&wire.EndsWith("\tFindDock"),
            "Refill: provider failure leaves the usable first result intact");

          var delayed=new TaskCompletionSource<string>();
          var began=new TaskCompletionSource<CancellationToken>();
          model.TestCodex=(role,text,img,token,update)=>{
            if(!role.StartsWith(ChoiceRefill.Instructions,StringComparison.Ordinal))return Task.FromResult(first);
            began.TrySetResult(token);
            return delayed.Task;
          };
          first=tag+"QuickFind\nSearchDock";
          Box("Keys").Text="<"+prompt+">";
          await WaitFor(()=>began.Task.IsCompleted);
          Assert(List.Items.Count==2&&List.IsHitTestVisible&&panel.Get<System.Windows.Controls.Button>("Confirm").IsEnabled&&
            await Result()=="QuickFind"&&!delayed.Task.IsCompleted,"Refill: desktop selection enabled while provider is paused");
          List.SelectedIndex=1;
          var selected=List.SelectedItem;
          delayed.SetResult(tag+"QuickFind\nGoToItem\nLocateBar");
          await WaitFor(()=>List.Items.Count==4);
          Assert(List.SelectedIndex==1&&List.SelectedItem==selected&&await Result()=="SearchDock"&&
            ((Candidate)List.Items[2]).Text=="GoToItem","Refill: append without moving selection or replacing item");

          began=new TaskCompletionSource<CancellationToken>();delayed=new TaskCompletionSource<string>();
          first="SearchDock";
          Box("Keys").Text="<再给搜索入口起个名字>";
          await WaitFor(()=>began.Task.IsCompleted);
          Assert(List.Items.Count==1&&await Result()=="SearchDock","Refill: one ready value is immediately selectable");
          Box("Keys").Clear();
          await WaitFor(()=>began.Task.Result.IsCancellationRequested);
          delayed.SetResult(tag+"StaleItem\nStaleEntry");
          await Task.Delay(80);
          Assert(List.Items.Count==0,"Refill: cleared panel ignores late results from cancelled requests");
        }finally{Box("Keys").Clear();panel.taskBook=original;model.TestCodex=fake;}
      }
    }
  }
}
#endif
