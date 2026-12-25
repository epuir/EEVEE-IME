#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckWorkingMemory(ModelService client){
      var saved=panel.taskBook;
      var original=client.TestCodex;
      const string task="活动联调",summary="准备向测试说明活动验收范围",focus="关注弹窗样式和奖励配置";
      const string a="活动入口需要换成金色按钮",b="奖励表需要核对每日积分",c="确认排行榜预制体";
      const string ask="帮我跟测试说一下";
      string location=Path.Combine(folder,"work-ledger");
      var json=new JavaScriptSerializer();
      string Group(int[] inputs,string note="")=>json.Serialize(new[]{
        new{inputs,task=1,title=task,summary,focus=note,related=new int[0],preference=""}});
      string reply=Group(new[]{1,2,3},focus),sent="",role="",routing="";
      int calls=0;
      string Read(TaskHint taskHint,bool full=true)=>taskHint?.Work?.Invoke(full)??"";
      using(var book=new TaskBook(location,null,(s,d,ct)=>{routing=d;return Task.FromResult(reply);})){
        try{
          panel.taskBook=book;
          book.ConfigureTopics(true,true,true);book.Create(task);
          var id=book.Snapshot().Active;
          book.Record("code.exe",a);book.Record("excel.exe",b);book.Record("cocoscreator.exe",c);
          Assert(book.WorkSnapshot().Items.Length==0,"Work: unclassified pending input stays out of context");
          await book.Update(true);
          var view=book.WorkSnapshot();
          Assert(view.Items.Select(i=>i.Text).SequenceEqual(new[]{c,b,a})&&view.App=="cocoscreator.exe"&&view.Focus==focus,
            "Work: stable chronological order across equal clock ticks and three applications");
          var hint=book.Hint("dingtalk.exe");
          Assert(Read(hint).Contains(a)&&Read(hint).Contains(b)&&Read(hint).Contains(c)&&
            Read(hint,false).Contains(focus)&&!Read(hint,false).Contains(a),"Work: approved task rows for commands, condensed focus for typing");
          client.TestCodex=(rules,data,image,ct,stream)=>{
            calls++;sent=data;role=rules;
            return Task.FromResult(data.Contains("本次输入")?"奖励表\n记录表":"请帮忙核对活动入口和奖励表。");
          };
          await panel.TestIme('a',"jlb",before:"今天确认",app:"dingtalk.exe");
          Assert(calls==1&&sent.Contains(focus)&&!sent.Contains(a)&&!sent.Contains(b)&&!sent.Contains(c),
            "Work: automatic spelling receives the gist without a separate model round trip");
          reply=Group(new[]{1});
          var answer=await panel.TestFollow("dingtalk.exe",ask);
          Assert(answer.StartsWith("+@\t")&&sent.Contains(a)&&sent.Contains(b)&&sent.Contains(c)&&sent.IndexOf(a)<sent.IndexOf(b)&&
            sent.Contains("VS Code")&&sent.Contains("Excel")&&sent.Contains("Cocos Creator")&&role.Contains(TaskHint.WorkRules)&&
            sent.EndsWith(ask)&&routing.Contains(focus)&&!routing.Contains(a),"Work: an implicit handoff in DingTalk receives only its own task's ordered activity");
          Assert(book.WorkSnapshot().Items.Count(i=>i.Text==ask&&i.Kind=="AI 指令")==1&&
            !Read(book.Hint("excel.exe"),false).Contains(ask),"Work: one submitted intention, no model response in typing context");
          using(var restart=new TaskBook(location,null))
            Assert(restart.WorkSnapshot().Items.Length==0&&restart.Snapshot().Active==id,"Work: short memory is volatile, task selection persists");
          Assert(!book.EditWork(id,view.Items[0].Id,"验证码不能保存")&&
            book.EditWork(id,view.Items[0].Id,"换成蓝色按钮")&&!hint.Current()&&Read(hint)=="",
            "Work: correction validates content and invalidates stale contexts");
          Assert(book.RemoveWork(id,view.Items[1].Id)&&!book.RemoveWork("unrelated",view.Items[2].Id),"Work: delete is scoped to the displayed task");
          await panel.TestFollow("dingtalk.exe","还有哪项待确认");
          Assert(sent.Contains("换成蓝色按钮")&&!sent.Contains(c)&&!sent.Contains(b)&&!sent.Contains(focus),
            "Work: correction and deletion reach the next command without a stale snippet cache");
          book.Create("摄影学习");
          Assert(Read(book.Hint("dingtalk.exe"))==""&&book.WorkSnapshot(id).Items.Length>0&&
            book.WorkSnapshot().Title=="摄影学习"&&book.WorkSnapshot().Items.Length==0,
            "Work: another pinned topic cannot consume another task's raw records");
          book.Select(id);
          book.Exclude("code.exe",true);
          Assert(!book.WorkSnapshot(id).Items.Any(w=>w.App=="code.exe")&&!Read(book.Hint("dingtalk.exe")).Contains(a),
            "Work: removed sources are purged");
          var count=book.WorkSnapshot(id).Items.Length;
          var stamp=book.WorkTicket();
          Assert(book.EnableWork(false)&&book.WorkTicket()==0&&Read(book.Hint("dingtalk.exe"))=="",
            "Work: paused memory cannot be read into a new prompt");
          using(var restart=new TaskBook(location,null))
            Assert(!restart.WorkSnapshot().Enabled,"Work: pause survives helper restart");
          book.Record("excel.exe","暂停期间的记录");
          book.EnableWork(true);
          book.RememberWorkCommand(book.Hint("excel.exe"),"excel.exe","上次的慢请求",stamp);
          await book.Update(true);
          Assert(book.WorkSnapshot(id).Items.Length==count&&!book.WorkSnapshot().Items.Any(i=>i.Text=="暂停期间的记录"),
            "Work: resuming never imports input made while paused or late command completions");
          book.ClearWork(id);
          Assert(book.WorkSnapshot(id).Items.Length==0&&book.WorkSnapshot(id).Title==task,
            "Work: clear does not remove the task");
        }finally{client.TestCodex=original;panel.taskBook=saved;}
      }
      using(var book=new TaskBook(Path.Combine(folder,"work-sources"),null,(s,d,ct)=>Task.FromResult(Group(new[]{1,2},focus)))){
        book.ConfigureTopics(true,true,true);book.Create(task);
        book.Record("code.exe",a);book.Record("excel.exe",b);
        await book.Update(true);
        Assert(book.WorkSnapshot().Focus==focus,"Work: coalesced focus available before source removal");
        book.Exclude("code.exe",true);
        Assert(book.WorkSnapshot().Items.Single().Text==b&&book.WorkSnapshot().Focus==""&&
          !Read(book.Hint("excel.exe"),false).Contains(focus),"Work: excluding one source also drops its shared short summary");
      }
      using(var book=new TaskBook(Path.Combine(folder,"work-time"),null,(s,d,ct)=>Task.FromResult("1|活动联调|活动内容待检查"))){
        book.UseCodex(true);book.Enable(true);book.Create(task);
        var id=book.Snapshot().Active;
        var now=DateTime.UtcNow;
        book.TestWorkClock=()=>now;
        var hint=book.Hint("excel.exe");
        for(int i=0;i<30;i++)book.RememberWorkCommand(hint,"excel.exe","测试记录"+i,book.WorkTicket());
        book.RememberWorkCommand(hint,"excel.exe","https://example.org",book.WorkTicket());
        book.RememberWorkCommand(hint,"excel.exe","验证码信息",book.WorkTicket());
        Assert(book.WorkSnapshot().Items.Length==24&&book.WorkSnapshot().Items.First().Text=="测试记录29"&&
          !Read(hint).Contains("测试记录21")&&Read(hint).Contains("测试记录22"),"Work: bounded timeline, latest eight, no URL or secrets");
        now=now.AddMinutes(30);
        Assert(Read(hint)==""&&book.WorkSnapshot().Items.Length==0,"Work: expiry applies at 30 minutes, even without an open panel");
        book.TestWorkClock=null;
        book.Record("excel.exe","任务里尚未归类的内容");
        book.ClearWork(id);await book.Update(true);
        Assert(book.WorkSnapshot().Items.Length==0,"Work: an in-flight classification cannot repopulate a cleared task");
        book.RememberWorkCommand(book.Hint("excel.exe"),"excel.exe",ask,book.WorkTicket());
        book.Enable(false);book.Enable(true);
        Assert(book.WorkSnapshot().Items.Length==0,"Work: master switch purges volatile entries");
      }
    }
  }
}
#endif
