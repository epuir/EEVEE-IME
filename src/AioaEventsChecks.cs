#if CHECK
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckAioaEvents(){
      const string first="event: response.output_text.delta\r\ndata: {\"delta\":\"昨日 GA\\n\"}\r\n\r\n";
      const string second="data: {\"type\":\"response.output_text.delta\",\"delta\":\"新增 42 人\"}\n\n";
      const string done="data: {\"type\":\"response.output_text.done\",\"text\":\"昨日 GA\\n新增 42 人\"}\n\n";
      const string end="event: response.completed\ndata: {\"response\":{\"status\":\"completed\",\"output\":[\n"+
        "data: {\"type\":\"reasoning\",\"text\":\"私有内容\"},{\"type\":\"message\",\"role\":\"assistant\",\"content\":["+
        "{\"type\":\"output_text\",\"text\":\"昨日 GA\\n新增 42 人\"}]}]}}\n\n";
      const string ignored=": keep-alive\n\nevent: response.function_call_arguments.delta\ndata: {\"delta\":\"私有内容\"}\n\n"+
        "data: {\"type\":\"response.reasoning_text.delta\",\"delta\":\"私有内容\"}\n\n";
      const string sentinel="data: [DONE]\n\n";
      const string answer="昨日 GA\n新增 42 人";
      var visible=new List<string>();
      string early=null;
      int progress=0;
      async Task<string> Read(string input,Func<bool> current=null,CancellationToken token=default){
        using(var content=new StringContent(input,Encoding.UTF8,"text/event-stream"))
          return await ModelService.ReadAioaEvents(content,current,x=>early=x,visible.Add,n=>progress=n,token);
      }
      async Task Rejected(string input,string label,Func<bool> current=null){
        try{await Read(input,current);}
        catch(InvalidOperationException e){
          Assert(!e.Message.Contains("私有内容"),"AIOA rejects "+label+" without exposing server payloads");
          return;
        }
        throw new Exception("AIOA accepted "+label);
      }
      var result=await Read(ignored+first+second+done+end+sentinel);
      Assert(result==answer&&early=="昨日 GA"&&visible.Count==2&&visible[0]=="昨日 GA\n"&&visible[1]==answer&&progress==answer.Length,
        "AIOA streams cumulative text and complete lines, skipping tool and reasoning events and repeated final text");
      visible.Clear();early=null;progress=0;
      const string script="[[TERMINAL]]\nWrite-Host 1";
      Assert(await Read("data: {\"delta\":\"[[TERMINAL]]\\nWrite-Host 1\"}\n\n"+sentinel)==script&&
        visible.Count==0&&early==null&&progress==script.Length,
        "AIOA streams script progress without offering unvalidated script wire text");
      progress=0;
      await Read("data: {\"delta\":\"[[EEVEE_TOOL]]{}\"}\n\n"+sentinel);
      Assert(visible.Count==0&&early==null&&progress==0,"AIOA does not show internal tool exchanges as generated text");
      Assert(await Read(end)==answer,"AIOA accepts final assistant output when no deltas were sent");
      Assert(await Read(first+second+done+sentinel)==answer,"AIOA text done never duplicates deltas");
      Assert(await Read(done+sentinel)==answer,"AIOA accepts text done followed by an explicit end");
      Assert(await Read("data: {\"delta\":\"你\"}\ndata: {\"delta\":\"好\"}\ndata: [DONE]")=="你好",
        "AIOA accepts explicit newline-delimited gateway deltas");
      Assert(await Read("data: {\"choices\":[{\"delta\":{\"content\":\"结果\"}}]}\n\n"+sentinel)=="结果",
        "AIOA accepts a compatible chat delta without sending another request");
      await Rejected(first+second+done,"EOF after a single part");
      await Rejected(first+"event: response.failed\ndata: {\"message\":\"私有内容\"}\n\n"+sentinel,"failure");
      await Rejected(first+"data: {\"type\":\"response.incomplete\"}\n\n"+sentinel,"incomplete output");
      const string limited="{\"status\":\"incomplete\",\"incomplete_details\":{\"reason\":\"max_output_tokens\"}}";
      bool capped=false;
      try{await Read(first+"event: response.incomplete\ndata: {\"response\":"+limited+"}\n\n");}
      catch(ModelFailure error){capped=ModelFailure.Unfinished(error)=="昨日 GA";}
      Assert(capped,"AIOA can recover a draft only for an explicit output token limit");
      bool empty=false;
      try{await Read("data: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n");}
      catch(ModelFailure error){empty=ModelFailure.EmptyCompletion(error);}
      Assert(empty,"AIOA complete empty answer uses common empty-output handling");
      await Rejected(first+"data: {\"type\":\"response.completed\",\"response\":{\"status\":\"failed\"}}\n\n","nested failure");
      await Rejected(ignored+sentinel,"tool-only output");
      await Rejected(first+"data: invalid\n\n"+sentinel,"malformed event");
      await Rejected(first+sentinel,"a superseded request",()=>false);
      await Rejected("data: "+new string('a',1024*1024)+"\n\n"+sentinel,"an overlong event");
      bool cancelled=false;
      try{await Read(first+sentinel,null,new CancellationToken(true));}
      catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled,"AIOA respects request cancellation");

      const string reasoning="{\"type\":\"reasoning\",\"text\":\"私有内容\",\"summary\":["+
        "{\"type\":\"summary_text\",\"text\":\"确认范围\"},{\"type\":\"summary_text\",\"text\":\"汇总结果\"}]}";
      const string tool="{\"type\":\"function_call\",\"arguments\":\"私有内容\"}";
      const string complete="{\"status\":\"completed\",\"output\":["+tool+","+reasoning+","+
        "{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"仅正文\"}]}]}";
      const string summaryEvents=
        "data: {\"type\":\"response.reasoning_summary_part.added\",\"output_index\":1,\"summary_index\":1,\"part\":{\"type\":\"summary_text\",\"text\":\"\"}}\n\n"+
        "data: {\"type\":\"response.reasoning_summary_text.delta\",\"output_index\":1,\"summary_index\":1,\"delta\":\"汇总\"}\n\n"+
        "data: {\"type\":\"response.reasoning_summary_text.delta\",\"output_index\":1,\"summary_index\":1,\"delta\":\"结果\"}\n\n"+
        "data: {\"type\":\"response.reasoning_summary_text.done\",\"output_index\":1,\"summary_index\":1,\"text\":\"汇总结果\"}\n\n"+
        "data: {\"type\":\"response.reasoning_summary_part.done\",\"output_index\":1,\"summary_index\":0,\"part\":{\"type\":\"summary_text\",\"text\":\"确认范围\"}}\n\n";
      const string items="data: {\"type\":\"response.output_item.done\",\"output_index\":0,\"item\":"+tool+"}\n\n"+
        "data: {\"type\":\"response.output_item.done\",\"output_index\":1,\"item\":"+reasoning+"}\n\n";
      const string final="data: {\"type\":\"response.completed\",\"response\":"+complete+"}\n\n";
      var summaries=new List<string>();
      const string expected="确认范围\n\n汇总结果";
      async Task<string> WithSummary(string input,bool sse=true){
        summaries.Clear();visible.Clear();
        using(var content=new StringContent(input,Encoding.UTF8,sse?"text/event-stream":"application/json")){
          if(sse)return await ModelService.ReadAioaEvents(content,null,null,visible.Add,null,CancellationToken.None,summaries.Add);
          return await ModelService.ReadAioaJson(content,null,summaries.Add,CancellationToken.None);
        }
      }
      Assert(await WithSummary(ignored+summaryEvents+items+final)=="仅正文"&&summaries[0]=="汇总"&&
        summaries[summaries.Count-1]==expected&&summaries.TrueForAll(s=>!s.Contains("私有内容"))&&
        visible.Count==1&&visible[0]=="仅正文","AIOA ordered summary snapshots remain separate from answer and tools");
      Assert(await WithSummary(summaryEvents+done+sentinel)==answer&&summaries[summaries.Count-1]==expected,
        "AIOA summary deltas, text done and part done commit each indexed part once");
      Assert(await WithSummary(items+done+sentinel)==answer&&summaries.Count==1&&summaries[0]==expected,
        "AIOA handles an output-item summary without delta events");
      Assert(await WithSummary(final)=="仅正文"&&summaries.Count==1&&summaries[0]==expected,
        "AIOA completed event recovers public summary without interim events");
      Assert(await WithSummary(complete,false)=="仅正文"&&summaries.Count==1&&summaries[0]==expected,
        "AIOA nonstreaming response splits answer and summary");
      Assert(await WithSummary(ignored+done+sentinel)==answer&&summaries.Count==0,
        "AIOA tool and raw reasoning payloads never become summaries");
      visible.Clear();
      Assert(await Read(summaryEvents+items+final)=="仅正文"&&visible.Count==1&&visible[0]=="仅正文",
        "AIOA disabled summary ignores process events entirely");
      foreach(string status in new[]{"in_progress","failed","incomplete","cancelled",""}){
        bool rejected=false;
        try{await WithSummary(complete.Replace("completed",status),false);}
        catch(InvalidOperationException){rejected=true;}
        Assert(rejected&&summaries.Count==0,"AIOA nonstreaming rejects non-completion without showing summary "+status);
      }
    }
  }
}
#endif
