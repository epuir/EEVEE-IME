#if CHECK
using System;
using System.Linq;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal static class ExternalMappingChecks {
    static void Check(bool pass,string what){
      if(!pass)throw new InvalidOperationException("External mapping: "+what);
    }
    static void Reject(Action call){
      try{call();}
      catch(InvalidOperationException e){
        Check(!e.Message.Contains("sample-private")&&e.InnerException==null,"no raw JSON in error");
        return;
      }
      throw new InvalidOperationException("External mapping accepted invalid input");
    }
    internal static void Run(){
      var json=new JavaScriptSerializer();
      object Read(object value)=>json.DeserializeObject(json.Serialize(value));
      object user=Read(new{result=new{current_user=new{user_id=17,display_name="甲"}}});
      Check(ExternalMapping.User(user)=="甲"&&ExternalMapping.UserId(user)=="17","nested current user");
      Check(ExternalMapping.User(null)==""&&ExternalMapping.UserId("甲")=="","no guessed account id");
      object list=Read(new{data=new{items=new object[]{
        new{id=42,title="示例任务",assignee=new{displayName="甲"},status=new{label="已完成"},priority=2,due_date="2030-01-01"},
        new{编号="A-2",标题="准备测试",负责人=new[]{"乙","丙"},优先级="普通",状态="进行中",描述="备注"}
      }}});
      var rows=ExternalMapping.Rows(list,"");
      Check(rows.Count==2&&rows[0].Id=="42"&&rows[0].Title=="示例任务"&&rows[0].Assignee=="甲"&&
        rows[0].Status=="已完成"&&rows[0].Priority=="2"&&rows[0].Due=="2030-01-01"&&rows[0].Body=="","automatic fields");
      Check(rows[1].Id=="A-2"&&rows[1].Assignee=="乙、丙"&&rows[1].Body=="备注"&&rows[1].Status=="进行中","Chinese fields");
      var sameNames=Read(new{result=new{items=new object[]{
        new{id=1,assignee=new{userId=17,name="甲"}},
        new{id=2,owner=new{id="018",displayName="甲"}},
        new{id=3,assignedTo=new{uid=19,name="乙"}},
        new{id=4,assigneeId=20},new{id=5,owner_id=21},new{id=6,assignedToId="22"}
      }}});
      var byId=ExternalMapping.Rows(sameNames,"");
      Check(byId[0].Assignee==byId[1].Assignee&&byId.Select(x=>x.AssigneeId).SequenceEqual(new[]{"17","018","19","20","21","22"}),
        "distinguish equal display names and preserve remote ids");
      foreach(string kind in new[]{"task","defect","requirement","workItem"}){
        var item=new Map{{kind+"Id","01"},{"title","任务"},{"owner",new Map{{"uid","88"},{"name","甲"}}}};
        var multiple=new Map{{"result",new Map{{kind+"s",new[]{item}}}}};
        var single=new Map{{"data",new Map{{kind,item}}}};
        Check(ExternalMapping.Rows(multiple,"").Single().Id=="01"&&
          ExternalMapping.Rows(single,"{\"assignee\":\"owner.name\"}").Single().AssigneeId=="88","task wrappers");
      }
      var paths=json.Serialize(new{items="page.cards",id="ref",title="nested.caption",assignee="owners.0.display",
        assigneeId="owners.0.ref",due="expected"});
      var custom=Read(new{page=new{cards=new[]{new{@ref="007",nested=new{caption="预览"},
        owners=new[]{new{display="丁",@ref="F-01"}},expected="2030-04-02"}}}});
      var first=ExternalMapping.Rows(custom,paths).Single();
      Check(first.Id=="007"&&first.Title=="预览"&&first.Assignee=="丁"&&first.AssigneeId=="F-01"&&first.Due=="2030-04-02","dot paths");
      var detail=ExternalMapping.Rows(Read(new{task=new{id="007",title="单项",description="内容"}}),paths).Single();
      Check(detail.Id=="007"&&detail.Title=="单项"&&detail.Body=="内容","independent detail shape");
      Check(ExternalMapping.Rows(Read(new{rows=Array.Empty<string>()}),paths).Count==0,"empty page");
      Check(ExternalMapping.Rows("正文\n第二行",null).Single().Title=="正文","plain text");
      Reject(()=>ExternalMapping.Rows(new object[501],null));
      Reject(()=>ExternalMapping.Rows(Read(new{unexpected="sample-private"}),null));
      Reject(()=>ExternalMapping.Validate("{\"title\":\"foo..sample-private\"}","","",""));
      Reject(()=>ExternalMapping.Validate("{\"sample-private\":1}","","",""));
      Reject(()=>ExternalMapping.Validate("","","{\"broken\":sample-private}",""));
      Reject(()=>ExternalMapping.Validate("","","[]",""));
      Reject(()=>ExternalMapping.Validate("",new string('x',32769),"",""));
      Reject(()=>ExternalMapping.Validate("","","{\"{query}\":true}",""));
      Reject(()=>ExternalMapping.Validate("","","{\"x\":\"{id}\"}",""));
      const string escaped="{\"q\":\"\\u007bquery\\u007d\"}";
      Check(ExternalMapping.Parameters(escaped).Contains("query"),"detect escaped remote search");
      Reject(()=>ExternalMapping.Validate("",escaped,"",""));
      Reject(()=>ExternalMapping.Validate("","","",escaped));

      string query="\"},\"extra\":true,\"ignore\":\"{id}\\\n";
      var template=json.Serialize(new{nested=new{filter=new[]{"prefix {query}","{userId}","{id}"}},count=20});
      var args=ExternalMapping.Arguments(template,query,"007","17");
      var values=(object[])((Map)args["nested"])["filter"];
      Check(args.Count==2&&(int)args["count"]==20&&values.Cast<string>().SequenceEqual(new[]{"prefix "+query,"17","007"}),
        "nested parameters, single-pass literal substitution and type preservation");
      Check(ExternalMapping.Arguments(null,query,"","").Count==0,"empty arguments");
      Reject(()=>ExternalMapping.Arguments(template,query,null,"17"));
      Reject(()=>ExternalMapping.Arguments(template,query,"sample-private",null));
      Reject(()=>ExternalMapping.Arguments(template,new string('z',65537),"007","17"));
      var schema=(Map)Read(new{properties=new{search_text=new{type="string"},ownerId=new{type="integer"},taskId=new{type="integer"}},
        required=new[]{"ownerId","taskId"}});
      var listArgs=ExternalMapping.Suggest("List",schema);
      var detailArgs=ExternalMapping.Suggest("detail",schema);
      ExternalMapping.Validate(paths,"",listArgs,detailArgs);
      var inferred=ExternalMapping.Arguments(listArgs,query,"","17");
      Check((string)inferred["search_text"]==query&&(long)inferred["ownerId"]==17,"search and numeric user id");
      Check((long)ExternalMapping.Arguments(detailArgs,"","42","")["taskId"]==42,"numeric detail id");
      Reject(()=>ExternalMapping.Arguments(detailArgs,"","sample-private",""));
      Reject(()=>ExternalMapping.Arguments("{\"x\":\"bad{id:int}\"}","","42",""));
      var strArgs=ExternalMapping.Suggest("detail",(Map)Read(new{properties=new{key=new{type="string"}}}));
      Check((string)ExternalMapping.Arguments(strArgs,"","007","")["key"]=="007","string id preserves leading zeros");
    }
  }
}
#endif
