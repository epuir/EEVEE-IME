#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace EeveeIme {
  internal static class StitchTestSite {
    internal static void Bind(CoreWebView2 browser){
      browser.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
      browser.WebResourceRequested+=(s,e)=>{
        var bytes=Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Local fixture</title>"+
          "<h1>示例内容</h1><input id='draft'><video id='player' controls></video><button id='tab'>课程标签</button>");
        e.Response=browser.Environment.CreateWebResourceResponse(new MemoryStream(bytes),200,"OK",
          "Content-Type: text/html; charset=utf-8\r\nX-Frame-Options: DENY\r\nContent-Security-Policy: frame-ancestors 'none'");
      };
    }
  }
  internal static partial class Checks {
    static int StitchProbe(Application app){
      int result=1;
      Directory.CreateDirectory(folder);
      panel=new PanelApp(folder,false);
      app.MainWindow=panel.Window;
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        StitchWindow window=null;
        try{
          CheckStitchDocument();
          string a="https://learn.example.com/lessons",b="https://learn.example.com/unselected",c="https://listen.example.com/english";
          var options=new[]{new PageCandidate("英语入门课程",a,"按章节浏览课程和配套练习。"),
            new PageCandidate("词汇练习",b,"通过随堂练习巩固词汇。"),new PageCandidate("英语听力与跟读",c,"打开播放器，边听边练习。")};
          window=new StitchWindow(folder,options);
          window.Show();window.UpdateLayout();
          var picker=(StitchPicker)window.Content;
          void Press(string name)=>((Button)picker.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          var first=(CheckBox)picker.FindName("PickSite1");
          ((CheckBox)picker.FindName("PickSite2")).IsChecked=false;
          first.IsChecked=false;
          var text=(TextBox)picker.FindName("SiteUrl");
          text.Text="file:///C:/private";
          Press("AddSite");
          Assert(!((Button)picker.FindName("JoinPages")).IsEnabled&&picker.FindName("PickSite4")==null&&window.FilePage==null,
            "Stitch picker: disallow file URLs and a single website");
          text.Text=a;Press("AddSite");
          Assert(picker.FindName("PickSite4")==null,"Stitch picker: reject duplicates");
          text.Text="https://speak.example.com/lesson";Press("AddSite");
          Assert(picker.FindName("PickSite4") is CheckBox added&&added.IsChecked==true,"Stitch picker: allow manually adding a public site");
          text.Text="";((CheckBox)picker.FindName("PickSite4")).IsChecked=false;
          first.IsChecked=true;
          window.UpdateLayout();
          ChatSnap(window,"-stitch");
          Press("JoinPages");
          Assert(window.FilePage!=null&&window.FilePage.Intact(),"Stitch: save a separate HTML file without a model");
          var html=File.ReadAllText(window.FilePage.FileName);
          Assert(html.Contains(a)&&html.Contains(c)&&!html.Contains(b)&&!html.Contains("speak.example.com"),"Stitch: keep exact chosen origins only");
          Assert(StitchPicker.ReadLinks(html).SequenceEqual(new[]{a,c})&&
            StitchPicker.ReadLinks(ResearchDocument.Parse(ExamplePageJson,u=>u==ExamplePageUrl,DateTime.Today).Html)
              .SequenceEqual(new[]{ExamplePageUrl})&&StitchPicker.ReadLinks("<iframe src='https://learn.example.com/'>").Length==0,
            "Stitch: read links from either EEVEE file format without executing the document");
          var sites=window.TestPanes;
          Assert(sites.Length==2,"Stitch: independent browser controls");
          for(int i=0;i<260&&sites.Any(p=>p.TestView?.CoreWebView2?.DocumentTitle!="Local fixture");i++)await Task.Delay(50);
          var browsers=sites.Select(p=>p.TestView?.CoreWebView2).ToArray();
          Assert(browsers.All(v=>v!=null&&v.DocumentTitle=="Local fixture"&&v.Profile.IsInPrivateModeEnabled&&
            !v.Settings.AreHostObjectsAllowed&&!v.Settings.IsWebMessageEnabled),"Stitch: local test pages with framing denied work as separate private top-level views");
          Assert(browsers[0].Source==a&&browsers[1].Source==c,"Stitch: pages loaded at the correct origins");
          await browsers[0].ExecuteScriptAsync("window.testPlayer=player;draft.value='saved';tab.textContent='selected';");
          ButtonIn(window,"SiteTab2").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          await Task.Delay(100);
          Assert(!sites[0].IsVisible&&sites[1].IsVisible,"Stitch: single site focus");
          ButtonIn(window,"GridSites").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          await Task.Delay(100);
          Assert(sites.All(p=>p.IsVisible)&&await browsers[0].ExecuteScriptAsync("player===window.testPlayer&&draft.value==='saved'&&tab.textContent==='selected'")=="true",
            "Stitch: preserve original player object, input and tabs when returning to grid");
          result=0;
        }catch(Exception ex){Console.WriteLine(ex);}
        finally{window?.Close();panel.Window.Close();app.Shutdown(result);}
      }));
      return app.Run();
    }
  }
}
#endif
