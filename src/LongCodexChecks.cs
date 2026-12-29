#if CHECK
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    // All turns are simulated. Nothing here starts Codex, opens a document
    // on disk, sends user data or consumes account quota.
    static void CheckLongCodex(){
      const string mark="\n[[EEVEE_CONTINUE]]",first="第一段最后的完整句子。";
      var json=new JavaScriptSerializer();
      var streams=new List<string>();
      var selected=ModelProfile.Preset(4);selected.Model="test-dynamic";selected.EffortLevels=new[]{"light","high"};
      using(var worker=new CodexText(selected)){
        string scenario="",docSample="文档首段示例";
        string command="Write-Output '"+new string('x',31985)+"'";
        int turn=0,threads=0,released=0,documentReceipts=0;
        bool isolated=true,allowed=true,docsVisible=false,docReturned=false;
        worker.TestTransport=(message,emit)=>{
          var rpc=json.Deserialize<Dictionary<string,object>>(message);
          if(!rpc.ContainsKey("id")&&(string)rpc["method"]=="initialized")return;
          object id=rpc["id"];
          if(rpc.ContainsKey("result")){docReturned=message.Contains(docSample);if(docReturned)documentReceipts++;return;}
          string method=(string)rpc["method"];
          Action<object> reply=result=>emit(json.Serialize(new{id,result}));
          string threadId="chat"+threads;
          switch(method){
            case "initialize":case "turn/interrupt":reply(new{});return;
            case "account/read":reply(new{account=new{type="chatgpt"}});return;
            case "thread/start":
              turn=0;threads++;isolated&=message.Contains(selected.Model);
              docsVisible=message.Contains("eevee_read_text")&&message.Contains("eevee_search_text");
              reply(new{thread=new{id="chat"+threads,ephemeral=true},model=selected.Model,
                modelProvider="openai",isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});
              return;
            case "thread/unsubscribe":released++;reply(new{});return;
            case "turn/start":break;
            default:throw new Exception("Unexpected test method "+method);
          }
          var args=(Dictionary<string,object>)rpc["params"];
          isolated&=(string)args["threadId"]==threadId&&Equals(args["effort"],"light");
          string turnId="a"+(++turn);
          if(turn>1)isolated&=!message.Contains("模拟原始问题")&&!message.Contains("base64,");
          reply(new{turn=new{id=turnId}});
          Action<string,object> send=(kind,p)=>emit(json.Serialize(new{method=kind,@params=p}));
          if(scenario=="documents"||scenario=="resumeDocuments")
            emit(json.Serialize(new{id="tool",method="item/tool/call",@params=new{threadId,turnId,callId="read"+turn,
              tool="eevee_read_text",arguments=new{document=1,offset=0}}}));
          if(turn>1)send("item/completed",new{threadId,turnId="a1",item=new{type="agentMessage",phase="final_answer",text="过期消息"}});
          send("item/started",new{threadId,turnId,item=new{type="agentMessage",id="c",phase="commentary"}});
          send("item/agentMessage/delta",new{threadId,turnId,itemId="c",delta="过程"});
          send("item/started",new{threadId,turnId,item=new{type="agentMessage",id="f",phase="final_answer"}});
          send("item/agentMessage/delta",new{threadId,turnId,itemId="c",delta="其他消息"});
          string answer=first;
          if(scenario=="resumeDocuments"&&turn==1)answer+=mark;
          if(scenario=="append")answer=turn==1?first+mark:first+"接第二段。";
          if(scenario=="length")answer=turn==1?"中途断":"开的文本";
          if(scenario=="bounded")answer="段落"+turn+mark;
          if(scenario=="broken")answer=turn==1?first+mark:"";
          if(scenario=="regular"||scenario=="revoke")answer+=mark;
          if(scenario=="choices")answer="[[EEVEE_CHOICES]]\n选项";
          if(scenario=="plain")answer=new string('a',9800)+" length";
          if(scenario.StartsWith("command",StringComparison.Ordinal))
            answer=scenario=="commandComplete"?command:"Write-Output 'valid prefix'";
          send("item/agentMessage/delta",new{threadId,turnId,itemId="f",delta=answer.Split('[')[0]+(answer.Contains("[")?"[":"")});
          if(answer.Contains("["))send("item/agentMessage/delta",new{threadId,turnId,itemId="f",delta=answer.Substring(answer.IndexOf('[')+1)});
          if(scenario=="length"&&turn==1)
            send("turn/completed",new{threadId,turn=new{id=turnId,status="incomplete",incomplete_details=new{reason="max_output_tokens"}}});
          else{
            send("item/completed",new{threadId,turnId,item=new{type="agentMessage",phase="final_answer",id="f",text=answer,
              finish_reason=scenario=="commandItemCut"?"length":null}});
            send("turn/completed",new{threadId,turn=new{id=turnId,status="completed",
              stopReason=scenario=="commandTurnCut"?"max_tokens":null}});
            if(scenario=="commandRevoke")allowed=false;
          }
        };
        Func<string,string> run=name=>{
          scenario=name;streams.Clear();
          var docs=name=="documents"||name=="resumeDocuments"?new LongText(docSample+new string('文',16000)):null;
          Action<string> preview=s=>{streams.Add(s);if(name=="revoke")allowed=false;};
          return worker.Generate("模拟聊天","模拟原始问题",new byte[]{1},CancellationToken.None,
            canSend:()=>allowed,documents:docs,streamText:name=="regular"?null:preview).GetAwaiter().GetResult();
        };
        Assert(run("append")==first+"接第二段。"&&turn==2&&threads==1&&released==1&&isolated&&
          streams.Count>=2&&streams.All(s=>s.StartsWith(first,StringComparison.Ordinal)&&!s.Contains("[")&&!s.Contains("过程")&&!s.Contains("其他消息")),
          "Chat continuations share only the current private thread, suppress protocol fragments and remove overlap");
        Assert(run("length")=="中途断开的文本"&&turn==2,"Structured output-token cutoff resumes mid-line");
        Assert(run("bounded").Contains("已保留")&&turn==4&&threads==released,"Chat continuation budget preserves the partial answer");
        Assert(run("broken").StartsWith(first)&&turn==2&&threads==released,"Failed continuation preserves completed parts");
        Assert(run("choices").StartsWith("[[EEVEE_CHOICES]]")&&streams.Count==0,"Structured UI protocol stays out of streamed chat");
        Assert(run("regular")==first+mark&&turn==1&&streams.Count==0,"Ordinary requests do not trigger chat continuation");
        Assert(run("documents")==first&&docsVisible&&docReturned&&streams.All(s=>!s.Contains(docSample)),"Read-only document tools stay on the private transport");
        documentReceipts=0;
        string blocked=run("resumeDocuments");
        Assert(documentReceipts==1&&blocked.StartsWith(first)&&blocked.Contains("已保留")&&turn==2,
          "A continuation cannot reopen documents, the first answer remains available");
        Assert(run("plain").Length>9800&&turn==1&&!docsVisible&&isolated&&streams.Last().Length>9800,
          "Long final answer streams without candidate limits or prior tools, plain text cannot trigger continuation");
        string Command(string name,bool extended=true){
          scenario=name;streams.Clear();
          return worker.Generate("模拟单行命令","模拟原始问题",null,CancellationToken.None,
            onLines:streams.Add,canSend:()=>allowed,longCommand:extended).GetAwaiter().GetResult();
        }
        foreach(var name in new[]{"commandItemCut","commandTurnCut"}){
          bool refused=false;
          try{Command(name);}catch(InvalidOperationException e){refused=e.Message.Contains("截断");}
          Assert(refused&&turn==1&&streams.Count==0&&threads==released,
            "Truncation on either item or completed turn cannot publish a valid-looking partial command");
        }
        bool shortCut=false;
        try{Command("commandItemCut",false);}catch(InvalidOperationException e){shortCut=e.Message.Contains("截断");}
        Assert(shortCut&&streams.Count==0,"An ordinary command also rejects explicit output truncation");
        Assert(Command("commandComplete")==command&&command.Length==32000&&turn==1&&streams.Count==0,
          "A complete 32000-unit command stays intact and waits for turn completion");
        bool revoked=false;
        try{Command("commandRevoke");}catch(InvalidOperationException e){revoked=e.Message==CodexText.Changed;}
        Assert(revoked&&threads==released,"Extended command checks permission again after the long wait");
        allowed=true;
        bool changed=false;
        try{run("revoke");}catch(InvalidOperationException e){changed=e.Message==CodexText.Changed;}
        Assert(changed&&turn==1&&threads==released,"Revoked chat permission prevents another turn");
      }
    }
  }
}
#endif
