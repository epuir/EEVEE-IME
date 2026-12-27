using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EeveeIme {
  // Use a top-level browser per site, with the runtime's normal security
  // boundaries. The host never receives page messages, credentials or DOM.
  internal sealed class SitePane:Border,IDisposable {
    static bool configured;
    readonly PageCandidate entry;
    readonly string directory;
    readonly TextBlock domain;
    readonly Grid body;
    readonly Action<bool> fullscreen;
    WebView2 view;
    bool disposed;
#if CHECK
    internal WebView2 TestView=>view;
    internal string TestStatus=>domain.Text;
#endif
    internal SitePane(PageCandidate entry,string folder,Action focus,Action<bool> fullscreen){
      this.entry=entry;
      this.fullscreen=fullscreen;
      directory=Path.Combine(folder,"SiteViewer");
      Margin=new Thickness(4);BorderThickness=new Thickness(1);BorderBrush=SkinUI.Border;
      Background=SkinUI.Wash;CornerRadius=new CornerRadius(8);
      var layout=new DockPanel();
      Child=layout;
      var top=new DockPanel{Margin=new Thickness(4,1,4,1)};
      DockPanel.SetDock(top,Dock.Top);layout.Children.Add(top);
      var right=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(right,Dock.Right);top.Children.Add(right);
      right.Children.Add(StitchWindow.Chip("FocusSite","切换","单页与分栏切换",focus));
      right.Children.Add(StitchWindow.Chip("OriginalSite","原站 ↗",entry.Url,OpenOriginal));
      top.Children.Add(StitchWindow.Chip("BackSite","‹","后退",()=>{
        try{if(view?.CoreWebView2?.CanGoBack==true)view.CoreWebView2.GoBack();}catch(InvalidOperationException){}
      }));
      top.Children.Add(StitchWindow.Chip("ReloadSite","↻","重新加载",()=>{
        try{if(view?.CoreWebView2!=null)view.CoreWebView2.Reload();else if(view==null)Start();}catch(InvalidOperationException){}
      }));
      domain=new TextBlock{Text=new Uri(entry.Url).IdnHost,FontWeight=FontWeights.SemiBold,Foreground=SkinUI.Ink,FontSize=13,
        TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,3,0)};
      top.Children.Add(domain);
      body=new Grid();
      layout.Children.Add(body);
      Loaded+=(s,e)=>Start();
    }
    internal static bool Web(string url)=>Uri.TryCreate(url,UriKind.Absolute,out var u)&&
      (u.Scheme==Uri.UriSchemeHttps||u.Scheme==Uri.UriSchemeHttp)&&u.HostNameType==UriHostNameType.Dns&&
      u.UserInfo.Length==0&&!u.IsLoopback&&u.IsDefaultPort&&u.Host.Contains(".");
    void OpenOriginal(){
      if(disposed||!PageCandidate.Allowed(entry.Url))return;
      try{Process.Start(new ProcessStartInfo(entry.Url){UseShellExecute=true})?.Dispose();}
      catch{domain.Text="未能打开原站";}
    }
    void Failed(string message){
      if(disposed)return;
      var old=view;view=null;
      body.Children.Clear();
      old?.Dispose();
      body.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(22),
        Foreground=SkinUI.Muted,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
    }
    internal static void EnsureLoader(){
      if(configured)return;
      CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime"));
      configured=true;
    }
    async void Start(){
      if(view!=null||disposed)return;
      try{
        EnsureLoader();
        if((File.GetAttributes(Path.GetDirectoryName(directory))&FileAttributes.ReparsePoint)!=0)throw new IOException();
        Directory.CreateDirectory(directory);
        if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        var browser=view=new WebView2{CreationProperties=new CoreWebView2CreationProperties{
          UserDataFolder=directory,IsInPrivateModeEnabled=true
        }};
        body.Children.Clear();
        body.Children.Add(browser);
        await browser.EnsureCoreWebView2Async();
        if(disposed||view!=browser)return;
        var core=browser.CoreWebView2;
        core.Settings.AreHostObjectsAllowed=false;
        core.Settings.IsWebMessageEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;
        core.Settings.IsGeneralAutofillEnabled=false;
        browser.AllowExternalDrop=false;
        core.NavigationStarting+=(s,e)=>{if(!Web(e.Uri))e.Cancel=true;};
        core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        core.DownloadStarting+=(s,e)=>e.Cancel=true;
        core.NewWindowRequested+=(s,e)=>{
          e.Handled=true;
          if(e.IsUserInitiated&&PageCandidate.Allowed(e.Uri)&&!disposed){
            try{Process.Start(new ProcessStartInfo(e.Uri){UseShellExecute=true})?.Dispose();}
            catch{domain.Text="未能打开新标签";}
          }
        };
        core.PermissionRequested+=(s,e)=>{if(!e.IsUserInitiated)e.State=CoreWebView2PermissionState.Deny;};
        core.SourceChanged+=(s,e)=>{
          if(disposed||view!=browser||!Web(core.Source))return;
          domain.Text=new Uri(core.Source).IdnHost;
          domain.ToolTip=new Uri(core.Source).GetLeftPart(UriPartial.Authority);
        };
        core.ContainsFullScreenElementChanged+=(s,e)=>{if(!disposed&&view==browser)fullscreen(core.ContainsFullScreenElement);};
        core.NavigationCompleted+=(s,e)=>{
          if(!disposed&&view==browser&&!e.IsSuccess&&e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
            domain.Text="加载失败 · 可重试或打开原站";
        };
#if CHECK
        // Automated checks must never load a real page. Intercept all requests
        // and supply a local stand-in, including a site that disallows framing.
        StitchTestSite.Bind(core);
#endif
        core.Navigate(entry.Url);
      }catch(Exception ex){
        Debug.WriteLine("SitePane initialization: "+ex.GetType().Name);
#if CHECK
        Console.WriteLine("SitePane test: "+ex.GetType().Name+" "+ex.Message);
#endif
        Failed("无法加载内置浏览器。请点「原站 ↗」或用「打开 HTML」在浏览器里查看。");
      }
    }
    public void Dispose(){
      if(disposed)return;
      disposed=true;
      view?.Dispose();view=null;
    }
  }
}
