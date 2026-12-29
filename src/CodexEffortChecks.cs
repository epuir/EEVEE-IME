#if CHECK
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckEffortRouting(){
      var saved=ReasoningPolicy.Default;
      try{
        int Pick(string prompt,int? choice=null,bool terminal=false,bool image=false,bool docs=false,bool address=false)=>
          ReasoningPolicy.Resolve(choice,prompt,terminal,image,docs,address,false);
        ReasoningPolicy.Default=0;
        Assert(Pick("帮我写一句问候")==1&&Pick("如何调整这个布局？",image:true)==2&&
          Pick("请生成一段 PowerShell 脚本",terminal:true)==3&&Pick("比较两个版本",docs:true)==3&&
          Pick("我想学英语",address:true)==1,"Effort: automatic routing considers task, destination, image and attachments");
        ReasoningPolicy.Default=4;
        Assert(Pick("你好")==4&&Pick("你好",0)==1&&Pick("修复脚本",1)==1&&Pick("你好",3)==3,
          "Effort: explicit Auto and manual choices override settings per request");
        ReasoningPolicy.Default=99;
        Assert(ReasoningPolicy.Default==0,"Effort: invalid settings restore Auto");
        foreach(string body in new[]{"i~k\ti3\t示例","if\ti4+\t示例","i~n\tS文字\ti3\t示例","i~p\ti3\t示例","i~y\ti4+\t示例"}){
          var wire="i~E4\t"+body;
          Assert(ReasoningPolicy.Unwrap(ref wire,out var choice)&&choice==4&&wire==body,"Effort: envelope preserves "+body.Split('\t')[0]);
        }
        string legacy="i~k\ti3\t原指令",invalid="i~E5\ti3\t请求",normal="a~\t普通打字";
        Assert(ReasoningPolicy.Unwrap(ref legacy,out var previous)&&previous==null&&legacy=="i~k\ti3\t原指令"&&
          ReasoningPolicy.Unwrap(ref normal,out var typing)&&!typing.HasValue&&!ReasoningPolicy.Unwrap(ref invalid,out _),
          "Effort: no unsolicited frames for legacy clients or typing, malformed level rejected");
      }finally{ReasoningPolicy.Default=saved;}
    }
    // Only an explicit -- real test mode makes these two turns. No history,
    // tools, user drafts, project data or screenshots are loaded.
    static async Task<int> ProbeEffort(){
      int failures=0;
      using(var server=new CodexText()){
        foreach(int level in new[]{1,4}){
          var watch=Stopwatch.StartNew();
          using(var stop=new CancellationTokenSource(TimeSpan.FromMinutes(4))){
            try{
              string text=await server.Generate("只输出 OK。","连接测试，请仅回复 OK。",null,stop.Token,reasoningLevel:level).ConfigureAwait(false);
              bool ok=text.Trim()=="OK";
              Console.WriteLine("model={0} effort={1} ok={2} elapsed={3}ms",CodexText.Model,ReasoningPolicy.Wire(level),ok,watch.ElapsedMilliseconds);
              if(!ok)failures++;
            }catch(Exception e){
              failures++;
              Console.WriteLine("effort={0} failed: {1}",ReasoningPolicy.Wire(level),e is InvalidOperationException?e.Message:e.GetType().Name);
            }
          }
        }
      }
      return failures==0?0:1;
    }
  }
}
#endif
