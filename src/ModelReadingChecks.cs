#if CHECK
using System.Collections.Generic;
using System.Linq;

namespace EeveeIme {
  internal static partial class Checks {
    static void TestModelReadings(Language lm){
      ModelReadings Read(string[] lines,string pins=null){
        var page=new ModelReadings();
        page.Accept(lines,"nh",false,lm,null,pins,new HashSet<string>{Lexicon.Identity("排除")});
        return page;
      }
      var page=Read(new[]{"你们","雨停了","你好","你们"});
      Assert(page.Slots(page.Best.ToArray()).SequenceEqual(new[]{"你好","","","","","你们","雨停了"}),
        "First matching output and sparse slots");
      var rows=new List<Candidate>{new Candidate{Text="你好",Number="1"}};
      page.AppendTo(rows);
      Assert(rows.Select(x=>x.Number).SequenceEqual(new[]{"1","6","7"})&&rows.Skip(1).All(ModelReadings.IsExtra),"Panel hotkeys stay stable");
      var exact=Read(new[]{"你好","你会","你喝","你画"});
      Assert(exact.Extras(new[]{"你好","你会"}).SequenceEqual(new[]{"你喝","你画"}),"Only unseen alternatives in slots 6 and 7");
      var raw=Read(new[]{"天气不错","天气不错！","明天再试","排除"});
      Assert(raw.Best.Count==0&&raw.Extras(new[]{"你好"}).SequenceEqual(new[]{"天气不错","明天再试"}),"No mismatches in primary slots or repeats");
      Assert(Read(new[]{"他问","你问"},"你.").Extras(new[]{"你好"}).SequenceEqual(new[]{"你问"}),"Keep locked positions");
    }
  }
}
#endif
