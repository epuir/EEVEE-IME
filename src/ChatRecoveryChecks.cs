#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ImageQuestion(Discussion turn,string question,CancellationToken token)=>
      WriteFromPrompt("",token,appName:AppScope.Panel,owner:"replay",chat:turn,directText:question);
  }

  internal static partial class Checks {
    static async Task CheckChatRecovery(ModelService service){
      var original=panel.taskBook;
      var fake=service.TestCodex;
      using(var book=new TaskBook(Path.Combine(folder,"chat-repair"),null)){
        panel.taskBook=book;
        const string question="为什么报错",ok="找不到文件。\n请检查路径。";
        var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(64,64,96,96,
          System.Windows.Media.PixelFormats.Bgr32,null,new byte[64*64*4],64*4);
        var image=AttachedPicture.FromBitmap(bitmap);
        int count=0;
        bool safe=true;
        string first="",second="";
        Exception problem=null;
        CancellationTokenSource cancel=null;
        Discussion reply=null;
        async Task<string> Run(string broken,string next=ok,bool force=false){
          count=0;first=broken;second=next;
          reply=new Discussion{Force=force,CanChoose=true,CanDescribe=true,Pictures=new[]{image}};
          return await panel.ImageQuestion(reply,question,cancel?.Token??CancellationToken.None);
        }
        try{
          service.TestCodex=(rules,body,preview,ct,lines)=>{
            count++;
            safe&=preview==null&&service.TestPictures?.Length==1&&service.TestPictures[0]==image&&
              body.Contains(question)&&service.TestAgent==null&&service.TestDocuments==null&&service.TestLinked==null;
            if(count>1)safe&=rules==ChatRecovery.RetryRules&&service.TestSearch==null&&body==question;
            if(problem!=null&&count==1)throw problem;
            if(cancel!=null)cancel.Cancel();
            return Task.FromResult(count==1?first:second);
          };
          string tag=Discussion.Tag;
          Assert(await Run("\ufeff"+tag+"[[EEVEE_FIELD:错误分析]]"+tag+"\u001b[31m找不到\u0000文件。\u001b[0m\r\n请检查路径。")
            ==Discussion.Opened&&count==1&&reply.Answer==ok,"Chat repair: local cleanup, one request");
          Assert(await Run("这是示例\n\tconst x = 1;",force:true)==Discussion.Opened&&
            reply.Answer=="这是示例\n\tconst x = 1;"&&count==1,"Chat repair: preserve ordinary code indentation");
          Assert(await Run(tag+Discussion.ExplainTag+ok)==Discussion.Opened&&count==1&&reply.Answer==ok,
            "Chat repair: redundant explanation label after chat");
          Assert(ChatRecovery.Envelope("[[EEVEE_CONTINUE]]"+Discussion.ExplainTag+ok,false,true,question)
            =="[[EEVEE_CONTINUE]]"+tag+ok,"Chat repair: keep the thread decision when restoring a standalone explanation");
          Assert(await Run(tag+ok+CommandChoice.Tag+"核对路径\n查看日志")==Discussion.Opened&&
            count==1&&reply.Answer==ok&&reply.Options?.Length==2,"Chat repair: keep valid choices");
          var pair=await Run(CommandChoice.Tag+"A\nB"+Discussion.ExplainTag);
          Assert(pair.StartsWith("~")&&reply.Explanation?.Answer==ok&&!reply.Open&&count==2&&reply.Options?.Length==2,
            "Chat repair: regenerate missing explanation and retain verified choices");
          foreach(var bad in new[]{tag,tag+"为什么报错？",tag+"[[EEVEE_UNKNOWN]]","",question,tag+"\u0001",
            "[[EEVEE_NEW]]","[[EEVEE_CONTINUE]]"+question,"[[EEVEE_CHAT]"}){
            Assert(await Run(bad)==Discussion.Opened&&count==2&&reply.Answer==ok&&reply.Open&&reply.Options==null&&safe,
              "Chat repair: one image replay, validated display-only answer");
          }
          Assert((await Run(tag,tag)).StartsWith("!\t")&&
            count==2&&!reply.Open,"Chat repair: stop after one correction");
          Assert((await Run(tag,"[[EEVEE_CHOICES]]\n不填入")).StartsWith("!\t")&&count==2&&
            !reply.Open&&reply.Options==null,"Chat repair: never dispatch a retry as an action");
          problem=CodexText.TestBlank(true);
          Assert(await Run("")==Discussion.Opened&&count==2&&reply.Answer==ok,"Chat repair: completed empty transport reply");
          foreach(var error in new[]{CodexText.TestBlank(false),new InvalidOperationException(CodexText.Changed),new TimeoutException()}){
            problem=error;
            Assert((await Run("")).StartsWith("!\t")&&count==1&&!reply.Open,"Chat repair: no retry of transport failure or revoked grant");
          }
          problem=null;
          using(cancel=new CancellationTokenSource()){
            bool stopped=false;
            try{await Run(tag);}catch(OperationCanceledException){stopped=true;}
            Assert(stopped&&count==1&&!reply.Open,"Chat repair: cancellation stops retry");
          }
        }finally{panel.taskBook=original;service.TestCodex=fake;}
      }
    }

    // Explicit opt-in integration probe. Use a fresh, isolated profile, with
    // no desktop capture, task, chat history, network lookup or project tools.
    static int RecoveryLive(Application app){
      string path=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE");
      string prompt=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
      if(!File.Exists(path)||string.IsNullOrWhiteSpace(prompt))return 4;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1,calls=0;
        try{
          Directory.CreateDirectory(folder);
          ModelProfile.Preset(4).Save(folder);
          panel=new PanelApp(folder,false);
          var service=panel.TestPictureService();
          var pictures=AttachedPicture.Read(new[]{path},1);
          service.TestImageRequest=(text,frame,detail,images)=>{
            if(++calls>2||frame!=null||detail!=null||text!=prompt||images!=pictures||service.TestAgent!=null||
               service.TestLinked!=null||service.TestDocuments!=null||service.TestSearch!=null)
              throw new InvalidOperationException("Unexpected test context, request blocked. prompt="+(text==prompt)+" image="+(images==pictures)+" project="+(service.TestAgent!=null));
          };
          var turn=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,Pictures=pictures};
          var elapsed=Stopwatch.StartNew();
          using(var limit=new CancellationTokenSource(TimeSpan.FromSeconds(150))){
            string result=await panel.ImageQuestion(turn,prompt,limit.Token);
            Console.WriteLine("Calls="+calls+" elapsed="+elapsed.ElapsedMilliseconds+"ms chat="+turn.Open);
            if(!turn.Open||result!=Discussion.Opened||string.IsNullOrWhiteSpace(turn.Answer)){
              Console.WriteLine("No chat: "+result.Substring(0,Math.Min(140,result.Length)));return;
            }
            Console.WriteLine(turn.Answer.Substring(0,Math.Min(600,turn.Answer.Length)));
            exit=0;
          }
        }catch(Exception e){Console.WriteLine(e.GetBaseException().Message);}
        finally{panel?.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }
  }
}
#endif
