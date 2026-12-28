#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal static class ExternalReportChecks {
    static void Check(bool condition,string message){
      if(!condition)throw new Exception("External report: "+message);
    }
    static readonly object Identity=ExternalMcpChecks.Tool("current_user");
    static readonly object User=new{data=new{user=new{id="u-main",displayName="张三",avatarUrl="hidden-avatar"}}};
    static readonly object Bugs=ExternalMcpChecks.Tool("defect_list");
    static readonly object Mine=new{assignee=new{id="u-main",displayName="张三"},title="保留",status="待处理"};
    static async Task<ExternalReport> RunQuery(ExternalQuestion q,object[] tools,Func<string,Map,object> data){
      var mock=new ExternalMcpChecks.Handler();
      mock.respond=(m,p,id)=>m=="tools/list"?(object)new{tools}:new{structuredContent=data((string)p["name"],(Map)p["arguments"])};
      using(var client=ExternalMcpChecks.Client(mock)){
        var report=await ExternalReport.Query(client,q,CancellationToken.None);
        Check(mock.valid&&!string.IsNullOrEmpty(report.Local),"valid requests and local answer");
        Check(report.HasItems==(report.Json.Length>0),"empty payload when not answerable");
        return report;
      }
    }
    internal static async Task Run(){
      var q=new ExternalQuestion{Requirements=true,Bugs=true,Self=true};
      var scope=new{type="string",@enum=new[]{"open","closed","all"}};
      var cursor=new{type="string"};
      var req=ExternalMcpChecks.Tool("requirement_list",null,new{scope,view=new{@enum=new[]{"roots","all"}},
        mine=new{@enum=new[]{"owned"}},cursor,limit=new{type="integer",maximum=100}});
      var defects=ExternalMcpChecks.Tool("defect_list",null,new{scope,mine=new{@enum=new[]{"assigned","involved"}},
        cursor,limit=new{type="integer",maximum=200}});
      bool valid=true;
      var calls=new List<string>();
      var response=await RunQuery(q,new[]{Identity,req,defects},(name,args)=>{
        calls.Add(name);
        if(name=="current_user"){valid&=args.Count==0;return User;}
        valid&=(string)args["scope"]=="open";
        if(name=="requirement_list"){
          valid&=(string)args["mine"]=="owned"&&(string)args["view"]=="all"&&(int)args["limit"]==100;
          if(args.ContainsKey("cursor")){
            valid&=(string)args["cursor"]=="after";
            return new{data=new{nextCursor="",items=new[]{new{owner=new{id="u-main",displayName="张三"},displayId=41,
              id="internal-row",title="布局 https://private.example.invalid/a 张三",status="评审",priority=new{name="高"},
              dueAt="2030-08-02T13:15:00+08:00",noteHtml="private-body"}}}};
          }
          return new{data=new{nextCursor="after",items=new[]{new{owner=new{id="u-other",displayName="张三"},title="同名其他人"}}}};
        }
        valid&=(string)args["mine"]=="assigned"&&(int)args["limit"]==200;
        return new{data=new{items=new object[]{
          new{displayId=8,id="internal-bug",title="图标",status=new{name="进行中",id="internal-state"},assignee=new{id="u-main",displayName="张三"}},
          new{title="完成项",isDone=true},new{title="已关闭项",status="已关闭"},new{description="private-body",displayId=9}
        }}};
      });
      Check(valid&&calls.SequenceEqual(new[]{"current_user","requirement_list","requirement_list","defect_list"}),"pagination, identity and open scope");
      Check(response.HasItems&&response.Json.Contains("布局")&&response.Json.Contains("图标")&&response.Json.Contains("2030-08-02")&&
        response.Local.Contains("#41")&&response.Local.Contains("Bug 2 项"),"only active results and dates");
      Check(!new[]{"张三","u-main","internal","private","hidden","https","同名其他人","完成项","已关闭项"}.Any(response.Json.Contains),"private fields");
      var parsed=new JavaScriptSerializer().DeserializeObject(response.Json) as Map;
      Check(parsed.Count==2&&((object[])parsed["需求"]).Length==1&&((object[])parsed["Bug"]).Length==2,"complete categories");

      q=new ExternalQuestion{Bugs=true,Person="张三"};
      calls.Clear();
      response=await RunQuery(q,new[]{Bugs,Identity},(n,args)=>{
        calls.Add(n);valid&=args.Count==0;
        return new{defects=new object[]{Mine,new{title="不匹配",assigneeName="张三丰",status="待处理"}}};
      });
      Check(valid&&calls.SequenceEqual(new[]{"defect_list"})&&response.HasItems&&response.Json.Contains("保留")&&
        !response.Json.Contains("不匹配"),"named owner matched locally, no search or identity call");
      var ambiguous=new{items=new object[]{Mine,new{assignee=new{id="u-other",displayName="张三"},title="同名",status="进行中"}}};
      response=await RunQuery(q,new[]{Bugs},(n,args)=>ambiguous);
      Check(!response.HasItems&&response.Local.Contains("同名"),"ambiguous name refused");
      response=await RunQuery(new ExternalQuestion{Bugs=true,Self=true},new[]{Bugs,Identity},(n,args)=>n=="current_user"?User:ambiguous);
      Check(response.HasItems&&response.Json.Contains("保留")&&!response.Json.Contains("同名"),"current user's ID wins");

      foreach(object item in new object[]{new{items=new object[0]},new{items=new[]{new{title="无负责人",status="待处理"}}},
        new{items=new[]{new{assigneeName="张三",status="无法判断"}}},new{items=new[]{Mine},hasMore=true},
        new{items=new[]{Mine},nextCursor="unsupported"},new{unexpected="private-body"}}){
        response=await RunQuery(q,new[]{Bugs},(n,args)=>item);
        Check(!response.HasItems&&!response.Local.Contains("private-body"),"unconfirmed reports stay local");
      }
      int sent=0;
      foreach(object tool in new[]{ExternalMcpChecks.Tool("defect_list",new{readOnlyHint=false}),ExternalMcpChecks.Tool("list_defects")}){
        response=await RunQuery(q,new[]{tool},(n,args)=>{sent++;return new{items=new[]{Mine}};});
        Check(!response.HasItems&&sent==0,"only exact, approved query tools");
      }
      var noOwner=await ExternalReport.Query(null,new ExternalQuestion{Bugs=true},CancellationToken.None);
      Check(!noOwner.HasItems&&noOwner.Local.Contains("指定"),"unscoped report never reaches the server");
      try{await ExternalReport.Query(null,q,new CancellationToken(true));throw new Exception("cancellation was ignored");}
      catch(OperationCanceledException){}
    }
  }
}
#endif
