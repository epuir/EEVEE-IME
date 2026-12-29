#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestWrite(string text,WindowShot shot=null)=>WriteFromPrompt("i\t"+text+"\t\ts",CancellationToken.None,shot);
  }
  internal static partial class Checks {
    static async Task CheckResident(){
      int processes=0,threads=0,turns=0,released=0,interrupted=0;
      bool isolated=true;
      var efforts=new List<string>();
      var json=new JavaScriptSerializer();
      using(var worker=new CodexText())
      using(var cancel=new CancellationTokenSource()){
        worker.TestTransport=(message,notify)=>{
          var row=json.Deserialize<Dictionary<string,object>>(message);
          string method=(string)row["method"];
          if(method=="initialized")return;
          var args=(Dictionary<string,object>)row["params"];
          object id=row["id"];
          Action<object> reply=value=>notify(json.Serialize(new{id,result=value}));
          string thread="t"+threads;
          switch(method){
            case "initialize":processes++;reply(new{});break;
            case "account/read":reply(new{account=new{type="chatgpt"}});break;
            case "thread/start":
              isolated&=(bool)args["ephemeral"]&&(bool)args["isolatedDynamicTools"];
              threads++;
              reply(new{thread=new{id="t"+threads,ephemeral=true},model=CodexText.Model,
                modelProvider="openai",isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});
              break;
            case "turn/start":
              turns++;
              efforts.Add((string)args["effort"]);
              if((string)((Dictionary<string,object>)((System.Collections.ArrayList)args["input"])[0])["text"]=="附件顺序"){
                var items=(System.Collections.ArrayList)args["input"];
                var last=(Dictionary<string,object>)items[items.Count-1];
                Assert(items.Count==7&&message.IndexOf("base64,AQI=",StringComparison.Ordinal)<
                  message.IndexOf("base64,AwQ=",StringComparison.Ordinal)&&((string)last["url"]).StartsWith("data:image/jpeg;base64,/9j/"),
                  "Pictures: text, whole window, detail and four manually attached images in order");
              }
              if(turns==3)Assert(message.IndexOf("base64,AQI=",StringComparison.Ordinal)>0&&
                message.IndexOf("base64,AwQ=",StringComparison.Ordinal)>message.IndexOf("base64,AQI=",StringComparison.Ordinal),
                "Focus: entire window followed by the matching detail on one turn");
              isolated&=(string)args["threadId"]==thread;
              reply(new{turn=new{id="answer"}});
              if(turns==1){cancel.Cancel();break;}
              notify(json.Serialize(new{method="item/completed",@params=new{threadId=thread,turnId="answer",
                item=new{type="agentMessage",text="第二次输入"}}}));
              notify(json.Serialize(new{method="turn/completed",@params=new{threadId=thread,turn=new{id="answer",status="completed"}}}));
              break;
            case "turn/interrupt":interrupted++;reply(new{});break;
            case "thread/unsubscribe":released++;reply(new{status="unsubscribed"});break;
            default:throw new Exception("Unexpected method "+method);
          }
        };
        try{await worker.Generate("写作","测试",null,cancel.Token);}catch(OperationCanceledException){}
        string result=await worker.Generate("翻译","new",null,CancellationToken.None);
        Assert(processes==1&&threads==2&&turns==2&&isolated,"One Codex worker with two independent ephemeral threads");
        Assert(interrupted==1&&released==2&&result=="第二次输入","Cancellation interrupts the right turn and releases both threads");
        bool blocked=false;
        try{await worker.Generate("写作","请求",new byte[]{1},CancellationToken.None,canSend:()=>false);}
        catch(InvalidOperationException e){blocked=e.Message==CodexText.Changed;}
        Assert(blocked&&turns==2&&released==3,"Stale image blocked at turn/start after queueing and thread setup");
        await worker.Generate("按位置填值","test",new byte[]{1,2},CancellationToken.None,detail:new byte[]{3,4});
        foreach(var body in new[]{null,new byte[2097152]}){
          bool refused=false;
          try{await worker.Generate("test","test",body,CancellationToken.None,detail:new byte[]{1});}
          catch(InvalidOperationException){refused=true;}
          Assert(refused&&turns==3,"Focus: reject orphaned or over-budget detail");
        }
        Assert(efforts.All(e=>e=="low"),"Effort: completions use Low by default");
        var previous=ReasoningPolicy.Default;
        try{
          ReasoningPolicy.Default=4;
          foreach(int choice in new[]{1,2,3,4})
            await worker.Generate("测试","同一后台切换档位",null,CancellationToken.None,reasoningLevel:choice);
          await worker.Generate("普通输入","拼音",null,CancellationToken.None);
          Assert(efforts.Skip(3).SequenceEqual(new[]{"low","medium","high","ultra","low"})&&processes==1,
            "Effort: exact per-turn wire levels, no Ultra leak into typing on a reused server");
        }finally{ReasoningPolicy.Default=previous;}
        var sample=AttachedPicture.FromBitmap(System.Windows.Media.Imaging.BitmapSource.Create(1,1,96,96,
          System.Windows.Media.PixelFormats.Bgr32,null,new byte[]{25,120,230,255},4));
        await worker.Generate("测试","附件顺序",new byte[]{1,2},CancellationToken.None,detail:new byte[]{3,4},
          pictures:Enumerable.Repeat(sample,4).ToArray());
        int count=turns;
        try{await worker.Generate("测试","拒绝超量",null,CancellationToken.None,pictures:Enumerable.Repeat(sample,5).ToArray());}
        catch(InvalidOperationException){}
        Assert(turns==count,"Pictures: excessive manual attachments do not start a turn");
      }
    }
    static async Task CheckCodex(ModelService client){
      CheckEffortRouting();
      await CheckResident();
      await CheckPublicSearch();
      CheckFields();
      CheckRecentPagePolicy();
      await AgentChecks();
      var prefixes=new List<string>();
      var parser=new CodexText.Answer("now",prefixes.Add);
      parser.Bind("turn");
      Action<string,string> start=(id,phase)=>parser.Observe(new CodexText.Frame{method="item/started",
        @params=new CodexText.Notice{threadId="now",turnId="turn",item=new CodexText.Data{id=id,type="agentMessage",phase=phase}}});
      Action<string,string,string> delta=(thread,id,text)=>parser.Observe(new CodexText.Frame{method="item/agentMessage/delta",
        @params=new CodexText.Notice{threadId=thread,turnId="turn",itemId=id,delta=text}});
      start("comment","commentary");delta("now","comment","正在思考\n");
      start("answer","final_answer");delta("old","answer","过期的结果\n");delta("now","comment","更早的消息\n");
      delta("now","answer","今天晚");
      Assert(prefixes.Count==0,"No commentary, stale messages or unfinished lines in the candidate bar");
      delta("now","answer","上一起吃饭吗\r\n第二");
      Assert(prefixes.SequenceEqual(new[]{"今天晚上一起吃饭吗\r\n"}),"Publish a complete first line before item completion");
      delta("now","answer","行\n第三行\n未完成");
      Assert(prefixes.Last()=="今天晚上一起吃饭吗\r\n第二行\n第三行\n","A chunk may end halfway through another line");
      var answer=new CodexText.Answer("new");
      answer.Bind("2");
      Func<string,string,string,string,CodexText.Frame> message=(thread,turn,phase,text)=>
        new CodexText.Frame{method="item/completed",@params=new CodexText.Notice{
          threadId=thread,turnId=turn,item=new CodexText.Data{type="agentMessage",phase=phase,text=text}}};
      Func<string,string,CodexText.Frame> finish=(thread,status)=>new CodexText.Frame{method="turn/completed",
        @params=new CodexText.Notice{threadId=thread,turn=new CodexText.Data{id="2",status=status}}};
      answer.Observe(message("new","2","final_answer","正文"));
      answer.Observe(message("new","2","commentary","进度"));
      answer.Observe(message("old","1","final_answer","已取消的上次输入"));
      answer.Observe(finish("old","completed"));
      bool rejected=false;
      try{var unfinished=answer.Text;}catch(InvalidOperationException){rejected=true;}
      Assert(rejected&&!answer.Done,"Codex rejects interrupted or stale completions");
      answer.Observe(finish("new","completed"));
      Assert(answer.Text=="正文","Codex extracts the final message only");
      rejected=false;
      try{new CodexText.Answer("new").Observe(finish("new","interrupted"));}catch(InvalidOperationException){rejected=true;}
      Assert(rejected,"Codex cannot commit partial text from an interrupted turn");
      rejected=false;
      try{answer.Bind("3");}catch(InvalidOperationException){rejected=true;}
      Assert(rejected,"Codex enforces the turn id within a thread");
      var r=new CodexText.Reply{model=CodexText.Model,modelProvider="openai",approvalPolicy="never",
        isolatedDynamicTools=true,thread=new CodexText.Data{id="one",ephemeral=true},sandbox=new CodexText.Data{type="readOnly"}};
      Assert(CodexText.Isolated(r),"Codex checks isolated ephemeral startup before sending content");
      Assert(!CodexText.Isolated(r,"another-model"),"Codex never submits to a server-selected replacement model");
      var identity=ModelProfile.Preset(ModelProfile.CodexId);
      identity.SettingsRoot=Path.Combine(folder,"account-submodel-test");
      var nextIdentity=identity.Copy();nextIdentity.Model="different-model";nextIdentity.Validate();
      Assert(ModelScope.BindAccount(identity,"account-one")&&ModelScope.BindAccount(nextIdentity,"account-one")&&
        !ModelScope.BindAccount(nextIdentity,"account-two")&&ModelScope.Workspace(identity.SettingsRoot,identity)!=ModelScope.Workspace(identity.SettingsRoot,nextIdentity),
        "Desktop account guard persists across submodels, with separate workspaces");
      Assert(ModelScope.BindAccount(identity,"account-one","user-a","space-one")&&
        ModelScope.BindAccount(nextIdentity,"account-one","user-a","space-one")&&
        !ModelScope.BindAccount(nextIdentity,"account-one","user-b","space-one")&&
        !ModelScope.BindAccount(nextIdentity,"account-one","user-a","space-two")&&
        !ModelScope.BindAccount(nextIdentity,"account-one","user-a",null),
        "Desktop account guards pin available user and workspace IDs even if the email stays the same");
      r.thread.ephemeral=false;
      Assert(!CodexText.Isolated(r),"No submission to a persistent conversation");
      r.thread.ephemeral=true;r.isolatedDynamicTools=false;
      Assert(!CodexText.Isolated(r),"No submission if tool isolation was ignored");
      int calls=0;string sent=null;byte[] seen=null;
      client.TestCodex=(role,input,picture,token,progress)=>{
        calls++;sent=input;seen=picture;
        if(input.Contains("whsxhkzc"))return Task.FromResult("我还是喜欢看中超");
        if(role.Contains(CommandField.Planner))
          return Task.FromResult(input=="把「早上好」翻译成英语"?"Good morning.":"清风入梦，愿君安好。");
        return Task.FromResult("今天晚上一起吃饭吗\n今晚一起吃饭吗\n晚上一起吃饭吗\n今天晚上一起吃饭嘛");
      };
      var old=File.ReadAllText(ModelProfile.SettingsPath(folder));
      Click("ModelMenu");
      var providers=panel.Get<ComboBox>("Provider");
      providers.SelectedIndex=3;
      Assert(panel.Get<FrameworkElement>("ApiFields").Visibility==Visibility.Collapsed&&
        panel.Get<PasswordBox>("ApiKey").Password==""&&Box("ModelId").Text==CodexText.Model,
        "Codex selection never inherits an API key");
      Assert(panel.Get<CheckBox>("ModelContext").IsVisible&&panel.Get<CheckBox>("ModelWritingShot").IsVisible&&
        panel.Get<CheckBox>("ImeAuto").IsChecked!=true,"Desktop account uses the common privacy controls and requires typing opt-in");
      // First-use completion starts off. Simulate the user enabling both types of completion.
      panel.Get<CheckBox>("ImeAuto").IsChecked=true;
      panel.Get<CheckBox>("Automatic").IsChecked=true;
      panel.Get<CheckBox>("Remember").IsChecked=true;
      panel.Get<CheckBox>("ModelContext").IsChecked=true;
      Click("SaveModel");Click("ModelMenu");Snap("codex-settings");Click("SettingsBack");
      Assert(File.ReadAllText(ModelProfile.SettingsPath(folder))==old,"Codex preserves the previous encrypted settings");
      const string raw="jtwsyqcfm";
      CodexText.Installed=false;
      try{
        var offline=await panel.TestIme('q',raw);
        var skipped=await panel.TestIme('a',raw);
        Assert(offline.StartsWith("+\t")&&offline.Split('\t').Length>2&&skipped=="!\t"&&calls==0,
          "No Codex installed: keep local candidates, skip automatic requests");
      }finally{CodexText.Installed=true;}
      var quick=await panel.TestIme('q',raw);
      Assert(quick.StartsWith("*\t")&&calls==0,"Codex mode keeps instant results offline");
      var auto=await panel.TestIme('a',raw,before:"今天有空，",last:"试试",app:"dingtalk.exe");
      Assert(calls==1&&client.TestSearch==null&&seen==null&&sent.Contains(raw)&&sent.Contains("今天有空，")&&!sent.Contains("钉钉")&&
        !sent.Contains("dingtalk")&&!sent.Contains("历史选词")&&!sent.Contains("参考初稿")&&
        auto.Contains("今天晚上一起吃饭吗")&&auto.Split('\t').Length==9,"One Codex call supplies regular and extra slots");
      var more=await panel.TestIme('r',raw,"1",history:new[]{"只在本机出现的候选","今天晚上一起吃饭吗"});
      Assert(calls==2&&!sent.Contains("只在本机出现")&&!sent.Contains("今天晚上一起吃饭吗")&&sent.Contains("翻页")&&
        more.StartsWith("+\t"),"Paging does not upload earlier choices");
      await panel.TestIme('g',raw,before:"六点下班");
      Assert(calls==3&&sent.Contains("六点下班")&&seen==null,"Ctrl+G uses Codex text");
      foreach(char retired in "tT"){
        var blocked=await panel.TestIme(retired,"zsh","早上好","不能发送","不能发送");
        Assert(calls==3&&client.TestSearch==null&&blocked.StartsWith("!\t")&&blocked.Contains("AI 指令"),
          "Legacy "+retired+" is rejected without sending selected text or context");
      }
      var translation=await panel.TestWrite("把「早上好」翻译成英语");
      Assert(calls==4&&client.TestSearch?.Used==false&&sent=="把「早上好」翻译成英语"&&translation=="+\tGood morning.",
        "Translation remains available through an explicit AI instruction");
      var result=await panel.TestWrite("写一句问候");
      Assert(calls==5&&client.TestSearch?.Used==false&&sent=="写一句问候"&&result=="+\t清风入梦，愿君安好。","Codex writing receives just the bracketed instruction");
      var model=ModelProfile.Preset(4);
      var image=new byte[]{1,2,3};
      foreach(var mode in new[]{VisionMode.Cancel,VisionMode.ReaderOnly,VisionMode.Selected}){
        rejected=false;
        try{await client.VisionExpand(mode,model,image,raw,"",false,null,()=>mode!=VisionMode.Selected,CancellationToken.None);}
        catch(InvalidOperationException){rejected=true;}
        Assert(rejected&&calls==5,"No Codex upload for cancelled, stale or mismatched preview "+mode);
      }
      await client.VisionExpand(VisionMode.Selected,model,image,raw,"今晚",false,null,()=>true,CancellationToken.None);
      Assert(calls==6&&seen==image&&sent.Contains("今晚"),"Confirmed screenshot reaches Codex once");
      try{await client.Chat(model,"","",20,new CancellationToken(true));}catch(OperationCanceledException){}
      Assert(calls==6,"Cancelled input does not start another generation");
      string match=await panel.TestIme('g',"whsxhkzc",before:"英超比赛也好看，");
      Assert(match.Split('\t')[2]=="我还是喜欢看中超","An exact Codex reading can outrank a local grammar guess");
      var opt=panel.Get<CheckBox>("ModelWritingShot");
      void ToggleShot(bool active){
        opt.IsChecked=active;opt.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      }
      int written=0,captured=0;
      string rules=null;
      client.TestCodex=(role,input,picture,token,progress)=>{
        written++;rules=role;seen=picture;sent=input;return Task.FromResult("周五下午开会。");
      };
      var shot=WindowShot.ForTest("codex.exe",()=>true,()=>{captured++;return image;});
      Assert(WindowShot.BindWriting(0,"0","1")==null&&WindowShot.BindWriting(1,"0","bad")==null&&
        WindowShot.ForPanel(null,IntPtr.Zero)==null,"An image request requires a valid source and focus");
      ToggleShot(false);
      Assert(await panel.TestWrite("何时开会",shot)=="+\t周五下午开会。"&&captured==0&&written==1&&
        seen==null&&sent.Contains("何时开会")&&!rules.Contains(Writing.VisualInstruction),
        "Codex skips disabled capture and sends the text command once");
      ToggleShot(true);
      var visual=await panel.TestWrite("何时开会",shot);
      Assert(visual=="+\t周五下午开会。"&&rules.Contains(Writing.VisualInstruction)&&seen==image&&
        sent.Contains("Codex")&&sent.EndsWith("何时开会")&&captured==1&&written==2,
        "Command sends the app name, one image and the instruction together");
      var priorMock=client.TestCodex;
      try{
        byte[] sample=new byte[]{1,2,3};
        var independent=WindowShot.ForTest("chatgpt.exe",()=>true,()=>sample);
        client.TestCodex=(role,input,picture,ct,progress)=>{
          Assert(client.TestSearch!=null&&role.Contains(Writing.QuestionInstruction)&&role.Contains(Writing.VisualInstruction)&&
            !role.Contains("项目分析助手")&&picture==sample&&input.EndsWith("今天天气怎么样"),"Unpunctuated question with screenshot goes to direct Q&A");
          return Task.FromResult("今天天气怎么样？");
        };
        Assert((await panel.TestWrite("今天天气怎么样",independent)).StartsWith("!\t模型只复述"),
          "A punctuation-only echo cannot become a preview");
        client.TestCodex=(role,input,picture,ct,progress)=>Task.FromResult(role.Contains(Writing.QuestionInstruction)?"60":"?");
        Assert(await panel.TestWrite("一小时是多少分钟")=="+\t60","Ordinary question receives an answer, not a chat draft");
      }finally{client.TestCodex=priorMock;}
      bool stillHere=true;
      var bound=WindowShot.ForTest("codex.exe",()=>stillHere,()=>{captured++;return image;});
      await panel.TestWrite("核对图中内容",bound);
      stillHere=false;
      Assert(client.TestSendGuard!=null&&client.TestSendGuard()&&seen==image&&captured==2,
        "A verified frame stays valid after a switch without capturing the new foreground");
      ToggleShot(false);
      Assert(!client.TestSendGuard(),"Revoking screenshots still invalidates the frozen frame");
      ToggleShot(true);
      await panel.TestWrite("只要文字");
      Assert(sent=="只要文字"&&rules.Contains(CommandField.Planner)&&seen==null&&written==4&&captured==2,
        "A text-only override removes the image");
      var blank=WindowShot.ForTest("code.exe",()=>true,()=>null);
      Assert(await panel.TestWrite("何时开会",blank)=="+\t周五下午开会。"&&written==5&&
        seen==null&&sent.Contains("何时开会")&&!rules.Contains(Writing.VisualInstruction),
        "Codex keeps the command without claiming a blank frame was provided");
      bool focused=true;
      var stale=WindowShot.ForTest("code.exe",()=>focused,()=>{focused=false;return image;});
      Assert((await panel.TestWrite("读图",stale)).StartsWith("!")&&written==5,"Focus loss during capture blocks generation");
      ToggleShot(false);
      await CheckDraftCompletion(client,ToggleShot);
      await CheckFieldHints();
      await CheckCommandFields(client,ToggleShot);
      await CheckTerminalCommands(client,ToggleShot);
      await CheckCocosConsole(client,ToggleShot);
      await CheckRecentPages(client);
      await CheckOwnerMemory(client,ToggleShot);
      await CheckReopen(client);
      await CheckDiscussion(client);
      await CheckChatRecovery(client);
      await CheckDiscussionReuse(client);
      await CheckPanelEffort(client);
      await CheckPanelPictures(client);
      await CheckTerminalContext(client);
      await CheckLongText(client);
      await CheckCombined(client);
      await CheckRefill(client);
      await CheckNavigationRecovery(client,ToggleShot);
      CheckResearchDocument();
      CheckStitchDocument();
      CheckPageCandidates();
      await CheckResearchPage(client);
      await CheckChoices(client);
      await CheckTasks(client);
      await CheckWorkingPanel();
      await CheckHubChat();
      await CheckWorkingMemory(client);
      await CheckTopics(client,ToggleShot);
      await CheckCommandProjects(client);
      await CheckContacts(client,ToggleShot);
      await CheckDialogue(client);
      await CheckProjects(client);
      const string firstLine="今天晚上一起吃饭吗";
      const string finalText=firstLine+"\n今天晚上一起吃面吗\n晚饭要不要一起吃\n今天晚上一起吃点什么";
      var delay=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      client.TestCodex=(role,input,picture,token,progress)=>{
        progress?.Invoke("不匹配\n");
        progress?.Invoke(firstLine+"\n");
        progress?.Invoke(firstLine+"\n晚上要一起吃饭吗\n");
        return delay.Task;
      };
      var firstPage=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      int updates=0;
      var finalPage=panel.TestIme('g',raw,progress:value=>{updates++;firstPage.TrySetResult(value);});
      await WaitFor(()=>firstPage.Task.IsCompleted||finalPage.IsCompleted);
      Assert(!finalPage.IsCompleted&&firstPage.Task.IsCompleted&&firstPage.Task.Result.Split('\t')[2]==firstLine,
        "Selected model result is available while inference is pending");
      delay.SetResult(finalText);
      var finished=await finalPage;
      Assert(updates==1&&finished.Split('\t').Length==9&&finished.Split('\t')[2]==firstLine,
        "Exactly one usable interim page followed by a complete seven-slot page");
      delay=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      Box("Keys").Text=raw;
      await WaitFor(()=>panel.Get<TextBlock>("ModelTip").Text.Contains("首条已到"));
      Assert(!delay.Task.IsCompleted&&List.Items.Cast<Candidate>().Any(c=>c.Text==firstLine),
        "Desktop panel displays a selectable candidate before the final batch");
      Box("Keys").Text="nh";
      delay.SetResult(finalText);
      await WaitFor(()=>List.Items.Count>0&&((Candidate)List.Items[0]).Text=="你好");
      Assert(!List.Items.Cast<Candidate>().Any(c=>c.Text==firstLine),"Changed input discards the pending desktop result");
      Click("Clear");
      Click("ModelMenu");providers.SelectedIndex=0;
      Assert(panel.Get<PasswordBox>("ApiKey").Password==ModelProfile.Load(folder).Secret,"Restore original API profile after Codex");
      Click("SaveModel");client.TestCodex=null;
    }
  }
}
#endif
