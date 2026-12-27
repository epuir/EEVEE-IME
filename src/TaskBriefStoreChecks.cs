#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckTaskBriefStore(){
      string dir=Path.Combine(folder,"snapshot-briefs");
      string index=Path.Combine(dir,TaskBook.FileName);
      string a,b,task,first,second;
      long original,other;
      string FileFor(string id)=>Directory.GetFiles(dir,"task-brief-"+id+"-*.dat").Single();
      TaskBrief Sample(string goal)=>new TaskBrief{
        Goal=goal,Progress="已建立测试计划",Next="核对测试结果",Risks="等待验收反馈",
        Created=DateTime.UtcNow.Ticks,ImageCount=0,People=Array.Empty<TaskBriefPerson>()};
      var summary=Sample("校对活动试运行结果");
      using(var book=new TaskBook(dir,null)){
        a=book.CreateProject("活动甲");b=book.CreateProject("活动乙");
        book.CreateProjectTask(a,"活动试运行");
        task=book.Snapshot().Items.Single().Id;
        book.SetCommandProject(task,b,true);
        foreach(var p in new[]{a,b})book.BindTaskWebsite(p,task,"测试单","https://example.org/plan");
        var materials=book.Snapshot().Items.Single().Materials;
        first=materials.Single(m=>m.ProjectId==a).Id;
        second=materials.Single(m=>m.ProjectId==b).Id;
        Assert(!book.SetBriefAllowed(a,task,true)&&book.SaveTaskSnapshot(a,task,first,"甲的记录")&&
          book.SaveTaskSnapshot(b,task,second,"乙的记录")&&book.SetBriefAllowed(a,task,true)&&
          !book.BriefAllowed(b,task)&&!book.AutoReadAllowed(a,task),
          "Task brief: a link alone grants nothing, auto summary and command consent are independent");
        materials=book.Snapshot().Items.Single().Materials;
        original=materials.Single(m=>m.ProjectId==a).Captured;
        other=materials.Single(m=>m.ProjectId==b).Captured;
        var data=File.ReadAllBytes(index);
        Assert(book.BriefCurrent(a,task,first,original)&&book.SaveBrief(a,task,first,original,summary)&&
          book.SaveBrief(b,task,second,other,Sample("另一份活动"))&&!book.BriefAllowed(b,task)&&
          data.SequenceEqual(File.ReadAllBytes(index))&&!Encoding.UTF8.GetString(File.ReadAllBytes(FileFor(first))).Contains(summary.Goal),
          "Task brief: encrypted single-use and automatic writes never change the primary index");
      }
      using(var book=new TaskBook(dir,null)){
        var pathA=FileFor(first);
        var pathB=FileFor(second);
        Assert(book.BriefAllowed(a,task)&&book.ReadBrief(a,task,first,original)?.Goal==summary.Goal&&
          book.ReadBrief(b,task,first,original)==null&&book.ReadBrief(a,task,first,original+1)==null&&
          book.ReadBrief(a,a,first,original)==null&&book.ReadBrief(a,task,"../"+first,original)==null,
          "Task brief: persisted consent and exact project, task, material and capture bindings");
        var old=File.ReadAllBytes(pathB);
        File.Copy(pathA,pathB,true);
        Assert(book.ReadBrief(b,task,second,other)==null,"Task brief: swapped encrypted summaries cannot be read");
        File.WriteAllBytes(pathB,old);
        int checks=0;
        Assert(!book.SaveBrief(a,task,first,original,Sample("已取消"),()=>++checks==1)&&
          book.ReadBrief(a,task,first,original)?.Goal==summary.Goal,"Task brief: cancellation at publish preserves prior summary");
        using(var staleGrant=new TaskBook(dir,null)){
          Assert(book.SetAutoRead(a,task,true)&&book.SetBriefAllowed(a,task,false)&&book.AutoReadAllowed(a,task)&&
            !book.BriefAllowed(a,task)&&!staleGrant.BriefAllowed(a,task)&&book.ReadBrief(a,task,first,original)?.Goal==summary.Goal&&
            book.SetBriefAllowed(a,task,true)&&book.EnableProject(a,false)&&!book.BriefAllowed(a,task)&&
            !book.BriefCurrent(a,task,first,original)&&book.EnableProject(a,true),
            "Task brief: revoke and pause control automatic generation separately from local viewing and commands");
        }
        using(var stale=new TaskBook(dir,null)){
          using(var held=new FileStream(pathA,FileMode.Open,FileAccess.Read,FileShare.Read)){
            Assert(!book.SaveBrief(a,task,first,original,Sample("不可写"))&&
              book.ReadBrief(a,task,first,original)?.Goal==summary.Goal&&
              book.SaveTaskSnapshot(a,task,first,"替换后的记录")&&book.ReadBrief(a,task,first,original)==null,
              "Task brief: locked summary cannot block recapture or replace the prior summary on failure");
          }
          long latest=book.Snapshot().Items.Single().Materials.Single(m=>m.Id==first).Captured;
          var data=File.ReadAllBytes(index);
          Assert(latest!=original&&!stale.BriefCurrent(a,task,first,original)&&stale.ReadBrief(a,task,first,original)==null&&
            !stale.SaveBrief(a,task,first,original,summary)&&!stale.SetBriefAllowed(a,task,false)&&
            data.SequenceEqual(File.ReadAllBytes(index))&&book.BriefAllowed(a,task)&&
            book.ReadBrief(a,task,first,latest)==null&&book.SaveBrief(a,task,first,latest,summary),
            "Task brief: delayed second instance cannot overwrite a refreshed snapshot or main index");
        }
        Assert(book.SaveTaskSnapshot(a,task,first,"")&&!book.BriefAllowed(a,task)&&!File.Exists(pathA)&&
          Directory.GetFiles(dir,"task-brief-"+first+"-*.dat").Length==0&&File.Exists(pathB),
          "Task brief: clearing the last capture revokes consent and retries obsolete files for this pair only");
        Assert(book.SetCommandProject(task,b,false)&&!File.Exists(pathB),
          "Task brief: unlink removes the corresponding encrypted summary");
        Assert(book.SaveTaskSnapshot(a,task,first,"最后一份")&&book.SaveBrief(a,task,first,
          book.Snapshot().Items.Single().Materials.Single().Captured,summary)&&book.Delete(task)&&
          !Directory.GetFiles(dir,"task-brief-*.dat").Any(),"Task brief: task deletion collects remaining summaries");
      }
    }
  }
}
#endif
