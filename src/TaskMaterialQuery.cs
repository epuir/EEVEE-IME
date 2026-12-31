using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    // A separate per-pair handle prevents the shared project, topic, and typing
    // catalogs from ever acquiring the private roots, even while pinned.
    static bool IsMaterialId(string id)=>id!=null&&id.StartsWith("materials-",StringComparison.Ordinal);
    readonly SemaphoreSlim materialPrompt=new SemaphoreSlim(1,1);
    static string MaterialId(string parent,string task)=>"materials-"+parent+"-"+task;
    bool IsPinnedPair(string parent,string task)=>state.Pinned&&state.PinnedProject==parent&&state.Active==task;
    bool CanMatch(string app,string parent,string task){
      if(!ContextAllowed||!ProjectApp(app)||!state.Projects.Any(p=>p.Id==parent&&p.AvailableForCommands))return false;
      var row=LinkedTask(state,parent,task);
      return row!=null&&!row.Archived&&ReadableMaterials(row,parent);
    }
    bool CurrentMaterials(string app,string id){
      if(!IsMaterialId(id))return false;
      var parts=id.Split('-');
      return parts.Length==3&&CanMatch(app,parts[1],parts[2])&&
        (IsPinnedPair(parts[1],parts[2])||AutoReadAllowed(parts[1],parts[2]));
    }

    internal TaskHint PinnedMaterials(string app){
      lock(sync){
        if(!state.Pinned||state.PinnedProject==null)return null;
        return ReadableMaterial(app,state.PinnedProject,state.Active);
      }
    }
    TaskHint ReadableMaterial(string app,string projectId,string taskId){
        string id=MaterialId(projectId,taskId);
        if(!CurrentMaterials(app,id))return null;
        var row=state.Items.Find(t=>t.Id==taskId);
        var parent=state.Projects.Find(p=>p.Id==projectId);
        var sources=row.Materials.Where(m=>m.ProjectId==parent.Id&&(!m.Website||m.Captured>0)).ToArray();
        if(sources.Length==0)return null;
        long generation=revision;
        bool Current(){lock(sync)return CurrentMaterials(app,id)&&generation==revision;}
        byte[] Picture(string material,string picture){
          if(!Current())return null;
          var jpeg=LoadTaskPicture(parent.Id,row.Id,material,picture);
          return Current()?jpeg:null;
        }
        TaskBrief Brief(string material,long captured){
          // Permission to generate a summary never grants access to it.
          if(!Current())return null;
          var brief=ReadBrief(parent.Id,row.Id,material,captured);
          return Current()?brief:null;
        }
        bool pinned=IsPinnedPair(projectId,taskId);
        return new TaskHint(parent.Title+(pinned?" / 固定子任务 ":" / 子任务 ")+row.Title,"",Current,new ProjectContext(sources,Picture,Brief),id,
          ProjectHistoryApps(app)){ProjectPreferred=pinned||row==Active(),MaterialPinned=pinned,MaterialTask=row.Id,MaterialParent=parent.Id};
    }

    // Only called for an explicit AI command. The routing model sees names,
    // not paths, URLs, excerpts, picture counts or even a pending file handle.
    internal TaskHint[] CommandMaterials(string app,Func<string,string,Func<bool>,CancellationToken,bool> confirm){
      lock(sync){
        if(!ContextAllowed||!ProjectApp(app))return Array.Empty<TaskHint>();
        var pinned=PinnedMaterials(app);
        long generation=revision;
        TaskHint Candidate(Entry row,Entry parent){
          string task=row.Id,project=parent.Id;
          if(pinned!=null&&pinned.MaterialTask==task&&pinned.MaterialParent==project)return pinned;
          bool Current(){lock(sync)return CanMatch(app,project,task)&&generation==revision;}
          TaskHint Unlock(CancellationToken token){
            token.ThrowIfCancellationRequested();
            if(!Current())throw new InvalidOperationException(ModelFailure.Changed);
            if(!AutoReadAllowed(project,task)){
              // Concurrent command windows may request the same permission.
              // Never hold sync while awaiting the user or another command.
              materialPrompt.Wait(token);
              try{
                if(!Current())throw new InvalidOperationException(ModelFailure.Changed);
                if(!AutoReadAllowed(project,task)){
                  if(confirm==null||!confirm(parent.Title,row.Title,Current,token))return null;
                  token.ThrowIfCancellationRequested();
                  if(!SetAutoRead(project,task,true,()=>!token.IsCancellationRequested&&Current()))return null;
                }
              }finally{materialPrompt.Release();}
            }
            lock(sync)return Current()?ReadableMaterial(app,project,task):null;
          }
          return new TaskHint(parent.Title+" / 子任务 "+row.Title,"",Current,null,MaterialId(project,task)){
            MaterialTask=task,MaterialParent=project,ProjectPreferred=row==Active(),UnlockMaterial=Unlock};
        }
        return (from row in state.Items where !row.Archived&&row.Materials.Count>0
          from id in row.Materials.Select(m=>m.ProjectId).Distinct()
          join parent in state.Projects on id equals parent.Id where CanMatch(app,parent.Id,row.Id)
          orderby IsPinnedPair(parent.Id,row.Id) descending,row.Id==state.Active descending,row.Last descending
          select Candidate(row,parent)).ToArray();
      }
    }
  }

  internal sealed partial class ProjectContext {
    sealed class PageExcerpt {
      internal string Label,Captured,Body;
      internal int PictureCount;
      internal Func<int,byte[]> Picture;
      internal Func<TaskBrief> Brief;
    }
    readonly PageExcerpt[] pages=Array.Empty<PageExcerpt>();
    bool HasPagePictures=>pages.Any(p=>p.PictureCount>0);
    internal string[] MaterialKinds=>new[]{links.Length>0?"子任务本地资料":null,pages.Length>0?"已确认网页快照":null,
        HasPagePictures?"已保存图片 "+pages.Sum(p=>p.PictureCount)+" 张":null}
      .Where(k=>k!=null).ToArray();

    internal ProjectContext(TaskMaterial[] sources,Func<string,string,byte[]> load,Func<string,long,TaskBrief> brief):this(sources.Where(m=>!m.Website)
      .Select(m=>new ProjectLink{Path=m.Path,Folder=m.Folder})){
      // Do not pass a bookmark URL, query string, default host, or browser
      // profile to the agent. Keep only reviewed text behind a read tool.
      pages=sources.Where(m=>m.Website&&m.Captured>0).Select((m,i)=>new PageExcerpt{
        Label=m.Label==new Uri(m.Path).Host?"网页 "+(i+1):m.Label,
        Captured=new DateTime(m.Captured,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
        Body=m.Snapshot,PictureCount=m.Pictures.Length,Picture=index=>load(m.Id,m.Pictures[index]),
        Brief=()=>brief(m.Id,m.Captured)
      }).ToArray();
    }

    internal sealed partial class Agent {
      // Never preload pixels in a prompt or text search. A model must first
      // list the current project's sources and then request one exact index.
      readonly HashSet<string> sentPictures=new HashSet<string>();
      object ReadTaskPicture(Args args,out byte[] jpeg){
        string key=args.Get("page",true);
        int index=args.Number("index");
        var page=project.pages.Where((p,i)=>Handle("w",i+1)==key).FirstOrDefault();
        if(!scope.SourcesIssued||SelectedProject?.MaterialTask==null||page==null||index<1||index>page.PictureCount)
          throw new BadInput("请先用 project_sources 查询当前子任务，按返回的网页编号和图片序号读取。");
        string entry=key+"-"+index;
        if(sentPictures.Contains(entry))throw new BadInput("此图已在本轮提供，请直接参考。");
        if(sentPictures.Count>=TaskMaterial.MaxPictures)throw new BadInput("本轮已达图片读取上限，请缩小范围。");
        jpeg=page.Picture(index-1);
        if(jpeg==null||jpeg.Length==0||jpeg.Length>AttachedPicture.MaxBytes)
          throw new BadInput("该图片不可用，请重新打开绑定页并保存快照。");
        sentPictures.Add(entry);
        Note(page.Label,"快照图 "+index);
        return new{page=key,label=page.Label,captured=page.Captured,index};
      }
      // Only send the requested summary. Keep original text and pixels
      // behind their existing tools and suggestions out of name evidence.
      static string PageText(string body)=>string.Join("\n",(body??"").Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries)
        .Where(line=>!ProjectDocuments.SensitivePageLine(line)));
      object ReadTaskBrief(Args args,out string[] names){
        names=null;
        string key=args.Get("page",true);
        var page=project.pages.Where((p,i)=>Handle("w",i+1)==key).FirstOrDefault();
        if(!scope.SourcesIssued||SelectedProject?.MaterialTask==null||page==null)
          throw new BadInput("请先用 project_sources 查询当前子任务，使用返回的网页编号。");
        var brief=page.Brief();
        if(brief==null)throw new BadInput("该快照暂无可用摘要，请按需用 read_task_page 核对原文。");
        var text=PageText(page.Body);
        var people=brief.People.Where(p=>CommandChoice.Clean(p.Name,48)&&!ProjectDocuments.SensitivePageLine(p.Name)&&text.Contains(p.Name))
          .Select(p=>new{name=p.Name,note=PageText(p.Note)}).ToArray();
        names=people.Select(p=>p.name).ToArray();
        Note(page.Label,"快照摘要 "+page.Captured);
        return new{page=key,label=page.Label,captured=page.Captured,kind="AI 快照摘要",
          summarized=new DateTime(brief.Created,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
          imagesAnalyzed=brief.ImageCount,goal=PageText(brief.Goal),progress=PageText(brief.Progress),people,
          openQuestions=PageText(brief.Risks),suggestions=PageText(brief.Next)};
      }
      object ReadTaskPage(Args args){
        string key=args.Get("page",true),term=args.Get("text");
        var page=project.pages.Where((p,i)=>Handle("w",i+1)==key).FirstOrDefault();
        if(page==null)throw new BadInput("请用当前子任务 project_sources 返回的网页编号。");
        // Filter whole lines before slicing to avoid exposing the tail of a
        // sensitive field at a page boundary. Offsets refer to filtered text.
        var body=PageText(page.Body);
        int start=args.Number("offset");
        if(start>body.Length||start<body.Length&&char.IsLowSurrogate(body[start]))throw new BadInput("无效的正文位置。");
        if(term.Length>0){
          int match=body.IndexOf(term,start,StringComparison.OrdinalIgnoreCase);
          if(match<0)return new{page=key,found=false};
          start=Math.Max(start,match-300);
          if(char.IsLowSurrogate(body[start]))start--;
        }
        int end=Math.Min(body.Length,start+1500);
        if(end<body.Length&&char.IsLowSurrogate(body[end]))end--;
        string text=body.Substring(start,end-start);
        if(text.Length>0){
          Note(page.Label,"网页快照 "+page.Captured);
          scope.ChoiceEvidence.Add(text);
        }
        return new{page=key,label=page.Label,captured=page.Captured,pictures=page.PictureCount,text,next=end<body.Length?(int?)end:null};
      }
    }
  }
}
