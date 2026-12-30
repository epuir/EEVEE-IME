#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;

namespace EeveeIme {
  internal partial class PanelApp {
    internal CommandTool TestCommandTool;
    internal ModelService SwapToolService(ModelService next){
      var prior=service;service=next;return prior;
    }
  }
  internal static partial class Checks {
    static async Task CheckCommandTools(StickerFixture api,bool live){
      const string natural="他又放我鸽子了，甩张图吐槽一下";
      const string picture="[[EEVEE_CALL:reaction_images]]\ntopic=无语";
      const string report="[[EEVEE_CALL:forecast]]\ncity=杭州\nday=明天";
      Assert(!StickerCommand.TryParse(natural,out _),"Tools: no dedicated phrase or keyword required");
      int executions=0;
      var sample=new CommandTool("forecast","按城市和日期查询天气",
        (args,ct)=>{
          Interlocked.Increment(ref executions);
          return Task.FromResult(new CommandTool.Result(args["city"]+args["day"]+"有雨"));
        },new CommandTool.Parameter("city"),new CommandTool.Parameter("day","今天","明天"));
      CommandToolSession Offered(Func<bool> current){
        var session=new CommandToolSession(new[]{sample},current);
        session.Offer("杭州明天要带伞吗",()=>true);
        return session;
      }
      foreach(string invalid in new[]{report.Replace("杭州","上海"),report.Replace("明天","未来"),report+"\nurl=http://example.com",
               report.Replace("day=明天","city=杭州"),report+"\n"+report,"说明\n"+report,report.Replace("forecast","copy0")})
        Assert(Offered(()=>true).Select(invalid,false)==CommandToolSession.Invalid,"Tools: whole response, registered name and bounded arguments");
      bool valid=true;
      var stale=Offered(()=>valid);
      Assert(stale.Select("[[EEVEE_NEW]]\n"+report,true)==CommandToolSession.Selected,"Tools: field decision before request");
      valid=false;
      Assert(await stale.Execute(CancellationToken.None)==CommandToolSession.Invalid&&executions==0,
        "Tools: changed target cannot start a provider");
      Assert(ModelService.SafeDraft(picture)==null,"Tools: interrupted invocation cannot become an insertion");
      var writer=ModelProfile.Preset(ModelProfile.CodexId);
      writer.WritingScreenshot=false;
      var old=panel.SwapTestProfile(writer);
      var previous=panel.StickerModel.TestCodex;
      var oldWriter=panel.TestWriter;
      var oldOrigin=panel.TestPipeOrigin;
      var active=true;
      int modelCalls=0,initial=api.Queries;
      string result=picture,instruction="";
      byte[] sentFrame=null;
      try{
        panel.TestWriter=null;
        panel.TestCommandTool=sample;
        panel.TestPipeOrigin=WindowShot.ForTest("test.exe",()=>active,()=>throw new Exception("Unrequested capture"));
        panel.StickerModel.TestCodex=(rules,prompt,image,ct,progress)=>{
          Interlocked.Increment(ref modelCalls);instruction=rules;sentFrame=image;
          return Task.FromResult(result);
        };
        string bound=Writing.SessionEnvelope+writer.Session+"\t";
        const string source="i~k\ti3\t";
        string Packet(string prompt,string field="c",string wrapper=LongReply.ToolPrefix)=>
          bound+wrapper+source+prompt+"\t\tf\t\t"+field+"\t25\t30";
        var wire=await panel.CheckPipe(Packet(natural));
        var parts=wire.Split(new[]{'\t'},8);
        Assert(parts.Length==8&&parts[0]=="~B"&&parts[4]=="无语"&&parts[6].Length==6&&
          instruction.Contains("reaction_images")&&instruction.Contains("forecast")&&modelCalls==1&&api.Queries==initial+1&&
          api.LastSearch=="?msg=无语&num=6&page=1",
          "Tools: ordinary submission selects image results once ("+wire.Substring(0,Math.Min(52,wire.Length))+")");
        var paged=await panel.CheckPipe("iB\t25\t30\tnext\t"+parts[1]);
        Assert(paged.StartsWith("~B\t")&&modelCalls==1&&api.LastSearch=="?msg=无语&num=6&page=2",
          "Tools: negotiated card reuses pagination and never calls the model again");
        result=report;
        var weather=await panel.CheckPipe(Packet("杭州明天要带伞吗","d"));
        Assert(weather=="+\t杭州明天有雨"&&executions==1&&modelCalls==2,
          "Tools: independent two-parameter provider returns ordinary text "+weather);
        foreach(var denied in new[]{Packet("不要联网，杭州明天要带伞吗"),Packet("杭州明天要带伞吗","c",LongReply.PagedPrefix),
          Packet("杭州明天要带伞吗").Substring(bound.Length),bound+LongReply.ToolPrefix+"i~n\tinvalid"}){
          var rejected=await panel.CheckPipe(denied);
          Assert(rejected.StartsWith("!\t")&&!rejected.Contains(CommandToolSession.Marker)&&executions==1,
            "Tools: no implicit invocation through opt-out or incompatible clients");
        }
        result=CommandChoice.Enough+"\n周末见！";
        var regular=await panel.CheckPipe(Packet("回复他周末见，只要一句"));
        Assert(regular.Contains("周末见")&&executions==1&&api.Queries==initial+2,
          "Tools: ordinary answer makes no additional request ("+regular+", "+executions+", "+(api.Queries-initial)+")");
        result=picture;
        Box("Keys").Text="<"+natural+">";
        await WaitFor(()=>panel.TestStickerView?.Items.Length==6);
        Assert(panel.Get<UniformGrid>("StickerTiles").IsVisible&&panel.TestStickerView.Keyword=="无语"&&
          !List.IsVisible&&api.Queries==initial+3,"Tools: same model-selected result in the standalone panel");
        Click("Clear");
        if(live){
          var offline=panel.TestStickerClient;
          try{
            panel.TestStickerClient=null;
            int callsBefore=modelCalls;
            Box("Keys").Text="<"+natural+">";
            await WaitFor(()=>panel.TestStickerView?.Items.Length>0,850);
            var display=panel.TestStickerView;
            Assert(modelCalls==callsBefore+1&&display.Keyword=="无语"&&display.Items.Length<=6,
              "Tools: synthetic model selection, live image service ("+display.Status+", "+display.Items.Length+")");
            Snap("tool-reaction");
          }finally{Click("Clear");panel.TestStickerClient=offline;}
        }
        writer.WritingScreenshot=true;
        var example=new byte[]{43,27,86};
        int captures=0,priorCalls=modelCalls;
        panel.TestPipeOrigin=WindowShot.ForTest("test.exe",()=>active,()=>{captures++;return example;});
        var withPicture=await panel.CheckPipe(Packet(natural).Replace("\ti3\t","\tiA+\t"));
        Assert(withPicture.StartsWith("~B\t")&&captures==1&&sentFrame==example&&modelCalls==priorCalls+1&&
          api.LastSearch=="?msg=无语&num=6&page=1","Tools: original authorized screenshot is used once, only the label reaches the provider");
        writer.WritingScreenshot=false;
        var http=new SimulatedAPI{forced=picture};
        using var client=new ModelService(http);
        var previousService=panel.SwapToolService(client);
        try{
          var other=ModelProfile.Preset(0);other.Secret="fixture-only";
          panel.SwapTestProfile(other);
          var reply=await panel.CheckPipe(Packet(natural).Replace(writer.Session,other.Session));
          Assert(reply.StartsWith("~B\t")&&http.calls==1&&http.body.Contains("reaction_images"),
            "Tools: compatible API and desktop model use the same result contract");
        }finally{panel.SwapToolService(previousService);panel.SwapTestProfile(writer);}
      }finally{
        panel.TestCommandTool=null;panel.TestPipeOrigin=oldOrigin;panel.TestWriter=oldWriter;
        panel.StickerModel.TestCodex=previous;panel.SwapTestProfile(old);
        Box("Keys").Clear();
      }
    }
  }
}
#endif
