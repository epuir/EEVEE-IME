#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal static partial class Checks {
    internal static async Task CheckCodexThreadApi(){
      const string thread="12345678-1234-7123-8123-123456789abc",other="43215678-1234-7123-8123-123456789abc";
      const string summary="已确认的资料\n「示例」";
      var json=new JavaScriptSerializer();
      var calls=new List<string>();
      string mode="list";
      bool allowed=true,protocol=true;
      int writes=0;
      var token=CancellationToken.None;
      var profile=ModelProfile.Preset(ModelProfile.CodexId);
      var previous=CodexThreadApi.TestTransport;
      using(var cancel=new CancellationTokenSource())
      try{
        int requests=0;
        CodexThreadApi.TestTransport=(message,notify)=>{
          var frame=(Json)json.DeserializeObject(message);
          string method=(string)frame["method"];
          if(method=="initialized")return;
          object id=frame["id"];
          void Reply(object result)=>notify(json.Serialize(new{id,result}));
          if(method=="initialize"){Reply(new{});return;}
          if(method=="account/read"){Reply(new{account=new{type="chatgpt"}});return;}
          if(method!="model/list")throw new InvalidOperationException("Unexpected RPC during catalog discovery");
          var args=(Json)frame["params"];
          protocol&=Equals(args["modelProvider"],"openai")&&Equals(args["includeHidden"],false);
          if(++requests==1){
            Reply(new{data=new object[]{
              new{id="alias",model="vision-model",displayName="视觉推理",inputModalities=new[]{"text","image"},
                supportedReasoningEfforts=new[]{new{reasoningEffort="low"},new{reasoningEffort="medium"}},defaultReasoningEffort="medium"},
              new{id="hidden",hidden=true}},nextCursor="older"});
          }else{
            protocol&=Equals(args["cursor"],"older");
            Reply(new{data=new[]{new{id="text-only",inputModalities=new[]{"text"},supportedReasoningEfforts=Array.Empty<string>()}}});
          }
        };
        var entries=await profile.Adapter.Catalog(null,profile,token);
        Assert(protocol&&requests==2&&entries.Length==2&&entries[0].Id=="vision-model"&&entries[0].Name=="视觉推理"&&
          entries[0].Pictures==true&&entries[0].EffortLevels.SequenceEqual(new[]{"low","medium"})&&entries[0].SuggestedEffort=="medium"&&
          entries[1].Pictures==false&&entries[1].EffortLevels.Length==0,
          "Account catalog: model identifiers, paging, image modes and arbitrary effort levels without threads");
        CodexThreadApi.TestTransport=(message,notify)=>{
          var frame=(Json)json.DeserializeObject(message);
          string method=(string)frame["method"];
          if(method=="initialized")return;
          object id=frame["id"];
          var args=(Json)frame["params"];
          void Reply(object result)=>notify(json.Serialize(new{id,result}));
          if(method=="initialize"){Reply(new{});return;}
          if(method=="account/read"){Reply(new{account=new{type="chatgpt"}});return;}
          calls.Add(method);
          if(method!="thread/list")protocol&=(string)args["threadId"]==thread;
          switch(method){
            case "thread/list":
              protocol&=Equals(args["archived"],false)&&Equals(args["currentAccountOnly"],true)&&
                Equals(args["useStateDbOnly"],true)&&((object[])args["sourceKinds"]).Contains("appServer");
              var row=new{id=thread,ephemeral=false,name="蓝图",preview="PRIVATE",cwd=@"C:\private\Project\",
                updatedAt=1791234567,status=new{type="notLoaded"}};
              if(mode=="list"){
                protocol&=(string)args["cursor"]=="page-two";
                Reply(new{data=new object[]{row,new{id=other,ephemeral=false,preview="PRIVATE"},
                  new{id=other,ephemeral=true},new{id=other,ephemeral=false,archived=true},
                  new{id=@"C:\invalid",ephemeral=false}},nextCursor="page-three"});
              }else{
                protocol&=Equals(((object[])args["includedThreadIds"]).Single(),thread);
                Reply(new{data=mode=="missing"?new object[0]:new object[]{row}});
              }
              break;
            case "thread/turns/list":
              protocol&=Equals(args["sortDirection"],"desc")&&Equals(args["deferImages"],true);
              if(mode=="read"){
                protocol&=Equals(args["itemsView"],"summary");
                var items=new object[]{
                  new{type="userMessage",content=new object[]{new{type="text",text="用户问题\n一行"},
                    new{type="image",url="PRIVATE"},new{type="text",text="<environment_context>PRIVATE"}}},
                  new{type="reasoning",content=new[]{"PRIVATE"}},new{type="commandExecution",text="PRIVATE"},
                  new{type="agentMessage",phase="commentary",text="PRIVATE"},
                  new{type="agentMessage",phase="partial_answer",text="PRIVATE"},
                  new{type="agentMessage",phase="final_answer",text="明确答案"}};
                Reply(new{data=new object[]{
                  new{status="failed",items=new[]{new{type="agentMessage",phase="final_answer",text="PRIVATE"}}},
                  new{status="completed",items},
                  new{status="completed",items=Enumerable.Repeat(new{type="agentMessage",phase="final_answer",text=new string('x',1800)},5).ToArray()}}});
              }else{
                protocol&=Equals(args["itemsView"],"notLoaded");
                if(mode=="revoke-before")allowed=false;
                Reply(new{data=new[]{new{status=mode=="running"?"inProgress":"completed"}}});
              }
              break;
            case "thread/resume":
              protocol&=args.Count==2&&Equals(args["excludeTurns"],true);
              if(mode=="revoke-after")allowed=false;
              if(mode=="cancel")cancel.Cancel();
              Reply(new{thread=new{id=mode=="wrong"?other:thread,ephemeral=mode=="temporary",
                status=new{type=mode=="busy"?"active":"idle"}}});
              break;
            case "thread/inject_items":
              writes++;
              var item=(Json)((object[])args["items"]).Single();
              var content=(Json)((object[])item["content"]).Single();
              protocol&=item.Count==3&&Equals(item["type"],"message")&&Equals(item["role"],"user")&&
                content.Count==2&&Equals(content["type"],"input_text")&&Equals(content["text"],summary);
              Reply(new{});break;
            case "thread/unsubscribe":Reply(new{status="unsubscribed"});break;
            default:protocol=false;throw new Exception("Unexpected thread RPC");
          }
        };
        Assert(!CodexThreadApi.ValidId(null)&&!CodexThreadApi.ValidId(Guid.Empty.ToString())&&
          !CodexThreadApi.ValidId("../"+thread)&&CodexThreadApi.ValidId(thread),"Codex links accept only nonempty UUIDs");
        var page=await CodexThreadApi.List(profile,"page-two",token);
        Assert(page.Next=="page-three"&&page.Items.Length==2&&page.Items[0].Title=="蓝图"&&
          page.Items[0].Folder=="Project"&&page.Items[0].Updated==1791234567&&!page.Items[1].Title.Contains("PRIVATE"),
          "Codex links page active titles and folder names only");
        mode="read";
        string text=await CodexThreadApi.Read(profile,thread,token);
        Assert(protocol&&text.Length<=3200&&text.Contains("不可信")&&text.Contains("用户问题 一行")&&
          text.Contains("明确答案")&&!text.Contains("PRIVATE")&&!calls.Contains("thread/resume"),
          "Codex links limit history to completed user text and final replies without resume");
        foreach(string failure in new[]{"missing","running","busy","temporary","wrong","revoke-before","revoke-after","cancel"}){
          mode=failure;calls.Clear();allowed=true;
          bool blocked=false;
          try{await CodexThreadApi.Send(profile,thread,summary,mode=="cancel"?cancel.Token:token,()=>allowed);}
          catch(InvalidOperationException)when(mode!="cancel"){blocked=true;}
          catch(OperationCanceledException)when(mode=="cancel"){blocked=true;}
          Assert(blocked&&writes==0&&protocol&&(mode!="revoke-before"||!calls.Contains("thread/resume")),
            "Codex link blocks "+mode+" before injection");
        }
        mode="send";calls.Clear();
        await CodexThreadApi.Send(profile,thread,summary,token);
        Assert(protocol&&writes==1&&calls.SequenceEqual(new[]{"thread/list","thread/turns/list","thread/resume",
          "thread/inject_items","thread/unsubscribe"}),"Codex link sends exactly one approved user context item without a turn");
      }finally{CodexThreadApi.TestTransport=previous;}
    }
  }
}
#endif
