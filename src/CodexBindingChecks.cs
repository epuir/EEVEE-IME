#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckCodexBindings(){
      const string app="code.exe",title="合成演示会话",excerpt="测试进度青豆";
      string dir=Path.Combine(folder,"codex-bindings-"+Guid.NewGuid().ToString("N"));
      var original=panel.taskBook;
      var previous=panel.HubTestProvider(ModelProfile.Preset(4));
      var client=panel.TestPictureService();
      var old=client.TestCodex;
      var item=new LinkedThreadItem{Id=Guid.NewGuid().ToString("D"),Title=title,Folder="private-dir"};
      int reads=0;
      CodexLinkIO.TestRead=(id,ct)=>{reads++;return Task.FromResult(id==item.Id?excerpt:"不正确的来源");};
      var args=new Dictionary<string,object>{{"index",1}};
      var token=CancellationToken.None;
      try{
        using(var book=new TaskBook(dir,null)){
          panel.taskBook=book;
          Assert(book.Enable(true)&&book.Create("联通示例")&&book.CodexBindings().Length==0,"Link: opt in only");
          var target=book.CodexTargets().Single();
          Assert(book.BindCodex(target,item)&&!book.BindCodex(target,item)&&reads==0,"Link: no reads on bind, no duplicates");
          var ctx=book.LinkedContext(app,book.Hint(app));
          Assert(ctx!=null&&!ctx.Call(new Dictionary<string,object>{{"index",2}},token).Ok&&
            !ctx.Call(new Dictionary<string,object>{{"index",1},{"id",item.Id}},token).Ok&&reads==0,"Link: no arbitrary id or index");
          bool menu=false;
          client.TestCodex=(role,input,img,ct,progress)=>{
            var link=client.TestLinked;
            menu=link!=null&&role.Contains(CodexLinkContext.Name)&&input.Contains(title)&&
              !input.Contains(excerpt)&&!input.Contains(item.Id)&&!input.Contains(item.Folder)&&reads==0;
            var data=link?.Call(args,ct);
            return Task.FromResult(data?.Ok==true&&link.Call(args,ct).Text==excerpt?"收到"+data.Text:"未能读取");
          };
          var packet=await panel.TestFollow(app,"上次讨论了什么进展");
          Assert(menu&&reads==1&&packet.EndsWith("收到"+excerpt),"Link: explicit command, numbered on-demand read and request cache");
          var temporary=book.ForTurn(app,packet.Split('\t')[1]);
          Assert(temporary?.Comparison!=null&&book.Dialogues.Read(temporary,"101",packet.Split('\t')[1],"进度").Contains(excerpt)&&
            !book.Dialogues.Read(book.Hint(app),"101","","进度").Contains(excerpt),
            "Link: derived answers isolated from ordinary history");
          var row=book.CodexBindings().Single();
          Assert(book.PauseCodex(row.Id,true)&&!ctx.Current&&!temporary.Current()&&book.LinkedContext(app,book.Hint(app))==null,
            "Link: pause invalidates active tools and temporary history");
          Assert(book.PauseCodex(row.Id,false)&&!ctx.Current,"Link: resume never revalidates a stale tool");
          bool hidden=false;
          client.TestCodex=(role,input,img,ct,progress)=>{
            hidden=client.TestLinked==null&&!input.Contains(title)&&!role.Contains(CodexLinkContext.Name);
            return Task.FromResult("此处不引用任务");
          };
          await panel.TestFollow("msedge.exe","找一个公开站点",field:FieldKind.Address);
          Assert(hidden&&reads==1,"Link: navigation does not receive the tool or titles");
          book.Create("另一个话题");
          Assert(book.LinkedContext(app,book.Hint(app))==null,"Link: no cross-task access");
        }
        using(var book=new TaskBook(dir,null)){
          panel.taskBook=book;
          var link=book.CodexBindings().Single();
          Assert(link.ThreadId==item.Id&&link.Title==title,"Link: load metadata from encrypted task store");
          var a=book.CreateProject("项目甲");
          var b=book.CreateProject("项目乙");
          book.SetCommandProject(link.TaskId,a,true);
          book.SetCommandProject(link.TaskId,b,true);
          book.OpenProjectTask(a,link.TaskId);
          Assert(book.CodexBindings().Length==1&&book.LinkedContext(app,book.Hint(app))==null,"Link: no automatic grant when adding a parent project");
          var target=book.CodexTargets().Single(t=>t.ProjectId==a);
          Assert(book.BindCodex(target,item)&&book.LinkedContext(app,book.Hint(app))!=null,"Link: pinned project can read without binding a folder");
          book.OpenProjectTask(b,link.TaskId);
          Assert(book.LinkedContext(app,book.Hint(app))==null,"Link: same task in another project is isolated");
          book.OpenProjectTask(a,link.TaskId);
          var ctx=book.LinkedContext(app,book.Hint(app));
          var projectLink=book.CodexBindings().Single(x=>x.ProjectId==a);
          await CheckLinkProtocol(book.LinkedContext(app,book.Hint(app)),item.Id,excerpt);
          CodexLinkIO.TestRead=(id,ct)=>{book.UnbindCodex(projectLink.Id);return Task.FromResult("不应返回");};
          bool revoked=false;
          try{ctx.Call(args,token);}catch(InvalidOperationException ex){revoked=ex.Message==CodexText.Changed;}
          Assert(revoked&&!ctx.Used,"Link: unlink revokes an in-flight read");
          Assert(book.Delete(link.TaskId)&&book.CodexBindings().Length==0,"Link: delete removes stale bindings");
        }
      }finally{
        CodexLinkIO.TestRead=null;client.TestCodex=old;
        panel.taskBook=original;panel.HubTestProvider(previous);
      }
    }
    static async Task CheckLinkProtocol(CodexLinkContext link,string thread,string excerpt){
      var json=new JavaScriptSerializer();
      bool registered=false,received=false,leaked=false;
      using(var worker=new CodexText()){
        worker.TestTransport=(wire,emit)=>{
          var rpc=json.Deserialize<Dictionary<string,object>>(wire);
          leaked|=wire.Contains(thread);
          if(!rpc.ContainsKey("method")){
            received=wire.Contains(excerpt);
            emit(json.Serialize(new{method="item/completed",@params=new{threadId="linked",turnId="response",
              item=new{type="agentMessage",phase="final_answer",text="已参考"}}}));
            emit(json.Serialize(new{method="turn/completed",@params=new{threadId="linked",turn=new{id="response",status="completed"}}}));
            return;
          }
          if((string)rpc["method"]=="initialized")return;
          object id=rpc["id"];
          void Reply(object result)=>emit(json.Serialize(new{id,result}));
          switch((string)rpc["method"]){
            case "initialize":case "thread/unsubscribe":case "turn/interrupt":Reply(new{});break;
            case "account/read":Reply(new{account=new{type="chatgpt"}});break;
            case "thread/start":
              registered=wire.Contains(CodexLinkContext.Name)&&!wire.Contains(excerpt);
              Reply(new{thread=new{id="linked",ephemeral=true},model=CodexText.Model,modelProvider="openai",
                isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
            case "turn/start":
              Reply(new{turn=new{id="response"}});
              emit(json.Serialize(new{method="item/tool/call",id="link-call",@params=new{threadId="linked",turnId="response",
                callId="request-1",tool=CodexLinkContext.Name,arguments=new{index=1}}}));break;
            default:throw new Exception("unexpected RPC");
          }
        };
        var answer=await worker.Generate("测试只读","进度",null,CancellationToken.None,canSend:()=>link.Current,linked:link);
        Assert(registered&&received&&link.Used&&!leaked&&answer=="已参考","Link: ephemeral tool registration and RPC reply without a thread id");
      }
    }
  }
}
#endif
