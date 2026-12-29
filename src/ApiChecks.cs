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
    internal void FixtureWord(string spelling,string word)=>memory.Save(spelling,word);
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
        if(url==ModelProfile.AioaUrl){
          string delta=new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=answer});
          string events="data: "+delta+"\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";
          return new HttpResponseMessage(code){Content=new StringContent(events,Encoding.UTF8,"text/event-stream")};
        }
        var content=new JavaScriptSerializer().Serialize(new{choices=new[]{new{message=new{content=answer},finish_reason="stop"}}});
        return new HttpResponseMessage(code){Content=new StringContent(content,Encoding.UTF8,"application/json")};
      }
    }
    static async Task WaitFor(Func<bool> condition,int loops=200){
      for(int i=0;i<loops&&!condition();i++)await Task.Delay(25);
      if(!condition())throw new Exception("Wait timeout "+panel.Get<TextBlock>("ModelTip").Text+" / "+panel.Get<TextBlock>("ProfileStatus").Text);
    }
    static async Task CheckModels(){
      await SharedGenerationTests();
      string legacyDir=Path.Combine(folder,"legacy");
      Directory.CreateDirectory(legacyDir);
      File.WriteAllText(ModelProfile.SettingsPath(legacyDir),"{\"Provider\":3,\"Auto\":true,\"Recall\":true}");
      var retired=ModelProfile.Load(legacyDir);
      Assert(!retired.Configured&&!retired.Auto&&!retired.SystemAuto&&!retired.Codex(),
        "A retired profile cannot implicitly authorize another service");
      var endpoint=new SimulatedAPI();
      var client=new ModelService(endpoint);
      panel.TestService(client);
      Click("ModelMenu");var providers=panel.Get<ComboBox>("Provider");
      Assert(providers.Items.Cast<string>().SequenceEqual(ModelProfile.Titles)&&ModelProfile.Providers.Distinct().Count()==providers.Items.Count,"Only supported services appear");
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
      var learnedChoice=await Result();
      Assert(learnedChoice=="只在本机出现的候选","Local learned choice is visible before manual API request "+learnedChoice);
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
      ModelService.ComposePrompt(ModelProfile.Preset(4),"kyxskjjm",combined,new[]{"可以显示快捷键吗"},false,true,out instruction,out prompt,"主要是UI上");
      Assert(prompt.Contains("光标前原文")&&prompt.Contains("最近上屏")&&prompt.Contains("讨论翻页")&&
        prompt.Split(new[]{"主要是UI上"},StringSplitOptions.None).Length==2&&prompt.Contains("本次输入：kyxskjjm"),
        "Codex prompt keeps the unmodified UI acronym and deduplicates history");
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
      var missing=await panel.TestIme('a',"jwcdsm");
      Assert(missing.StartsWith("!")&&endpoint.calls==2,"API automatic completion requires opt-in");
      endpoint.forced="你好，世界。";
      Assert((await panel.TestWrite("写一句问候语")).Contains("你好，世界")&&endpoint.url=="https://api.openai.com/v1/chat/completions"&&
        endpoint.body.Contains("gpt-4.1-mini"),"OpenAI writes commands using the saved model");
      endpoint.forced=null;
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
      var proLevel=panel.Get<ComboBox>("ProCommandThinking");
      var textLevel=panel.Get<ComboBox>("ImeProThinking");
      Assert(!proLevel.IsVisible&&!textLevel.IsVisible,"A model without thinking does not expose inactive controls");
      keyBox.Password="fake-test-key";endpoint.slow=false;Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url=="https://api.deepseek.com/chat/completions"&&endpoint.body.Contains("deepseek-flash")&&endpoint.body.Contains("disabled"),"DeepSeek route and non-thinking preset");
      endpoint.code=HttpStatusCode.Unauthorized;Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("密钥无效"),"401 error explanation");
      endpoint.code=HttpStatusCode.OK;
      Box("ModelId").Text="deepseek-v4-pro";
      Assert(proLevel.IsVisible&&textLevel.IsVisible&&proLevel.Items.Count==4&&textLevel.Items.Count==4&&
        proLevel.SelectedIndex==3&&textLevel.SelectedIndex==3&&proLevel.SelectedItem.ToString().Contains("Max"),
        "Text-thinking models default to Max with separate command and completion options");
      Click("SaveModel");
      Assert(!panel.Get<CheckBox>("ImeAuto").IsChecked.Value,"API does not inherit legacy idle requests");
      Assert(ModelProfile.Load(folder).CommandThinking==Thinking.Max,"Saved Pro profile restores the configured Max level");
      int sent=endpoint.calls;
      endpoint.forced="夜空里亮着两颗星。";
      string written;
      var originalBook=panel.taskBook;
      using(var privateBook=new TaskBook(Path.Combine(folder,"api-task"),ModelProfile.Preset(1))){
        privateBook.Enable(true);privateBook.Create("非公开任务资料");
        panel.taskBook=privateBook;
        try{written=await panel.TestWrite("屏幕上有两个星星");}
        finally{panel.taskBook=originalBook;}
      }
      bool Pro()=>endpoint.url=="https://api.deepseek.com/chat/completions"&&endpoint.body.Contains("\"model\":\"deepseek-v4-pro\"")&&endpoint.key=="fake-test-key";
      Assert(written.Contains("夜空里亮着两颗星")&&Pro()&&endpoint.calls==sent+1&&endpoint.body.Contains("屏幕上有两个星星")&&
        !endpoint.body.Contains("image_url")&&!endpoint.body.Contains("非公开任务资料")&&!endpoint.body.Contains("仅属于面板的上文"),"DeepSeek Pro handles bracket text without attachments");
      Assert(endpoint.body.Contains("\"reasoning_effort\":\"max\"")&&endpoint.body.Contains("\"type\":\"enabled\""),
        "Default Pro command sends enabled Max thinking");
      endpoint.code=HttpStatusCode.Unauthorized;
      Assert((await panel.TestWrite("再写一句")).Contains("密钥无效")&&Pro()&&endpoint.calls==sent+2,"API error has no fallback");
      endpoint.code=HttpStatusCode.OK;
      endpoint.forced=null;
      Click("ModelMenu");
      var opt=panel.Get<CheckBox>("ImeAuto");
      opt.IsChecked=true;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert(ModelProfile.Load(folder).SystemAuto&&(await panel.TestIme('q',"jwcdsm")).StartsWith("*\t"),"System API completion explicitly enabled");
      var draft=await panel.TestIme('a',"jwcdsm","<","帮我想想","不要发送这个",app:"code.exe");
      Assert(draft.Contains("今晚吃点什么")&&Pro()&&endpoint.body.Contains("指令草稿")&&endpoint.body.Contains("帮我想想")&&
        !endpoint.body.Contains("不要发送这个"),"API draft uses the selected model without unrelated field text");
      panel.FixtureWord("jwcdsm","个人词库里的地址");
      try{
        await panel.TestIme('a',"jwcdsm");
        Assert(Pro()&&endpoint.calls==sent+4&&!endpoint.body.Contains("个人词库里的地址")&&endpoint.body.Contains("disabled")&&!endpoint.body.Contains("reasoning_effort"),"Ordinary automatic completion uses DeepSeek Pro without personal dictionary entries");
      }finally{panel.FixtureWord("jwcdsm",null);}
      await panel.TestIme('g',"jwcdsm");
      Assert(Pro()&&endpoint.calls==sent+5&&endpoint.body.Contains("\"reasoning_effort\":\"max\""),"Manual completion uses DeepSeek Pro Max");
      opt.IsChecked=false;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      providers.SelectedIndex=2;
      Box("ModelId").Text="my-test-model";
      Box("ApiBase").Text="http://example.com/v1";Click("TestModel");
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("HTTPS"),"Insecure remote URL rejected");
      Box("ApiBase").Text="http://127.0.0.1:11434/v1/chat/completions";Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url==Box("ApiBase").Text,"Custom completion URL");
      Click("SaveModel");endpoint.forced="示例文字";
      Assert((await panel.TestWrite("写个例子")).Contains("示例文字")&&endpoint.body.Contains("my-test-model")&&
        endpoint.url=="http://127.0.0.1:11434/v1/chat/completions","Custom endpoint uses its own model for commands");
      endpoint.forced=null;
      Click("ModelMenu");providers.SelectedIndex=0;keyBox.Password="new-openai-fixture";panel.Get<CheckBox>("Automatic").IsChecked=true;
      Click("SaveModel");await Result();int before=endpoint.calls;
      Box("Keys").Text="jwcd";await Task.Delay(170);Box("Keys").Text="jwcdsm";
      await WaitFor(()=>panel.Get<TextBlock>("Caption").Text=="整句候选");
      Assert(endpoint.calls==before+1&&endpoint.body.Contains("jwcdsm"),"Automatic mode groups rapid input into one request");
      Click("Clear");Click("ContextButton");
      await CheckGrammar(endpoint);
      await CheckPins(endpoint);
      await CheckVision(endpoint);
      if(Environment.GetEnvironmentVariable("EEVEE_UI")!="models-offline")await CheckCodex(client);
    }
  }
}
#endif
