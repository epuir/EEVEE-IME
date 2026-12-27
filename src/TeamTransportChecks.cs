#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    // Use only in-memory protocol messages, never a signed-in account.
    static async Task CheckTeamTransport(){
      int renewed=0;
      var progress=new List<int>();
      var meter=new CodexText.TeamMeter(progress.Add,()=>renewed++);
      var answer=new CodexText.Answer("team",meter:meter);
      answer.Bind("a");
      void Observe(string method,string item,string delta=null,string type=null,string thread="team",string turn="a"){
        answer.Observe(new CodexText.Frame{method=method,@params=new CodexText.Notice{
          threadId=thread,turnId=turn,itemId=item,delta=delta,
          item=type==null?null:new CodexText.Data{id=item,type=type,phase="final_answer"}}});
      }
      Observe("item/started","r",type:"reasoning",thread:"other");
      Observe("item/completed","r",type:"reasoning",turn:"old");
      Observe("item/started","",type:"reasoning");
      Assert(renewed==0,"Terminal: require a live thread, turn and reasoning item id");
      Observe("item/started","r",type:"reasoning");
      Observe("item/started","r",type:"reasoning");
      Observe("item/reasoning/summaryTextDelta","r","思考");
      Observe("item/completed","r",type:"reasoning");
      Observe("item/reasoning/textDelta","r","迟到");
      Observe("item/completed","r",type:"reasoning");
      Observe("item/started","r",type:"reasoning");
      Assert(renewed==3&&progress.Count==0,"Terminal: renew on reasoning progress, never on replay or late deltas");
      for(int i=0;i<41;i++){
        Observe("item/started","silent"+i,type:"reasoning");
        Observe("item/completed","silent"+i,type:"reasoning");
      }
      Assert(renewed==85&&progress.Count==0,"Terminal: reasoning-only boundaries renew the timer without exposing private content");
      renewed=0;
      Observe("item/started","f",type:"agentMessage");
      const string deltaMethod="item/agentMessage/delta";
      Observe(deltaMethod,"f","过期",thread:"other");
      Observe(deltaMethod,"f","过期",turn:"old");
      Observe(deltaMethod,"other","无关");
      Observe(deltaMethod,"f","");
      Observe("thread/status/changed","f","在线");
      Assert(renewed==0&&progress.Count==0,"Team: stale frames and status notifications cannot renew");
      Observe(deltaMethod,"f","abcd");
      Observe(deltaMethod,"f","xyz");
      Observe("item/completed","f",type:"agentMessage");
      Observe(deltaMethod,"f","迟到");
      Assert(renewed==2&&progress.First()==4,"Team: every live delta renews even when the display is throttled");

      var json=new JavaScriptSerializer();
      var body="Write-Output '"+new string('x',42000)+"'";
      foreach(string mode in new[]{"ok","cut","empty","cancel","revoke","idle","cap","private","partial","missingFinish"})
      using(var worker=new CodexText())
      using(var cancel=new CancellationTokenSource()){
        progress.Clear();
        bool allowed=true;
        int interrupted=0,released=0;
        bool idle=mode=="idle"||mode=="private"||mode=="partial";
        bool cap=mode=="cap"||mode=="missingFinish";
        if(idle)worker.TestTeamIdleMs=150;
        if(cap)worker.TestTeamCapMs=150;
        worker.TestTransport=(message,emit)=>{
          var rpc=json.Deserialize<Dictionary<string,object>>(message);
          string method=(string)rpc["method"];
          if(method=="initialized")return;
          var id=rpc["id"];
          void Reply(object result)=>emit(json.Serialize(new{id,result}));
          void Send(string name,object args)=>emit(json.Serialize(new{method=name,@params=args}));
          const string threadId="team",turnId="test";
          switch(method){
            case "initialize":Reply(new{});return;
            case "account/read":Reply(new{account=new{type="chatgpt"}});return;
            case "thread/start":
              Reply(new{thread=new{id=threadId,ephemeral=true},model=CodexText.Model,
                modelProvider="openai",isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});
              return;
            case "turn/interrupt":interrupted++;Reply(new{});return;
            case "thread/unsubscribe":released++;Reply(new{});return;
            case "turn/start":break;
            default:throw new Exception("Unexpected team test RPC "+method);
          }
          Reply(new{turn=new{id=turnId}});
          if(mode=="idle"||mode=="cap")return;
          if(mode=="private"||mode=="partial"){
            Send("item/started",new{threadId,turnId,item=new{id="r",type="reasoning"}});
            Send("item/reasoning/textDelta",new{threadId,turnId,itemId="r",delta="私密"});
            Send("item/started",new{threadId,turnId,item=new{id="c",type="agentMessage",phase="commentary"}});
            Send(deltaMethod,new{threadId,turnId,itemId="c",delta="旁白"});
            if(mode=="private")return;
          }
          Send("item/started",new{threadId,turnId,item=new{id="f",type="agentMessage",phase="final_answer"}});
          Send(deltaMethod,new{threadId,turnId,itemId="f",delta=body.Substring(0,9000)});
          if(mode=="cancel"||mode=="partial")return;
          Send(deltaMethod,new{threadId,turnId,itemId="f",delta=body.Substring(9000)});
          Send("item/completed",new{threadId,turnId,item=new{id="f",type="agentMessage",phase="final_answer",text=mode=="empty"?"  ":body}});
          if(mode=="missingFinish")return;
          Send("turn/completed",new{threadId,turn=new{id=turnId,status="completed",finish_reason=mode=="cut"?"length":null}});
        };
        void Report(int size){
          progress.Add(size);
          if(mode=="cancel")cancel.Cancel();
          if(mode=="revoke")allowed=false;
        }
        string result=null,error=null;
        try{
          result=await worker.Generate("模块","模拟指令",null,cancel.Token,canSend:()=>allowed,teamProgress:Report);
        }catch(OperationCanceledException)when(cancel.IsCancellationRequested){error="cancel";}
         catch(InvalidOperationException e){
          error=e.Message;
          Assert(CodexText.GenerationTimedOut(e)==(idle||cap),"Terminal: distinguish idle/cap and non-timeout failures for "+mode);
          string expectedPartial=mode=="partial"?body.Substring(0,9000):mode=="missingFinish"||mode=="cut"?body:null;
          Assert(CodexText.Unfinished(e)==expectedPartial&&!error.Contains("私密")&&!error.Contains("旁白")&&!error.Contains("Write-Output"),
            "Terminal: preserve only the exact final prefix outside diagnostics for "+mode);
          Assert((CodexText.TeamOutputError(e)!=null)==(mode=="cut"||mode=="empty"),
            "Team: only invalid outputs are retryable for "+mode);
        }
        if(mode=="ok")Assert(result==body&&progress.First()==9000&&progress.Last()==body.Length,
          "Team: large final output intact, progress reports only lengths including completion");
        else{
          string expected=mode=="cut"?"截断":mode=="empty"?"未返回正文":mode=="revoke"?CodexText.Changed:mode=="cancel"?"cancel":idle?"120 秒":"30 分钟";
          Assert(result==null&&error!=null&&error.Contains(expected),"Team: no partial output after "+mode);
        }
        Assert(released==1&&interrupted==(idle||cap||mode=="cancel"?1:0),
          "Team: clean up only the affected turn on "+mode);
      }
    }
  }
}
#endif
