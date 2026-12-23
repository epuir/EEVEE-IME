#if CHECK
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace EeveeIme{
  internal static partial class Checks{
    static async Task CheckPins(SimulatedAPI endpoint){
      var model=panel.TestDecoder;
      const string spelling="clzqwhxhpq",mask="........排球";
      var callCount=endpoint.calls;
      Assert(!model.ValidPins(spelling,"错误")&&!model.ValidPins(spelling,"对.......排球")&&
        !model.ValidPins(spelling,"........篮球")&&model.ValidPins(spelling,mask),"Validate aligned pins");
      var normal=await panel.TestIme('q',spelling);
      var locked=await panel.TestIme('q',spelling,pins:mask);
      var rows=locked.Split('\t').Skip(2).ToArray();
      Console.WriteLine("Pair example "+normal+" | "+locked);
      Assert(rows.Length>0&&rows.All(x=>x.Length==10&&x.EndsWith("排球")),"Right anchor constrains the whole page");
      var result=await panel.TestIme('q',spelling,pins:"..足球....排球");
      Assert(result.Split('\t').Skip(2).Any()&&result.Split('\t').Skip(2).All(x=>
        x.Substring(2,2)=="足球"&&x.EndsWith("排球")),"Two independent pins without literal fallback");
      var next=await panel.TestIme('p',spelling,history:rows,pins:mask);
      Assert(next.StartsWith("+")&&next.Split('\t').Skip(2).All(x=>x.EndsWith("排球")&&!rows.Contains(x)),
        "Next page obeys the same pins and skips rejected sentences");
      Assert((await panel.TestIme('q',spelling))==normal,"Unpin restores ordinary decoding without a stale beam");
      Assert((await panel.TestIme('q',spelling,pins:"..苹果......")).StartsWith("!"),"Incompatible pin fails closed");
      Assert((await panel.TestIme('q',"nh",pins:"你好")).Split('\t').Skip(2).SequenceEqual(new[]{"你好"}),"All characters pinned");
      var arbitrary=await panel.TestIme('q',"wmyqcf",pins:"..一起..");
      Assert(arbitrary.StartsWith("*")||arbitrary.StartsWith("+"),"Non-parallel pin returns a page");
      Assert(arbitrary.Split('\t').Skip(2).All(x=>x.Substring(2,2)=="一起"),"Middle lock in ordinary clause");
      Assert(endpoint.calls==callCount,"Quick pins use no remote calls");
      var old=await panel.TestIme('q',"clbgwhxhsqm",pins:"..报告.......");
      Assert(old.Split('\t').Skip(2).Any()&&old.Split('\t').Skip(2).All(x=>x.Substring(2,2)=="报告"),"Pin overrides conflicting grammar");
      try{
        panel.TestHabits.Record(spelling,false,"出来之前我还喜欢爬墙");
        endpoint.forced="出来之前我还喜欢爬墙\n除了足球我还喜欢排球";
        var cloud=await panel.TestIme('g',spelling,pins:mask);
        Assert(cloud.Split('\t').Skip(2).All(x=>x.EndsWith("排球"))&&cloud.Contains("足球")&&endpoint.body.Contains(mask),
          "Manual model sees pins and cannot override them");
        Assert((await panel.TestIme('q',spelling,pins:mask)).Split('\t').Skip(2).All(x=>x.EndsWith("排球")),
          "Personal history cannot override a pin");
      }finally{endpoint.forced=null;panel.TestHabits.Clear();}
    }
  }
}
#endif
