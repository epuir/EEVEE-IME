#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckChatMemory(){
      const string advice="Tushare Token 和证券账户密码都保存在你本机，不需要发给我。";
      const string marker="[已脱敏]";
      var ct=CancellationToken.None;
      foreach(int id in ModelProfile.Providers){
        var writer=ModelProfile.Preset(id);
        if(!writer.Codex())writer.Secret="synthetic-chat-only";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="mock";writer.Base="https://example.invalid/v1";}
        if(writer.Aioa)writer.AioaModelId="mock-aioa";
        writer.ShareContext=true;
        string label=" · "+writer.Name();
        var api=new SimulatedAPI();
        string dir=Path.Combine(folder,"m"+id);
        using(var client=new ModelService(api))
        using(var book=new TaskBook(dir,writer)){
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{AppScope.Panel});book.Create("记忆测试");
          var task=book.Hint(AppScope.Panel);
          Assert(task!=null,"Chat memory: fixture has a task"+label);
          string sent="";int calls=0;
          api.onBody=body=>{if(writer.Codex())throw new Exception("Unexpected API");calls++;sent=body;};
          client.TestCodex=(r,t,img,token,lines)=>{
            if(!writer.Codex()||img!=null)throw new Exception("Unexpected Codex or image");
            calls++;sent=t;return Task.FromResult(api.forced);
          };
          await panel.WithWritingModel(writer,client,book,async ()=>{
            var first=new Discussion{Recipient=writer,App=AppScope.Panel,Owner="panel",TaskId=task.Id,Id=""};
            api.forced=advice;
            var a=await panel.ApiFollow(first,"如何安全保存证券账户密码？");
            Assert(calls==1&&a.Id?.Length==32&&!a.Redacted&&a.Answer==advice,"Chat memory: screenshot repro keeps an id"+label);
            api.forced="保持原有流程。验证码：271936，下面先做单元测试。";
            var b=await panel.ApiFollow(a,"项目松果，密码：PineA7zz，请往下讲。");
            Assert(calls==2&&sent.Contains("证券账户密码")&&sent.Contains("松果")&&!sent.Contains("PineA7zz")&&
              b.Redacted&&b.Status.Contains("已脱敏")&&b.Id?.Length==32&&!b.Answer.Contains("271936"),"Chat memory: masked before send and after reply"+label);
            var restored=book.Dialogues.ResumeTask(task,b.Id);
            Assert(restored.Question.Contains(marker)&&restored.Answer.Contains(marker)&&!restored.Question.Contains("PineA7zz")&&
              !restored.Answer.Contains("271936")&&restored.Answer.Contains("单元测试"),"Chat memory: encrypted history restores safe text"+label);
            string path=Directory.GetFiles(dir,"dialogue-"+task.Id+".dat",SearchOption.AllDirectories).Single();
            Discussion temporary,another;
            using(var held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
              api.forced="下一步选蓝色纸鹤。密码：FakePass721。";
              temporary=await panel.ApiFollow(b,"下一步怎么做？");
              Assert(calls==3&&sent.Contains("单元测试")&&!sent.Contains("271936")&&!sent.Contains("PineA7zz")&&
                temporary.Id==""&&temporary.Tail!=null&&temporary.Status.Contains("写入失败"),"Chat memory: locked history uses a live excerpt"+label);
              Assert(!book.Dialogues.Read(task,"other","","纸鹤").Contains("纸鹤")&&
                !book.Dialogues.CanUseTail(temporary.Tail,task,AppScope.Panel,"other"),"Chat memory: other windows cannot recall temporary text"+label);
              api.forced="最后折一颗星星。";
              another=await panel.ApiFollow(temporary,"接下来呢？");
              Assert(calls==4&&sent.Contains("蓝色纸鹤")&&sent.Contains("松果")&&!sent.Contains("FakePass721")&&
                another.Id==""&&another.Tail.Turns.Length==2,"Chat memory: consecutive failed writes continue safely"+label);
            }
            api.forced="组合完成。";
            var saved=await panel.ApiFollow(another,"最后总结一下");
            Assert(calls==5&&sent.Contains("纸鹤")&&sent.Contains("星星")&&!sent.Contains("FakePass721")&&saved.Tail==null&&
              saved.Id?.Length==32&&book.Dialogues.ResumeTask(task,saved.Id)?.Answer=="组合完成。","Chat memory: writes resume without retrying model"+label);
            Assert(!book.Dialogues.Read(task,"panel",saved.Id,"查记录").Contains("蓝色纸鹤"),"Chat memory: ephemeral content never backfilled"+label);
            if(writer.Codex()){
              var room=panel.Present(another,false);
              try{
                var window=room.View;
                var box=(TextBox)window.FindName("Input");
                var send=(Button)window.FindName("Send");
                box.Text="继续讨论";
                Assert(box.IsEnabled&&send.IsEnabled&&((TextBlock)window.FindName("Notice")).Text.Contains("本窗口继续"),
                  "Chat memory: failed record leaves visible editor and send button enabled");
                api.forced="已经完成验证。";
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await WaitFor(()=>!box.IsReadOnly);
                Assert(calls==6&&sent.Contains("蓝色纸鹤")&&box.Text==""&&box.IsEnabled,"Chat memory: UI follow-up uses only this window's fallback");
              }finally{room.View.Close();}
              var doc=saved.ForSubmit();
              doc.Documents=new[]{new ChatAttachment("notes.txt","附件开头。api_key=FakeAmber451。"+new string('页',13500)+"附件结束")};
              api.forced="已读取附件";
              var d=await panel.ApiFollow(doc,"检查这份文档");
              var reloaded=book.Dialogues.ResumeTask(task,d.Id);
              Assert(d.Redacted&&!sent.Contains("FakeAmber451")&&reloaded.Question.Contains(marker)&&
                !reloaded.Question.Contains("FakeAmber451")&&reloaded.Question.EndsWith("附件结束"),
                "Chat memory: attached original and summary are masked before storage");
              var safe=new Discussion();
              string eid=book.Dialogues.Complete(task,AppScope.Panel,"panel",d.Id,"问题","测试结果","线索 token=PurpleMaple432。",ct,conversation:safe);
              string history=book.Dialogues.Read(task,"panel",eid,"继续",conversation:safe);
              Assert(safe.Redacted&&safe.HistoryShortened&&history.Contains("线索")&&!history.Contains("PurpleMaple432"),
                "Chat memory: evidence sanitized and partial history signalled");
            }
            int prior=calls;
            book.Dialogues.Clear(task.Id);
            bool rejected=false;
            try{await panel.ApiFollow(another,"再来一次");}catch(InvalidOperationException){rejected=true;}
            Assert(rejected&&prior==calls,"Chat memory: user clearing history revokes the temporary context"+label);
          });
        }
      }
    }
  }
}
#endif
