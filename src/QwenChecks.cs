#if CHECK
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task TestQwenReadings(Language lm){
      var ct=CancellationToken.None;
      Assert(lm.CorrectionHint("jtwsyqcfm","今天晚一起吃饭吗").Contains("第4位缺首字母为s")&&
             lm.CorrectionHint("jtwsyqcfm","今天晚上都一起吃饭吗").Contains("第5字“都”多余"),"Correction aligns omissions and insertions");
      int calls=0;
      var page=await QwenReadings.Generate("nh",false,lm,null,null,null,hint=>{
        if(++calls==1)return Task.FromResult(new List<string>{"你们","雨停了"});
        Assert(hint.Contains("第2位")&&hint.Contains("为h"),"Retry points to incorrect initial");
        return Task.FromResult(new List<string>{"你好","你们"});
      },ct);
      var slots=page.Slots(page.Best.ToArray());
      Assert(calls==2&&page.Corrected&&slots.SequenceEqual(new[]{"你好","","","","","你们","雨停了"}),"Unmatched originals survive correction and sparse slots");
      var rows=new List<Candidate>{new Candidate{Text="你好",Number="1"}};
      page.AppendTo(rows);
      Assert(rows.Select(x=>x.Number).SequenceEqual(new[]{"1","6","7"}),"Panel hotkeys stay stable");
      calls=0;
      var exact=await QwenReadings.Generate("nh",false,lm,null,null,null,hint=>{
        calls++;return Task.FromResult(ModelService.ParseReadings("1. 你好\n2. 你会\n3. 你喝\n4. 你画","",true,null,4));
      },ct);
      Assert(calls==1&&exact.Extras(exact.Best).SequenceEqual(new[]{"你会","你喝"}),"Matching alternatives are also eligible in 6 and 7");
      calls=0;
      var overlap=await QwenReadings.Generate("nh",false,lm,null,null,null,hint=>{
        return Task.FromResult(hint.Length==0?new List<string>{"你好","你会","你喝"}:new List<string>{"你画"});
      },ct,new[]{"你好","你会"});
      Assert(overlap.Extras(new[]{"你好","你会"}).SequenceEqual(new[]{"你喝","你画"}),"Retry can fill missing raw slot after overlap with quick page");
      var raw=await QwenReadings.Generate("nh",false,lm,null,null,new[]{"排除"},hint=>{
        calls++;return Task.FromResult(new List<string>{"天气不错","天气不错！","明天再试","排除"});
      },ct);
      Assert(calls==2&&raw.Best.Count==0&&raw.Extras(new[]{"你好"}).SequenceEqual(new[]{"天气不错","明天再试"}),"Two attempts at most, no mismatches in primary slots, no prior page repeats");
      var locked=await QwenReadings.Generate("nh",false,lm,null,"你.",null,hint=>{
        if(hint.Length!=0)throw new InvalidOperationException();
        return Task.FromResult(new List<string>{"他问","你问"});
      },ct);
      Assert(locked.Extras(new[]{"你好"}).SequenceEqual(new[]{"你问"}),"Keep locked positions and original when retry fails");
      using(var cancel=new CancellationTokenSource()){
        calls=0;
        try{
          await QwenReadings.Generate("nh",false,lm,null,null,null,hint=>{
            calls++;cancel.Cancel();return Task.FromResult(new List<string>{"天气不错"});
          },cancel.Token);
          Assert(false,"Cancelled request must stop");
        }catch(OperationCanceledException){Assert(calls==1,"Editing cancels local retry");}
      }
    }
  }
}
#endif
