#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    sealed class AioaMock:HttpMessageHandler {
      internal const string Question="帮我汇总昨天的 GA 数据";
      internal const string Answer="昨日 GA 数据\n新增用户 42 人";
      internal const string Secret="synthetic-aioa-test";
      internal const string Expert="expert_0b7e3f4a11114c2d9e8f000000000001";
      internal const string Team="team-mcp:0b7e3f4a-1111-4c2d-9e8f-000000000001";
      internal const string Summary="按日期范围统计新增用户。";
      internal const string Pending="resp_8c1d2e3f4a5b6c7d8e9f0a1b2c3d4e5f";
      internal int gets,polls;
      internal bool chosen,empty,nonstream,removed,partial,pending,business,modelListFailed;
      internal string[] expected=new[]{"ga"};
      internal byte[][] images;
      internal int calls;
      internal string input;
      internal bool navigation;
      internal bool valid=true;
      internal HttpStatusCode code=HttpStatusCode.OK;
      internal bool wait;
      protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        HttpResponseMessage Json(string value,HttpStatusCode status=HttpStatusCode.OK)=>
          new HttpResponseMessage(status){Content=new StringContent(value,Encoding.UTF8,"application/json")};
        string complete="{\"status\":\"completed\",\"output\":[{\"type\":\"reasoning\",\"summary\":[{\"type\":\"summary_text\",\"text\":\""+
          Summary+"\"}]},{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"完整回答\"}]}]}";
        if(req.Method==HttpMethod.Get){
          if(req.RequestUri.AbsolutePath=="/v1/responses/"+Pending){polls++;return Json(complete);}
          gets++;
          valid&=req.RequestUri.Host=="api-aioa.tuyoo.com"&&req.Headers.Authorization.Parameter==Secret;
          string rows;
          switch(req.RequestUri.AbsolutePath){
            case "/v1/models":if(modelListFailed)return Json("{}",HttpStatusCode.ServiceUnavailable);rows=removed?"":@"{""id"":""model-demo-A""},{""id"":""model-demo-B""}";break;
            case "/v1/experts":
              if(partial)return Json("{}",HttpStatusCode.Forbidden);
              rows="{\"id\":\""+Expert+"\",\"name\":\"示例专家\",\"title\":\"数据分析\"}";break;
            case "/v1/connectors":
              rows=@"{""id"":""ga"",""name"":""GA""},{""id"":""dws"",""name"":""钉钉""},{""id"":""td"",""name"":""TD""},"+
                "{\"id\":\""+Team+"\",\"name\":\"团队工具（示例）\"}";break;
            default:throw new Exception("Unexpected AIOA route");
          }
          return Json("{\"object\":\"list\",\"data\":["+rows+"]}");
        }
        calls++;
        string json=await req.Content.ReadAsStringAsync();
        var body=(Dictionary<string,object>)new JavaScriptSerializer{MaxJsonLength=12*1024*1024}.DeserializeObject(json);
        input=body["input"] as string;
        if(images!=null){
          var user=(Dictionary<string,object>)((object[])body["input"]).Single();
          var parts=((object[])user["content"]).Cast<Dictionary<string,object>>().ToArray();
          valid&=user.Count==2&&(string)user["role"]=="user"&&parts.Length==images.Length+1&&
            parts.All(x=>x.Count==2)&&(string)parts[0]["type"]=="input_text";
          input=(string)parts[0]["text"];
          for(int i=0;i<images.Length;i++)valid&=(string)parts[i+1]["type"]=="input_image"&&
            (string)parts[i+1]["image_url"]=="data:image/jpeg;base64,"+Convert.ToBase64String(images[i]);
        }
        valid&=req.Method==HttpMethod.Post&&req.RequestUri.AbsoluteUri=="https://api-aioa.tuyoo.com/v1/responses"&&
          req.Headers.Authorization?.Scheme=="Bearer"&&req.Headers.Authorization.Parameter==Secret&&
          req.Content.Headers.ContentType.MediaType=="application/json"&&!json.Contains(Secret)&&
          body.Count==(chosen?(business?6:5):3)&&input!=null&&(bool)body["stream"]!=nonstream&&body["connectors"] is object[] connectors&&
          connectors.Cast<string>().SequenceEqual(!business||empty?Array.Empty<string>():expected)&&
          (business?(string)body["expert"]==Expert:!body.ContainsKey("expert"))&&
          (!chosen||((string)body["model"]=="model-demo-B"&&(bool)body["include_events"]));
        if(wait)await Task.Delay(20000,ct);
        if(pending)return Json("{\"status\":\"in_progress\",\"id\":\""+Pending+"\"}",HttpStatusCode.Accepted);
        if(nonstream)return Json(code==HttpStatusCode.OK?complete:"private-error",code);
        string events="data: {\"type\":\"response.reasoning_summary_text.delta\",\"output_index\":0,\"summary_index\":0,\"delta\":\""+Summary+"\"}\n\n"+
          "data: {\"type\":\"response.output_text.delta\",\"delta\":\"昨日 GA 数据\\n\"}\n\n"+
          "data: {\"type\":\"response.output_text.delta\",\"delta\":\"新增用户 42 人\"}\n\n"+
          "data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";
        if(navigation){
          string reply=input.Contains("本次公开网页清单")?"点餐 | @1\n菜谱 | @2\n无效 | @9":"外卖 点餐";
          string delta=new JavaScriptSerializer().Serialize(new{type="response.output_text.delta",delta=reply});
          events="data: "+delta+"\n\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";
        }
        return new HttpResponseMessage(code){Content=new StringContent(code==HttpStatusCode.OK?events:"private-error",Encoding.UTF8,"text/event-stream")};
      }
    }
    static async Task CheckAioa(){
      var prior=new JavaScriptSerializer().Deserialize<ModelProfile>(
        "{\"Provider\":5,\"Model\":\"GA 数据查询\",\"Base\":\"https://api-aioa.tuyoo.com/v1/responses\",\"Secret\":\"old-test\"}");
      prior.Validate();
      Assert(prior.AioaSelection.Length==0&&prior.AioaStreaming&&!prior.AioaShowSummary&&prior.AioaModelId==null&&!prior.WritingScreenshot,
        "An absent legacy selection must never grant business access");
      var mock=new AioaMock();
      var api=new ModelService(mock){TestDirectoryEnabled=true};
      panel.TestService(api);
      Click("ModelMenu");
      var list=panel.Get<ComboBox>("Provider");
      var key=panel.Get<PasswordBox>("ApiKey");
      list.SelectedIndex=1;key.Password="previous-test";
      Click("SaveModel");Click("ModelMenu");
      var previous=File.ReadAllBytes(ModelProfile.SettingsPath(folder));
      int index=ModelProfile.Preset(ModelProfile.AioaId).Index();
      list.SelectedIndex=index;
      var shot=panel.Get<CheckBox>("ModelWritingShot");
      Snap("aioa-settings");
      Assert(shot.IsVisible&&shot.IsChecked==false,"AIOA shares the generic screenshot control and starts with capture off");
      Assert(index==4&&list.SelectedItem.ToString()=="AIOA"&&key.Password==""&&Box("ApiBase").IsReadOnly&&
        Box("ApiBase").Text==ModelProfile.AioaUrl&&Box("ModelId").IsReadOnly&&
        panel.Get<CheckBox>("ImeAuto").IsVisible&&panel.Get<CheckBox>("ImeAuto").IsChecked==false&&
        panel.Get<CheckBox>("ModelContext").IsVisible&&panel.Get<CheckBox>("ModelContext").IsChecked==false&&
        panel.Get<ComboBox>("TerminalContext").IsVisible&&panel.Get<CheckBox>("Automatic").IsVisible,
        "AIOA exposes shared controls with no inherited credentials, screenshot, context or auto-completion");
      Click("TestModel");
      Assert(mock.calls==0&&panel.Get<TextBlock>("ProfileStatus").Text.Contains("密钥"),"AIOA empty key refused locally");
      var models=panel.Get<ComboBox>("DirectoryModels");
      var experts=panel.Get<ComboBox>("DirectoryExpert");
      var connectors=panel.Get<WrapPanel>("DirectoryConnectors");
      var summary=panel.Get<CheckBox>("DirectorySummary");
      var streaming=panel.Get<CheckBox>("DirectoryStream");
      CheckBox Connector(string id)=>connectors.Children.OfType<CheckBox>().Single(c=>(string)c.Tag==id);
      Task Ready()=>WaitFor(()=>panel.Get<Button>("DirectoryRefresh").IsEnabled);
      key.Password="partial-key";shot.IsChecked=true;key.Password=AioaMock.Secret;
      Assert(shot.IsChecked==false,"AIOA changing the key clears screenshot permission");
      await Ready();
      Assert(mock.valid&&mock.gets==3&&mock.calls==0&&models.Items.Count==3&&experts.Items.Count==2&&
        connectors.Children.Count==4&&Connector("ga").IsChecked==false,"AIOA auto-loads only the last key without enabling GA");
      Click("TestModel");
      await WaitFor(()=>panel.Get<Button>("TestModel").IsEnabled);
      Assert(mock.calls==1&&mock.valid&&mock.input.Contains("测试连接")&&panel.Get<TextBlock>("ProfileStatus").Text.Contains("已返回"),
        "AIOA settings test uses the real Responses request builder");
      models.SelectedIndex=2;experts.SelectedIndex=1;summary.IsChecked=true;shot.IsChecked=true;
      Connector("ga").IsChecked=false;Connector("td").IsChecked=true;Connector(AioaMock.Team).IsChecked=true;
      mock.chosen=true;mock.expected=new[]{"td",AioaMock.Team};
      mock.partial=true;Click("DirectoryRefresh");await Ready();
      Assert(models.SelectedIndex==2&&experts.SelectedIndex==1&&Connector("td").IsChecked==true&&
        panel.Get<TextBlock>("DirectoryStatus").Text.Contains("专家"),"one list can fail without losing the other lists or the previous selection");
      mock.partial=false;mock.removed=true;Click("DirectoryRefresh");await Ready();
      Click("SaveModel");
      Assert(panel.Get<TextBlock>("ProfileStatus").Text.Contains("不可用")&&mock.calls==1,"removed model never silently falls back to a default");
      mock.removed=false;Click("DirectoryRefresh");await Ready();
      Snap("aioa-selected");
      Click("SaveModel");
      var saved=ModelProfile.LoadAioa(folder);
      Assert(saved.Aioa&&saved.Secret==AioaMock.Secret&&saved.Configured&&!saved.ContextEnabled&&saved.SupportsPictures&&saved.WritingScreenshot&&
        saved.AioaModelId=="model-demo-B"&&saved.AioaExpertId==AioaMock.Expert&&saved.AioaStreaming&&saved.AioaShowSummary&&
        saved.AioaSelection.SequenceEqual(mock.expected)&&
        !File.ReadAllText(ModelProfile.SettingsPath(ModelProfile.AioaFolder(folder))).Contains(AioaMock.Secret)&&
        previous.SequenceEqual(File.ReadAllBytes(ModelProfile.SettingsPath(folder))),"AIOA DPAPI round trip preserves existing API settings");
      Click("ModelMenu");list.SelectedIndex=1;
      Assert(key.Password=="previous-test"&&shot.IsVisible&&shot.IsChecked==false,
        "switch back to DeepSeek with the same control, without sharing AIOA credentials or screenshot permission");
      list.SelectedIndex=index;await Ready();
      Assert(models.SelectedIndex==2&&experts.SelectedIndex==1&&Connector(AioaMock.Team).IsChecked==true&&
        Connector("ga").IsChecked==false&&summary.IsChecked==true&&shot.IsChecked==true,"AIOA selections survive switching away and refreshing");
      Connector("ga").IsChecked=true;Connector("td").IsChecked=false;
      mock.expected=new[]{"ga",AioaMock.Team};
      shot.IsChecked=false;
      Click("SaveModel");
      Assert(!ModelProfile.LoadAioa(folder).WritingScreenshot,"AIOA screenshot permission can be revoked");
      bool refused=false;
      saved.Base="https://example.invalid/v1/responses";
      try{await api.AioaQuery(saved,AioaMock.Question,CancellationToken.None);}catch(ArgumentException){refused=true;}
      Assert(refused&&mock.calls==1,"AIOA keys cannot be sent to another host");
      var native=new Discussion{InteractiveApi=true};
      string result=await panel.TestCard(native,AioaMock.Question);
      Assert(mock.calls==2&&mock.valid&&mock.input.Contains(CommandField.Planner)&&mock.input.Contains(AioaMock.Question)&&result.StartsWith("+@\t")&&result.EndsWith(AioaMock.Answer),
        "AIOA commands use the selected model and summary without connectors or expert");
      Assert(native.Summary==AioaMock.Summary&&!result.Contains(AioaMock.Summary),
        "AIOA summary is available for transfer but never appears in the insertion packet");
      mock.business=true;
      await panel.CheckAioaUi(Assert,()=>mock.input);
      mock.business=false;
      Assert(mock.valid&&mock.calls==4&&ModelProfile.LoadAioa(folder).AioaSelection.SequenceEqual(mock.expected),
        "independent chat sends both GA requests to the selected model, connectors and expert");
      var p=ModelProfile.LoadAioa(folder);
      p.AioaStreaming=false;mock.nonstream=true;p.AioaConnectorIds=Array.Empty<string>();mock.empty=true;
      string thought=null;
      var whole=await api.AioaQuery(p,AioaMock.Question,CancellationToken.None,summary:s=>thought=s);
      Assert(mock.valid&&whole=="完整回答"&&thought==AioaMock.Summary,"nonstream JSON and an explicit empty connector array");
      mock.pending=true;
      int before=mock.calls;
      whole=await api.AioaQuery(p,AioaMock.Question,CancellationToken.None);
      Assert(whole=="完整回答"&&mock.polls==1&&mock.calls==before+1,"AIOA 202 polls the issued receipt without repeating the POST");
      mock.pending=mock.nonstream=mock.empty=false;p=ModelProfile.LoadAioa(folder);
      foreach(var status in new[]{HttpStatusCode.Unauthorized,HttpStatusCode.Forbidden,(HttpStatusCode)429}){
        mock.code=status;
        bool handled=false;
        try{await api.AioaQuery(p,AioaMock.Question,CancellationToken.None);}
        catch(InvalidOperationException ex){handled=ex.Message.Contains(((int)status).ToString())&&!ex.Message.Contains("private-error");}
        Assert(handled,"AIOA safe HTTP diagnostics "+status);
      }
      mock.wait=true;
      using(var stop=new CancellationTokenSource()){
        var task=api.AioaQuery(p,AioaMock.Question,stop.Token);
        stop.Cancel();
        try{await task;}catch(OperationCanceledException){}
        Assert(task.IsCanceled&&mock.valid,"AIOA in-flight cancellation and request schema");
      }
    }
  }
  internal partial class PanelApp {
    internal async Task CheckAioaUi(Action<bool,string> check,Func<string> query){
      const string request="帮我汇总昨天的 GA 数据",response="昨日 GA 数据\n新增用户 42 人";
      var previews=new List<string>();
      var start=new Discussion{Recipient=profile,App=AppScope.Panel,Owner="panel",Id="",StreamText=previews.Add};
      var first=await Discuss(start,request,CancellationToken.None);
      check(first.Answer==response&&previews.Count>=2&&previews[0].Trim()=="昨日 GA 数据"&&previews.Last()==response&&query().Contains(request)&&query().Contains("EEVEE 输入法处理规则"),
        "AIOA independent chat displays cumulative streamed text");
      var second=await Discuss(first,"再对比前天",CancellationToken.None);
      check(second.Answer==response&&query().Contains(request)&&query().Contains("再对比前天")&&
        first.Summary=="按日期范围统计新增用户。"&&!query().Contains(first.Summary),"AIOA follow-up keeps same-chat context without the summary");
    }
  }
}
#endif
