#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestCard(Discussion card,string prompt,FieldKind field=FieldKind.Text,WindowShot shot=null)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,shot,appName:"CocosCreator.exe",owner:"123",
        field:field,fieldKey:"test",chat:card,nativeText:true,longText:true);

    internal async Task<bool> TestChoiceResults(string prompt,string expected,string label=null){
      var prior=target;var prev=commandTarget;
      try{
        Page("Compose");
        var origin=new Native.Target{App="CocosCreator.exe",Field=FieldKind.Text};
        target=commandTarget=origin;
        keys.Text="<"+prompt;
        await RefreshWriting(keys.Text+">",pending.Token,true);
        Window.UpdateLayout();
        if(!ClickList||choices.Items.Count<2||Label("Caption").Text!="选择答案")return false;
        var item=(ListBoxItem)choices.ItemContainerGenerator.ContainerFromIndex(1);
        var point=item.TranslatePoint(new Point(item.ActualWidth/2,item.ActualHeight/2),choices);
        return BeginChoicePress(point,1,true)&&EndChoicePress(point,true)&&
          PanelInsertion(origin,choices.SelectedItem as Candidate)==expected&&
          ((Candidate)choices.SelectedItem).Kind==(label??profile.Name())&&Label("ModelTip").Text.Contains("单击填入");
      }finally{
        keys.Clear();target=prior;commandTarget=prev;
      }
    }
  }
  internal static partial class Checks {
    static async Task CheckCommandReview(){
      string root=Path.Combine(folder,"command-review");
      var author=ModelProfile.Preset(0);
      author.Secret="fixture-writer";author.ShareContext=true;
      ProviderSettings.Save(root,author);
      var helper=ModelProfile.Preset(2);
      helper.Model="fixture-judge";helper.Secret="fixture-helper";
      ProviderSettings.Save(root,helper);
      var consent=ProviderSettings.Choices(author,ModelRole.Review).Single(c=>c.Id==helper.Provider);
      ProviderSettings.SetRole(author,ModelRole.Review,ProviderSettings.Authorize(author,consent,ModelRole.Review,null),null);
      ProviderSettings.Save(root,author);
      author=ProviderSettings.Load(root,author.Provider);
      var local=new PanelApp(root,false);
      var api=new SimulatedAPI();
      var bodies=new List<string>();
      api.onBody=body=>{
        bodies.Add(body);
        api.forced=api.key==helper.Secret?"OK":"春风";
      };
      try{
        local.OwnerForTest.Configure(true,false,"昵称甲",2,1);
        using(var client=new ModelService(api))
        using(var book=new TaskBook(root,author)){
          await local.WithWritingModel(author,client,book,async ()=>{
            const string prompt="帮忙想一个标题，只给一个";
            var wire=await local.TestCard(new Discussion(),prompt);
            Assert(wire.EndsWith("\t春风")&&bodies.Count==2&&bodies[0].Contains("参考以下表达偏好")&&
              bodies[1].Contains(helper.Model)&&bodies[1].Contains(prompt)&&bodies[1].Contains("春风")&&
              !bodies[1].Contains("表达偏好")&&!bodies[1].Contains("昵称甲")&&!bodies[1].Contains("来源应用")&&
              !bodies[1].Contains(CommandField.Planner),"Review receives only the typed request and answer while style preferences are enabled");
            bodies.Clear();
            await local.TestCard(new Discussion(),"上一个标题换个说法");
            Assert(bodies.Count==1&&!bodies[0].Contains(helper.Model),"Review never receives a conversation follow-up");
          });
        }
      }finally{local.Window.Close();}
    }
    static async Task CheckProviderChoices(){
      await CheckCommandReview();
      const string request="把边框改成咖啡色",tag=CommandChoice.Tag+"\n",info=CommandChoice.InfoTag;
      const string colours=tag+"6F4E37"+info+"经典咖啡色\n8B5A2B"+info+"浅咖啡色\n5C4033"+info+"深咖啡色";
      const string prose="rightBorder 节点的 Sprite 颜色目前是 000000。要改成咖啡色，可以输入 #6F4E37、#8B5A2B 或 #5C4033，然后回车确认。";
      string[] values={"6F4E37","8B5A2B","5C4033"};
      var endpoint=new SimulatedAPI();
      var responses=new AioaChoiceEndpoint();
      using(var client=new ModelService(endpoint))
      using(var aioaClient=new ModelService(responses))
      using(var book=new TaskBook(Path.Combine(folder,"provider-choices"),ModelProfile.Preset(0))){
        int codex=0;
        string role="",answer=colours;
        client.TestCodex=aioaClient.TestCodex=(rules,content,image,ct,stream)=>{role=rules;codex++;return Task.FromResult(answer);};
        Discussion Card(bool paged=true){
          string wire="i3\t"+request+"\t\ts\t\td\t1\t2";
          Discussion.Unwrap(ref wire,out var parsed);
          Writing.RequestChoices(parsed,paged,false,false,true);
          return parsed;
        }
        foreach(int provider in ModelProfile.Providers){
          var selected=provider==ModelProfile.AioaId?AioaChoiceProfile():ModelProfile.Preset(provider);
          if(!selected.Codex()&&!selected.Aioa)selected.Secret="mock";
          if(provider==2)selected.Model="example-model";
          await panel.WithWritingModel(selected,selected.Aioa?aioaClient:client,book,async ()=>{
            panel.TestDeepSeekShot=false;
            answer=endpoint.forced=responses.forced=colours;
            var card=Card();
            int calls=endpoint.calls+responses.calls,priorCodex=codex;
            string wire=await panel.TestCard(card,request);
            Assert(wire.StartsWith("~#\t")&&card.Options?.Select(x=>x.Value).SequenceEqual(values)==true&&
              card.Options[1].Intro=="浅咖啡色"&&!wire.Contains("[[")&&!card.Open,
              "Provider choices: separate insert values and descriptions for "+selected.Name()+" ("+wire.Substring(0,Math.Min(24,wire.Length))+")");
            if(!selected.Codex()){
              var body=selected.Aioa?responses.body:endpoint.body;
              Assert(endpoint.calls+responses.calls==calls+1&&codex==priorCodex&&wire.StartsWith("~#\t\t")&&
                body.Contains(CommandChoice.Tag)&&body.Contains(info)&&body.Contains(selected.DisplayModel)&&
                !body.Contains("CocosCreator.exe")&&responses.valid&&card.Refill==null&&card.Explanation==null,
                "Provider choices: one request, no chat, memory turn or provider switch for "+selected.Name());
            }else Assert(codex==priorCodex+1&&endpoint.calls+responses.calls==calls&&role.Contains(CommandChoice.Tag),
              "Provider choices: Codex retains its own service and choice rules");
            if(Environment.GetEnvironmentVariable("EEVEE_UI")=="provider-choices")
              Assert(await panel.TestChoiceResults(request,values[1]),"Provider choices: click second rendered result inserts only 8B5A2B for "+selected.Name());
            answer=endpoint.forced=responses.forced=PlumColourTable;
            var interactive=Card();interactive.PlainCard=false;interactive.InteractiveApi=true;
            Assert(PlumPacket(await panel.TestCard(interactive,PlumRequest))&&!interactive.Open&&
              interactive.Options?.Select(x=>x.Value).SequenceEqual(PlumValues)==true&&(!selected.Aioa||responses.HasRules(PlumRequest)),
              "Provider choices: same five RGBA values from a Markdown table for "+selected.Name());
            string rules=role;
            if(!selected.Codex()){
              var payload=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(selected.Aioa?responses.body:endpoint.body);
              rules=selected.Aioa?(string)payload["input"]:(string)((Dictionary<string,object>)((System.Collections.IList)payload["messages"])[0])["content"];
            }
            Assert(new[]{CommandField.Planner,CommandField.Rules(FieldKind.Text,"CocosCreator.exe",false),
              CommandChoice.Fill,CommandChoice.InfoRules,CommandChoice.ValueExample,CommandChoice.CountRules,
              CommandChoice.DirectFirst}.All(part=>rules.Contains(part)),"Provider choices: common field, output and validation rules for "+selected.Name());
            if(Environment.GetEnvironmentVariable("EEVEE_UI")=="provider-choices")
              Assert(await panel.TestChoiceResults(PlumRequest,PlumValues[1],"胭脂梅"),
                "Provider choices: click the second table row inserts D94F708B alone for "+selected.Name());
          });
        }
        var pro=ModelProfile.Preset(1);pro.Model="deepseek-v4-pro";pro.Secret="mock";
        await panel.WithWritingModel(pro,client,book,async ()=>{
          panel.TestDeepSeekShot=true;
          var frame=SnapshotTestJpeg(89);
          int captures=0;
          var shot=WindowShot.ForTest("CocosCreator.exe",()=>true,()=>{captures++;return frame;});
          bool flash=false,proText=false;
          endpoint.onBody=body=>{
            if(body.Contains("image_url")){
              flash=body.Contains("deepseek-flash")&&!body.Contains(CommandChoice.Tag);
              endpoint.forced="Color 属性的输入框中是 000000，没有前缀。";
            }else{
              proText=body.Contains("deepseek-v4-pro")&&body.Contains(CommandChoice.Tag)&&body.Contains("000000");
              endpoint.forced=prose;
            }
          };
          var api=Card();int start=endpoint.calls;
          var result=await panel.TestCard(api,request,shot:shot);
          Assert(captures==1&&endpoint.calls==start+2&&flash&&proText&&CommandChoice.IsPacket(result)&&
            api.Options.Select(x=>x.Value).SequenceEqual(values),
            "Provider choices: Flash to Pro recovers the screenshot example with no third call");
          endpoint.onBody=null;
          endpoint.forced=tag+"1. #6F4E37"+info+"第一项\n2. #8B5A2B"+info+"第二项\n3. #8B5A2B";
          var css=Card();
          await panel.TestCard(css,"给我带 # 的 CSS 颜色");
          Assert(css.Options?.Select(x=>x.Value).SequenceEqual(new[]{"#6F4E37","#8B5A2B"})==true,
            "Provider choices: explicit prefix, distinct values and no numbering");
          endpoint.forced="经典咖啡色：6F4E37\n浅咖啡色：8B5A2B\n深咖啡色：5C4033";
          var labels=Card();await panel.TestCard(labels,request);
          Assert(labels.Options?.Select(x=>x.Value).SequenceEqual(values)==true&&labels.Options[1].Intro=="浅咖啡色",
            "Provider choices: bare hex with labels keeps only the code insertable");
          endpoint.forced="星河"+info+"第一项\n飞鸟"+info+"第二项";
          var captions=Card();await panel.TestCard(captions,"起几个名字");
          Assert(captions.Options?.Select(x=>x.Value).SequenceEqual(new[]{"星河","飞鸟"})==true,
            "Provider choices: handle missing list header without leaking descriptions");
          endpoint.forced="1. 星河\n2. 飞鸟\n3. 风铃";
          var names=Card();await panel.TestCard(names,"起几个名字");
          Assert(names.Options?.Select(x=>x.Value).SequenceEqual(new[]{"星河","飞鸟","风铃"})==true,
            "Provider choices: a numbered list of alternatives remains independently selectable");
          endpoint.forced="1. 打开属性面板\n2. 点击颜色框";
          Assert((await panel.TestCard(Card(),"解释修改颜色的步骤")).StartsWith("+\t"),"Provider choices: do not split steps");
          endpoint.forced=tag+"12\n不应写入\n12\n24";
          var number=Card();await panel.TestCard(number,"给几个宽度",FieldKind.Number);
          Assert(number.Options?.Select(x=>x.Value).SequenceEqual(new[]{"12","24"})==true,
            "Provider choices: invalid values removed, numeric validation retained");
          endpoint.forced=tag+"12"+info+"唯一值";
          Assert(await panel.TestCard(Card(),"只给一个宽度",FieldKind.Number)=="+\t12",
            "Provider choices: single value keeps ordinary preview without metadata");
          endpoint.forced=tag+string.Join("\n",Enumerable.Range(1,12).Select(i=>"Item"+i+new string('a',190)));
          var longCard=Card();string large=await panel.TestCard(longCard,"列出十二个名字");
          Assert(longCard.Options?.Length==12&&large.Length>2048&&large==PanelApp.FitReply(large,true),
            "Provider choices: preserve paged values beyond the legacy response length");
          var old=Card(false);await panel.TestCard(old,"列出十二个名字");
          Assert(old.Options?.Length==5,"Provider choices: old card respects its five-item limit");
          int sent=endpoint.calls;
          Assert((await panel.TestCard(Card(),request,FieldKind.Protected)).StartsWith("!\t")&&
            (await panel.TestCard(Card(),request,FieldKind.Address)).StartsWith("!\t")&&sent==endpoint.calls,
            "Provider choices: protected fields and non-browser address scopes are blocked");
        });
      }
    }
  }
}
#endif
