#if CHECK
using System;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal partial class PanelApp {
    internal HttpClient TestStickerClient;
    internal ModelService StickerModel=>service;
    internal Action<DataObject> TestStickerCopy;
    internal StickerBrowser TestStickerView=>busy?null:panelStickers;
    internal string StickerTestPage(string page){
      string previous=currentPage;Page(page);return previous;
    }
  }
  internal static partial class Checks {
    sealed class StickerFixture:HttpMessageHandler {
      public int Queries;
      public string LastSearch;
      public TaskCompletionSource<bool> Started,Cancelled;
      async Task<HttpResponseMessage> WaitForClear(CancellationToken ct){
        Started.TrySetResult(true);
        try{await Task.Delay(Timeout.Infinite,ct);}
        finally{Cancelled.TrySetResult(ct.IsCancellationRequested);}
        throw new Exception("Expected cancellation");
      }
      protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        var uri=request.RequestUri;
        if(uri.Host=="xiaoapi.cn"){
          Interlocked.Increment(ref Queries);
          LastSearch=Uri.UnescapeDataString(uri.Query);
          if(Started!=null)return WaitForClear(ct);
          var start=uri.Query.EndsWith("&page=1")?1:7;
          var data=Enumerable.Range(start,6).Select(i=>new{img_url="https://biaoqing.gtimg.com/product/"+i});
          return Task.FromResult(new HttpResponseMessage{Content=new StringContent(new JavaScriptSerializer().Serialize(new{code=200,data}))});
        }
        if(uri.Host!="biaoqing.gtimg.com")throw new Exception("Unexpected sticker target");
        int n=int.Parse(uri.Segments.Last());
        using var stream=new MemoryStream();
        using var bitmap=new System.Drawing.Bitmap(10*n,41);
        using(var g=System.Drawing.Graphics.FromImage(bitmap))g.Clear(System.Drawing.Color.FromArgb(15*n,80,50));
        bitmap.Save(stream,ImageFormat.Png);
        return Task.FromResult(new HttpResponseMessage{Content=new ByteArrayContent(stream.ToArray())});
      }
    }
    static async Task CheckStickers(bool live){
      StickerImageChecks.Run();
      await Task.Run(()=>StickerSearchChecks.Run());
      bool Search(string text,string expected)=>StickerCommand.TryParse(text,out string keyword)&&keyword==expected;
      const string contextual="给一个应景的表情包哦";
      foreach(var prompt in new[]{contextual,"给我来个应景的表情","来张适合这段对话的表情包吧","根据聊天内容帮我选张表情包",
          "用表情包回复他","用什么表情包回他？","配个表情包","找个表情包","来一个表情包吧","斗图",
          "有没有适合这段对话的表情包","能不能给我来张应景的表情包呀","再来个应景的表情包","可以来点表情包吗？"})
        Assert(Search(prompt,null),"Stickers: contextual request "+prompt);
      foreach(var prompt in new[]{"教我怎么做表情包","给我讲讲什么是表情包","给我做个无语的表情包","推荐如何制作表情包",
          "这张表情包是什么意思","给我写一个表情包文案","给我解释这个表情包"})
        Assert(!StickerCommand.TryParse(prompt,out _),"Stickers: ordinary discussion "+prompt);
      Assert(Search("帮我找个无语的表情包！","无语")&&Search("表情包：收到","收到")&&
        Search("搜表情 哈哈哈","哈哈哈")&&Search("我的表情收藏","")&&Search("给我找个无语的表情包","无语")&&
        Search("表情 怎么办","怎么办")&&Search("表情 应景","应景")&&Search("给一个开心的表情包哦","开心")&&
        Search("来张小猫搓手的动图吧","小猫搓手")&&Search("帮我找个猫猫的表情包呗","猫猫")&&
        Search("给我一个无语的表情","无语")&&
        !StickerCommand.Safe("地址 https://example.org")&&!StickerCommand.Safe("验证码123456")&&
        !CommandToolSession.Allowed("cmd.exe",FieldKind.Text)&&!CommandToolSession.Allowed("chrome.exe",FieldKind.Address)&&
        !CommandToolSession.Allowed("chat.exe",FieldKind.Protected),"Stickers: explicit keywords only, sensitive inputs excluded");
      var original=panel.StickerTestPage("Compose");
      var mock=new StickerFixture();
      using var client=new HttpClient(mock);
      panel.TestStickerClient=client;
      int copies=0;
      panel.TestStickerCopy=data=>{if(data.ContainsImage()&&data.ContainsFileDropList())copies++;};
      panel.TestPipeOrigin=WindowShot.ForTest("test.exe",()=>true,()=>throw new Exception("Stickers captured a window"));
      try{
        const string prefix="iB\t25\t30\t";
        async Task<string[]> Frame(string verb,string arg,int expected){
          var result=await panel.CheckPipe(prefix+verb+"\t"+arg);
          var parts=result.Split(new[]{'\t'},8);
          Assert(parts.Length==8&&parts[0]=="~B"&&Guid.TryParseExact(parts[1],"N",out _)&&
            parts[6].Length==expected&&parts[7].Length==96*96*2*expected,
            "Sticker IPC "+verb+" ("+expected+"): "+result.Substring(0,Math.Min(95,result.Length)).Split('\t').Take(7).Last());
          return parts;
        }
        var first=await Frame("find","表情 收到",6);
        Assert(first[4]=="收到"&&first[6]=="000000"&&first[7][0]==65535,"Stickers: six thumbnails, centred with white margins");
        var star=await Frame("star0",first[1],6);
        Assert(star[6]=="100000"&&star[1]!=first[1],"Stickers: refreshed ticket and favourite flag");
        foreach(string invalid in new[]{prefix+"copy0\t"+first[1],"iB\t25\t31\tcopy0\t"+star[1],
                prefix+"copy6\t"+star[1],prefix+"find\t表情 密码1234",prefix+"find\t这是一句普通输入"})
          Assert((await panel.CheckPipe(invalid)).StartsWith("!\t"),"Stickers: reject stale, unrelated or malformed requests");
        var next=await Frame("next",star[1],6);
        Assert(next[3]=="2"&&next[7]!=first[7]&&copies==0,"Stickers: new results and no implicit clipboard changes");
        var saved=await Frame("saved",next[1],1);
        var copied=await Frame("copy0",saved[1],1);
        var back=await Frame("back",copied[1],6);
        Assert(copies==1&&back[7]==next[7]&&mock.Queries==2,"Stickers: copying a saved image and returning stays offline");
        var savedAgain=await Frame("find","我的表情收藏",1);
        await Frame("star0",savedAgain[1],0);
        Assert(mock.Queries==2,"Stickers: standalone offline collection");
        var neutral=await Frame("find",contextual,6);
        Assert(neutral[4]=="万能回复"&&neutral[5].Contains("未结合聊天")&&!mock.LastSearch.Contains("应景"),
          "Stickers: an unbound card gets common replies without attempting a screenshot");
        var model=ModelProfile.Preset(ModelProfile.CodexId);
        model.WritingScreenshot=true;
        var priorModel=panel.SwapTestProfile(model);
        var service=panel.StickerModel;
        var previous=service.TestCodex;
        var priorOrigin=panel.TestPipeOrigin;
        int captures=0,calls=0;
        byte[] jpeg={1,2,3};
        string response="小猫搓手期待.jpg";
        try{
          panel.TestPipeOrigin=WindowShot.ForTest("test.exe",()=>true,()=>{captures++;return jpeg;});
          service.TestCodex=(rules,prompt,image,token,progress)=>{
            calls++;
            return Task.FromResult(image==jpeg&&rules.Contains("期待")?response:"");
          };
          string bound=Writing.SessionEnvelope+model.Session+"\t"+prefix;
          foreach(var invalid in new[]{prefix+"suggest\t"+contextual,bound+"suggest\t表情 期待",
              Writing.SessionEnvelope+Guid.NewGuid().ToString("N")+"\t"+prefix+"suggest\t"+contextual})
            Assert((await panel.CheckPipe(invalid)).StartsWith("!\t")&&captures==0,"Stickers: refuse unsolicited or stale screenshot");
          var card=(await panel.CheckPipe(bound+"suggest\t"+contextual)).Split(new[]{'\t'},8);
          Assert(card.Length==8&&card[0]=="~B"&&card[4]=="期待"&&card[6].Length==6&&
            mock.LastSearch=="?msg=期待&num=6&page=1"&&captures==1&&calls==1,
            "Stickers: contextual model filename becomes a known reaction and six real thumbnail slots");
          await Frame("next",card[1],6);
          Assert(captures==1&&calls==1&&mock.LastSearch=="?msg=期待&num=6&page=2",
            "Stickers: next page retains the reaction without another screenshot");
          response="https://example.org/private/期待.jpg";
          await panel.CheckPipe(bound+"suggest\t"+contextual);
          Assert(mock.LastSearch=="?msg=万能回复&num=6&page=1"&&calls==2,"Stickers: untrusted output cannot become a query");
          model.WritingScreenshot=false;
          var plain=await panel.CheckPipe(bound+"suggest\t"+contextual);
          Assert(plain.StartsWith("~B\t")&&captures==2&&calls==2,"Stickers: disabled screenshot never invokes vision");
        }finally{panel.TestPipeOrigin=priorOrigin;service.TestCodex=previous;panel.SwapTestProfile(priorModel);}
        var tiles=panel.Get<UniformGrid>("StickerTiles");
        async Task<StickerBrowser> Ready(Func<StickerBrowser,bool> done){
          var watch=Stopwatch.StartNew();
          while(watch.ElapsedMilliseconds<22000){
            var view=panel.TestStickerView;
            if(view!=null&&done(view)){panel.Window.UpdateLayout();return view;}
            await Task.Delay(40);
          }
          throw new Exception("Sticker panel timeout "+panel.Get<TextBlock>("ModelTip").Text);
        }
        await CheckCommandTools(mock,live);
        Box("Keys").Text="<"+contextual+">";
        var reaction=await Ready(v=>v.Items.Length==6);
        Assert(reaction.Recommendation&&tiles.IsVisible&&mock.LastSearch=="?msg=万能回复&num=6&page=1",
          "Stickers: panel's casual request shows pictures when no source window exists");
        Click("Clear");
        Box("Keys").Text="srf";
        var selected=await Result();
        Assert(StickerCommand.Safe(selected)&&panel.Get<Button>("StickerEntry").IsVisible,"Stickers: candidate search entry");
        Click("StickerEntry");
        var fromWord=await Ready(v=>v.Items.Length==6);
        Assert(fromWord.Keyword==selected,"Stickers: only the chosen candidate is searched");
        Click("Clear");
        mock.Started=new TaskCompletionSource<bool>();
        mock.Cancelled=new TaskCompletionSource<bool>();
        Box("Keys").Text="<找个无语的表情包>";
        Assert(await Task.WhenAny(mock.Started.Task,Task.Delay(3000))==mock.Started.Task,"Stickers: pending panel search");
        Click("Clear");
        Box("Keys").Text="srf";
        Assert(await Task.WhenAny(mock.Cancelled.Task,Task.Delay(3000))==mock.Cancelled.Task&&await mock.Cancelled.Task&&
          await Result()==selected&&!tiles.IsVisible&&panel.TestStickerView==null,"Stickers: clear cancels the request and keeps new candidates");
        mock.Started=null;
        Click("Clear");
        if(live){
          await StickerSearchChecks.LiveBackup();
          panel.TestStickerClient=null;
        }
        Box("Keys").Text="<表情 鼓掌>";
        var initial=await Ready(v=>v.Items.Length>0);
        var ids=initial.Items.Select(i=>i.Id).ToArray();
        Assert(tiles.IsVisible&&!List.IsVisible&&tiles.Children.Count==6&&tiles.ActualHeight>100,"Stickers: real panel shows six tiles");
        void Tile(int icon)=>((Grid)tiles.Children[0]).Children.OfType<Button>().ElementAt(icon).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Tile(1);await Ready(v=>v.Starred(0));
        if(live)Snap("sticker-results");
        Click("StickerNext");
        var second=await Ready(v=>v.Page==2);
        Assert(second.Items.All(i=>!ids.Contains(i.Id)),"Stickers: unique next batch");
        Click("StickerSaved");await Ready(v=>v.Local&&v.Items.Length==1);
        Tile(0);await Ready(v=>copies==2);
        Click("StickerSaved");await Ready(v=>!v.Local&&v.Page==2);
        Click("Clear");Click("StickerEntry");await Ready(v=>v.Local&&v.Items.Length==1);
        Tile(1);await Ready(v=>v.Local&&v.Items.Length==0);
        Click("Clear");
        Assert(!tiles.IsVisible&&tiles.Children.Count==0&&panel.Get<Button>("Confirm").IsVisible,
          "Stickers: collection, removal and exit restore ordinary composition");
      }finally{
        panel.TestStickerCopy=null;panel.TestPipeOrigin=null;panel.TestStickerClient=null;
        Box("Keys").Clear();panel.StickerTestPage(original);
      }
    }
  }
}
#endif
