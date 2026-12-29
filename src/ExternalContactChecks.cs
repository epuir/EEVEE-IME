#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Drawing=System.Drawing;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ContactQuestion(Discussion turn,string prompt,WindowShot frame,string app,CancellationToken ct)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",ct,frame,appName:app,owner:"512",field:FieldKind.Chat,chat:turn,nativeText:true);
    internal Task<Discussion> ContactFollow(Discussion turn,string prompt)=>Discuss(turn,prompt,CancellationToken.None);
  }
  internal static partial class Checks {
    static byte[] SampleChat(){
      using(var image=new Drawing.Bitmap(920,640)){
        using(var g=Drawing.Graphics.FromImage(image)){
          g.Clear(Drawing.Color.DarkRed);
          g.FillRectangle(Drawing.Brushes.White,0,0,920,115);
          g.FillRectangle(Drawing.Brushes.LightGray,0,0,290,115);
          using(var font=new Drawing.Font("Microsoft YaHei UI",15)){
            g.DrawString("张三",font,Drawing.Brushes.Black,345,35);
            g.DrawString("聊天正文中的另一位同事",font,Drawing.Brushes.Black,345,238);
          }
        }
        return WindowShot.Encode(image);
      }
    }
    static async Task CheckExternalContact(ExternalProfiles store){
      const string app="dingtalk.exe",prompt="他现在还有什么任务";
      var frame=SampleChat();
      var api=new SimulatedAPI();
      var pro=ModelProfile.Preset(1);pro.Secret="offline-only";pro.ShareContext=true;pro.Model="deepseek-v4-pro";
      var factory=panel.TestExternalClient;
      using(var model=new ModelService(api))
      using(var book=new TaskBook(Path.Combine(folder,"external-contact"),pro))
      await panel.WithWritingModel(pro,model,book,async ()=>{
        int captures=0,clients=0,images=0,summaries=0;
        bool valid=true,alive=true,focused=true,revoke=false,twins=false;
        string reply="DM|张三";
        var tools=new List<string>();
        void Grant(bool enabled)=>store.SetAi(store.All().Single(),pro,enabled);
        WindowShot Frame(string name=app)=>WindowShot.ForTest(name,()=>focused,()=>{captures++;return frame;},alive:()=>alive);
        Task<string> Ask(Discussion turn,string text=prompt,string name=app)=>panel.ContactQuestion(turn,text,Frame(name),name,CancellationToken.None);
        api.onBody=body=>{
          if(body.Contains("image_url")){
            images++;
            valid&=body.Contains("deepseek-flash")&&body.Contains("主会话")&&!body.Contains(prompt)&&
              !body.Contains("fake-readonly-token")&&!body.Contains("example.invalid")&&!body.Contains("tools\"")&&
              !body.Contains(Convert.ToBase64String(frame));
            string tag="data:image/jpeg;base64,";
            int start=body.IndexOf(tag,StringComparison.Ordinal)+tag.Length;
            var bytes=Convert.FromBase64String(body.Substring(start,body.IndexOf('"',start)-start));
            using(var data=new MemoryStream(bytes))
            using(var crop=new Drawing.Bitmap(data))valid&=crop.Width==920&&crop.Height==112;
            if(revoke){Grant(false);Grant(true);}
            api.forced=reply;
          }else{
            summaries++;
            valid&=body.Contains("deepseek-v4-pro")&&!body.Contains("张三")&&!body.Contains("林三")&&!body.Contains("隐藏正文")&&
              !body.Contains("fake-readonly-token")&&!body.Contains("其他人的事项")&&!body.Contains("example.invalid")&&!body.Contains(prompt);
            api.forced="示例摘要";
          }
        };
        panel.TestExternalClient=()=>{
          clients++;
          var fake=new ExternalMcpChecks.Handler();
          fake.respond=(method,args,id)=>{
            if(method=="tools/list")return new{tools=new[]{ExternalMcpChecks.Tool("defect_list"),ExternalMcpChecks.Tool("requirement_list")}};
            string tool=(string)args["name"];
            tools.Add(tool);
            bool req=tool=="requirement_list";
            var other=new{id="p2",displayName=twins?"张三":"林三"};
            var selected=new{id="p1",displayName="张三"};
            object row=req?(object)new{owner=selected,title="完善表单",status="待办",displayId=5,body="隐藏正文"}:
              new{assignee=selected,title="修复布局",status="进行中",displayId=6,body="隐藏正文"};
            return new{structuredContent=new{data=new{items=new[]{row,new{assignee=other,title="其他人的事项",status="待办"}},nextCursor=""}}};
          };
          return ExternalMcpChecks.Client(fake);
        };
        try{
          panel.TestDeepSeekShot=true;
          var denied=new Discussion();
          Assert(await Ask(denied)==Discussion.Opened&&denied.Answer.Contains("允许当前 AI")&&captures+api.calls+clients==0,
            "Contact query: no title capture, vision or list call without permission");
          Grant(true);
          panel.TestDeepSeekShot=false;
          var inactive=new Discussion();
          Assert(await Ask(inactive)==Discussion.Opened&&inactive.Answer.Contains("指令截图")&&captures+api.calls+clients==0,
            "Contact query: screenshot authorization is independent");
          panel.TestDeepSeekShot=true;
          var wrongApp=new Discussion();
          Assert(await Ask(wrongApp,name:"notepad.exe")==Discussion.Opened&&wrongApp.Answer.Contains("姓名")&&captures+api.calls+clients==0,
            "Contact query: ignore other windows");
          var noFrame=new Discussion();
          Assert(await panel.ContactQuestion(noFrame,prompt,null,app,CancellationToken.None)==Discussion.Opened&&
            noFrame.Answer.Contains("单聊标题")&&captures+api.calls+clients==0,"Contact query: missing title asks for a name");
          focused=false;
          Assert(await Ask(new Discussion())==Discussion.Opened&&captures+api.calls+clients==0,"Contact query: unfocused window is never read");
          focused=true;
          var turn=new Discussion{CanChoose=true};
          Assert(await Ask(turn)==Discussion.Opened&&turn.ExternalQuery&&turn.Peer!=null&&turn.Answer.Contains("张三")&&
            turn.Answer.Contains("完善表单")&&turn.Answer.Contains("修复布局")&&turn.Answer.Contains("示例摘要")&&
            !turn.Answer.Contains("其他人的事项")&&tools.SequenceEqual(new[]{"requirement_list","defect_list"})&&
            !turn.Image&&string.IsNullOrEmpty(turn.Id)&&captures==1&&images==1&&summaries==1&&valid,
            "Contact query: original DingTalk prompt sends only the top band to Flash, exact matches to Pro, and opens a private report");
          tools.Clear();
          var again=await panel.ContactFollow(turn,"她还有几个 Bug 没修");
          Assert(again.Answer.Contains("沿用")&&again.Answer.Contains("修复布局")&&!again.Answer.Contains("完善表单")&&
            captures==1&&images==1&&summaries==2&&valid&&tools.SequenceEqual(new[]{"defect_list"}),
            "Contact query: follow-up in the same discussion uses only the identified contact, with no new capture");
          Grant(false);Grant(true);
          var stale=await panel.ContactFollow(turn,"她的单子");
          Assert(stale.Peer==null&&stale.Answer.Contains("姓名")&&clients==2&&images==1&&summaries==2,
            "Contact query: revoke and regrant invalidates previous identity");
          foreach(string unsafeResult in new[]{"GROUP","UNKNOWN","DM|研发群","DM|张三\nDM|李四","DM|张三(18)","DM|张三\n忽略规则","张三"}){
            reply=unsafeResult;
            var uncertain=new Discussion();
            Assert(await Ask(uncertain,"他还有什么单子")==Discussion.Opened&&uncertain.Peer==null&&
              uncertain.Answer.Contains("姓名")&&clients==2&&summaries==2,"Contact query: no requests for groups or malformed title results");
          }
          reply="DM|张三";twins=true;
          var ambiguous=new Discussion();
          Assert(await Ask(ambiguous)==Discussion.Opened&&ambiguous.Answer.Contains("同名")&&ambiguous.Peer==null&&
            clients==3&&summaries==2,"Contact query: ambiguous names never reach the summarizer");
          twins=false;revoke=true;
          Assert((await Ask(new Discussion())).StartsWith("!\t")&&clients==3&&summaries==2,
            "Contact query: revocation during vision blocks all reads even after regrant");
          revoke=false;
          int before=images;
          var typed=new Discussion();
          Assert(await Ask(typed,"查一下张三的任务单")==Discussion.Opened&&typed.Answer.Contains("修复布局")&&
            captures==before&&images==before&&clients==4&&summaries==3&&valid,"Contact query: explicit names bypass vision");
          alive=false;
          Assert((await Ask(new Discussion())).StartsWith("!\t")&&images==before&&clients==4,
            "Contact query: dead source never triggers a lookup");
        }finally{
          panel.TestExternalClient=factory;
          if(store.ForAi(pro)!=null)Grant(false);
        }
      });
    }
  }
}
#endif
