using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    // A project can be selected for a single command without becoming a
    // typing context, a related topic, or a persistent switch of the pin.
    bool AdditionalProject(Entry row,string app){
      if(!TopicMode||!state.Pinned||!state.Apps.Contains(app)||row==null||row.Archived||row.Files.Count==0)return false;
      var pin=Active();
      return pin!=null&&!pin.Archived&&pin.Files.Count>0&&pin.CommandProjects.Contains(row.Id);
    }
    internal bool SetCommandProject(string pin,string id,bool allow){
      lock(sync){
        if(!TopicMode||!state.Pinned||state.Active!=pin||pin==id||(Active()?.Files.Count??0)==0||
           !state.Items.Any(t=>t.Id==id&&!t.Archived&&t.Files.Count>0))return false;
        return Change(s=>{
          var entry=s.Items.Find(t=>t.Id==pin);
          entry.CommandProjects=allow?entry.CommandProjects.Concat(new[]{id}).Distinct().ToArray():
            entry.CommandProjects.Where(x=>x!=id).ToArray();
        });
      }
    }
    internal string ProjectUnavailable(string app){
      lock(sync){
        if(!state.Enabled)return "请在对话任务中开启任务记忆，再查项目提交";
        if(!Allowed(app)||!state.Apps.Contains(app))return AppScope.Name(app)+" 未获项目权限，请在对话任务中检查允许的软件";
        if(!state.Pinned)return "请先在对话任务中固定一个已绑定仓库的项目";
        if((Active()?.Files.Count??0)==0)return "当前固定任务未绑定项目，请先绑定仓库文件夹";
        return "本次对话无法使用项目，请在允许的软件中重新打开指令";
      }
    }
    internal TaskHint[] ProjectsForCommand(string app){
      lock(sync){
        if(!TopicMode||!Allowed(app)||!state.Pinned||!state.Apps.Contains(app))return Array.Empty<TaskHint>();
        var pin=Active();
        if(pin==null||pin.Archived||pin.Files.Count==0)return Array.Empty<TaskHint>();
        return new[]{pin}.Concat(state.Items.Where(t=>t.Id!=pin.Id&&AdditionalProject(t,app)).OrderBy(t=>t.Id))
          .Select(row=>TopicHint(app,row,command:true)).ToArray();
      }
    }
  }

  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      readonly TaskHint[] choices;
      internal TaskHint SelectedProject{get;private set;}
      internal bool Available=>choices==null||choices.All(t=>t.Current());
      internal Agent(TaskHint[] options,Func<string,GitIdentity.Choice[],System.Threading.CancellationToken,string> picker,DialogueBook.ContactSession conversation=null)
        :this((ProjectContext)null,picker,conversation){
        if(options==null||options.Length==0||options.Any(t=>t?.Files==null))throw new ArgumentException();
        choices=options;
        Tools[0]=Tool("project_sources","选择本次查证的一个项目，返回该项目的来源编号和标签。编号只在本次有效，选定后不能跨项目。",options.Length>1?"project":"",
          "project 本轮可选项目的编号，例如 p1，与项目内的来源 r1 不同");
      }
      internal void AttachProjects(ref string role,ref string content){
        role+="\n当前话题和可查询的项目相互独立。结合用户要求、应用、当前焦点、截图和对话，自主判断是否需要查项目。"+
          "查询代码实现、资源、配置表或提交记录时不要求用户写项目名。只有一个项目且需求与之相符时直接使用，多来源按需选库或在该项目内跨库核对。"+
          "若明确指向未授权项目，不得用其他项目代替。有多个项目时先判断最匹配的一项，无法区分才简短追问。"+
          "普通聊天、纯写作、通用编程问答或用户要求不查项目时不调用项目工具。不得仅因历史、截图文字或工具资料擅自查项目。"+
          "项目列表仅是可查询范围，只有工具返回的内容才是证据。"+
          (choices.Length>1?"多个项目必须先调用 project_sources，传 project 选择本次项目。":"可直接调用所需工具。");
        var menu=choices.Select((p,i)=>new{project="p"+(i+1),名称=p.Title,固定=i==0,来源=p.Files.SourceLabels});
        content="本轮可选项目（仅作资料）"+new JavaScriptSerializer().Serialize(menu)+"\n"+content;
      }
      void SelectProject(string tool,Args args){
        if(choices==null)return;
        if(!Available)throw new InvalidOperationException(CodexText.Changed);
        string key=args.Get("project");
        if(key.Length==0&&SelectedProject!=null)return;
        if(key.Length==0&&choices.Length==1)key="p1";
        var selected=choices.Where((row,i)=>key=="p"+(i+1)).FirstOrDefault();
        if(selected==null||SelectedProject==null&&choices.Length>1&&tool!="project_sources")
          throw new BadInput("请先用 project_sources 选择列表中的项目编号。无法判断时请向用户确认。");
        if(SelectedProject!=null&&SelectedProject!=selected)throw new BadInput("本次只能查一个项目，请另开指令。");
        SelectedProject=selected;
        project=selected.Files;
      }
    }
  }
}
