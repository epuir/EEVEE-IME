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
    internal void TestService(ModelService m){service.Dispose();service=m;}
    internal Task<string> TestIme(char operation,string keys,string choice="",string before="",string last=""){
      return Candidates(operation,false,keys,choice,CancellationToken.None,before,last);
    }
  }
  internal static partial class Checks{
    sealed class SimulatedAPI:HttpMessageHandler{
      public string url,body,key;
      public int calls;
      public HttpStatusCode code=HttpStatusCode.OK;
      public bool slow;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message,CancellationToken ct){
        url=message.RequestUri.AbsoluteUri;body=await message.Content.ReadAsStringAsync();
        key=message.Headers.Authorization?.Parameter;
        calls++;
        var answer=body.Contains("专业翻译")||body.Contains("Translate the user")?"Let's go for dinner.":body.Contains("测试连接")?"OK":"1. 今晚吃点什么？\n2. 今晚吃什么呢？";
        if(slow)await Task.Delay(450);
        var content=new JavaScriptSerializer().Serialize(new{choices=new[]{new{message=new{content=answer},finish_reason="stop"}}});
        return new HttpResponseMessage(code){Content=new StringContent(content,Encoding.UTF8,"application/json")};
      }
    }
    static async Task WaitFor(Func<bool> condition,int loops=200){
      for(int i=0;i<loops&&!condition();i++)await Task.Delay(25);
      if(!condition())throw new Exception("Wait timeout "+panel.Get<TextBlock>("TranslationStatus").Text+" / "+panel.Get<TextBlock>("ModelTip").Text+" / "+panel.Get<TextBlock>("ProfileStatus").Text);
    }
    static async Task CheckModels(){
      var endpoint=new SimulatedAPI();
      var client=new ModelService(endpoint);
      panel.TestService(client);
      Click("ModelMenu");var providers=panel.Get<ComboBox>("Provider");
      providers.SelectedIndex=0;Snap("settings");
      var keyBox=panel.Get<PasswordBox>("ApiKey");
      keyBox.Password="not-a-real-credential-unit-test";
      Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(endpoint.url=="https://api.openai.com/v1/chat/completions"&&endpoint.key==keyBox.Password&&endpoint.body.Contains("gpt-4.1-mini")&&endpoint.body.Contains("max_completion_tokens"),"OpenAI endpoint, auth and model (simulated transport)");
      Click("SaveModel");
      Assert(!File.ReadAllText(ModelProfile.SettingsPath(folder)).Contains("not-a-real-credential")&&ModelProfile.Load(folder).Secret==endpoint.key,"DPAPI settings round trip");
      Assert(keyBox.Password.Length==0,"Key field cleared when leaving");
      Click("ContextButton");Box("Context").Text="不要把这句话放入翻译";
      Box("Keys").Text="jwcdsm";
      await Result();await Task.Delay(840);
      Assert(endpoint.calls==1,"No API call when manual mode is on");
      var typed=await panel.TestIme('q',"wbzdzmb");
      Assert(typed.Split('\t')[2]=="我不知道怎么办"&&endpoint.calls==1,"TSF spelling stays offline");
      var price=await panel.TestIme('q',"gj",before:"这只股票的");
      var country=await panel.TestIme('q',"gj",before:"出国旅游你最想去哪个");
      var remembered=await panel.TestIme('q',"gj",last:"打算出国旅游，选哪个");
      Assert(price.Split('\t')[2]=="股价"&&country.Split('\t')[2]=="国家"&&remembered.Split('\t')[2]=="国家"&&endpoint.calls==1,"TSF caret context and recent commits disambiguate offline");
      Assert(PanelApp.CombineContext("股票的","讨论股票")=="讨论股票的"&&PanelApp.CombineContext("这只股票的","股票")=="这只股票的","TSF overlap is not repeated");
      Assert(Lexicon.RefineComparison("这个很好看")=="这个很好看"&&Lexicon.RefineComparison("这款很旧版不一样")=="这款和旧版不一样","Comparison repair is limited to comparative clauses");
      Assert(Lexicon.OpeningPath("wfxzgsjhywt").StartsWith("我发现")&&Lexicon.OpeningPath("wfx")==null,"Keep short inputs and add alternative long-sentence openings");
      Assert(ModelService.Echo("这个 api 测试完成。","这个API测试完成！")&&!ModelService.Echo("下次再试","天气很好"),"Filter context echoes despite punctuation and case");
      var completion=await panel.TestIme('g',"jwcdsm",before:"下班之后",last:"朋友约饭");
      Assert(completion.Contains("\t今晚吃点什么？")&&endpoint.calls==2&&endpoint.body.Contains("jwcdsm")&&endpoint.body.Contains("下班之后")&&endpoint.body.Contains("朋友约饭")&&!endpoint.body.Contains("不要把这句话放入翻译"),"Ctrl+G uses TSF context, excludes panel state");
      if(!ModelService.Installed){
        var missing=await panel.TestIme('a',"jwcdsm");
        var unavailable=await panel.TestIme('t',"jwcdsm","今晚吃点什么？");
        Assert(missing.StartsWith("!")&&unavailable.StartsWith("!")&&endpoint.calls==2,"No cloud fallback when local model is absent");
      }
      Click("Expand");
      await WaitFor(()=>panel.Get<TextBlock>("Caption").Text=="整句候选");
      Assert(endpoint.body.Contains("jwcdsm")&&endpoint.body.Contains("不要把这句话放入翻译")&&await Result()=="今晚吃点什么？","Contextual model candidates override quick choices");
      Snap("enhanced");
      Click("Translate");await WaitFor(()=>Box("TranslationText").Text.Length>0);
      Assert(Box("TranslationText").Text=="Let's go for dinner."&&endpoint.body.Contains("今晚吃点什么？")&&!endpoint.body.Contains("不要把这句话放入翻译")&&!endpoint.body.Contains("粗略候选"),"Translate chosen result only");
      Snap("translate");Click("TransClear");endpoint.slow=true;
      Box("SourceText").Text="先翻译旧句";Click("DoTranslate");
      Box("SourceText").Text="换句话";await Task.Delay(570);
      Assert(Box("TranslationText").Text=="","Cancelled translation does not overwrite current text");
      int backCalls=endpoint.calls;
      Click("TranslationBack");await Result();
      Assert((List.SelectedItem as Candidate).Text=="今晚吃点什么？"&&endpoint.calls==backCalls,"Back keeps selected model text without a new request");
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
      if(Environment.GetEnvironmentVariable("EEVEE_REAL")=="1"){
        ModelService.Folder=Environment.GetEnvironmentVariable("EEVEE_LLM_DIR")??Path.GetFullPath(Path.Combine(where,@"..\..\outputs\EEVEE-IME\llm"));
        Assert(ModelService.Installed,"Real Qwen present");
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
        Assert((List.SelectedItem as Candidate).Kind=="Qwen3-8B","Qwen completion");
        var imeSentence=await panel.TestIme('g',"jtwsyqcfm");
        Assert(imeSentence.StartsWith("+\t")&&imeSentence.Split('\t')[2].Contains("吃饭"),"TSF Qwen completion");
        var imeEnglish=await panel.TestIme('t',"jtwsyqcfm","今天晚上一起吃饭吗？");
        Assert(imeEnglish.StartsWith("+\t")&&imeEnglish.Split('\t')[2].Any(c=>c>='a'&&c<='z'),"TSF Qwen translation");
        Snap("real-input");
        Click("Translate");await WaitFor(()=>Box("TranslationText").Text.Length>0,1500);
        Box("SourceText").Text="今天的 API 测试通过了。";Click("DoTranslate");
        await WaitFor(()=>Box("TranslationText").Text.Length>0,1500);
        Console.WriteLine("REAL "+Box("TranslationText").Text);
        Assert(!Box("TranslationText").Text.Any(c=>c>=0x4e00&&c<=0x9fff)&&Box("TranslationText").Text.Contains("API"),"Mixed Chinese + API into English");
        Box("SourceText").Text="我们明天下午三点开会，别忘了带上项目计划。";Click("DoTranslate");
        await WaitFor(()=>Box("TranslationText").Text.Length>0,1500);
        Console.WriteLine("REAL "+Box("TranslationText").Text);
        Assert(Box("TranslationText").Text.ToLowerInvariant().Contains("tomorrow"),"Chinese to English");
        Snap("real-translation");
        Box("SourceText").Text="Please send the new build before Friday.";Click("DoTranslate");
        await WaitFor(()=>Box("TranslationText").Text.Length>0,1500);
        Console.WriteLine("REAL "+Box("TranslationText").Text);
        Assert(Box("TranslationText").Text.Any(c=>c>0x4e00&&c<0x9fff),"English to Chinese");
        panel.Get<ComboBox>("Language").SelectedItem="日语";Click("DoTranslate");
        await WaitFor(()=>Box("TranslationText").Text.Length>0,1500);
        Console.WriteLine("REAL "+Box("TranslationText").Text);
        Assert(Box("TranslationText").Text.Any(c=>c>=0x3040&&c<=0x30FF),"Japanese translation");
        local.Release();Assert(!local.Running,"GPU model released");
      }
    }
  }
}
#endif
