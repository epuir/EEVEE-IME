#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<Discussion> ApiFollow(Discussion previous,string text)=>Discuss(previous,text,CancellationToken.None);
    internal Task<string> ApiAddress(Discussion request,string prompt,string parent="")=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,appName:"chrome.exe",owner:"201",parent:parent,
        field:FieldKind.Address,fieldKey:"demo",chat:request,nativeText:true,allowSites:true);
  }
  internal static partial class Checks {
    static async Task CheckModelParity(){
      await CheckEffortCatalog();
      const string link="https://example.org/recipes",rss="<rss><channel><item><title>新鲜食材</title><link>"+link+
        "</link><description>公开菜谱摘要</description></item><item><title>更多晚餐</title><link>https://example.org/dinner</link></item></channel></rss>";
      const string request="[[EEVEE_TOOL]]";
      const string firstEvent="data: {\"choices\":[{\"delta\":{\"content\":\"晚餐\\n\"}}]}\n\n";
      const string lastEvent="data: {\"choices\":[{\"delta\":{\"content\":\"今天\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
      string early=null;
      var json=new System.Web.Script.Serialization.JavaScriptSerializer();
      using(var events=new System.Net.Http.StringContent(firstEvent+lastEvent)){
        var result=await ModelService.ReadEvents(events,json,()=>true,x=>early=x,null,null,CancellationToken.None);
        Assert(early=="晚餐"&&result.Text=="晚餐\n今天"&&result.Finish=="stop","Streaming preserves both the early candidate and the final answer");
      }
      bool truncated=false;
      using(var events=new System.Net.Http.StringContent(firstEvent)){
        try{await ModelService.ReadEvents(events,json,()=>true,null,null,null,CancellationToken.None);}
        catch(InvalidOperationException){truncated=true;}
      }
      Assert(truncated,"A partial stream cannot become a final command");
      foreach(int id in ModelProfile.Providers){
        var selected=ModelProfile.Preset(id);
        if(!selected.Codex())selected.Secret="offline-binding-test";
        if(id==1)selected.Model="deepseek-v4-pro";
        if(id==2)selected.Model="mock";
        string prefix=Writing.SessionEnvelope+selected.Session+"\t";
        string original=prefix+"iA4+\t正文",requestCopy=original,repeated=prefix+original;
        Assert(Writing.UnwrapProvider(ref requestCopy,selected,out var interactive,out var session)&&interactive&&session&&
          requestCopy=="iA4+\t正文"&&!Writing.UnwrapProvider(ref repeated,selected,out _),
          "Universal session and screenshot envelope "+selected.Name());
        var other=ModelProfile.Preset(id);other.Model=selected.Model;other.Secret=selected.Secret;
        Assert(!Writing.UnwrapProvider(ref original,other,out _),"Changed profile with identical label rejected "+selected.Name());
        string manual="i~T0\ti3\t正文",badScale="i~T4\ti3\t正文",unbound=manual;
        bool text=selected.Has(ModelFeatures.TextThinking)&&!selected.SupportsEffortPicker;
        Assert(!Writing.UnwrapThinking(ref badScale,selected,true,out _)&&!Writing.UnwrapThinking(ref unbound,selected,false,out _)&&
          Writing.UnwrapThinking(ref manual,selected,true,out var choice)==text&&
          (!text||choice==Thinking.Off&&manual=="i3\t正文"&&selected.CommandThinking==Thinking.Max),
          "Text-thinking zero is explicit and does not change the profile "+selected.Name());
      }
      foreach(var id in ModelProfile.Providers.Where(id=>id!=ModelProfile.CodexId)){
        var p=ModelProfile.Preset(id);
        p.Secret="parity-fake-key";
        if(p.Aioa)p.AioaModelId="parity-selected";
        if(id==1)p.Model="deepseek-v4-pro";
        if(id==2){p.Model="my-model";p.Base="https://test.example.org/v1";}
        string name=p.Name(),tag="i~A\t"+name+"\t"+p.Session+"\t";
        string wire=tag+"i~P\ti~k\ti3\t测试\t\ts\t\td\t1\t2",bad=tag+"i3\t";
        Assert(Writing.UnwrapProvider(ref wire,p,out var api)&&api&&LongReply.Unwrap(ref wire,out _,out var paged)&&paged&&
          wire.StartsWith("i~k\t")&&!Writing.UnwrapProvider(ref bad,ModelProfile.Preset(4),out _),"API envelope pins "+name);
        var different=ModelProfile.Preset(id);different.Model=p.Model;different.Secret=p.Secret;
        Assert(!Writing.UnwrapProvider(ref bad,different,out _),"Stale card blocked after reconfiguring "+name);
        string shot=LongReply.PagedPrefix+Writing.ApiShotHeader+"测试\t\ts\t\td\t1\t2";
        Assert(LongReply.Unwrap(ref shot,out _)&&Writing.ScopedCommand(shot)&&
          Writing.ShotRecipient(p,false,true)==(id!=1)&&!Writing.ShotRecipient(p,false),"Screenshot recipient "+name);
        string focus=LongReply.PagedPrefix+"i~n\tS选区\t"+(id==1?Writing.DeepFocusTag:Writing.ApiFocusTag)+"\t图\t\ts\t\td\t1\t2\t1,2,3,4";
        Assert(LongReply.Unwrap(ref focus,out _)&&NestedCommand.Unwrap(ref focus,out var nested)&&nested!=null&&
          Writing.FocusedShot(focus)&&Writing.ScopedCommand(focus),"Nested visual command preserves focus geometry "+name);
        Assert(!p.ContextEnabled&&!p.WritingScreenshot,"Context defaults off for "+name);
        var endpoint=new SimulatedAPI();
        using(var client=new ModelService(endpoint))
        using(var book=new TaskBook(Path.Combine(folder,"parity"+id),p)){
          client.TestCodex=(rule,text,image,token,callback)=>throw new Exception("Unexpected Codex worker");
          var ct=CancellationToken.None;
          int lookups=0;
          client.TestAddressIndex=(q,token)=>{lookups++;return Task.FromResult(rss);};
          await panel.WithWritingModel(p,client,book,async ()=>{
            Discussion Card()=>new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,InteractiveApi=true};
            if(id==1)p.ProCommandThinking=1;
            var card=Card();
            endpoint.forced=CommandChoice.Tag+"\n6F4E37\n8B5A2B\n5C4033";
            var reply=await panel.TestCard(card,"三个咖啡色值");
            Assert(CommandChoice.IsPacket(reply)&&card.Options?.Length==3&&card.Options[1].Value=="8B5A2B"&&
              reply.Split('\t')[1].Length==32&&endpoint.calls==1&&endpoint.url==p.Endpoint()&&endpoint.body.Contains(p.DisplayModel)&&
              !endpoint.body.Contains("CocosCreator.exe"),"Interactive options and local turn ID "+name+" "+reply.Substring(0,Math.Min(60,reply.Length)));
            if(id==1){
              Assert(endpoint.body.Contains("reasoning_effort")&&endpoint.body.Contains("enabled"),"Pro command effort applies to the selected Pro model");
              var once=Card();
              once.TextThinkingChoice=Thinking.Off;
              await panel.TestCard(once,"三个米色值");
              Assert(endpoint.body.Contains("disabled")&&!endpoint.body.Contains("reasoning_effort")&&p.CommandThinking==Thinking.Low,
                "Command text-thinking override affects the dispatched request only");
              p.ProCommandThinking=0;
            }
            endpoint.forced="我建议用浅咖啡色，和白底搭配。";
            var next=await panel.ApiFollow(new Discussion{Recipient=p,Owner="123",App="CocosCreator.exe",Id=reply.Split('\t')[1]},"哪个比较适合白底？");
            Assert(next.Open&&next.Recipient==p&&endpoint.body.Contains("8B5A2B")&&endpoint.body.Contains("白底"),"Explicit continuation "+name);
            var material=Card();material.Force=true;
            material.Documents=new[]{new ChatAttachment("memo.txt","本地测试文件内容")};
            endpoint.forced="已读取测试文件。";
            Assert(await panel.TestCard(material,"这份文件写了什么")==Discussion.Opened&&endpoint.body.Contains("本地测试文件内容"),"Chat attachment "+name);
            var doc=new LongText(new string('甲',60000)+"尾部校验");
            int start=endpoint.calls;
            endpoint.onBody=body=>endpoint.forced=endpoint.calls==start+1?
              request+"{\"name\":\"eevee_read_text\",\"arguments\":{\"document\":1,\"offset\":60000}}":"已核对。";
            var text=await client.Chat(p,"只读","找末尾",500,ct,documents:doc);
            Assert(endpoint.calls==start+2&&text=="已核对。"&&endpoint.body.Contains("尾部校验")&&!endpoint.body.Contains(new string('甲',50)),"Bounded long text lookup "+name);
            start=endpoint.calls;
            endpoint.onBody=body=>endpoint.forced=endpoint.calls==start+1?
              request+"{\"name\":\"search_public_web\",\"arguments\":{\"query\":\"晚餐\"}}":"查到了。";
            var search=PublicSearch.For("查询晚餐",true);
            await client.Chat(p,"查证","查询晚餐",500,ct,search:search);
            Assert(lookups==1&&search.Used&&endpoint.body.Contains("公开菜谱摘要")&&endpoint.url==p.Endpoint(),"Current provider public search "+name);
            endpoint.onBody=body=>endpoint.forced=body.Contains("本次公开网页清单")?CommandChoice.Tag+"\n食材 | @1\n晚餐 | @2":"晚餐";
            var address=Card();
            reply=await panel.ApiAddress(address,"晚餐菜谱");
            Assert(CommandChoice.IsPacket(reply)&&address.ChoosingLink&&address.Options[0].Value==link&&
              panel.CanBuildPage(reply.Split('\t')[1],"chrome.exe","201"),"Address card supports pages "+name+" "+reply.Substring(0,Math.Min(60,reply.Length)));
            var selected=book.Dialogues.PageOptions(reply.Split('\t')[1],"chrome.exe","201").Take(1).ToArray();
            var page=PublicSearch.ForPage("晚餐菜谱",selected);
            endpoint.onBody=null;endpoint.forced="{\"title\":\"菜谱\"}";
            await client.Research(p,page,"晚餐菜谱",selected,()=>true,ct);
            Assert(page.PageSource(link)&&!page.PageSource("https://example.org/dinner")&&endpoint.body.Contains("公开菜谱摘要"),"Page evidence restricted to selected links "+name);
            start=endpoint.calls;bool sawImage=false;
            endpoint.onBody=body=>{
              if(body.Contains("image_url"))sawImage=body.Contains(id==1?"deepseek-flash":p.DisplayModel);
              endpoint.forced=body.Contains("image_url")&&id==1?"有一个红色圆圈。":"图中有红色。";
            };
            var image=Card();image.Force=true;
            image.Pictures=new[]{AttachedPicture.FromBitmap(System.Windows.Media.Imaging.BitmapSource.Create(
              40,30,96,96,System.Windows.Media.PixelFormats.Bgr32,null,new byte[40*30*4],160))};
            var received=await panel.TestCard(image,"图上是什么颜色");
            Assert(received==Discussion.Opened&&sawImage&&endpoint.calls==start+(id==1?2:1)&&endpoint.body.Contains(p.DisplayModel)&&
              (id!=1||!endpoint.body.Contains("image_url")&&endpoint.body.Contains("红色圆圈")),"Picture route "+name+" "+received);
            endpoint.onBody=null;
            var delivery=new TerminalSubmission{Interactive=true};
            endpoint.forced=CommandField.AskTag+"需要哪个目录？";
            var question=await panel.TerminalTurn("powershell.exe","查找指定目录","",delivery,Card());
            Assert(question.StartsWith("?@\t")&&delivery.Launchers==null&&question.Contains("哪个目录"),"Parameter question has a turn ID but no command "+name);
            endpoint.forced=Discussion.Tag+"这里是对输出的解释。";
            var explanation=Card();
            Assert(await panel.TerminalTurn("powershell.exe","解释输出","",delivery,explanation)==Discussion.Opened&&
              delivery.Launchers==null&&explanation.Answer.Contains("解释"),"Terminal explanation stays in chat "+name);
            endpoint.forced="[[TERMINAL]]Write-Output 42";
            Assert((await panel.TerminalTurn("powershell.exe","测试格式","",delivery,Card())).StartsWith("!\t")&&delivery.Launchers==null,
              "Malformed terminal marker cannot authorize a command "+name);
            endpoint.forced=request+"{\"name\":\"not_a_tool\",\"arguments\":{}}";
            bool stopped=false;
            try{await client.Chat(p,"问答","问题",200,ct,search:PublicSearch.For("问题",true));}catch(InvalidOperationException){stopped=true;}
            Assert(stopped,"Reject unoffered tool "+name);
            var context=panel.Get<System.Windows.Controls.CheckBox>("ImeContext");
            bool wasEnabled=context.IsChecked==true;
            void Context(bool enabled){
              context.IsChecked=enabled;
              context.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            try{
              endpoint.forced="今晚吃点什么";
              foreach(bool enabled in new[]{true,false}){
                Context(enabled);start=endpoint.calls;
                await panel.TestIme('g',"jwcdsm",before:"短前文标记",last:"上屏标记");
                Assert(endpoint.calls==start+1&&endpoint.body.Contains("短前文标记")==enabled&&
                  endpoint.body.Contains("上屏标记")==enabled,"Short typing context follows its own consent "+name+" "+enabled);
              }
            }finally{Context(wasEnabled);}
            start=endpoint.calls;endpoint.code=HttpStatusCode.Unauthorized;
            var failure=await panel.TestCard(Card(),"写一句话");
            Assert(failure.Contains(p.Aioa?"HTTP 401":"密钥无效")&&endpoint.calls==start+1&&endpoint.url==p.Endpoint(),"Failure never changes service "+name);
            stopped=false;start=endpoint.calls;panel.SwapTestProfile(ModelProfile.Preset(4));
            try{await panel.ApiFollow(next,"重复上次回答");}catch(InvalidOperationException){stopped=true;}
            Assert(stopped&&endpoint.calls==start,"Previous room cannot send after switching "+name);
          });
        }
      }
    }
  }
}
#endif
