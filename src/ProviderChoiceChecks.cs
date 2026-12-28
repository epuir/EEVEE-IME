#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestCard(Discussion card,string prompt,FieldKind field=FieldKind.Text,WindowShot shot=null)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,shot,appName:"CocosCreator.exe",owner:"123",
        field:field,fieldKey:"test",chat:card,nativeText:true,longText:true);

    internal async Task<bool> TestChoiceResults(string prompt,string expected){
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
          ((Candidate)choices.SelectedItem).Kind==profile.Name()&&Label("ModelTip").Text.Contains("单击填入");
      }finally{
        keys.Clear();target=prior;commandTarget=prev;
      }
    }
  }
  internal static partial class Checks {
    static async Task CheckProviderChoices(){
      const string request="把边框改成咖啡色",tag=CommandChoice.Tag+"\n",info=CommandChoice.InfoTag;
      const string colours=tag+"6F4E37"+info+"经典咖啡色\n8B5A2B"+info+"浅咖啡色\n5C4033"+info+"深咖啡色";
      const string prose="rightBorder 节点的 Sprite 颜色目前是 000000。要改成咖啡色，可以输入 #6F4E37、#8B5A2B 或 #5C4033，然后回车确认。";
      string[] values={"6F4E37","8B5A2B","5C4033"};
      var endpoint=new SimulatedAPI();
      using(var client=new ModelService(endpoint))
      using(var book=new TaskBook(Path.Combine(folder,"provider-choices"),ModelProfile.Preset(0))){
        int codex=0;
        string role="",answer=colours;
        client.TestCodex=(rules,content,image,ct,stream)=>{role=rules;codex++;return Task.FromResult(answer);};
        Discussion Card(bool paged=true){
          string wire="i3\t"+request+"\t\ts\t\td\t1\t2";
          Discussion.Unwrap(ref wire,out var parsed);
          Writing.RequestChoices(parsed,paged,false,false,true);
          return parsed;
        }
        await panel.WithWritingModel(ModelProfile.Preset(0),client,book,async ()=>{
          panel.TestDeepSeekShot=false;
          foreach(int provider in ModelProfile.Providers){
            var selected=ModelProfile.Preset(provider);
            if(!selected.Codex())selected.Secret="mock";
            if(provider==2)selected.Model="example-model";
            panel.SwapTestProfile(selected);
            answer=endpoint.forced=colours;
            var card=Card();
            int calls=endpoint.calls,priorCodex=codex;
            string wire=await panel.TestCard(card,request);
            Assert(wire.StartsWith("~#\t")&&card.Options?.Select(x=>x.Value).SequenceEqual(values)==true&&
              card.Options[1].Intro=="浅咖啡色"&&!wire.Contains("[[")&&!card.Open,
              "Provider choices: separate insert values and descriptions for "+selected.Name()+" ("+wire.Substring(0,Math.Min(24,wire.Length))+")");
            if(!selected.Codex()){
              Assert(endpoint.calls==calls+1&&codex==priorCodex&&wire.StartsWith("~#\t\t")&&
                endpoint.body.Contains(CommandChoice.Tag)&&endpoint.body.Contains(info)&&endpoint.body.Contains(selected.Model)&&
                !endpoint.body.Contains("CocosCreator.exe")&&card.Refill==null&&card.Explanation==null,
                "Provider choices: one request, no chat, memory turn or provider switch for "+selected.Name());
            }else Assert(codex==priorCodex+1&&endpoint.calls==calls&&role.Contains(CommandChoice.Tag),
              "Provider choices: Codex retains its own service and choice rules");
            if(Environment.GetEnvironmentVariable("EEVEE_UI")=="provider-choices")
              Assert(await panel.TestChoiceResults(request,values[1]),"Provider choices: click second rendered result inserts only 8B5A2B for "+selected.Name());
          }
          var pro=ModelProfile.Preset(1);pro.Model="deepseek-v4-pro";pro.Secret="mock";
          panel.SwapTestProfile(pro);panel.TestDeepSeekShot=true;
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
