using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed class ExternalRow {
    public string Id="",DisplayId="",Title="",Assignee="",AssigneeId="",Status="",Priority="",Start="",Due="",Body="";
    internal string Number=>DisplayId!=""?DisplayId:Id;
  }

  // Mapping is local data. Paths walk JSON objects and arrays only.
  internal static class ExternalMapping {
    const int MaxConfig=32768,MaxRows=500;
    static readonly string[] Fields={"items","id","title","assignee","assigneeId","status","priority","due","body"};
    static readonly string[] NameKeys={"displayName","fullName","name","userName","nickname","login","姓名","名称","用户名"};
    static readonly Regex Placeholder=new Regex(@"\{(id|userId|query)(:int)?\}");
    static InvalidOperationException Invalid(string message)=>new InvalidOperationException(message);
    static Map Parse(string json,string label){
      if(string.IsNullOrWhiteSpace(json))return new Map();
      if(json.Length>MaxConfig)throw Invalid(label+"过长，请简化设置。");
      try{
        var reader=new JavaScriptSerializer{MaxJsonLength=MaxConfig,RecursionLimit=12};
        if(reader.DeserializeObject(json) is Map value)return value;
      }catch(Exception ex) when(ex is ArgumentException||ex is InvalidOperationException||
        ex is FormatException||ex is OverflowException||ex is InvalidCastException){}
      throw Invalid(label+"需要填写 JSON 对象。无需设置时可留空。");
    }
    static Map Paths(string json){
      var paths=Parse(json,"字段映射");
      foreach(var field in paths){
        if(!Fields.Contains(field.Key))throw Invalid("字段映射只支持 "+string.Join("、",Fields)+"。");
        if(!(field.Value is string path)||path.Length>256||path.Split('.').Length>10||
          path.Split('.').Any(part=>string.IsNullOrWhiteSpace(part)||part.Any(char.IsControl)))
          throw Invalid("映射值应为字段名，嵌套字段用点分隔。");
      }
      return paths;
    }
    static object Path(object value,string path){
      foreach(var key in path.Split('.')){
        if(value is Map row)row.TryGetValue(key,out value);
        else if(value is IList items&&int.TryParse(key,NumberStyles.None,CultureInfo.InvariantCulture,out int i)&&i<items.Count)
          value=items[i];
        else return null;
      }
      return value;
    }
    static string Key(string key)=>key.Replace("_","").Replace("-","").ToLowerInvariant();
    static object Find(Map source,params string[] fields){
      foreach(string field in fields)
        if(source.TryGetValue(field,out var value)&&value!=null)return value;
      foreach(var pair in source)
        if(pair.Value!=null&&pair.Key.Length<=64&&fields.Contains(Key(pair.Key),StringComparer.OrdinalIgnoreCase))return pair.Value;
      return null;
    }
    static string Short(string text,int length){
      if(text.Length<=length)return text;
      int end=length-1;
      if(char.IsHighSurrogate(text[end-1]))end--;
      return text.Substring(0,end)+"…";
    }
    static string Text(object value,int max=512,int depth=0){
      if(value==null||depth>4)return "";
      if(value is Map obj)
        return Text(Find(obj,NameKeys)??Find(obj,"label","title","text","value","id","标题","状态"),max,depth+1);
      if(value is IList values)
        return Short(string.Join("、",values.Cast<object>().Take(10)
          .Select(x=>Text(x,max,depth+1)).Where(x=>x.Length!=0)),max);
      if(value is DateTime time)return time.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
      return Short(Convert.ToString(value,CultureInfo.InvariantCulture).Trim(),max);
    }
    // Never use an abbreviated display string as a remote identifier.
    static string Identifier(object value){
      if(value==null||value is Map||value is IList||value is bool)return "";
      var id=Convert.ToString(value,CultureInfo.InvariantCulture).Trim();
      return id.Length<=512&&!id.Any(char.IsControl)?id:"";
    }
    static object Account(object value){
      for(int i=0;i<8;i++){
        if(value is IList users&&users.Count==1){value=users[0];continue;}
        if(!(value is Map map))break;
        var nested=Find(map,"currentUser","user","me","profile","data","result","用户");
        if(!(nested is Map)&&!(nested is IList))break;
        value=nested;
      }
      return value;
    }
    internal static string User(object value){
      object user=Account(value);
      return user is Map map?Text(Find(map,NameKeys),128):user is string?Text(user,128):"";
    }
    internal static string UserId(object value)=>Account(value) is Map map?
      Identifier(Find(map,"userId","user_id","id","uid","accountId","sub","用户编号")):"";

    internal static List<ExternalRow> Rows(object value,string mapping){
      var paths=Paths(mapping);
      if(paths.TryGetValue("items",out var path)){
        var selected=Path(value,(string)path);
        if(selected is IList||selected is Map)value=selected;
      }
      for(int i=0;i<8&&value is Map envelope;i++){
        var items=Find(envelope,"items","rows","tasks","issues","tickets","records","results","nodes","list",
          "defects","requirements","iterations","sprints","workItems","bugs","stories","任务列表","需求列表","缺陷列表","迭代列表","列表");
        if(items is IList||items is Map){value=items;continue;}
        if(Find(envelope,"title","summary","subject","标题","任务名称")!=null)break;
        var nested=Find(envelope,"task","issue","ticket","item","defect","requirement","workItem","bug","story","result","data","任务","数据");
        if(nested==null&&Find(envelope,"id","name","iterationId","sprintId")==null)nested=Find(envelope,"iteration","sprint");
        if(!(nested is Map)&&!(nested is IList))break;
        value=nested;
      }
      var result=new List<ExternalRow>();
      if(value==null)return result;
      IList list=value as IList??new object[]{value};
      if(list.Count>MaxRows)throw Invalid("结果超过 500 条，请缩小查询范围或在参数中限制条数。");
      foreach(object entry in list){
        var row=new ExternalRow();
        if(entry is Map map){
          object Field(string name,params string[] aliases){
            if(paths.TryGetValue(name,out var p)&&Path(map,(string)p) is object found)return found;
            return Find(map,aliases);
          }
          row.Id=Identifier(Field("id","id","taskId","issueId","ticketId","defectId","requirementId",
            "workItemId","bugId","storyId","key","number","code","displayId","iterationId","sprintId","编号","任务编号"));
          row.DisplayId=Identifier(Find(map,"displayId","number","key"));
          row.Title=Text(Field("title","title","summary","subject","taskName","name","iterationName","sprintName","标题","任务标题","任务名称","名称"));
          object owner=Find(map,"assignee","assignees","owner","assignedTo","负责人","执行者","经办人");
          object person=Field("assignee","assigneeName","ownerName","assignedToName")??owner;
          row.Assignee=Text(Account(person));
          row.AssigneeId=Identifier(Field("assigneeId","assigneeId","ownerId","assignedToId","负责人编号"));
          if(row.AssigneeId.Length==0)row.AssigneeId=UserId(person);
          if(row.AssigneeId.Length==0)row.AssigneeId=UserId(owner);
          row.Status=Text(Field("status","status","state","statusName","stage","状态","进度"));
          row.Priority=Text(Field("priority","priority","severity","level","优先级","等级"));
          row.Start=Text(Find(map,"startAt","startDate","startTime","startsAt","开始时间"));
          row.Due=Text(Field("due","due","dueDate","deadline","dueAt","endDate","endAt","endTime","endsAt","截止日期","截止时间","结束时间"));
          row.Body=Text(Field("body","body","description","content","note","details","text","goal","描述","正文","详情"),20000);
          if(row.Body==""){
            var html=Text(Find(map,"noteHtml","descriptionHtml","contentHtml"),20000);
            if(html!="")row.Body=System.Net.WebUtility.HtmlDecode(Regex.Replace(
              Regex.Replace(html,@"(?i)</?(?:br|p|div|li)\b[^<>]{0,512}>","\n"),@"<[^<>]{0,1024}>","")).Trim();
          }
        }else if(entry is string text)row.Body=Text(text,20000);
        if(row.Title.Length==0)row.Title=row.Body.Length>0?Short(row.Body.Split('\n')[0].Trim(),120):row.Id;
        if(row.Title.Length!=0)result.Add(row);
      }
      if(list.Count!=0&&result.Count==0)throw Invalid("未识别到任务，请检查列表路径和标题字段映射。");
      return result;
    }

    // Only substitute within parsed values, never keys or raw JSON. Content inserted by
    // a match is never re-evaluated, even if it contains another placeholder.
    static Map Expand(string template,string query,string id,string userId,string label,HashSet<string> parameters=null){
      var source=Parse(template,label);
      int remaining=65536;
      object Visit(object value){
        if(value is Map obj){
          var copy=new Map();
          foreach(var item in obj){
            if(Placeholder.IsMatch(item.Key))throw Invalid(label+"只能在参数值中使用占位符。");
            copy.Add(item.Key,Visit(item.Value));
          }
          return copy;
        }
        if(value is IList values)return values.Cast<object>().Select(Visit).ToArray();
        if(!(value is string text))return value;
        string Replace(Match match){
          string name=match.Groups[1].Value;
          parameters?.Add(name);
          string replacement=name=="query"?query:name=="userId"?userId:id;
          if(name!="query"&&string.IsNullOrWhiteSpace(replacement))
            throw Invalid(name=="userId"?"未获取到用户编号，请检查当前用户工具和查询参数。":"未获取到任务编号，请检查编号字段映射。");
          remaining-=replacement?.Length??0;
          if(remaining<0)throw Invalid("替换后的查询参数过长，请简化查询。");
          return replacement??"";
        }
        if(text.Contains(":int}")&&Placeholder.IsMatch(text)){
          Match match=Placeholder.Match(text);
          if(match.Length!=text.Length||!match.Groups[2].Success||match.Groups[1].Value=="query")
            throw Invalid("整数占位符只能单独填写为 {id:int} 或 {userId:int}。");
          if(!long.TryParse(Replace(match),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long number))
            throw Invalid("编号无法转换成整数，请检查查询参数和编号字段。");
          return number;
        }
        return Placeholder.Replace(text,Replace);
      }
      return (Map)Visit(source);
    }
    internal static Map Arguments(string template,string query,string id,string userId)=>
      Expand(template,query,id,userId,"工具参数");
    internal static Map AutoListArguments(Map schema,string template,string query,string userId){
      var args=Arguments(template,query,null,userId);
      var required=Find(schema,"required") as IList;
      // Optional search strings often have minLength=1. An unfiltered
      // request should let the server apply its own defaults.
      if(query=="")foreach(var key in args.Keys.ToArray())
        if(args[key] as string==""&&required?.Contains(key)!=true)args.Remove(key);
      return args;
    }
    internal static string DetailId(string template,ExternalRow row){
      var key=Parse(template,"详情参数").Keys.FirstOrDefault();
      if(key==null||row.DisplayId=="")return row.Id;
      var field=Key(key);
      return field=="displayid"||field=="number"||field.EndsWith("key",StringComparison.Ordinal)||
        template.Contains("{id:int}")&&!long.TryParse(row.Id,out _)?row.DisplayId:row.Id;
    }
    // Inspect the same decoded JSON values used by the request, including
    // placeholders spelled with JSON escapes. Never infer privacy from raw text.
    internal static HashSet<string> Parameters(string template){
      var parameters=new HashSet<string>();
      Expand(template,"","1","1","工具参数",parameters);
      return parameters;
    }
    internal static void Validate(string mapping,string userArgs,string listArgs,string detailArgs){
      Paths(mapping);
      var other=new HashSet<string>();
      Expand(userArgs,"",null,null,"当前用户参数",other);
      Expand(listArgs,"",null,"1","列表参数");
      Expand(detailArgs,"","1","1","详情参数",other);
      if(other.Contains("query"))throw Invalid("关键词 {query} 仅可用于任务列表参数。");
    }
    internal static string Suggest(string role,Map schema){
      role=role?.ToLowerInvariant();
      if((role!="list"&&role!="detail")||schema==null||!(Find(schema,"properties") is Map props))return "";
      if(props.Count>256)return "";
      var required=new HashSet<string>();
      if(Find(schema,"required") is IList keys)required.UnionWith(keys.OfType<string>());
      var result=new Map();
      void Add(string token,bool requiredOnly,params string[] names){
        foreach(var property in props.OrderByDescending(p=>required.Contains(p.Key))){
          if(property.Key.Length>64||!names.Contains(Key(property.Key))||
            requiredOnly&&!required.Contains(property.Key)||!(property.Value is Map field))continue;
          object type=Find(field,"type");
          string kind=type is IList types?types.OfType<string>().FirstOrDefault(t=>t!="null"):type as string;
          bool numeric=kind=="integer"||kind=="number";
          if(kind!=null&&kind!="string"&&!numeric||numeric&&token=="query")continue;
          result[property.Key]="{"+token+(numeric?":int":"")+"}";
          break;
        }
      }
      if(role=="list"){
        Add("query",false,"query","q","keyword","search","searchtext","keywords","searchquery","text","title","关键词");
        Add("userId",true,"userid","assigneeid","ownerid","assignedtoid","用户编号");
      }else if(role=="detail")Add("id",false,"id","taskid","issueid","ticketid","defectid","requirementid","workitemid",
        "bugid","storyid","key","issuekey","taskkey","requirementkey","defectkey","number","displayid","任务编号");
      return result.Count==0?"":new JavaScriptSerializer().Serialize(result);
    }
  }
}
