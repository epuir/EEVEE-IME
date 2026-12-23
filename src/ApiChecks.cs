#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Controls;
using System.Windows;
namespace EeveeIme{
  internal partial class PanelApp{
    internal Language TestDecoder {get{return engine;}}
    internal void TestService(ModelService m){service.Dispose();service=m;}
    internal Task<string> TestIme(char operation,string keys,string choice="",string before="",string last="",string[] history=null,string app=AppScope.Panel,string pins=null,Action<string> progress=null,bool autoSpelling=false){
      return Candidates(operation,autoSpelling,keys,choice,CancellationToken.None,before,last,history,app,pins,progress:progress);
    }
  }
  internal static partial class Checks{
    sealed class SimulatedAPI:HttpMessageHandler{
      public string url,body,key;
      public int calls;
      public HttpStatusCode code=HttpStatusCode.OK;
      public bool slow;
      public string forced;
      public Action<string> onBody;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct){
        url=message.RequestUri.AbsoluteUri;body=await message.Content.ReadAsStringAsync();
        key=message.Headers.Authorization?.Parameter;
        calls++;
        onBody?.Invoke(body);
        var answer=body.Contains("测试连接")?"OK":"1. 今晚吃点什么？\n2. 今晚吃什么呢？";
        if(forced!=null)answer=forced;
        if(slow)await Task.Delay(450);
        var content=new JavaScriptSerializer().Serialize(new{choices=new[]{new{message=new{content=answer},finish_reason="stop"}}});
        return new HttpResponseMessage(code){Content=new StringContent(content,Encoding.UTF8,"application/json")};
      }
    }
    static async Task WaitFor(Func<bool> condition,int loops=200){
      for(int i=0;i<loops&&!condition();i++)await Task.Delay(25);
      if(!condition())throw new Exception("Wait timeout "+panel.Get<TextBlock>("ModelTip").Text+" / "+panel.Get<TextBlock>("ProfileStatus").Text);
    }
    static async Task CheckModels(){
      var chat=new ModelService.LocalRequest{messages=new[]{
        new ModelService.ChatLine{role="system",content="本机测试"},
        new ModelService.ChatLine{role="user",content="你好"}
      }};
      Assert(chat.Valid(),"Accept a local chat turn");
      chat.messages[1].role="system";
      Assert(!chat.Valid(),"Reject a second system message");
      chat.messages[1].role="user";chat.messages[1].content=new string('字',3000);
      Assert(!chat.Valid(),"Bound local chat request size in bytes");
      var endpoint=new SimulatedAPI();
      var client=new ModelService(endpoint);
      panel.TestService(client);
      Click("ModelMenu");var providers=panel.Get<ComboBox>("Provider");
      providers.SelectedIndex=0;Snap("settings");
      var keyBox=panel.Get<PasswordBox>("ApiKey");
      keyBox.Password="not-a-real-credential-unit-test";
      panel.OpenSettings();
      Assert(panel.Get<FrameworkElement>("SettingsPage").Visibility==Visibility.Visible&&
        providers.SelectedIndex==0&&keyBox.Password=="not-a-real-credential-unit-test"&&endpoint.calls==0,
        "Reopening settings keeps unsaved fields without contacting a provider");
      Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url=="https://api.openai.com/v1/chat/completions"&&endpoint.key==keyBox.Password&&endpoint.body.Contains("gpt-4.1-mini")&&endpoint.body.Contains("max_completion_tokens"),"OpenAI endpoint, auth and model (simulated transport)");
      Click("SaveModel");
      Assert(!File.ReadAllText(ModelProfile.SettingsPath(folder)).Contains("not-a-real-credential")&&ModelProfile.Load(folder).Secret==endpoint.key,"DPAPI settings round trip");
      Assert(keyBox.Password.Length==0,"Key field cleared when leaving");
      panel.TestHabits.Record("jwcdsm",false,"只在本机出现的候选");
      Click("ContextButton");Box("Context").Text="仅属于面板的上文";
      Box("Keys").Text="jwcdsm";
      Assert(await Result()=="只在本机出现的候选","Local learned choice is visible before manual API request");
      await Task.Delay(840);
      Assert(endpoint.calls==1,"No API call when manual mode is on");
      var typed=await panel.TestIme('q',"wbzdzmb");
      Assert(typed.Split('\t')[2]=="我不知道怎么办"&&endpoint.calls==1,"TSF spelling stays offline");
      foreach(string prefix in new[]{"主要是UI上","主要是 UI 上","主要是ui上，","主要是界面上"}){
        var fast=await panel.TestIme('q',"kyxskjjm",before:prefix,last:"上一条消息",app:"chatgpt.exe");
        var rows=fast.Split('\t').Skip(2).ToArray();
        Assert(fast.Contains("前文"+prefix.Length+"字")&&rows.Length==5&&rows[0]=="可以显示快捷键吗"&&endpoint.calls==1,
          "First local page uses caret and phrase context "+prefix);
      }
      Assert(panel.TestDecoder.KeepExactDraft("kyxskjjm","可以显示快捷键吗","可以显示快捷键界面")&&
        !panel.TestDecoder.KeepExactDraft("kyxskjjm","可以显示快捷键码","可以显示快捷键吗？"),
        "Automatic fuzzy extension stays below an exact draft, a matching correction can still win");
      var variation=await panel.TestIme('q',"nbnxskjj",before:"主要是UI上");
      Assert(variation.Split('\t')[2]=="能不能显示快捷键","Term inside a different sentence works without an exact shortcut");
      var recentOnly=await panel.TestIme('q',"kyxskjjm",last:"主要是UI上");
      Assert(recentOnly.Contains("上屏6字")&&!recentOnly.Contains("前文")&&recentOnly.Split('\t')[2]=="可以显示快捷键吗",
        "A recent commit is identified separately from caret text");
      string instruction,prompt;
      var combined=PanelApp.CombineContext("主要是UI上","讨论翻页主要是UI上");
      ModelService.ComposePrompt(ModelProfile.Preset(3),"kyxskjjm",combined,new[]{"可以显示快捷键吗"},false,true,null,
        "chatgpt.exe",null,out instruction,out prompt,"主要是UI上");
      Assert(prompt.Contains("光标前原文")&&prompt.Contains("最近上屏")&&prompt.Contains("讨论翻页")&&
        prompt.Split(new[]{"主要是UI上"},StringSplitOptions.None).Length==2&&prompt.Contains("本次输入：kyxskjjm"),
        "Qwen prompt keeps the unmodified UI acronym and deduplicates history");
      Assert(Lexicon.DecoderContext("GUID / build / UI")=="GUID / build / 界面","Acronym hints leave identifiers intact");
      var price=await panel.TestIme('q',"gj",before:"这只股票的");
      var country=await panel.TestIme('q',"gj",before:"出国旅游你最想去哪个");
      var remembered=await panel.TestIme('q',"gj",last:"打算出国旅游，选哪个");
      Assert(price.Split('\t')[2]=="股价"&&country.Split('\t')[2]=="国家"&&remembered.Split('\t')[2]=="国家"&&endpoint.calls==1,"TSF caret context and recent commits disambiguate offline");
      Assert(PanelApp.CombineContext("股票的","讨论股票")=="讨论股票的"&&PanelApp.CombineContext("这只股票的","股票")=="这只股票的","TSF overlap is not repeated");
      Assert(Lexicon.RefineComparison("这个很好看")=="这个很好看"&&Lexicon.RefineComparison("这款很旧版不一样")=="这款和旧版不一样","Comparison repair is limited to comparative clauses");
      Assert(Lexicon.OpeningPath("wfxzgsjhywt").StartsWith("我发现")&&Lexicon.OpeningPath("wfx")==null,"Keep short inputs and add alternative long-sentence openings");
      Assert(ModelService.Echo("这个 api 测试完成。","这个API测试完成！")&&!ModelService.Echo("下次再试","天气很好"),"Filter context echoes despite punctuation and case");
      panel.TestHabits.Record("jwcdsm",false,"只在本机出现的候选","dingtalk.exe");
      var completion=await panel.TestIme('g',"jwcdsm",before:"下班之后",last:"朋友约饭",app:"dingtalk.exe");
      Assert(!endpoint.body.Contains("只在本机出现的候选")&&!endpoint.body.Contains("钉钉")&&!endpoint.body.Contains("dingtalk"),
        "TSF cloud request excludes app names and long-term hints");
      Assert(completion.Contains("\t今晚吃点什么？")&&endpoint.calls==2&&endpoint.body.Contains("jwcdsm")&&endpoint.body.Contains("下班之后")&&endpoint.body.Contains("朋友约饭")&&!endpoint.body.Contains("仅属于面板的上文"),"Ctrl+G uses TSF context, excludes panel state");
      if(!ModelService.Installed){
        var missing=await panel.TestIme('a',"jwcdsm");
        Assert(missing.StartsWith("!")&&endpoint.calls==2,"No cloud fallback when local model is absent");
      }
      Click("Expand");
      await WaitFor(()=>panel.Get<TextBlock>("Caption").Text=="整句候选");
      Assert(endpoint.body.Contains("jwcdsm")&&endpoint.body.Contains("仅属于面板的上文")&&await Result()=="今晚吃点什么？","Contextual model candidates override quick choices");
      Assert(!endpoint.body.Contains("只在本机出现的候选"),"Panel cloud request excludes long-term hints");
      panel.TestHabits.Clear();
      Snap("enhanced");
      endpoint.slow=true;
      int pageCalls=endpoint.calls;
      Click("NextPage");await WaitFor(()=>panel.Get<TextBlock>("PageNumber").Text=="2");
      Assert(endpoint.calls==pageCalls&&!List.Items.Cast<Candidate>().Any(c=>Lexicon.Identity(c.Text)=="今晚吃点什么"),"Paging after completion is local and skips previous choices");
      var revised=await panel.TestIme('g',"jwcdsm","1",history:new[]{"今晚吃点什么。","只在本机出现的候选"});
      Assert(!revised.Contains("今晚吃点什么")&&!endpoint.body.Contains("只在本机出现的候选")&&!endpoint.body.Contains("今晚吃点什么"),"Manual completion respects page exclusions without sending page history to cloud");
      Click("Expand");Box("Keys").Text="shlx";
      await Task.Delay(630);Assert(await Result()=="稍后联系","Late completion ignored");
      Click("ModelMenu");providers.SelectedIndex=1;
      Assert(keyBox.Password=="","Never reuse the key across providers");
      keyBox.Password="fake-test-key";endpoint.slow=false;Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url=="https://api.deepseek.com/chat/completions"&&endpoint.body.Contains("deepseek-flash")&&endpoint.body.Contains("disabled"),"DeepSeek route and non-thinking preset");
      endpoint.code=HttpStatusCode.Unauthorized;Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("密钥无效"),"401 error explanation");
      endpoint.code=HttpStatusCode.OK;providers.SelectedIndex=2;
      Box("ApiBase").Text="http://example.com/v1";Click("TestModel");
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("HTTPS"),"Insecure remote URL rejected");
      Box("ApiBase").Text="http://127.0.0.1:11434/v1/chat/completions";Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url==Box("ApiBase").Text,"Custom completion URL");
      providers.SelectedIndex=0;panel.Get<CheckBox>("Automatic").IsChecked=true;
      Click("SaveModel");await Result();int before=endpoint.calls;
      Box("Keys").Text="jwcd";await Task.Delay(170);Box("Keys").Text="jwcdsm";
      await WaitFor(()=>panel.Get<TextBlock>("Caption").Text=="整句候选");
      Assert(endpoint.calls==before+1&&endpoint.body.Contains("jwcdsm"),"Automatic mode groups rapid input into one request");
      Click("Clear");Click("ContextButton");
      await CheckGrammar(endpoint);
      await CheckPins(endpoint);
      await CheckVision(endpoint);
      await CheckCodex(client);
      if(Environment.GetEnvironmentVariable("EEVEE_REAL")=="1"){
        ModelService.Folder=Environment.GetEnvironmentVariable("EEVEE_LLM_DIR")??Path.GetFullPath(Path.Combine(where,@"..\..\outputs\EEVEE-IME\llm"));
        Assert(ModelService.Installed,"Real Qwen present");
        string legacyDir=Path.Combine(folder,"legacy");
        var legacy=ModelProfile.Preset(3);legacy.Model="Qwen3-8B";
        legacy.Auto=false;legacy.Recall=true;legacy.Save(legacyDir);
        var upgraded=ModelProfile.Load(legacyDir);
        Assert(upgraded.Local()&&upgraded.Model==ModelService.LocalName&&!upgraded.Auto&&upgraded.Recall,"Keep personal options on local model upgrade");
        var autoPrice=await panel.TestIme('a',"gj",before:"这只股票的");
        var autoCountry=await panel.TestIme('a',"gj",before:"出国旅游你最想去哪个");
        Console.WriteLine("TSF real "+autoPrice+" / "+autoCountry);
        Assert(autoPrice.Split('\t')[2]=="股价"&&autoCountry.Split('\t')[2]=="国家"&&endpoint.calls==before+1,"TSF automatic Qwen context resolution while API profile is active");
        var local=new ModelService();panel.TestService(local);
        Click("ModelMenu");providers.SelectedIndex=3;Click("SaveModel");
        Click("ContextButton");Box("Context").Text="朋友说他晚上有空。";
        Box("Keys").Text="jtwsyqcfm";
        await WaitFor(()=>panel.Get<TextBlock>("Caption").Text=="整句候选",2500);
        Console.WriteLine("REAL "+string.Join(" / ",List.Items.Cast<Candidate>().Select(c=>c.Text)));
        Assert((List.SelectedItem as Candidate).Kind==ModelService.LocalName,"Qwen completion");
        var imeSentence=await panel.TestIme('g',"jtwsyqcfm");
        Assert(imeSentence.StartsWith("+\t")&&imeSentence.Split('\t')[2].Contains("吃饭"),"TSF Qwen completion");
        Snap("real-input");
        local.Release();Assert(!local.Running,"GPU model released");
      }
    }
  }
}
#endif
