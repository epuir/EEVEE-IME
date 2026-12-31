using System;
using System.Linq;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    abstract class LibraryItem {
      internal readonly string ProjectId;
      public string Title {get;}
      protected LibraryItem(string projectId,string title){ProjectId=projectId;Title=title;}
    }
    sealed class LibrarySource:LibraryItem {
      public string FullPath {get;}
      public bool IsFolder {get;}
      public LibrarySource(string projectId,ProjectLink file):base(projectId,file.Source){
        FullPath=file.Path;
        IsFolder=file.Folder;
      }
    }
    sealed class LibraryMaterial:LibraryItem {
      internal readonly string TaskId,MaterialId;
      internal readonly long CaptureTime;
      public string ViewCaption {get;set;}="查看快照";
      public string Location {get;}
      public string Kind {get;}
      public string Stamp {get;}
      public Visibility ShowOpen {get;}
      public Visibility ShowClear {get;}
      public LibraryMaterial(string taskId,TaskMaterial m):base(m.ProjectId,m.Label){
        TaskId=taskId;MaterialId=m.Id;Location=m.Path;CaptureTime=m.Captured;
        Kind=m.Website?"网页":m.Folder?"文件夹":"文件";
        ShowOpen=m.Website?Visibility.Visible:Visibility.Collapsed;
        ShowClear=m.Captured>0?Visibility.Visible:Visibility.Collapsed;
        Stamp=!m.Website?"":m.Captured==0?"仅链接":"快照 · "+(m.Pictures.Length>0?m.Pictures.Length+" 张图 · ":"仅文字 · ")+
          new DateTime(m.Captured,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm");
      }
    }
    sealed class LibraryTask:LibraryItem {
      internal readonly string TaskId;
      public string Badge {get;}
      public string OpenLabel {get;}
      public string LinkLabel {get;}
      public string ReadStatus {get;}
      public Visibility ShowRead {get;}
      public Visibility ShowRevoke {get;}
      public LibraryMaterial[] Materials {get;}
      public LibraryTask(string projectId,TaskBook.State s,TaskBook.Entry task):base(projectId,task.Title){
        TaskId=task.Id;
        Materials=task.Materials.Where(m=>m.ProjectId==projectId).Select(m=>new LibraryMaterial(task.Id,m)).ToArray();
        bool auto=task.SuggestedProjects.Contains(projectId)&&!task.CommandProjects.Contains(projectId);
        bool pinned=s.Pinned&&s.Active==task.Id&&s.PinnedProject==projectId;
        bool granted=task.AutoReadProjects.Contains(projectId);
        bool paused=task.Archived||!s.ProjectAccess||!s.Projects.Any(p=>p.Id==projectId&&p.AvailableForCommands);
        ShowRead=TaskBook.ReadableMaterials(task,projectId)?Visibility.Visible:Visibility.Collapsed;
        ShowRevoke=granted?Visibility.Visible:Visibility.Collapsed;
        ReadStatus=paused?(granted?"已授权，查询已暂停":"查询已暂停"):
          granted?"已允许 AI 指令自动读取":pinned?"已固定，AI 指令可按需读取":"首次自动读取前会询问";
        Badge=string.Join(" · ",new[]{auto?"自动关联":null,task.Archived?"已归档":pinned?"已固定":null}.Where(x=>x!=null));
        OpenLabel=pinned?"打开":"打开并固定";
        LinkLabel=auto?"转为手动关联":"关联";
      }
    }
    static bool Linked(TaskBook.Entry task,string id)=>task.CommandProjects.Contains(id)||task.SuggestedProjects.Contains(id);
    sealed class LibraryCard:LibraryItem {
      public bool Allowed {get;}
      public string Status {get;}
      public LibrarySource[] Sources {get;}
      public LibraryTask[] Tasks {get;}
      public string SourceCount=>"资料  ·  "+Sources.Length+" / "+TaskBook.MaxLinks;
      public string TaskCount=>"子任务  ·  "+Tasks.Length;
      public string GitCaption {get;}
      public Visibility ShowStatus=>string.IsNullOrEmpty(Status)?Visibility.Collapsed:Visibility.Visible;
      public Visibility ShowGit=>GitCaption==null?Visibility.Collapsed:Visibility.Visible;
      public Visibility ShowRefresh=>Sources.Length==0?Visibility.Collapsed:Visibility.Visible;
      public LibraryCard(TaskBook.State s,TaskBook.Entry row,string status):base(row.Id,row.Title){
        Allowed=row.AvailableForCommands;
        Status=status;
        Sources=row.Files.Select(f=>new LibrarySource(row.Id,f)).ToArray();
        Tasks=s.Items.Where(t=>Linked(t,row.Id)).Select(t=>new LibraryTask(row.Id,s,t)).ToArray();
        if(row.Files.Any(f=>f.Folder)||row.GitNames.Count!=0)GitCaption="Git 账号 · "+row.GitNames.Count;
      }
    }
    LibraryCard CreateLibraryCard(TaskBook.State s,TaskBook.Entry row){
      string status=!s.ProjectAccess?"项目查询已暂停":!row.AvailableForCommands?"此项目已停用":
        row.Files.Count==0?null:!taskBook.ProjectReady?"请先配置模型并检查项目授权":!s.ProjectAllApps&&!s.Apps.Except(s.Excluded).Any()?"请先设置使用权限":
        taskBook.ProjectReportFor(row.Id);
      var card=new LibraryCard(s,row,status);
      foreach(var m in card.Tasks.SelectMany(t=>t.Materials).Where(m=>m.CaptureTime>0)){
        if(briefJobs.TryGetValue(m.MaterialId,out var job)&&job.Captured==m.CaptureTime)
          m.ViewCaption=job.Error==null?"总结中…":"查看快照";
        else if(taskBook.HasBrief(m.MaterialId,m.CaptureTime))m.ViewCaption="任务概览";
      }
      return card;
    }
  }
}
