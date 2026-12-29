using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  // Resolve identity, scope and pagination before constructing any model input.
  // Only the six presentation fields below can cross that boundary.
  internal sealed class ExternalReport {
    internal string Json="",Local="";
    internal bool HasItems;
    const string Incomplete="列表分页信息不完整，无法确认总数。请在「外部连接」中核对列表。";
    const string UnknownOwner="列表缺少可核对的负责人信息，请在「外部连接」中查看。";
    const string Ambiguous="发现同名负责人，无法确定要查询的是哪一位。请在「外部连接」中核对。";
    static ExternalReport Notice(string text)=>new ExternalReport{Local=text};
    sealed class Stop:Exception {internal Stop(string text):base(text){}}
    sealed class Owner {internal string Id="",Name="";}
    sealed class Entry {
      internal string Kind;
      internal ExternalRow Row;
      internal List<Owner> People;
      internal bool Mine,Open;
    }
    static object Field(Map map,params string[] keys){
      if(map==null)return null;
      foreach(var key in keys)if(map.TryGetValue(key,out var value)&&value!=null)return value;
      foreach(var pair in map)
        if(pair.Value!=null&&pair.Key.Length<64&&keys.Contains(pair.Key.Replace("_",""),StringComparer.OrdinalIgnoreCase))return pair.Value;
      return null;
    }
    static string Scalar(object value)=>value is string||value is int||value is long||value is decimal?
      Convert.ToString(value,CultureInfo.InvariantCulture).Trim():"";
    static string Label(object value)=>value is Map item?
      Scalar(Field(item,"name","displayName","label","text","title","value","state")):Scalar(value);
    static Owner Identity(object item)=>new Owner{Name=ExternalMapping.User(item),Id=ExternalMapping.UserId(item)};
    static List<Owner> People(Map raw,bool requirement){
      // An explicitly unassigned record must not inherit a different role.
      string preferred=requirement?"owner":"assignee";
      if(raw.TryGetValue(preferred,out var primary)&&primary==null&&Field(raw,preferred+"Id",preferred+"Name")==null)
        return new List<Owner>();
      var value=requirement?Field(raw,"owner","owners","assignee","assignees","responsible","assignedTo","负责人"):
        Field(raw,"assignee","assignees","assignedTo","owner","执行者","负责人");
      if(value is IList array){
        if(array.Count>50)throw new Stop(UnknownOwner);
        return array.Cast<object>().Select(Identity).ToList();
      }
      var person=Identity(value);
      var name=Scalar(requirement?Field(raw,"ownerName","assigneeName","responsibleName","assignedToName"):
        Field(raw,"assigneeName","assignedToName","ownerName"));
      var id=Scalar(requirement?Field(raw,"ownerId","assigneeId","responsibleId","assignedToId"):
        Field(raw,"assigneeId","assignedToId","ownerId"));
      if(name!="")person.Name=name;
      if(id!="")person.Id=id;
      if(value==null&&person.Name==""&&person.Id==""&&raw.Keys.Any(k=>new[]{"owner","assignee","ownerId","assigneeId","owners","assignees"}.Contains(k)))
        return new List<Owner>();
      return new List<Owner>{person};
    }
    static Entry Project(Map raw,bool requirement,bool mine,bool open){
      // Do not pass descriptions or internal IDs into Rows. Its general
      // purpose title fallback may deliberately use either in the local UI.
      var status=requirement?Field(raw,"currentStateName","currentState","statusName","status","state","stage","状态"):
        Field(raw,"statusName","status","state","stage","状态");
      var title=Field(raw,"title","summary","subject","name","标题") as string;
      var view=new Map{
        {"title",string.IsNullOrWhiteSpace(title)?"未命名":title},
        {"displayId",Scalar(Field(raw,"displayId","number"))},
        {"status",Label(status)},{"priority",Label(Field(raw,"priorityName","priority","severity","优先级"))},
        {"startAt",Scalar(Field(raw,"startAt","startDate","startTime","startsAt"))},
        {"dueAt",Scalar(Field(raw,"dueAt","dueDate","deadline","endAt","endDate","endsAt"))}
      };
      var row=ExternalMapping.Rows(view,"")[0];
      row.Id=Scalar(Field(raw,"id","requirementId","defectId"));
      var flags=new[]{raw,status as Map}.Where(m=>m!=null);
      if(flags.Any(m=>new[]{"done","completed","closed","isDone","isClosed","isCompleted","isTerminal","isArchived"}
          .Any(k=>true.Equals(Field(m,k))))||Field(raw,"closedAt","completedAt","archivedAt")!=null)return null;
      string state=Regex.Replace(row.Status,@"[\s_-]","").ToLowerInvariant();
      if(Regex.IsMatch(state,@"^(?:closed|resolved|fixed|completed|done|archived|cancelled|canceled|rejected|duplicate|invalid|"+
        @"已?(?:完成|关闭|修复|解决|取消|上线|归档|作废|拒绝|废弃)|无效|重复|无需处理|无需修复|不予解决)$"))return null;
      open|=false.Equals(Field(raw,"isDone"))||Regex.IsMatch(state,@"^(?:open|active|new|pending|assigned|inprogress|todo|reopened|backlog|doing|testing|"+
        @"未(?:开始|完成|关闭|解决|处理)|待(?:办|处理|完成|确认|排期|开发|修复|解决|测试|验证|验收|上线|评审|跟进)|"+
        @"(?:进行|处理|开发|评审|测试|验证|修复|验收|设计|联调)中|新建|已(?:分配|确认|激活|重开)|重新打开)$");
      return new Entry{Kind=requirement?"需求":"Bug",Row=row,People=People(raw,requirement),Mine=mine,Open=open};
    }

    static bool Option(Map fields,string key,string value){
      if(!fields.TryGetValue(key,out var schema)||!(schema is Map field))return false;
      return (!(Field(field,"type") is string type)||type=="string")&&
        (!(Field(field,"enum") is IList values)||values.Contains(value));
    }
    static int Number(object value)=>int.TryParse(Scalar(value),NumberStyles.None,CultureInfo.InvariantCulture,out int n)?n:-1;
    static IList Page(object response,bool requirement,out Map info){
      info=new Map();
      for(int i=0;i<6&&response is Map row;i++){
        foreach(var meta in new[]{row,Field(row,"pagination","pageInfo","page") as Map})
          if(meta!=null)foreach(var pair in meta)info[pair.Key]=pair.Value;
        response=Field(row,requirement?"requirements":"defects","items","rows","records","list","results","nodes","data","result");
      }
      return response as IList??throw new Stop("没有识别到任务列表，请在「外部连接」中检查服务返回的字段。");
    }
    static async Task Load(ExternalMcp client,ExternalTool tool,Owner target,bool self,List<Entry> all,CancellationToken ct){
      bool req=tool.Name=="requirement_list";
      var fields=Field(tool.Schema,"properties") as Map??new Map();
      var args=new Map();
      bool open=Option(fields,"scope","open");
      if(open)args["scope"]="open";
      if(req&&Option(fields,"view","all"))args["view"]="all";
      string role=req?"owned":"assigned";
      bool mine=self&&Option(fields,"mine",role);
      if(mine)args["mine"]=role;
      else if(self&&target.Id!=""&&fields.TryGetValue(req?"ownerId":"assigneeId",out var owner)){
        string type=Scalar(Field(owner as Map,"type"));
        if(type=="string")args[req?"ownerId":"assigneeId"]=target.Id;
        else if(type=="array")args[req?"ownerId":"assigneeId"]=new[]{target.Id};
      }
      int limit=-1;
      if(fields.TryGetValue("limit",out var size)){
        int max=Number(Field(size as Map,"maximum"));
        args["limit"]=limit=max>0?Math.Min(max,200):100;
      }
      if(Field(tool.Schema,"required") is IList required&&required.Cast<string>().Any(key=>!args.ContainsKey(key)))
        throw new Stop("查询还需要其他参数，请在「外部连接」中手动查询。");
      int count=0;
      var seen=new HashSet<string>(StringComparer.Ordinal);
      var identifiers=new HashSet<string>(StringComparer.Ordinal);
      for(int page=0;page<20;page++){
        var response=await client.Read(tool,args,ct).ConfigureAwait(false);
        var items=Page(response,req,out var info);
        count+=items.Count;
        if(count>2000)throw new Stop(Incomplete);
        foreach(var raw in items){
          ct.ThrowIfCancellationRequested();
          if(!(raw is Map record))throw new Stop(Incomplete);
          var id=Scalar(Field(record,"id","defectId","requirementId","displayId"));
          if(id!=""&&!identifiers.Add(id))throw new Stop(Incomplete);
          var entry=Project(record,req,mine,open);
          if(entry!=null)all.Add(entry);
        }
        var next=Field(info,"nextCursor","nextPageCursor");
        var more=Field(info,"hasMore","hasNextPage","hasNext","truncated");
        int total=Number(Field(info,"total","totalCount"));
        if(next==null||next as string==""){
          int sizeHint=Number(Field(info,"pageSize","limit"));
          if(sizeHint<=0)sizeHint=limit;
          bool finished=false.Equals(more)||total==count||info.Keys.Any(k=>k=="nextCursor"||k=="next_cursor");
          if(true.Equals(more)||total>=0&&total!=count||Field(info,"nextPage","nextPageToken")!=null||
             !finished&&(sizeHint>0&&items.Count>=sizeHint||sizeHint<0&&
              new[]{"cursor","page","pageNumber","offset","pageSize"}.Any(fields.ContainsKey)))
            throw new Stop(Incomplete);
          return;
        }
        if(!(next is string cursor)||string.IsNullOrWhiteSpace(cursor)||cursor.Length>4096||!seen.Add(cursor)||!fields.ContainsKey("cursor")||
           false.Equals(more)||items.Count==0)throw new Stop(Incomplete);
        args["cursor"]=cursor;
      }
      throw new Stop(Incomplete);
    }

    static List<Entry> Match(List<Entry> all,Owner target){
      var names=all.SelectMany(t=>t.People).Where(o=>o.Name!=""&&o.Name==target.Name&&o.Id!="")
        .Select(o=>o.Id).Distinct().ToArray();
      if(target.Id==""&&names.Length>1)throw new Stop(Ambiguous);
      var result=new List<Entry>();
      foreach(var item in all){
        bool matches=false;
        foreach(var owner in item.People){
          if(target.Id!=""&&owner.Id!=""){matches|=target.Id==owner.Id;continue;}
          if(target.Name==""||owner.Name==""){
            if(!item.Mine)throw new Stop(UnknownOwner);
            matches=true;
            continue;
          }
          if(owner.Name!=target.Name)continue;
          if(target.Id!=""&&names.Any(other=>other!=target.Id))throw new Stop(Ambiguous);
          matches=true;
        }
        if(!matches)continue;
        if(!item.Open)throw new Stop("部分事项的完成状态不明确，请在「外部连接」中核对。");
        result.Add(item);
      }
      return result;
    }

    static readonly Regex Private=new Regex(@"(?i)(?:[a-z][a-z0-9+.-]{0,24}://|//|www\.|mailto:|[a-z]:\\|\\\\)[^\s<>，。；]+|"+
      @"[a-z0-9._%+-]*@[^\s，。；]+|(?:[a-z0-9-]{1,64}\.)+[a-z]{2,24}\b[^\s，。；]*|(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?|"+
      @"Bearer\s+\S+|(?:token|secret|password|api[_-]?key)\s*[:=]\s*\S+|[A-Za-z0-9_=-]{24,}|[0-9]{11,}|<[^<>]*>|[\p{Cc}\p{Cf}]");
    static string Clean(string text,int max,IEnumerable<string> hidden){
      text=Private.Replace(text," ").Trim();
      foreach(string value in hidden)text=text.Replace(value,"…");
      return text.Length<=max?text:text.Substring(0,char.IsHighSurrogate(text[max-1])?max-1:max)+"…";
    }
    static string Date(string text)=>Regex.IsMatch(text,@"^\d{4}[-/]\d{1,2}[-/]\d{1,2}")&&DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,
      DateTimeStyles.AllowWhiteSpaces,out var date)?date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"";
    static ExternalReport Build(ExternalQuestion q,List<Entry> all,Owner owner){
      var selected=Match(all,owner);
      if(selected.Count==0)return Notice("本次返回的列表中未找到符合条件的未完成事项。"+
        (q.Contact?"如果聊天备注与任务系统的显示名不同，请直接用系统中的姓名查询。":""));
      if(selected.Count>200)throw new Stop("符合条件的事项较多，请分开查询需求和 Bug，或在「外部连接」中查看。");
      var hidden=all.SelectMany(t=>t.People).Concat(new[]{owner}).SelectMany(p=>new[]{p.Id,p.Name})
        .Concat(all.Select(t=>t.Row.Id)).Where(s=>s.Length>=2).Distinct().OrderByDescending(s=>s.Length).ToArray();
      var output=new Map();
      var local=new StringBuilder();
      foreach(var kind in new[]{"需求","Bug"}){
        if(kind=="需求"?!q.Requirements:!q.Bugs)continue;
        var rows=selected.Where(x=>x.Kind==kind).Select(x=>x.Row).ToList();
        var records=new List<Map>();
        output.Add(kind,records);
        local.AppendLine("未完成"+kind+" "+rows.Count+" 项");
        foreach(var row in rows){
          var cell=new Map();
          string number=Regex.IsMatch(row.DisplayId,@"\A(?:[A-Za-z]{1,8}[-_]?)?[0-9]{1,10}\z")?row.DisplayId:"";
          if(number!="")cell.Add("编号",number);
          string title=Clean(row.Title,128,hidden);
          cell.Add("标题",title==""?"未命名":title);
          string status=Clean(row.Status,24,hidden),priority=Clean(row.Priority,16,hidden);
          string start=Date(row.Start),due=Date(row.Due);
          if(status!="")cell.Add("状态",status);
          if(priority!="")cell.Add("优先级",priority);
          if(start!="")cell.Add("开始日期",start);
          if(due!="")cell.Add("截止日期",due);
          records.Add(cell);
          local.AppendLine("• "+string.Join(" · ",cell.Select(v=>v.Key=="编号"?"#"+v.Value:
            v.Key=="截止日期"?"截止 "+v.Value:v.Key=="开始日期"?"开始 "+v.Value:v.Value.ToString())));
        }
      }
      string json=new JavaScriptSerializer().Serialize(output);
      if(json.Length>24000)throw new Stop("符合条件的事项较多，请分开查询需求和 Bug，或在「外部连接」中查看。");
      return new ExternalReport{Json=json,Local=local.ToString().TrimEnd(),HasItems=true};
    }
    internal static async Task<ExternalReport> Query(ExternalMcp client,ExternalQuestion q,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(q==null||!q.Requirements&&!q.Bugs||!q.Self&&string.IsNullOrWhiteSpace(q.Person))
        return Notice("请指定查询对象，例如“我有哪些未完成的需求和 Bug”。");
      try{
        var tools=await client.Discover(ct).ConfigureAwait(false);
        ExternalTool Require(string name)=>tools.Find(t=>t.ReadOnly&&t.Name==name)??
          throw new Stop("所需只读工具不可用，请在「外部连接」中重新测试连接。");
        var lists=new List<ExternalTool>();
        if(q.Requirements)lists.Add(Require("requirement_list"));
        if(q.Bugs)lists.Add(Require("defect_list"));
        var person=q.Self?Identity(await client.Read(Require("current_user"),new Map(),ct).ConfigureAwait(false)):
          new Owner{Name=q.Person.Trim()};
        if(person.Name==""&&person.Id=="")return Notice("没有识别到当前用户，请在「外部连接」中核对账号。");
        var all=new List<Entry>();
        foreach(var tool in lists)await Load(client,tool,person,q.Self,all,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return Build(q,all,person);
      }catch(OperationCanceledException){throw;}
      catch(ExternalMcp.Failure error){return Notice(error.Message);}
      catch(Stop stop){return Notice(stop.Message);}
      catch(Exception){return Notice("暂时无法核对任务，请在「外部连接」中重新查询。");}
    }
  }
}
