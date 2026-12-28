using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // Each request owns its server session. No model, writing or task-memory
  // channel receives the tool catalog, credentials or results.
  internal sealed class ExternalTasks {
    internal string User="",UserId="";
    internal List<ExternalRow> Rows;
    internal ExternalProfile Binding;
    internal bool WithDetails=>Binding?.DetailTool.Length>0;

    // A few common phrases are shortcuts to local filters. Do not pass a
    // recognized question to the server as a literal search term.
    internal static (bool Mine,int Due) Filters(string input){
      var text=Regex.Replace(input.Trim().TrimEnd('？','?','。'),@"\s*(?:需求单?|缺陷|Bug|迭代)$","任务",RegexOptions.IgnoreCase);
      var match=Regex.Match(text,@"^(?:帮我|请)?(?:查一下|看看|查查|查看|显示|列出)?(?<mine>我的?|分配给我的)?"+
        @"(?:有哪些|有什么)?(?<when>今天|本周|这周|已过截止日)?(?:有哪些|有什么)?(?:到期|截止)?的?(?:任务单|任务|工作)?$");
      if(!match.Success||text=="我")return (false,0);
      var when=match.Groups["when"].Value;
      return (match.Groups["mine"].Success,when==""?0:when=="今天"?1:when=="已过截止日"?3:2);
    }
    static string Normal(string name)=>Regex.Replace(name.ToLowerInvariant(),@"[_.-]","");
    internal static bool MyList(string name)=>new[]{"mytasks","listmytasks","getmytasks"}.Contains(Normal(name));
    internal static ExternalTool Suggest(IEnumerable<ExternalTool> tools,string role){
      string[] choices=role=="User"?new[]{"currentuser","getcurrentuser","whoami","getme","me","getmyprofile"}:
        role=="List"?new[]{"listmytasks","mytasks","listtasks","searchtasks","listissues","searchissues","listworkitems","searchworkitems","listtickets","searchtickets","listdefects","searchdefects","listrequirements","searchrequirements","gettasks"}:
        new[]{"gettask","gettaskdetail","getissue","getworkitem","getticket","getdefect","getrequirement","readtask"};
      var available=tools.Where(t=>t.ReadOnly).ToLookup(t=>Normal(t.Name));
      return choices.Select(key=>available[key].FirstOrDefault()).FirstOrDefault(t=>t!=null);
    }

    internal static void Validate(ExternalProfile p){
      ExternalMcp.Validate(p.Endpoint,p.Secret);
      if(p.Name.Length==0)throw new InvalidOperationException("请填写连接名称。");
      if(p.ListTool.Length==0)throw new InvalidOperationException("请选择读取任务列表的工具。");
      ExternalMapping.Validate(p.Mapping,p.UserArgs,p.ListArgs,p.DetailArgs);
      var detail=ExternalMapping.Parameters(p.DetailArgs);
      if(p.DetailTool!=""&&!detail.Contains("id"))
        throw new InvalidOperationException("详情工具需要用 {id} 或 {id:int} 指定选中的任务。也可以不启用详情工具。");
      if(p.UserTool==""&&(ExternalMapping.Parameters(p.ListArgs).Contains("userId")||detail.Contains("userId")))
        throw new InvalidOperationException("使用 {userId} 时请先选择当前用户工具。");
    }

    static ExternalTool Require(List<ExternalTool> tools,string name)=>
      tools.Find(t=>t.ReadOnly&&t.Name==name)??throw new InvalidOperationException("查询工具已变更或不再可用，请在设置中重新测试连接。");

    internal static async Task<ExternalTasks> Fetch(ExternalMcp client,ExternalProfile p,string input,CancellationToken ct){
      var tools=await client.Discover(ct).ConfigureAwait(false);
      bool auto=p.AutoLists.Length!=0;
      if(auto)p=ExternalCatalog.Resolve(p,tools,p.ListTool);
      Validate(p);
      var list=Require(tools,p.ListTool);
      var result=new ExternalTasks{Binding=p};
      if(p.UserTool!=""){
        var user=await client.Read(Require(tools,p.UserTool),ExternalMapping.Arguments(p.UserArgs,"",null,null),ct).ConfigureAwait(false);
        result.User=ExternalMapping.User(user);
        result.UserId=ExternalMapping.UserId(user);
      }
      bool remote=ExternalMapping.Parameters(p.ListArgs).Contains("query");
      var args=auto?ExternalMapping.AutoListArguments(list.Schema,p.ListArgs,remote?input:"",result.UserId):
        ExternalMapping.Arguments(p.ListArgs,remote?input:"",null,result.UserId);
      var response=await client.Read(list,args,ct).ConfigureAwait(false);
      result.Rows=ExternalMapping.Rows(response,p.Mapping);
      if(!remote&&input!="")
        result.Rows=result.Rows.Where(r=>new[]{r.Id,r.DisplayId,r.Title,r.Assignee,r.Status,r.Priority,r.Body}
          .Any(value=>value.IndexOf(input,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
      return result;
    }

    internal async Task<ExternalRow> Detail(ExternalMcp client,ExternalRow selected,CancellationToken ct){
      if(!WithDetails||!Rows.Contains(selected)||selected.Id=="")
        throw new InvalidOperationException("当前记录不可读取详情。");
      var tools=await client.Discover(ct).ConfigureAwait(false);
      var p=Binding;
      bool auto=p.AutoLists.Length!=0;
      if(auto){
        p=ExternalCatalog.Resolve(p,tools,p.ListTool);
        if(p.DetailTool!=Binding.DetailTool)throw new InvalidOperationException("详情工具已变更，请重新查询列表。");
      }
      Validate(p);
      var tool=Require(tools,p.DetailTool);
      var args=ExternalMapping.Arguments(p.DetailArgs,"",auto?ExternalMapping.DetailId(p.DetailArgs,selected):selected.Id,UserId);
      var data=await client.Read(tool,args,ct).ConfigureAwait(false);
      var rows=ExternalMapping.Rows(data,p.Mapping);
      if(rows.Count!=1||rows[0].Id!=""&&rows[0].Id!=selected.Id&&
        !(auto&&selected.DisplayId!=""&&rows[0].DisplayId==selected.DisplayId&&
          (selected.Id==selected.DisplayId||rows[0].Id==rows[0].DisplayId)))
        throw new InvalidOperationException("未返回唯一匹配的任务，请检查详情工具和编号映射。");
      return rows[0];
    }

    internal bool CanFilterMine=>Rows.Any(row=>UserId!=""&&row.AssigneeId!=""||User!=""&&row.Assignee!="");
    internal bool Mine(ExternalRow row)=>UserId!=""&&row.AssigneeId!=""?
      UserId==row.AssigneeId:User!=""&&User==row.Assignee;
    internal static bool MatchesDue(string date,int filter,DateTime today){
      if(filter<=0)return true;
      if(!DateTime.TryParse(date,CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out var value))return false;
      var monday=today.Date.AddDays(-(((int)today.DayOfWeek+6)%7));
      return filter==1?value.Date==today.Date:filter==2?value.Date>=monday&&value.Date<monday.AddDays(7):value.Date<today.Date;
    }
  }

  internal sealed class ExternalListItem {
    internal readonly ExternalRow Row;
    internal ExternalListItem(ExternalRow row){Row=row;}
    public string Title=>Row.Title.Replace('\n',' ').Replace('\r',' ');
    public string Caption=>Join(Row.Number,Row.Status,Row.Priority,Row.Assignee);
    internal static string Join(params string[] values)=>string.Join("  ·  ",values.Where(v=>!string.IsNullOrWhiteSpace(v)));
  }
}
