#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<bool> TestBrowserResults(string prompt,string expected){
      var old=target;var previous=commandTarget;
      try{
        Page("Compose");
        var bar=new Native.Target{App="chrome.exe",Field=FieldKind.Address,DialogueField="address-test"};
        target=commandTarget=bar;keys.Text="<"+prompt;
        await RefreshWriting(keys.Text+">",pending.Token,true);
        Window.UpdateLayout();
        if(!ClickList||choices.Items.Count<2||Label("Caption").Text!="选择网址")return false;
        var row=(ListBoxItem)choices.ItemContainerGenerator.ContainerFromIndex(1);
        var point=row.TranslatePoint(new Point(20,12),choices);
        return BeginChoicePress(point,1,true)&&EndChoicePress(point,true)&&
          PanelInsertion(bar,choices.SelectedItem as Candidate)==expected&&!Visible("PanelAddPicture");
      }finally{keys.Clear();target=old;commandTarget=previous;}
    }
  }
  internal static partial class Checks {
    static async Task CheckProviderAddresses(){
      const string prompt="我想吃饭，找外卖点餐和家常菜谱",food="https://food.example.org/dinner?cat=a&n=2",recipes="https://cook.example.org/recipes";
      const string plan="外卖 点餐\n家常菜谱",rank=CommandChoice.Tag+"\n做饭 | @2"+CommandChoice.InfoTag+
        "看看今天的菜谱\n假网址 | https://forged.example.org/\n无效 | @9\n点餐 | @1\n重复 | @2";
      const string item="<item><title>美食平台</title><link>https://food.example.org/dinner?cat=a&amp;n=2</link></item>";
      const string result1="<rss><channel>"+item+item+
        "<item><title>本机</title><link>http://127.0.0.1/</link></item>"+
        "<item><title>密钥</title><link>https://example.org/?token=a</link></item>"+
        "<item><title>跳转</title><link>https://www.bing.com/ck/a?r=0</link></item>"+
        "<item><title>程序</title><link>https://example.org/setup.exe</link></item></channel></rss>";
      const string result2="<rss><channel><item><title>家常菜谱</title><link>"+recipes+
        "</link><description>菜谱与步骤</description></item></channel></rss>";
      var native=PublicSearch.For(prompt);
      native.CanChoose=true;
      native.AddressBar("chrome.exe");
      var unsafeLinks=new[]{"https://www.bing.com/ck/a?r=0","https://example.org/setup.exe","http://127.0.0.1/",
        "https://example.org/?token=a"};
      native.NavigationSources(null,unsafeLinks.Concat(new[]{food}).Select(link=>new Dictionary<string,object>{
        {"type","text_result"},{"url",link},{"title","查询结果"}}).ToArray());
      Assert(unsafeLinks.All(link=>native.VerifiedLink(link)==null)&&native.VerifiedLink(food)==food&&native.SourceMenu()!=null&&native.ResolveSource("@1")==food,
        "Navigation: native results use the same destination filter and evidence numbering as the public index");
      var api=new SimulatedAPI();
      using(var client=new ModelService(api))
      using(var book=new TaskBook(Path.Combine(folder,"address-choices"),ModelProfile.Preset(1))){
        int captures=0,codex=0;
        var shot=WindowShot.ForTest("msedge.exe",()=>true,()=>{captures++;return null;});
        client.TestCodex=(rules,text,image,ct,stream)=>{codex++;return Task.FromResult("不应使用");};
        Discussion Card()=>new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true};
        await panel.WithWritingModel(ModelProfile.Preset(1),client,book,async ()=>{
          panel.TestDeepSeekShot=true;
          var requests=new List<string>();var queries=new List<string>();bool endpointChanged=false;
          string wanted=rank;string terms=plan;
          var selected=ModelProfile.Preset(1);
          Action afterPlan=null;
          api.onBody=body=>{
            requests.Add(body);
            endpointChanged|=api.url!=selected.Endpoint()||api.key!=selected.Secret||!body.Contains("\"model\":\""+selected.Model+"\"");
            bool pick=body.Contains("本次公开网页清单");
            api.forced=pick?wanted:terms;
            if(!pick)afterPlan?.Invoke();
          };
          client.TestAddressIndex=(q,token)=>{
            queries.Add(q);
            return Task.FromResult(q=="外卖 点餐"?result1:result2);
          };
          foreach(var id in new[]{1,1,0,2}){
            bool pro=id==1&&requests.Count==0;
            selected=ModelProfile.Preset(id);selected.Secret="test-only";
            if(pro)selected.Model="deepseek-v4-pro";
            if(id==2)selected.Model="custom-test";
            panel.SwapTestProfile(selected);
            requests.Clear();queries.Clear();
            var card=Card();string wire=await panel.TestAddress(prompt,shot,card);
            Assert(wire.StartsWith("~#\t")&&wire.Contains("网址")&&card.ChoosingLink&&card.Options.Length==2&&
              card.Options[0].Value==recipes&&card.Options[1].Value==food&&!wire.Contains("forged")&&!card.Open&&card.Refill==null,
              "Address API: select verified source IDs, original order and exact URL for "+selected.Model+" ("+wire.Substring(0,Math.Min(wire.Length,24))+")");
            Assert(!endpointChanged&&requests.Count==2&&queries.SequenceEqual(plan.Split('\n'))&&
              requests.All(x=>x.Contains(prompt)&&!x.Contains("image_url")&&!x.Contains("msedge.exe"))&&
              requests[1].Contains("美食平台")&&requests[1].Contains("家常菜谱")&&!requests[1].Contains("127.0.0")&&
              !requests[1].Contains("token=a")&&!requests[1].Contains("setup.exe")&&captures==0&&codex==0,
              "Address API: both calls use "+selected.Model+", no image, browser value or Codex");
            if(Environment.GetEnvironmentVariable("EEVEE_UI")=="address-choices")
              Assert(await panel.TestBrowserResults(prompt,food),"Address API: panel click on row two inserts only the verified URL for "+selected.Model);
          }
          var legacy=await panel.TestAddress(prompt,null);
          Assert(legacy.StartsWith("+")&&legacy.EndsWith("\t"+recipes)&&!legacy.Contains(food),
            "Address API: a single-value caller receives only the first verified URL");
          int old=requests.Count,hits=queries.Count;
          foreach(var blocked in new[]{"不要联网查天气","密码 123456","https://example.org/private","内部地址 127.0.0.1"}){
            var bad=await panel.TestAddress(blocked,null,Card());
            Assert(bad.StartsWith("!\t")&&requests.Count==old&&queries.Count==hits,"Address API: private, unsafe or offline request stops before sending");
          }
          async Task<bool> Miss(){
            var miss=Card();
            string response=await panel.TestAddress(prompt,null,miss);
            return response==Discussion.Opened&&miss.Navigation&&miss.Open&&miss.Options==null&&
              !miss.Answer.Contains("://")&&miss.Answer.EndsWith("？");
          }
          wanted=CommandChoice.Tag+"\n假的 | https://elsewhere.example.org/\n假的 | @1/other";
          Assert(await Miss(),"Address API: model cannot mint a URL or alter a path, ask for clarification after retry");
          wanted="@1";
          var one=Card();string single=await panel.TestAddress(prompt,null,one);
          Assert(one.Options?.Length==1&&single.StartsWith("~@\t")&&single.Contains("网址")&&one.Options[0].Value==food,"Address API: one verified page is still clickable without history");
          terms="https://private.example.org/\n密钥 abc";
          old=queries.Count;
          Assert(await Miss()&&queries.Count==old,"Address API: unsafe search expansion never reaches the index");
          terms=plan;old=queries.Count;
          afterPlan=()=>panel.SwapTestProfile(ModelProfile.Preset(4));
          Assert((await panel.TestAddress(prompt,null,Card())).StartsWith("!\t")&&queries.Count==old&&codex==0,"Address API: provider switch aborts, no fallback");
          afterPlan=null;panel.SwapTestProfile(selected);
          client.TestAddressIndex=(q,token)=>Task.FromResult("<!DOCTYPE rss><rss><channel/></rss>");
          old=requests.Count;
          Assert(await Miss()&&requests.Count==old+2,
            "Address API: invalid index documents are not used as evidence");
          client.TestAddressIndex=(q,token)=>Task.FromResult("<rss><channel/></rss>");
          old=requests.Count;
          Assert(await Miss()&&requests.Count==old+2,
            "Address API: no results means no unverified suggestions");
          using(var stopped=new CancellationTokenSource()){
            client.TestAddressIndex=(q,token)=>{stopped.Cancel();return Task.FromResult(result1);};
            bool cancelled=false;old=requests.Count;
            try{await panel.TestAddress(prompt,null,Card(),stopped.Token);}catch(OperationCanceledException){cancelled=true;}
            Assert(cancelled&&requests.Count==old+1,"Address API: cancellation prevents ranking or insertion");
          }
        });
      }
    }

    // Opt in to a fixed public query. Neither search nor candidate selection
    // uses the user's configured API, their browser, or any real input field.
    static async Task CheckLiveAddressIndex(){
      var mock=new SimulatedAPI();
      using(var client=new ModelService(mock)){
        var model=ModelProfile.Preset(1);model.Secret="test-only";
        client.TestAddressIndex=AddressIndex.Search;
        mock.onBody=body=>mock.forced=mock.calls==1?"菜谱":CommandChoice.Tag+"\n@1\n@2\n@3";
        var search=PublicSearch.For("演示用公开菜谱");
        search.CanChoose=true;
        search.AddressBar("msedge.exe");
        string ranking=await client.Navigate(model,search,CommandField.AddressRule,search.PublicQuestions,1000,()=>true,
          model.CommandThinking,ReasoningPolicy.ForRole(model,search.PublicQuestions),null,null,null,CancellationToken.None);
        var choices=CommandChoice.Parse(CommandChoice.Split(ref ranking),FieldKind.Address,"演示用公开菜谱",search,paged:true);
        Assert(choices.Length>=2&&choices.All(row=>PublicSearch.PublicUrl(row.Value))&&mock.calls==2,
          "Live index: returned exact public source URLs with simulated model "+string.Join(", ",choices.Select(row=>new Uri(row.Value).Host)));
      }
    }
  }
}
#endif
