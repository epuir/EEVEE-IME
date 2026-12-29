using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace EeveeIme {
  internal static class WebsitePdf {
    internal static string DirectoryName(string root)=>Path.Combine(root,"WebPages","PDF");

    static string Folder(string path){
      if(!WebArchive.LocalDirectory(path,true))throw new IOException();
      Directory.CreateDirectory(path);
      if(!WebArchive.LocalDirectory(path))throw new IOException();
      return path;
    }

    // Clipboard file drops outlive the originating window. Keep the completed
    // PDF beside the archive and never replace a previous copy or the HTML.
    internal static string Save(string root,string title,byte[] data){
      if(data==null||data.Length<128||Encoding.ASCII.GetString(data,0,5)!="%PDF-"||
        !Encoding.ASCII.GetString(data,data.Length-128,128).Contains("%%EOF"))
        throw new InvalidOperationException("未能生成完整的 PDF，请重试。");
      string folder=Folder(DirectoryName(root));
      var name=Regex.Replace(title??"",@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}<>:""/\\|?*]+"," ").Trim();
      if(name.Length>70)name=name.Substring(0,char.IsHighSurrogate(name[69])?69:70);
      name=name.TrimEnd(' ','.');
      if(!WebArchive.ValidName(name+".html"))name="EEVEE 网页";
      var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
      bool created=false;
      try{
        using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          created=true;
          stream.Write(data,0,data.Length);
          stream.Flush(true);
        }
        for(int n=1;n<=1000;n++){
          string target=Path.Combine(folder,name+(n==1?"":" ("+n+")")+".pdf");
          if(File.Exists(target)||Directory.Exists(target))continue;
          try{File.Move(temp,target);created=false;return target;}
          catch(IOException)when(File.Exists(target)){}
        }
        throw new IOException();
      }finally{if(created)try{File.Delete(temp);}catch{}}
    }

#if CHECK
    internal static Func<string,CancellationToken,Task<string>> TestRead;
#endif
    static async Task<string> Excerpt(PageCandidate source,CancellationToken ct){
      if(!PageCandidate.Allowed(source.Url))return null;
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try{
#if CHECK
          return TestRead==null?null:await TestRead(source.Url,deadline.Token);
#else
          return await PublicPageReader.Read(source.Url,()=>!deadline.IsCancellationRequested,deadline.Token);
#endif
        }catch(Exception)when(!ct.IsCancellationRequested){return null;}
      }
    }

    internal static async Task<(string Html,int Missing)> Prepare(WebsiteEntry item,WebArchive file,bool links,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(file!=null&&!file.Stitched)return (WebsitePrintLayout.Report(file.Html,item.Title),0);
      var sources=file?.Sources??new[]{new PageCandidate(item.Title,item.Url)};
      if(links)return (WebsitePrintLayout.Collection(item.Title,sources,null),0);
      var texts=await Task.WhenAll(sources.Select(p=>Excerpt(p,ct)));
      ct.ThrowIfCancellationRequested();
      int missing=texts.Count(string.IsNullOrWhiteSpace);
      if(missing==sources.Length)
        throw new InvalidOperationException(file==null?"未读取到公开正文，请改用网址链接。":"各站都未能读取正文，可改选「PDF 网址清单」。");
      return (WebsitePrintLayout.Collection(item.Title,sources,texts),missing);
    }

    // The print view gets only a static, locally composed document. Do not
    // navigate it to the saved HTML, its frames, a live origin or file://.
    internal static async Task<byte[]> Print(IntPtr owner,string root,string html,CancellationToken ct){
      const string address="https://print.eevee.invalid/document";
      ct.ThrowIfCancellationRequested();
      SitePane.EnsureLoader();
      var env=await CoreWebView2Environment.CreateAsync(null,Folder(Path.Combine(root,"WebsitePrinter")));
      ct.ThrowIfCancellationRequested();
      var options=env.CreateCoreWebView2ControllerOptions();
      options.IsInPrivateModeEnabled=true;
      var controller=await env.CreateCoreWebView2ControllerAsync(owner,options);
      try{
        controller.IsVisible=false;
        controller.Bounds=new System.Drawing.Rectangle(0,0,800,1132);
        ct.ThrowIfCancellationRequested();
        var web=controller.CoreWebView2;
        var settings=web.Settings;
        settings.IsScriptEnabled=false;
        settings.IsWebMessageEnabled=false;
        settings.AreHostObjectsAllowed=false;
        settings.IsPasswordAutosaveEnabled=false;
        settings.IsGeneralAutofillEnabled=false;
        web.NewWindowRequested+=(s,e)=>e.Handled=true;
        web.DownloadStarting+=(s,e)=>e.Cancel=true;
        web.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        web.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        web.NavigationStarting+=(s,e)=>{if(e.Uri!=address)e.Cancel=true;};
        bool delivered=false;
        var ready=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        web.WebResourceRequested+=(s,e)=>{
          if(e.Request.Uri==address&&e.ResourceContext==CoreWebView2WebResourceContext.Document&&!delivered){
            delivered=true;
            e.Response=env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)),200,"OK",
              "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n");
          }else e.Response=env.CreateWebResourceResponse(null,403,"Forbidden","");
        };
        web.NavigationCompleted+=(s,e)=>ready.TrySetResult(e.IsSuccess&&delivered&&web.Source==address);
        web.ProcessFailed+=(s,e)=>ready.TrySetResult(false);
        using(ct.Register(()=>ready.TrySetCanceled())){
          web.Navigate(address);
          if(!await ready.Task)throw new IOException();
        }
        ct.ThrowIfCancellationRequested();
        var print=env.CreatePrintSettings();
        print.PageWidth=210.0/25.4;
        print.PageHeight=297.0/25.4;
        print.MarginTop=print.MarginBottom=print.MarginLeft=print.MarginRight=0;
        print.ShouldPrintBackgrounds=true;
        print.ShouldPrintHeaderAndFooter=false;
        var result=web.PrintToPdfStreamAsync(print);
        var stopped=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using(ct.Register(()=>stopped.TrySetResult(true))){
          await Task.WhenAny(result,stopped.Task);
          ct.ThrowIfCancellationRequested();
          using(var stream=await result)
          using(var bytes=new MemoryStream()){
            stream.CopyTo(bytes);
            return bytes.ToArray();
          }
        }
      }finally{controller.Close();}
    }
  }
}
