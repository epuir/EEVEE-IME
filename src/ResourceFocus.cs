using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      bool resourceFocus;
      sealed partial class ProjectState {internal bool FocusIssued;}

      // Pair public routing handles, never filenames, raw snapshots or task IDs.
      // The permission check is deferred until the model chooses a related task.
      internal void EnableResourceFocus(ref string role,ref string input){
        if(choices==null)return;
        var pairs=choices.Select((c,i)=>new{child=c,index=i,parent=c.MaterialTask==null?-1:
          Array.FindIndex(choices,p=>p.MaterialTask==null&&p.Id==c.MaterialParent)})
          .Where(pair=>pair.parent>=0).Select(pair=>new{
            project="p"+(pair.parent+1),focus="p"+(pair.index+1),
            priority=pair.child.MaterialPinned?"已固定":pair.child.ProjectPreferred?"当前匹配":"备选"
          }).ToArray();
        if(pairs.Length==0)return;
        resourceFocus=true;
        Tools[0]=SourceTool(true);
        role+="\n仅限项目资源或文件搜索。只说活动、模块等宽泛名称时，先比较本次意图与子任务。"+
          "若有同一功能的明确子任务，先调用 project_sources，project 填父项目编号、focus 填子任务编号，一次获取任务目标和项目来源，随后在该项目用 find_files 检索。"+
          "同一功能优先已固定、当前匹配的任务；没有固定时也可按名称和语义匹配。多个同样相关且会改变首选时先澄清，不逐个读取。"+
          "按目标找用户下一步最可能直接编辑的对象，具体交互所在的条目或组件优先于包含它的页面和活动入口。"+
          "只在任务相关且有多个结果时，在最直接相关的一项用途左侧加 ★，放第一行，简介用一句话解释与任务的关系。"+
          "本次明确指定了别的对象、已给排序或要求忽略任务时，不传 focus、不标星。人员搜索、写作、普通问答均不使用 focus。";
        input="资源搜索可用的父项目和子任务编号（仅供匹配）"+new JavaScriptSerializer().Serialize(pairs)+"\n"+input;
      }

      void ValidateFocus(Args args){
        string key=args.Get("focus",true),id=args.Get("project",true);
        var parent=choices?.Where((c,i)=>id=="p"+(i+1)).FirstOrDefault();
        if(!resourceFocus||parent==null||parent.MaterialTask!=null||args.Get("mode")!=""||
          !choices.Where((c,i)=>key=="p"+(i+1)).Any(c=>c.MaterialTask!=null&&c.MaterialParent==parent.Id))
          throw new BadInput("请用同一项目下的父项目和子任务编号，不可跨项目借用任务。");
      }
      object ResourceFocus(Args args,CancellationToken ct){
        string key=args.Get("focus",true);
        var parent=SelectedProject;
        // Follow the normal first-read dialog, revocation and single-task
        // rules, then return to the project for catalog verification.
        try{
          SelectProject("project_sources",new Args(new Dictionary<string,object>{{"project",key}}),ct);
          var task=SelectedProject;
          if(!task.Current()||!parent.Current())throw new InvalidOperationException(ModelFailure.Changed);
          var goals=project.pages.OrderByDescending(p=>p.Captured).Select(p=>new{p.Captured,brief=p.Brief()})
            .Where(p=>p.brief!=null).Take(3).Select(p=>new{captured=p.Captured,
              goal=PageText(p.brief.Goal),progress=PageText(p.brief.Progress)}).ToArray();
          ct.ThrowIfCancellationRequested();
          if(!task.Current()||!parent.Current())throw new InvalidOperationException(ModelFailure.Changed);
          Note(task.Title,goals.Length==0?"资源检索目标":"任务目标与进展");
          ActivateProject(parent);
          usedProject=true;
          return new{focus=key,task=task.Title,goals,sources=Sources(),
            scope="当前仍在父项目。任务内容仅供判断用途，不证明资源存在。用 find_files 核对实际文件。"};
        }finally{if(SelectedProject!=parent)ActivateProject(parent);}
      }

      internal bool HasLookupFocus()=>resourceFocus&&SelectedProject!=null&&
        (scope.FocusIssued||visited.Any(v=>v.Key.MaterialParent==SelectedProject.Id&&v.Value.MaterialRead));

      // Reading a brief last must not make validation look for project assets
      // inside the task's private snapshot. Only reuse an already searched
      // catalog in the same authorized family.
      void RestoreLookupCatalog(){
        if(!resourceFocus||SelectedProject?.MaterialTask==null||scope.Catalog!=null)return;
        var parent=visited.FirstOrDefault(v=>v.Key.Id==SelectedProject.MaterialParent&&v.Value.Catalog!=null);
        if(parent.Key!=null&&parent.Key.Current())ActivateProject(parent.Key);
      }
    }
  }
}
