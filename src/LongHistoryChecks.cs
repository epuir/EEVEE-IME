#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckLongHistory(){
      var ct=CancellationToken.None;
      string dir=Path.Combine(folder,"long-dialogues");
      var log=new DialogueBook(dir);
      string question="请审查开头\n"+new string('甲',18000)+"\nfunction HiddenTarget(){}\n"+
        new string('乙',18000)+"底部说明";
      string answer="回答开头"+new string('X',35000)+"回答末尾";
      string attachment="查一下\n【附件 1 · a.cs】\nclass OnlyInAttachment {}";
      var solo=log.Complete(null,"code.exe","one","",attachment,"收到","",ct);
      Assert(log.Originals(null,"one",solo,ct).Single().Value==attachment&&
        log.Originals(null,"two",solo,ct).Count==0&&!Directory.Exists(dir)&&
        !log.Read(null,"one",solo,"查一下").Contains("OnlyInAttachment"),
        "Short attachments stay in memory and require the same standalone reply chain");
      Assert(log.Transfer(null,"one","code.exe",solo).Question==attachment&&
        new DialogueBook(dir).Originals(null,"one",solo,ct).Count==0,"Standalone resume restores a file only in the live session");
      string end=solo;
      for(int i=0;i<6;i++)end=log.Complete(null,"code.exe","one",end,"继续","第"+i+"轮","",ct);
      Assert(log.Originals(null,"one",end,ct).Count==0,"Only the last six direct turns are eligible for document retrieval");
      bool active=true;
      string id=Guid.NewGuid().ToString("N");
      TaskHint Hint(string app="code.exe",bool project=false)=>new TaskHint("A","",()=>active,
        project?new ProjectContext(Array.Empty<ProjectLink>()):null,id,new[]{app});
      var task=Hint();
      string first=log.Complete(task,"code.exe","one","",question,answer,"依据",ct);
      Assert(first.Length==32&&!Directory.GetFiles(dir).Any(f=>Encoding.UTF8.GetString(File.ReadAllBytes(f)).Contains("HiddenTarget")),
        "Task index and full dialogue are encrypted on disk");
      log=new DialogueBook(dir);
      string callback=null;
      string summary=log.Read(task,"one",first,"检查",priorQuestion:q=>callback=q);
      Assert(summary.Length<5000&&summary.Contains("请审查开头")&&summary.Contains("底部说明")&&
        summary.Contains("回答末尾")&&summary.Contains("HiddenTarget")&&callback==null,
        "Compact history retains both ends and a local function index without passing files to search");
      var full=log.Originals(task,"one",first,ct);
      var previous=log.ResumeTask(task,first);
      Assert(full.Count==2&&full[0].Value==question&&full[1].Value==answer&&summary.Contains(full[0].Key)&&
        previous.Question==question&&previous.Answer==answer,"Exact question and answer survive restart");
      var sibling=log.Complete(task,"code.exe","one","",attachment,"另一条","",ct);
      var next=log.Complete(task,"code.exe","one",first,"再看一下","继续","",ct);
      Assert(log.Originals(task,"one",next,ct).SequenceEqual(full)&&log.Originals(task,"one",sibling,ct).Count==1&&
        log.Originals(task,"one","",ct).Count==0&&log.Originals(Hint("other.exe"),"one",first,ct).Count==0,
        "Originals exclude unrelated branches and revoked apps");
      Assert(log.ExtendChoices(task,sibling,"另一条","新答案",null,ct)&&log.ResumeTask(task,sibling).Question==attachment&&
        log.ResumeTask(task,sibling).Answer=="新答案"&&Directory.GetFiles(dir,"original-*.dat").Length==2,
        "Candidate extension rotates the encrypted document and keeps the attachment intact");
      Assert(log.Complete(task,"code.exe","one","",question+"密钥","答案","",ct)==""&&
        log.Complete(task,"code.exe","one","",new string('Z',LongText.StorageChars+1),"答案","",ct)==""&&
        log.ResumeTask(task,first).Answer==answer,"Reject oversized and sensitive history without damaging earlier turns");
      var project=Hint(project:true);
      var handle=log.Complete(project,"code.exe","one","",attachment,"项目答案","",ct);
      Assert(log.Originals(task,"one",handle,ct).Count==0&&log.Originals(project,"one",handle,ct).Count==1,
        "Project originals require the project binding");
      var contact=log.BeginContact("code.exe","one","window","",new[]{project});
      contact.Identify("陈星河");contact.Bind("陈星河","ExampleTester",true);
      var dm=log.Complete(project,"code.exe","one","",attachment,"给联系人的答案","",ct,contact:true);
      log.SaveContact(contact,project,dm,"");
      var follow=log.BeginContact("code.exe","one",null,dm,new[]{project});
      string context=follow.Read().ToString();
      Assert(context.Contains("给联系人的答案")&&!context.Contains("OnlyInAttachment")&&
        !log.Read(project,"one","","看看历史").Contains("给联系人的答案"),
        "Verified contact lookup uses excerpts and never reveals an attachment or mixes direct messages");
      log.Unbind(id);
      Assert(log.Originals(project,"one",handle,ct).Count==0&&log.Originals(task,"one",first,ct).Count==2,
        "Unbinding deletes project documents but preserves non-project originals");
      active=false;
      bool blocked=false;
      try{log.Originals(task,"one",first,ct);}catch(InvalidOperationException){blocked=true;}
      active=true;
      Assert(blocked,"A stale task cannot read historical documents");
      foreach(string file in Directory.GetFiles(dir,"original-*.dat"))File.Delete(file);
      bool missing=false;
      try{log.Originals(task,"one",first,ct);}catch(InvalidOperationException e){missing=e.Message.Contains("丢失");}
      Assert(missing&&log.Read(task,"one",first,"继续").Contains("底部说明")&&log.ResumeTask(task,next).Answer=="继续",
        "Missing document fails explicitly without breaking other dialogue or excerpts");
      log.Complete(task,"code.exe","one","",attachment,"待清理","",ct);
      // Windows indexers can still hold a short read handle on a new encrypted file.
      using(var reader=File.Open(Directory.GetFiles(dir,"original-*.dat").Single(),FileMode.Open,FileAccess.Read,FileShare.Read)){
        var release=new Thread(()=>{Thread.Sleep(35);reader.Dispose();});
        release.Start();
        try{Assert(log.Clear(id)&&Directory.GetFiles(dir).Length==0,"Clear removes the index and encrypted originals together");}
        finally{release.Join();}
      }
    }
  }
}
#endif
