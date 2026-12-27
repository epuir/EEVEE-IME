#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTasks(ModelService client){
      string location=Path.Combine(folder,"sample-task-memory"),source="",sent="",instruction="";
      int jobs=0,requests=0;
      string outcome="0|游园会活动换皮|计划按活动编号切换界面，奖励表中的图标待美术确认。";
      var previous=panel.taskBook;
      using(var book=new TaskBook(location,(rules,data,ct)=>{jobs++;source=data;return Task.FromResult(outcome);})){
        panel.taskBook=book;
        client.TestCodex=(rules,input,image,ct,progress)=>{
          requests++;sent=input;instruction=rules;
          return Task.FromResult(input.Contains("本次输入")?"奖励表\n记录表":"这期奖励图标什么时候能补齐？");
        };
        try{
          book.Record("code.exe","没有开启不应收集");
          await book.Update(true);
          Assert(jobs==0&&!book.Snapshot().Enabled,"Task memory starts disabled on a fresh install");
          book.Enable(true);
          book.Record("other.exe","未经允许的应用");
          book.Record("code.exe","密码不能记住");
          book.Record("code.exe","不能记住验证码");
          book.Record("code.exe","联系 user@example.com");
          book.Record("code.exe","账号数字123456");
          await book.Update(true);
          Assert(jobs==0&&book.Hint("other.exe")==null,"No work capture from private inputs or unlisted apps");
          book.Record("codex.exe","样本甲改活动界面");
          book.Record("dingtalk.exe","样本乙图标还缺三张");
          await book.Update(true);
          var task=book.Hint("excel.exe");
          Assert(task!=null&&task.Title=="游园会活动换皮"&&jobs==1&&source.Contains("样本甲")&&source.Contains("样本乙")&&
            source.Contains("Codex")&&source.Contains("钉钉")&&book.Hint(null)==null,"One local task groups two apps and follows to Excel");
          string id=book.Snapshot().Active;
          var stored=File.ReadAllBytes(Path.Combine(location,TaskBook.FileName));
          using(var reopened=new TaskBook(location,null)){
            Assert(reopened.Hint("winword.exe")?.Summary==task.Summary&&
              !System.Text.Encoding.UTF8.GetString(stored).Contains(task.Title),"User-protected task summary survives restart");
            var decoded=System.Security.Cryptography.ProtectedData.Unprotect(stored,null,System.Security.Cryptography.DataProtectionScope.CurrentUser);
            Assert(!System.Text.Encoding.UTF8.GetString(decoded).Contains("样本"),"Input fragments absent from persisted summaries");
          }

          if(Environment.GetEnvironmentVariable("EEVEE_QUICK_BENCH")=="1"){
            var codes=new[]{"nh","jlb","jtwsyqcfm","kyxskjjm","zqswsm","clzqwhxhpq","whsxhkzc","xzydsngmx"};
            var times=new System.Collections.Generic.List<double>();
            var timer=new System.Diagnostics.Stopwatch();
            for(int i=-24;i<160;i++){
              timer.Restart();
              var text=await panel.TestIme('q',codes[(i+24)%codes.Length],before:"今天要确认活动奖励和界面",app:"excel.exe");
              timer.Stop();
              if(i>=0)times.Add(timer.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Console.WriteLine("QUICK BENCH 160 samples p50 {0:0.000} ms p95 {1:0.000} ms",times[79],times[151]);
          }
          var quick=await panel.TestIme('q',"jlb",app:"excel.exe");
          Assert(requests==0&&quick.Split('\t')[2]=="奖励表","Task vocabulary in instant candidates without a network call");
          await panel.TestIme('a',"jlb",app:"dingtalk.exe");
          Assert(requests==1&&sent.Contains(task.Summary)&&!sent.Contains("样本")&&instruction.Contains("不执行背景"),
            "Only the active task summary is added to ordinary Codex input");
          await panel.TestWrite("帮我跟进一下");
          Assert(requests==2&&sent.Contains(task.Summary)&&sent.EndsWith("帮我跟进一下"),"Bracket commands receive the same context");
          var opt=panel.Get<CheckBox>("WritingShot");
          opt.IsChecked=true;opt.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
          await panel.TestWrite("根据当前画面写一句话",WindowShot.ForTest("excel.exe",()=>true,()=>new byte[]{1}));
          Assert(sent.Contains(task.Summary)&&sent.Contains("Excel")&&instruction.Contains(Writing.VisualInstruction),
            "Writing combines the current task with the selected application screenshot");
          opt.IsChecked=false;opt.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
          await panel.TestIme('g',"jlb",app:"unlisted.exe");
          Assert(!sent.Contains(task.Title)&&!sent.Contains(task.Summary),"Unlisted apps do not receive cross-app context");
          int beforeRetiredRequest=requests;
          var refused=await panel.TestIme('t',"jlb","翻译原文",app:"code.exe");
          Assert(refused.StartsWith("!\t")&&requests==beforeRetiredRequest,"Retired requests cannot upload text or work memory");
          Click("TaskButton");Click("WorkspaceTasks");await Task.Delay(90);Snap("task-memory");
          Click("WorkBack");await Task.Delay(90);Snap("task-choose");
          Click("TaskButton");Click("WorkspaceTasks");
          Box("WorkTitle").Text="战斗闪退排查";Click("WorkNew");
          Assert(book.Snapshot().Pinned&&book.Hint("code.exe").Title=="战斗闪退排查"&&!task.Current(),"New task is pinned and cancels stale snapshots");
          outcome="0|另一个任务|无关的内容不能改变固定任务";
          book.Record("code.exe","随便写一个无关的活动");await book.Update(true);
          Assert(book.Snapshot().Items.Count==2&&book.Hint("code.exe").Summary.Length==0,"Pinned task rejects reassignment");
          var picker=panel.Get<ComboBox>("WorkPicker");
          picker.SelectedIndex=2;
          Assert(book.Snapshot().Active==id&&book.Snapshot().Pinned,"Choose an existing conversation across apps");
          await panel.TestWrite("工作摘要");
          Assert(sent.Contains("游园会")&&!sent.Contains("战斗闪退"),"Only the selected conversation is attached");
          picker.SelectedIndex=0;
          Assert(!book.Snapshot().Pinned&&book.Hint("dingtalk.exe")==null,"Auto mode waits for fresh evidence");
          picker.SelectedIndex=2;
          Click("WorkDelete");Click("WorkDelete");
          Assert(!book.Snapshot().Items.Any(t=>t.Id==id)&&book.Hint("excel.exe")==null,"Deletion removes active context");
          picker.SelectedIndex=1;
          var current=book.Hint("codex.exe");
          book.Apps(new[]{"code.exe"});
          Assert(!current.Current()&&book.Hint("codex.exe")==null&&book.Hint("code.exe")!=null,"Removing an app stops both directions");
          book.Enable(false);
          Assert(book.Hint("code.exe")==null,"Pausing also stops task hints");
          Click("WorkBack");
        }finally{panel.taskBook=previous;}
      }
      var gate=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      using(var waiting=new TaskBook(Path.Combine(folder,"task-delay"),(rules,data,ct)=>gate.Task)){
        waiting.Enable(true);waiting.Record("excel.exe","处理奖励表里的异常记录");
        var pending=waiting.Update(true);
        waiting.Create("另一项工作");
        gate.SetResult("0|旧任务|不应写入");
        await pending;
        Assert(waiting.Snapshot().Items.Count==1&&waiting.Hint("code.exe").Title=="另一项工作","Stale local summary cannot overwrite selection");
      }
    }
    static async Task<int> CheckExampleTaskCodex(){
      // Opt-in integration test. Use only fabricated text, never any input from an installed profile.
      using(var client=new ModelService()){
        client.UseCodex(true);
        var p=ModelProfile.Preset(4);
        var ct=CancellationToken.None;
        var hint=new TaskHint("游园会活动换皮","第 4 期活动的奖励表还缺三张道具图标，需要向美术确认交付时间。",()=>true);
        var result=await client.ExtendedReadings(p,"jlb","",Array.Empty<string>(),false,ct,true,null,"excel.exe",null,"",
          null,null,null,Array.Empty<string>(),task:hint).ConfigureAwait(false);
        Console.WriteLine("jlb = "+string.Join(" / ",result.Best));
        string rules=Writing.Instruction,text="帮我跟进一下，写一句简短的询问";
        hint.Attach(ref rules,ref text);
        var draft=await client.Chat(p,rules,text,250,ct,canSend:hint.Current).ConfigureAwait(false);
        Console.WriteLine(draft);
        return draft.Contains("图标")&&result.Best.FirstOrDefault()=="奖励表"?0:1;
      }
    }
    static async Task<int> CheckRealTaskMemory(){
      using(var client=new ModelService())
      using(var book=new TaskBook(Path.Combine(folder,"test-"+Guid.NewGuid().ToString("N")),async (sys,data,ct)=>{
        string raw=await client.Chat(ModelProfile.Preset(3),sys,data,240,ct,localGrammar:TaskBook.Format).ConfigureAwait(false);
        if(raw.Split('|').Length==3&&!raw.Contains("\n"))Console.WriteLine(raw);return raw;
      })){
        book.Enable(true);
        book.Record("codex.exe","帮我改造游园会活动的界面，根据活动编号切换预制体");
        book.Record("dingtalk.exe","游园会这一期的奖励图标还缺三张，麻烦美术补一下");
        await book.Update(true);
        var a=book.Hint("excel.exe");
        if(a==null){Console.WriteLine(book.Status);return 1;}
        book.Record("code.exe","排查玩家进入战斗时闪退，先收集安卓手机的崩溃日志");
        await book.Update(true);
        var b=book.Hint("codex.exe");
        if(b==null||b.Title==a.Title){Console.WriteLine(book.Status);return 2;}
        book.Record("excel.exe","游园会活动奖励表要对一下，之前少的三张图标现在齐了吗");
        await book.Update(true);
        if(book.Hint("code.exe")?.Title!=a.Title){Console.WriteLine(book.Status);return 3;}
        Console.WriteLine("PASS local cross-app return to original topic");
        book.Select(book.Snapshot().Active);
        book.Record("dingtalk.exe","游园会的预制体还要增加新的奖励特效，具体时间周一再确认");
        await book.Update(true);
        if(book.Hint("code.exe")?.Summary==a.Summary||!book.Hint("code.exe").Summary.Contains("特效"))return 4;
        Console.WriteLine("PASS pinned summary");
        book.Select(null);
        book.Record("dingtalk.exe","今晚想不想一起去吃火锅呀");
        await book.Update(true);
        if(book.Hint("excel.exe")!=null)return 5;
        Console.WriteLine("PASS skip casual chat");
        return 0;
      }
    }
  }
}
#endif
