#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestFollow(string app,string question,string parent="",string owner="101",CancellationToken ct=default(CancellationToken),FieldKind field=FieldKind.Text,string fieldKey=null){
      return WriteFromPrompt("i\t"+question+"\t\ts",ct,appName:app,parent:parent,owner:owner,field:field,fieldKey:fieldKey);
    }
  }
  internal static partial class Checks {
    static async Task CheckDialogue(ModelService client){
      string dir=Path.Combine(folder,"dialogues");
      var original=panel.taskBook;
      var old=client.TestCodex;
      string summary="活动待办"+new string('甲',1500)+"表格红莲末尾";
      using(var book=new TaskBook(dir,null,(r,d,c)=>Task.FromResult("1|活动项目|"+summary))){
        try{
          panel.taskBook=book;
          book.Enable(true);book.UseCodex(true);book.Create("活动项目");
          string id=book.Snapshot().Active;
          book.Record("code.exe","红莲活动文字样例");
          await book.Update(true);
          Assert(book.Hint("dingtalk.exe").Summary==summary,"expanded task summary retained");
          int calls=0;string seen="",role="",reply="甲窗口的结论";
          client.TestCodex=(r,input,image,ct,p)=>{
            if(r.StartsWith(ChoiceRefill.Instructions,StringComparison.Ordinal))return Task.FromResult("NONE");
            calls++;seen=input;role=r;return Task.FromResult(reply);
          };
          var first=await panel.TestFollow("code.exe","查红莲活动");
          Assert(first.StartsWith("+@\t")&&first.Contains("活动项目")&&seen.Contains("表格红莲末尾")&&seen.Contains("红莲活动文字样例"),"dialogue retrieves matching approved fragment and full summary");
          string a=first.Split('\t')[1];
          reply="乙窗口的答案";
          var second=await panel.TestFollow("dingtalk.exe","再把它整理一下","","204");
          Assert(second.Contains("参考 1 轮")&&seen.Contains("甲窗口的结论")&&seen.EndsWith("再把它整理一下"),"shared context crosses two allowed applications");
          string b=second.Split('\t')[1];
          reply="返回第一条";
          await panel.TestFollow("code.exe","只改上一个回答",a);
          Assert(role.Contains("追问优先")&&seen.Contains("直接上文")&&seen.IndexOf("甲窗口的结论")<seen.IndexOf("乙窗口的答案"),"follow-up has an explicit parent despite the other card finishing later");
          Box("Keys").Text="<面板也能共享吗>";
          await WaitFor(()=>List.Items.Count>0);
          Assert(seen.Contains("甲窗口的结论")&&panel.Get<System.Windows.Controls.Button>("Follow").IsVisible&&
            (List.SelectedItem as Candidate)?.Text=="返回第一条","panel dialogue receives shared turns and hides transport fields");
          Click("Follow");Assert(Box("Keys").Text=="<","panel follow-up begins without resending");
          Box("Keys").Text="<把上一句再补充一下>";
          await WaitFor(()=>List.Items.Count>0);
          Assert(seen.Contains("直接上文")&&seen.Contains("面板也能共享吗"),"panel follow-up anchors the previous answer");
          Box("Keys").Clear();
          var stored=Directory.GetFiles(dir,"dialogue-*.dat").Single();
          Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(stored)).Contains("甲窗口"),"encrypted context has no plaintext turns");
          using(var loaded=new TaskBook(dir,null)){
            var next=loaded.Hint("code.exe");
            var restored=loaded.Dialogues.Read(next,"101",a,"红莲活动");
            Assert(restored.Contains("甲窗口的结论")&&!restored.Contains("文字样例"),"dialogue survives restart, original selections remain session only");
          }
          reply="奖励表";
          string before="前文头部"+new string('云',1993)+"奖励表";
          string last="上屏头部"+new string('树',2996);
          await panel.TestIme('g',"jlb",before:before,last:last,app:"code.exe");
          Assert(seen.Contains("前文头部")&&seen.Contains("上屏头部")&&!seen.Contains("甲窗口")&&!seen.Contains("表格红莲末尾"),"expanded manual context with no command log in ordinary typing");
          await panel.TestIme('a',"jlb",before:before,last:last,app:"code.exe");
          Assert(!seen.Contains("前文头部")&&!seen.Contains("上屏头部")&&seen.Contains("奖励表")&&!seen.Contains("甲窗口"),"automatic context budget favors nearby wording");
          int earlier=calls;
          book.Create("完全不同的任务");
          var stale=await panel.TestFollow("code.exe","继续",a);
          Assert(stale.StartsWith("!")&&calls==earlier,"follow-up fails closed when a task has changed");
          await panel.TestFollow("excel.exe","新工作");
          Assert(!seen.Contains("甲窗口")&&!seen.Contains("红莲"),"dialogue is isolated by task");
          book.Select(id);
          var isolated=await panel.TestFollow("unlisted.exe","仅本框","","401");
          Assert(!seen.Contains("甲窗口")&&!seen.Contains("红莲"),"unlisted application never receives shared context");
          string temp=isolated.Split('\t')[1];
          var rejected=await panel.TestFollow("unlisted.exe","继续",temp,"402");
          Assert(rejected.StartsWith("!"),"private dialogue handles are process scoped");
          await panel.TestFollow("unlisted.exe","继续",temp,"401");
          Assert(seen.Contains("仅本框")&&!seen.Contains("甲窗口"),"standalone follow-up receives only its own chain");
          Assert(client.TestSearch!=null&&client.TestSearch.Accept("仅本框")&&!client.TestSearch.Accept("甲窗口"),
            "Standalone search cannot borrow terms from a task or another window");
          book.Apps(new[]{"code.exe","excel.exe"});
          var revoked=await panel.TestFollow("code.exe","继续",b);
          Assert(revoked.StartsWith("!")&&!book.Dialogues.Read(book.Hint("code.exe"),"101","","上次").Contains("乙窗口的答案"),
            "dialogue excludes history from removed applications");
          book.Apps(TaskBook.WorkApps);
          string rejectedTurn=await panel.TestFollow("code.exe","密码是不能记住的");
          Assert(rejectedTurn.StartsWith("+\t")&&!book.Dialogues.Read(book.Hint("code.exe"),"101","","密码").Contains("不能记住"),"sensitive question omitted from dialogue");
          var hint=book.Hint("code.exe");
          for(int i=0;i<25;i++)book.Dialogues.Complete(hint,"code.exe","101","","无关轮次"+i,"回答"+i,"",CancellationToken.None);
          var text=book.Dialogues.Read(hint,"101",a,"只改上一个回答");
          Assert(text.Split(new[]{"\"序号\""},StringSplitOptions.None).Length==21&&text.Contains("甲窗口的结论"),"dialogue limits history to twenty turns and retrieves the older parent");
          Assert(book.ClearDialogue(id)&&!File.Exists(stored)&&!hint.Current(),"clearing dialogue invalidates pending snapshots and removes encrypted records");
          Assert((await panel.TestFollow("dingtalk.exe","继续",b)).StartsWith("!"),"cleared follow-up cannot be replayed");
          var gate=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
          client.TestCodex=(r,input,image,ct,p)=>{calls++;return gate.Task;};
          earlier=calls;
          var pending=panel.TestFollow("code.exe","迟到的回答");
          await WaitFor(()=>calls>earlier);
          book.Create("新事项");
          gate.SetResult("迟到的回答");
          Assert((await pending).StartsWith("!")&&!File.Exists(stored),"stale dialogue result cannot leak after switching tasks");
        }finally{panel.taskBook=original;client.TestCodex=old;}
      }
    }
  }
}
#endif
