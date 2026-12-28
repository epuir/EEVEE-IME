using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  // Pair resources, not positions in tools/list. A service may expose only
  // some lists, and each list can have a different identifier schema.
  internal static class ExternalCatalog {
    sealed class Resource {
      internal readonly string Label;
      internal readonly string[] List,Detail;
      internal Resource(string label,string[] lists,params string[] details){
        Label=label;List=lists;Detail=details;
      }
    }
    static readonly Resource[] Kinds={
      new Resource("需求",new[]{"requirement_list","list_requirements","search_requirements"},"requirement_get","get_requirement"),
      new Resource("Bug",new[]{"defect_list","list_defects","search_defects","bug_list","list_bugs"},"defect_get","get_defect","bug_get","get_bug"),
      new Resource("迭代",new[]{"iteration_list","list_iterations","sprint_list","list_sprints"})
    };
    static string Key(string name)=>Regex.Replace(name??"","[_.-]","").ToLowerInvariant();
    static Resource Kind(string name)=>Kinds.FirstOrDefault(k=>k.List.Any(x=>Key(x)==Key(name)));
    internal static string Label(string name)=>Kind(name)?.Label??"任务";
    static bool Iteration(string name)=>Kind(name)==Kinds[2];
    static ExternalTool Match(IEnumerable<ExternalTool> tools,IEnumerable<string> names){
      var available=tools.Where(t=>t.ReadOnly).ToLookup(t=>Key(t.Name));
      foreach(var name in names){
        var matches=available[Key(name)];
        var exact=matches.FirstOrDefault(t=>t.Name==name);
        if(exact!=null)return exact;
        if(matches.Count()==1)return matches.First();
      }
      return null;
    }
    internal static string[] Lists(IEnumerable<ExternalTool> tools)=>
      Kinds.Select(k=>Match(tools,k.List)?.Name).Where(name=>name!=null).ToArray();

    internal static ExternalProfile Resolve(ExternalProfile source,List<ExternalTool> tools,string listName){
      var kind=Kind(listName);
      var list=tools.Find(t=>t.ReadOnly&&t.Name==listName);
      if(kind==null||list==null)throw new InvalidOperationException("此列表已不可用，请在设置中重新测试连接。");
      var user=ExternalTasks.Suggest(tools,"User");
      var detail=Match(tools,kind.Detail);
      var p=source.Copy();
      p.AutoLists=Lists(tools);
      p.ManualTools=false;
      p.Mapping="";
      p.ListTool=list.Name;
      p.ListArgs=ExternalMapping.Suggest("List",list.Schema);
      p.UserTool=Iteration(listName)&&!ExternalMapping.Parameters(p.ListArgs).Contains("userId")?"":user?.Name??"";
      p.UserArgs="";
      p.DetailArgs=ExternalMapping.Suggest("Detail",detail?.Schema);
      if(detail!=null&&p.DetailArgs==""&&detail.Schema!=null&&
        (!detail.Schema.TryGetValue("properties",out var props)||props is Dictionary<string,object> fields&&fields.Count==0)&&
        (!detail.Schema.TryGetValue("additionalProperties",out var additional)||!false.Equals(additional)))
        p.DetailArgs="{\"id\":\"{id}\"}";
      p.DetailTool=p.DetailArgs==""?"":detail.Name;
      return p;
    }
  }
}
