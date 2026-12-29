#if CHECK
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTaskBriefGeneration(){
      var json=new JavaScriptSerializer();
      var sample=json.Serialize(new{Goal="修复商店入口",Progress="配表已改，尚未验收",Risks="目标版本未定",Next="核对跳转",
        People=new[]{new{Name="夏林",Note="评论者"},new{Name="夏林",Note="重复"},new{Name="未记载的人",Note="不应入选"}}});
      const string body="商店入口问题。夏林评论称配表已改。";
      var images=Enumerable.Range(1,TaskMaterial.MaxPictures).Select(i=>SnapshotTestJpeg((byte)(i*25))).ToArray();
      Assert(TaskBrief.Parse("{}",body,1)==null&&TaskBrief.Parse("unstructured",body,0)==null&&
        TaskBrief.Parse("~~~json\n"+sample+"\n~~~",body,1)?.People.Single().Name=="夏林",
        "Brief generation: reject invalid summaries, deduplicate and require names in the saved text");
      var writer=ModelProfile.Preset(ModelProfile.CodexId);
      using(var book=new TaskBook(Path.Combine(folder,"brief-generation"),writer))
      using(var client=new ModelService(new SimulatedAPI()))
      using(var worker=new CodexText()){
        client.TestCodex=(rules,input,preview,ct,lines)=>worker.Generate(rules,input,preview,ct,lines,
          canSend:client.TestSendGuard,longCommand:true,reasoningLevel:2,pictures:client.TestPictures);
        var p=book.CreateProject("活动");
        book.CreateProjectTask(p,"跳转");
        var t=book.Snapshot().Items.Single().Id;
        book.BindTaskWebsite(p,t,"第一份","https://example.test/review");
        var m=book.Snapshot().Items.Single().Materials.Single().Id;
        book.BindTaskWebsite(p,t,"另外一份","https://example.test/other");
        string other=book.Snapshot().Items.Single().Materials.Single(r=>r.Id!=m).Id;
        Assert(book.SaveTaskSnapshot(p,t,other,"UNRELATED-CONTENT")&&book.SaveTaskSnapshot(p,t,m,body,images),
          "Brief generation: independent saved pages and eight reviewed images");
        long Time()=>book.Snapshot().Items.Single().Materials.Single(r=>r.Id==m).Captured;
        int turns=0;
        bool clean=true;
        string answer=sample;
        worker.TestTransport=(wire,notify)=>{
          var row=json.Deserialize<Dictionary<string,object>>(wire);
          string method=(string)row["method"];
          if(method=="initialized")return;
          object id=row["id"];
          void Reply(object result)=>notify(json.Serialize(new{id,result}));
          clean&=!wire.Contains("example.test")&&!wire.Contains("UNRELATED-CONTENT");
          switch(method){
            case "initialize":Reply(new{});break;
            case "account/read":Reply(new{account=new{type="chatgpt"}});break;
            case "thread/start":
              var options=(Dictionary<string,object>)row["params"];
              clean&=(bool)options["ephemeral"]&&(bool)options["isolatedDynamicTools"]&&((ArrayList)options["dynamicTools"]).Count==0;
              Reply(new{thread=new{id="brief",ephemeral=true},model=CodexText.Model,modelProvider="openai",
                isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
            case "turn/start":
              turns++;
              var input=(ArrayList)((Dictionary<string,object>)row["params"])["input"];
              var text=(string)((Dictionary<string,object>)input[0])["text"];
              clean&=text.Contains(body)&&input.Count==1+(turns==1?images.Length:0);
              for(int i=1;i<input.Count;i++)
                clean&=(string)((Dictionary<string,object>)input[i])["url"]=="data:image/jpeg;base64,"+Convert.ToBase64String(images[i-1]);
              Reply(new{turn=new{id="turn"}});
              notify(json.Serialize(new{method="item/completed",@params=new{threadId="brief",turnId="turn",
                item=new{type="agentMessage",phase="final_answer",text=answer}}}));
              notify(json.Serialize(new{method="turn/completed",@params=new{threadId="brief",turn=new{id="turn",status="completed"}}}));
              break;
            case "turn/interrupt":Reply(new{});break;
            case "thread/unsubscribe":Reply(new{status="unsubscribed"});break;
            default:throw new Exception("Unexpected method");
          }
        };
        Task<TaskBrief> Run(bool once)=>TaskBrief.Generate(book,p,t,m,Time(),once,client,writer,book.ModelEpoch,CancellationToken.None);
        async Task<bool> Blocked(){
          try{await Run(false);return false;}catch(TaskBrief.Failure){return true;}
        }
        Assert(await Blocked()&&turns==0,"Brief generation: no automatic request before consent");
        var first=await Run(true);
        Assert(clean&&turns==1&&first.ImageCount==images.Length&&first.People.Single().Name=="夏林"&&
          !book.BriefAllowed(p,t)&&!book.AutoReadAllowed(p,t)&&book.ReadBrief(p,t,m,Time()).Created==first.Created,
          "Brief generation: isolated one-time request sends only reviewed page and its images in order");
        Assert(book.SetBriefAllowed(p,t,true)&&book.SaveTaskSnapshot(p,t,m,body)&&book.ReadBrief(p,t,m,Time())==null,
          "Brief generation: refresh drops outdated result");
        book.SetCodexSelected(false);
        Assert(await Blocked()&&turns==1&&book.BriefAllowed(p,t),"Brief generation: another provider suspends automatic requests without revoking consent");
        book.SetModel(writer);
        var second=await Run(false);
        Assert(clean&&turns==2&&second.ImageCount==0,"Brief generation: remembered consent and text-only next capture");
        answer="{}";
        Assert(await Blocked()&&turns==3&&book.ReadBrief(p,t,m,Time()).Created==second.Created&&
          book.SetBriefAllowed(p,t,false)&&await Blocked()&&turns==3,
          "Brief generation: bad retry preserves result, disabling prevents future turns");
      }
    }
  }
}
#endif
