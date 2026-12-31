#if CHECK
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static byte[] SnapshotTestJpeg(byte value){
      var pixels=Enumerable.Range(0,80*50).SelectMany(i=>new byte[]{value,(byte)(i%220),138,255}).ToArray();
      return AttachedPicture.FromBitmap(BitmapSource.Create(80,50,96,96,PixelFormats.Bgr32,null,pixels,80*4)).Jpeg;
    }

    static async Task CheckTaskImageCommands(ModelService client){
      const string app="code.exe",address="https://office.example.test/items/view?id=331";
      var original=panel.taskBook;
      var previous=client.TestCodex;
      var pic1=SnapshotTestJpeg(17);
      var pic2=SnapshotTestJpeg(182);
      using(var book=new TaskBook(Path.Combine(folder,"task-image-commands"),null)){
        try{
          panel.taskBook=book;
          var a=book.CreateProject("演示项目甲");
          var b=book.CreateProject("演示项目乙");
          book.CreateProjectTask(a,"任务预览");
          string task=book.Snapshot().Items.Single().Id;
          book.SetCommandProject(task,b,true);
          book.BindTaskWebsite(a,task,"界面问题",address);
          book.BindTaskWebsite(b,task,"第二项目",address);
          var sites=book.Snapshot().Items.Single().Materials;
          var first=sites.Single(m=>m.ProjectId==a).Id;
          var second=sites.Single(m=>m.ProjectId==b).Id;
          Assert(book.SaveTaskSnapshot(a,task,first,"说明文字",new[]{pic1,pic2})&&
            book.SaveTaskSnapshot(b,task,second,"",new[]{pic1})&&book.Enable(true)&&book.OpenProjectTask(a,task),
            "Page images: independent text+image and image-only snapshots");
          var hint=book.PinnedMaterials(app);
          var agent=new ProjectContext.Agent(new[]{hint},null);
          ProjectContext.Agent.Output Request(ProjectContext.Agent target,int number,string key="w1")=>
            target.Call("read_task_image",new Dictionary<string,object>{{"page",key},{"index",number}},CancellationToken.None);
          Assert(!Request(agent,1).Ok,"Page images: no implicit picture access before listing the selected project");
          var catalog=Invoke(agent,"project_sources");
          var text=Invoke(agent,"read_task_page","page","w1");
          Assert(catalog.Contains("\"pictures\":2")&&!catalog.Contains("base64")&&!catalog.Contains("office.example")&&
            !text.Contains("base64")&&text.Contains("说明文字")&&book.TypingHint(app,"")?.Files==null,
            "Page images: no automatic attachments in menus, text tools or typing");
          var response=Request(agent,2);
          Assert(response.Ok&&response.Picture.SequenceEqual(pic2)&&!response.Text.Contains("base64")&&
            !Request(agent,2).Ok&&!Request(agent,0).Ok&&!Request(agent,3).Ok&&!Request(agent,1,"w1p1").Ok,
            "Page images: exact image number, no invalid handles or repeated transmission");
          await CheckTaskImageTransport(hint,pic1,pic2);
          bool leaked=false;
          client.TestCodex=(role,input,image,ct,progress)=>{
            leaked|=image!=null||client.TestPictures?.Length>0||input.Contains("office.example")||input.Contains("base64");
            var tools=client.TestAgent;
            if(tools==null)return Task.FromResult("不可用");
            Invoke(tools,"project_sources","project","p1");
            return Task.FromResult(Request(tools,2,"w1p1").Picture.SequenceEqual(pic2)?"已看到第二张示意图":"缺少图片");
          };
          var answer=await panel.TestFollow(app,"看看任务单第二张图");
          Assert(!leaked&&answer.EndsWith("已看到第二张示意图")&&book.ForTurn(app,answer.Split('\t')[1])?.Comparison!=null,
            "Page images: explicit AI command reads only requested image in a volatile turn");
          book.OpenProjectTask(b,task);
          bool revoked=false;
          try{Request(agent,1);}catch(InvalidOperationException e){revoked=e.Message==CodexText.Changed;}
          var other=new ProjectContext.Agent(new[]{book.PinnedMaterials(app)},null);
          Assert(revoked&&Invoke(other,"project_sources").Contains("\"pictures\":1")&&!Request(other,2).Ok&&
            Request(other,1).Picture.SequenceEqual(pic1),"Page images: project switch revokes previous requests and cannot mix identical URLs");
          book.Select(task);
          client.TestCodex=(role,input,image,ct,progress)=>{
            var invalid=client.TestAgent.Call("read_task_image",new Dictionary<string,object>{{"page","w1p1"},{"index",1}},ct);
            Assert(!invalid.Ok&&invalid.Picture==null,"Page images: denied query returns no picture");
            return Task.FromResult(!invalid.Ok&&invalid.Picture==null?"不可用":"意外授权");
          };
          Assert(!other.Available&&book.PinnedMaterials(app)==null&&
            (await panel.TestFollow(app,"帮我看第二张图")).StartsWith("!\t项目查询失败"),"Page images: ordinary task selection grants no image access");
        }finally{panel.taskBook=original;client.TestCodex=previous;}
      }
    }

    // Real Codex transport framing, isolated in memory with no provider call.
    static async Task CheckTaskImageTransport(TaskHint hint,byte[] hidden,byte[] selected){
      var agent=new ProjectContext.Agent(new[]{hint},null);
      var json=new JavaScriptSerializer();
      string role="",content="请核对任务第二张图";
      agent.AttachProjects(ref role,ref content);
      bool clean=true,registered=false;
      int delivered=0;
      using(var worker=new CodexText()){
        worker.TestTransport=(wire,notify)=>{
          var row=json.Deserialize<Dictionary<string,object>>(wire);
          clean&=!wire.Contains(Convert.ToBase64String(hidden))&&!wire.Contains("office.example");
          if(row.TryGetValue("method",out var method)&&(string)method=="initialized")return;
          object id=row["id"];
          void Reply(object result)=>notify(json.Serialize(new{id,result}));
          void Call(string name,object arguments)=>notify(json.Serialize(new{method="item/tool/call",id=name,
            @params=new{threadId="fixture",turnId="turn",tool=name,callId=name,arguments}}));
          if(!row.ContainsKey("method")){
            var data=(Dictionary<string,object>)row["result"];
            var items=(ArrayList)data["contentItems"];
            if((string)id=="project_sources"){
              clean&=items.Count==1&&!wire.Contains("base64");
              Call("read_task_image",new{page="w1",index=2});
              return;
            }
            if((string)id!="read_task_image")throw new Exception("Unexpected tool");
            var picture=(Dictionary<string,object>)items[1];
            if(items.Count==2&&(bool)data["success"]&&(string)picture["type"]=="inputImage"&&
              (string)picture["imageUrl"]=="data:image/jpeg;base64,"+Convert.ToBase64String(selected))delivered++;
            notify(json.Serialize(new{method="item/completed",@params=new{threadId="fixture",turnId="turn",
              item=new{type="agentMessage",phase="final_answer",text="图片已核对"}}}));
            notify(json.Serialize(new{method="turn/completed",@params=new{threadId="fixture",turn=new{id="turn",status="completed"}}}));
            return;
          }
          clean&=!wire.Contains("base64");
          switch((string)method){
            case "initialize":Reply(new{});break;
            case "account/read":Reply(new{account=new{type="chatgpt"}});break;
            case "thread/start":
              registered=wire.Contains("read_task_image")&&wire.Contains("integer");
              Reply(new{thread=new{id="fixture",ephemeral=true},model=CodexText.Model,modelProvider="openai",
                isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
            case "turn/start":Reply(new{turn=new{id="turn"}});Call("project_sources",new{});break;
            case "turn/interrupt":Reply(new{});break;
            case "thread/unsubscribe":Reply(new{status="unsubscribed"});break;
            default:throw new Exception("Unexpected transport method");
          }
        };
        string reply=await worker.Generate(role,content,null,CancellationToken.None,canSend:hint.Current,agent:agent);
        Assert(registered&&clean&&delivered==1&&reply.Contains("图片已核对"),"Page images: dynamic Codex inputImage round trip, no other pixels or URLs sent");
      }
    }
  }
}
#endif
