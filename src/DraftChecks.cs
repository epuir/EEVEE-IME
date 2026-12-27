#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal void DraftAuto(bool value){imeAuto=value;}
    internal Task<string> DraftWithImage(WindowShot shot)=>Candidates('g',false,"wddt","<",CancellationToken.None,shot:shot);
  }
  internal static partial class Checks {
    // Only synthetic context, never the active desktop or installed tasks.
    static async Task<int> DraftDemo(){
      using(var client=new ModelService()){
        client.UseCodex(true);
        var model=ModelProfile.Preset(4);
        var hint=new TaskHint("地图编辑","正在排查游戏世界地图的视口缩放和拖动问题。",()=>true);
        foreach(var raw in new[]{"wddt","wodedt"}){
          var clock=Stopwatch.StartNew();
          string first=null;
          var rows=await client.ExtendedReadings(model,raw,"为什么",Array.Empty<string>(),raw.Length>4,
            CancellationToken.None,true,null,"code.exe",null,"为什么",null,null,null,Array.Empty<string>(),
            part=>first=part.Best.FirstOrDefault()+" / "+clock.ElapsedMilliseconds+"ms",hint,true).ConfigureAwait(false);
          Console.WriteLine(raw+" first "+first+" full "+clock.ElapsedMilliseconds+"ms "+string.Join(" / ",rows.Best));
          if(!rows.Best.Contains("我的地图"))return 1;
        }
      }
      return 0;
    }
    static async Task CheckDraftCompletion(ModelService client,Action<bool> toggle){
      var old=client.TestCodex;
      var previous=panel.taskBook;
      using(var book=new TaskBook(Path.Combine(folder,"draft-test"),null)){
        try{
          book.Enable(true);book.UseCodex(true);book.Create("世界地图编辑");
          string file=Path.Combine(folder,"SampleMap.ts");
          File.WriteAllText(file,"// 世界地图编辑 为什么 只有提交后才能查到这行代码");
          Assert(LinkSample(book,book.Snapshot().Active,new[]{file},false),"Draft: sample project enabled");
          panel.taskBook=book;
          int calls=0,frames=0,images=0;
          string sent="",role="",partial=null;
          toggle(true);
          var frame=WindowShot.ForTest("code.exe",()=>true,()=>{frames++;return new byte[]{3,2,1};});
          client.TestCodex=(sys,text,pic,token,stream)=>{
            calls++;sent=text;role=sys;
            if(pic!=null){images++;return Task.FromResult("检查地图节点的缩放比例。");}
            string response=text.Contains("翻页")?"我的地图\n我的电台\n我的动态":"我的地图\n我的电台\n我的动态\n我的截图";
            stream?.Invoke(response+"\n");return Task.FromResult(response);
          };
          var small=await panel.TestIme('q',"w","<","为什么",app:"code.exe",autoSpelling:true);
          var quick=await panel.TestIme('q',"wddt","<","为什么",app:"code.exe",autoSpelling:true);
          var known=await panel.TestIme('q',"scyssg","<",app:"code.exe",autoSpelling:true);
          Assert(small.StartsWith("+\t")&&quick.StartsWith("*\t")&&known.StartsWith("*\t指令选词")&&calls==0,
            "Draft: one key local, mixed pinyin and recognized commands schedule inference");
          var auto=await panel.TestIme('a',"wddt","<","为什么","外部输入框的原文",app:"code.exe",progress:x=>partial=x,autoSpelling:true);
          Assert(calls==1&&frames==0&&images==0&&client.TestAgent==null&&client.TestSearch==null&&sent.Contains("为什么")&&
            sent.Contains("世界地图编辑")&&!sent.Contains("外部输入框")&&!sent.Contains("只有提交后")&&!sent.Contains("SampleMap.ts")&&
            role.Contains("指令草稿")&&!role.Contains(CommandField.Planner)&&!book.NeedsUpdate,
            "Draft: pinyin, draft and authorized task brief only, no execution, recording, host text, files or image");
          Assert(auto.Split('\t')[2]=="我的地图"&&partial?.Split('\t')[2]=="我的地图","Draft: stream the first AI reading and preserve the final ranking");
          panel.DraftAuto(false);
          Assert((await panel.TestIme('q',"wddt","<","为什么")).StartsWith("+\t")&&
            (await panel.TestIme('a',"wddt","<","为什么")).StartsWith("!")&&calls==1,"Draft: automatic setting respected");
          var manual=await panel.TestIme('g',"wodedt","<","为什么",app:"code.exe",autoSpelling:true);
          Assert(calls==2&&manual.Contains("我的地图")&&images==0&&sent.Contains("wodedt"),"Draft: Ctrl+G works with mixed pinyin when auto is off");
          panel.DraftAuto(true);
          var page=await panel.TestIme('r',"wddt","<1","为什么",history:new[]{"我的地图","我的电台"},app:"code.exe");
          Assert(calls==3&&!page.Contains("我的地图")&&page.Contains("我的电台")&&sent.Contains("翻页")&&!sent.Contains("我的地图")&&images==0,
            "Draft: page excludes prior results without uploading them");
          await panel.TestIme('g',"wddt","<u","为什么","浏览记录",app:"code.exe");
          Assert(calls==4&&sent.Contains("为什么")&&!sent.Contains("浏览记录")&&!sent.Contains("世界地图编辑")&&frames==0,"Draft: address bar stays draft-only");
          Assert((await panel.DraftWithImage(frame)).StartsWith("!")&&(await panel.TestIme('a',"wddt","<","验证码")).StartsWith("!")&&
            calls==4&&frames==0&&images==0,"Draft: reject image and sensitive request before capture");
          var response=await panel.TestWrite("为什么我的地图",frame);
          Assert(response.StartsWith("+")&&frames==1&&images==1&&sent.Contains("为什么我的地图")&&role.Contains(CommandField.Planner),
            "Draft: only explicit submission executes with the requested image");
        }finally{panel.DraftAuto(true);toggle(false);client.TestCodex=old;panel.taskBook=previous;}
      }
    }
  }
}
#endif
