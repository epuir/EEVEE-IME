#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckWebsites(){
      var store=new WebsiteLibrary(folder);
      var w=panel.Window;
      var list=panel.Get<ListBox>("WebList");
      var status=panel.Get<TextBlock>("WebStatus");
      bool Shown(string name)=>panel.Get<FrameworkElement>(name).IsVisible;
      async Task Ready(){
        for(int i=0;i<2700&&(!panel.Get<Grid>("WebsitesPage").IsEnabled||Shown("WebPrintProgress")||status.Text.StartsWith("正在读取"));i++)
          await Task.Delay(20);
        w.UpdateLayout();
        if(!panel.Get<Grid>("WebsitesPage").IsEnabled||Shown("WebPrintProgress")||status.Text.StartsWith("正在读取"))throw new Exception("Website action timed out: "+status.Text);
      }
      IEnumerable<Button> Buttons(DependencyObject root){
        if(root is Button button)yield return button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
          foreach(var child in Buttons(VisualTreeHelper.GetChild(root,i)))yield return child;
      }
      async Task Row(string command){
        w.UpdateLayout();
        list.ScrollIntoView(list.Items[0]);w.UpdateLayout();
        var root=list.ItemContainerGenerator.ContainerFromIndex(0);
        var button=Buttons(root).First(b=>b.Tag as string==command);
        if(!button.IsVisible||!button.IsEnabled)throw new Exception("Missing "+command);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Ready();
      }
      async Task CheckPanes(StitchWindow window,int count){
        var panes=window.TestPanes;
        for(int i=0;i<260&&panes.Any(p=>p.TestView?.CoreWebView2?.DocumentTitle!="Local fixture");i++)await Task.Delay(50);
        Assert(panes.Length==count&&panes.All(p=>p.TestView?.CoreWebView2?.DocumentTitle=="Local fixture"),
          "Website UI: each of the "+count+" browser panes finished loading its local test page");
      }
      var page=ResearchDocument.Parse(ExamplePageJson,u=>true,new DateTime(2026,6,1));
      var report=ResearchPage.Save(folder,page,()=>true,CancellationToken.None);
      var urls=new[]{new PageCandidate("旅行手册","https://example.org/travel"),new PageCandidate("城市地图","https://example.net/map")};
      var local=new LocalWebFile(folder,StitchDocument.Render(urls));
      local.Write(()=>true,CancellationToken.None);
      store.Add("https://example.com/library","我的阅读清单");
      string launched=null;DataObject clip=null;
      panel.TestWebLaunch=path=>launched=path;
      panel.TestWebCopy=data=>clip=data;
      Click("NavWebsites");await Ready();
      Assert(Shown("WebList")&&list.Items.Count==3&&panel.Get<TextBlock>("HubTitle").Text=="网站管理",
        "Website UI: scan saved pages and links when opening the center");
      var nav=panel.Get<Button>("NavWebsites");
      Click("HubSettings");w.UpdateLayout();
      Assert(Shown("NavGeneral")&&nav.TranslatePoint(new Point(0,nav.ActualHeight),w).Y<panel.Get<Button>("NavInput").TranslatePoint(new Point(),w).Y,
        "Website UI: main navigation fits above expanded settings");
      Click("HubSettings");
      Click("WebLocal");Assert(list.Items.Count==2,"Website UI: filter local pages");
      Box("WebSearch").Text="example.net";
      Assert(list.Items.Count==1,"Website UI: find a page by its source domain");
      await Row("star");Assert(store.Load().Single(p=>p.Stitched).Favorite,"Website UI: star a stitched page");
      await Row("share");
      Assert(Shown("WebOriginal")&&Shown("WebMakePdf")&&Shown("WebLinksPdf")&&clip==null&&!store.Shares().Any(),
        "Website UI: choose a format before sharing without touching the clipboard");
      Snap("web-share-stitched");
      Click("WebOriginal");await Ready();
      Assert(clip.GetFileDropList().Cast<string>().Single()==local.FileName&&store.Shares().Length==1&&status.Text.Contains("Ctrl + V"),
        "Website UI: forward the real HTML file and record the clipboard event");
      await Row("detail");
      Assert(Shown("WebSources")&&panel.Get<StackPanel>("WebSourceList").Children.Count==2&&Shown("WebRejoin"),
        "Website UI: show the original sources and actions");
      Snap("website-detail");
      var source=Buttons(panel.Get<StackPanel>("WebSourceList")).First(x=>(string)x.Content=="收藏");
      source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Ready();
      Assert(store.Load().Any(x=>x.Url==urls[0].Url&&x.Favorite),"Website UI: favorite a source separately");
      Click("WebRejoin");
      var picker=Application.Current.Windows.OfType<StitchWindow>().Single();
      Assert(picker.Content is StitchPicker&&picker.FilePage==null,"Website UI: change a layout in the picker before opening sites");
      picker.Close();
      Click("WebOpen");await Ready();
      var viewer=Application.Current.Windows.OfType<StitchWindow>().Single();
      await CheckPanes(viewer,2);
      Assert(viewer.TestPanes.Length==2&&viewer.FilePage.FileName==local.FileName&&viewer.FilePage.Intact()&&
        Directory.GetFiles(Path.GetDirectoryName(local.FileName),"*.html").Length==2,
        "Website UI: restore both panes without making another HTML file");
      viewer.Close();
      Box("WebName").Text="海边旅行计划";Click("WebSave");await Ready();
      Assert(Shown("WebBrowse")&&store.Load().First().Title=="海边旅行计划","Website UI: rename without touching the saved document");
      Click("WebReset");Click("WebRecent");Click("WebAdd");
      Box("WebAddress").Text="file:///C:/bad.html";Click("WebSave");await Ready();
      Assert(Shown("WebEdit")&&status.Text.Contains("公开"),"Website UI: reject a non-web address in place");
      Box("WebAddress").Text="example.org/design";Box("WebName").Text="设计灵感";Click("WebSave");await Ready();
      Assert(list.Items.Count==4&&store.Load().First().Url=="https://example.org/design","Website UI: add a public favorite using a bare domain");
      await Row("share");Click("WebOriginal");await Ready();
      Assert(clip.GetText()=="https://example.org/design"&&store.Shares().Length==2,"Website UI: copy an ordinary URL as text");
      panel.TestWebCopy=data=>throw new IOException();
      await Row("share");Click("WebOriginal");await Ready();
      Assert(store.Shares().Length==2&&status.Text.Contains("复制失败"),"Website UI: no recorded transfer on failed copy");
      Click("WebCancelShare");
      panel.TestWebCopy=data=>clip=data;
      Click("WebShares");
      Assert(list.Items.Count==2&&Shown("WebClear"),"Website UI: clipboard history");
      Snap("website-transfers");
      Click("WebClear");Assert(store.Shares().Length==2,"Website UI: confirm before clearing");
      Click("WebClear");await Ready();
      Assert(!store.Shares().Any()&&Shown("WebBlank")&&store.Load().Length==5,"Website UI: clear transfers only");
      Click("WebRecent");
      Box("WebSearch").Text="AI 生成";await Row("open");
      Assert(launched==report.FileName&&store.Load().First().Name==Path.GetFileName(report.FileName),
        "Website UI: opening a saved AI page moves it to the top");
      string PdfFile()=>clip.GetFileDropList().Cast<string>().Single();
      int reads=0;
      WebsitePdf.TestRead=(url,ct)=>{
        Interlocked.Increment(ref reads);
        return Task.FromResult(url==urls[1].Url?null:"海边旅行手册\n清晨从码头出发，沿海岸向东走，经过白色灯塔后就能看见沙滩。\n带上饮用水和遮阳帽，返程请参考地图。");
      };
      await Row("share");
      Assert(Shown("WebMakePdf")&&!Shown("WebLinksPdf"),"Website PDF: local report only offers HTML or PDF");
      Snap("web-share-report");
      Click("WebMakePdf");await Ready();
      Assert(!Shown("WebFormat")&&Shown("WebPdfFolder")&&store.Shares().Single().Pdf&&reads==0,
        "Website PDF: render a report locally and record PDF format. "+status.Text);
      var originalPdf=PdfFile();
      Assert(originalPdf.EndsWith(".pdf")&&File.ReadAllBytes(originalPdf).Length>1000&&report.Intact(),
        "Website PDF: clipboard contains a complete file and original HTML remains intact");
      File.Copy(originalPdf,Path.Combine(where,"report.pdf"));
      await Row("detail");Click("WebShare");Click("WebMakePdf");await Ready();
      Assert(File.Exists(originalPdf)&&PdfFile()!=originalPdf&&store.Shares().Length==2,
        "Website PDF: repeated exports from details preserve existing files");
      Click("WebBack");
      Box("WebSearch").Text="海边";
      await Row("share");Click("WebLinksPdf");await Ready();
      Assert(reads==0&&store.Shares().Length==3&&store.Shares()[0].Pdf,"Website PDF: offline list does not request any website");
      File.Copy(PdfFile(),Path.Combine(where,"links.pdf"));
      await Row("share");Click("WebMakePdf");await Ready();
      Assert(reads==2&&store.Shares().Length==4&&status.Text.Contains("1 个网站仅保留链接"),"Website PDF: keep partial readings when one source fails");
      File.Copy(PdfFile(),Path.Combine(where,"collection.pdf"));
      Box("WebSearch").Text="设计灵感";
      await Row("share");Click("WebMakePdf");await Ready();
      Assert(reads==3&&store.Shares().First().Entry.Name==""&&store.Shares().First().Pdf,"Website PDF: capture a single public link as a reading");
      var last=clip;
      WebsitePdf.TestRead=(url,ct)=>Task.FromResult<string>(null);
      await Row("share");Click("WebMakePdf");await Ready();
      Assert(Shown("WebFormat")&&status.Text.Contains("未读取")&&store.Shares().Length==5&&last==clip,
        "Website PDF: no empty document, clipboard change or receipt when extraction fails");
      Click("WebCancelShare");
      var pending=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
      WebsitePdf.TestRead=async(url,ct)=>{pending.TrySetResult(true);await Task.Delay(30000,ct);return "过期数据";};
      await Row("share");Click("WebMakePdf");await Task.WhenAny(pending.Task,Task.Delay(3000));
      Click("WebCancelShare");await Task.Delay(90);
      Assert(pending.Task.IsCompleted&&!Shown("WebFormat")&&last==clip&&store.Shares().Length==5,"Website PDF: cancellation cannot share a stale response");
      WebsitePdf.TestRead=null;
      Click("WebReset");Click("WebShares");Snap("web-pdf-transfers");
      Click("WebClear");Click("WebClear");await Ready();Click("WebRecent");
      Click("WebReset");Snap("website-recent");
      Click("WebJoin");
      picker=Application.Current.Windows.OfType<StitchWindow>().Single();
      Assert(picker.Content is StitchPicker,"Website UI: open picker with favorites");
      picker.Close();
      Box("WebSearch").Text="海边";
      File.AppendAllText(local.FileName,"<!--changed-->");
      await Row("share");Click("WebMakePdf");await Ready();
      Assert(!store.Shares().Any()&&status.Text.Contains("修改"),"Website UI: detect changed file before copying");
      Click("WebCancelShare");
      await Row("detail");Click("WebRemove");Click("WebRemove");await Ready();
      Assert(store.Load().Length==4&&File.Exists(local.FileName)&&Shown("WebBlank"),"Website UI: removal preserves the original file");
      Click("NavHome");Click("NavWebsites");await Ready();
      Assert(list.Items.Count==4&&Box("WebSearch").Text=="","Website UI: reopen the library without a stale search");
      RecentPages.Enabled=true;RecentPages.SetContextAllowed(true);
      try{
        RecentPages.Seed(new RecentPage("临时浏览","https://example.com/recent","不应保存的摘录"));
        Click("WebAdd");
        var fill=Buttons(panel.Get<StackPanel>("WebSourceList")).First(x=>(string)x.Content=="填入");
        RecentPages.Clear();fill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(Box("WebAddress").Text==""&&status.Text.Contains("过期")&&store.Load().Length==4,
          "Website UI: private browser context cannot be imported after expiry");
        Click("WebBack");
      }finally{RecentPages.Enabled=false;RecentPages.SetContextAllowed(false);}
      Click("WebJoin");
      var make=Application.Current.Windows.OfType<StitchWindow>().Single();
      var join=(Button)((StitchPicker)make.Content).FindName("JoinPages");
      Assert(join.IsEnabled,"Website UI: ready to combine bookmarked links");
      join.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      make.UpdateLayout();
      Buttons(make).Single(x=>x.Name=="ManageSites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      await Ready();
      Assert(make.FilePage.Intact()&&list.Items.Count==5&&store.Load().First().Stitched,
        "Website UI: save a new layout and return to the library from its toolbar");
      Click("WebJoin");
      var another=Application.Current.Windows.OfType<StitchWindow>().Single(x=>x!=make);
      Assert(another.Content is StitchPicker,"Website UI: new picker remains available when a layout is open");
      another.Close();
      await CheckPanes(make,3);
      make.Close();
      Click("NavGeneral");
      var landing=panel.Get<ComboBox>("LandingPage");landing.SelectedIndex=4;
      panel.Reveal();await Ready();
      Assert(Shown("WebList"),"Website UI: use manager as the optional startup page");
      landing.SelectedIndex=0;
      for(int i=0;i<9;i++)store.Add("https://example.net/guide/"+i,"旅行指南 "+(i+1));
      store.Add("https://www.example.org/trips","自驾旅行攻略与沿途景点的长标题示例，用来确认标题不会挤掉星标和转发按钮");
      var skin=SkinUI.Current;
      SkinUI.Apply(5,true);Click("WebRefresh");await Ready();Snap("website-night");
      Assert(list.Items.Count==15&&Buttons(list.ItemContainerGenerator.ContainerFromIndex(0)).Any(x=>x.Tag as string=="share"&&x.IsVisible),
        "Website UI: long names in the night theme keep sharing controls visible");
      SkinUI.Apply(skin.Id,skin.Dark);
      Click("NavHome");
    }
  }
}
#endif
