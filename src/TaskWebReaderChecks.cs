#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace EeveeIme {
  internal static partial class Checks {
    internal static string TaskWebTestRoot=>folder;
    static int webImageLoads,webExcludedLoads,webCdnLoads;
    static byte[] WebPicture(int index){
      var color=new[]{Brushes.SteelBlue,Brushes.SeaGreen,Brushes.DarkOrange,Brushes.MediumPurple}[index];
      var sheet=new DrawingVisual();
      using(var g=sheet.RenderOpen()){
        g.DrawRectangle(Brushes.WhiteSmoke,null,new Rect(0,0,360,190));
        g.DrawRoundedRectangle(color,null,new Rect(9,10,342,34),8,8);
        for(int i=0;i<6;i++){
          double height=20+((i+3)*(index+5)*13%100);
          g.DrawRoundedRectangle(color,null,new Rect(18+i*56,178-height,42,height),4,4);
        }
      }
      var image=new RenderTargetBitmap(360,190,96,96,PixelFormats.Pbgra32);
      image.Render(sheet);
      var png=new PngBitmapEncoder();
      png.Frames.Add(BitmapFrame.Create(image));
      using(var bytes=new MemoryStream()){png.Save(bytes);return bytes.ToArray();}
    }
    internal static void BindTaskWebFixture(CoreWebView2 browser){
      webImageLoads=webExcludedLoads=webCdnLoads=0;
      string Img(int i)=>"<img src='data:image/png;base64,"+Convert.ToBase64String(WebPicture(i))+"'>";
      string pictures="<section id='diagrams'>"+Img(0)+Img(1)+Img(0)+"<div hidden>"+Img(2)+"</div></section>";
      var download=WebPicture(3);
      var external=WebPicture(2);
      browser.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
      browser.WebResourceRequested+=(s,e)=>{
        if(e.Request.Uri=="https://pictures.example.test/example.png"){
          webCdnLoads++;
          e.Response=browser.Environment.CreateWebResourceResponse(new MemoryStream(external),200,"OK","Content-Type: image/png");
          return;
        }
        if(e.Request.Uri=="https://tasks.example.test/assets/example.png"){
          webImageLoads++;
          e.Response=browser.Environment.CreateWebResourceResponse(new MemoryStream(download),200,"OK","Content-Type: image/png");
          return;
        }
        if(e.Request.Uri.Contains("/blocked/"))webExcludedLoads++;
        string page=@"<!doctype html><meta charset=utf-8><title>子任务测试</title>
          <h1>策划案</h1><p>活动规则</p><p>可删去的文字</p>
          <p hidden>隐藏字段</p><div style='display:none'>未显示</div>
          <div aria-hidden='true'><b>无障碍隐藏</b></div>
          <p style='visibility:hidden'>不可见</p><span style='opacity:0'>透明</span>
          <div style='height:0;overflow:hidden'>折叠</div>
          <p contenteditable>正在编辑</p><p role=textbox>输入区</p>
          <input value='账户'><input type=password value='密码' id=pwd>
          <select><option>表单选项</option></select><textarea>草稿</textarea>
          <iframe srcdoc='<p>内嵌页</p>'></iframe>
          <p><a download href='/assets/example.png'>附件图片</a></p>
          <a href='/blocked/ordinary.png' aria-label='ordinary' style='display:inline-block;width:120px;height:25px'></a>
          <a download hidden href='/blocked/hidden.png'>不可见附件</a>"+pictures;
        e.Response=browser.Environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(page)),200,"OK",
          "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data: https://pictures.example.test; connect-src 'self'");
      };
    }
    static async Task CheckTaskWebReader(){
      const string address="https://tasks.example.test/plans?id=42#detail";
      string project=Guid.NewGuid().ToString("N"),saved=null;
      byte[][] stored=null;
      var w=new TaskWebReader("策划案 · 测试",address,(text,pics)=>{saved=text;stored=pics;return true;},project,2);
      var content=w.TestContent;
      async Task Wait(Func<bool> condition,string title){
        for(int i=0;i<300&&!condition();i++)await Task.Delay(50);
        Assert(condition(),"Task web: "+title+" · "+w.TestStatus);
      }
      bool CanRead()=>ButtonIn(w,"TaskWebRead")?.IsEnabled==true;
      try{
        w.Show();w.UpdateLayout();
        await Wait(CanRead,"intercepted offline fixture");
        var browser=w.TestBrowser;
        Assert(!browser.Settings.IsPasswordAutosaveEnabled&&!browser.Settings.IsGeneralAutofillEnabled&&
          !browser.Settings.AreHostObjectsAllowed&&!browser.Settings.IsWebMessageEnabled&&
          !browser.Profile.IsInPrivateModeEnabled&&browser.Environment.UserDataFolder.TrimEnd('\\').EndsWith(project)&&
          w.TestPreview.Text==""&&saved==null&&webImageLoads==0,"Task web: dedicated persistent browser, no automatic capture");
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestStatus.Contains("登录控件"),"login form refused");
        Assert(webImageLoads==0&&content.TestChecks.Count==0,"Task web: no image retrieval on login page");
        await browser.ExecuteScriptAsync("document.querySelector('#pwd').remove()");
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestPreview.IsVisible,"explicit read presents preview");
        Assert(w.TestPreview.Text=="策划案\r\n活动规则\r\n可删去的文字\r\n附件图片"&&saved==null,
          "Task web: visible text only, excludes hidden subtrees, forms, editable areas and frames");
        Assert(webImageLoads==1&&webExcludedLoads==0&&content.TestChecks.Count==3&&content.Selected.Length==0,
          "Task web: two visible unique images and one explicit same-origin image attachment, unchecked");
        content.TestChecks[1].IsChecked=true;
        Assert(!ButtonIn(w,"TaskWebSave").IsEnabled,"Task web: requires acknowledgement before replacing prior images");
        w.TestReplace.IsChecked=true;
        ChatSnap(w,"-task-web");
        Press(w,"TaskWebImage2");
        w.UpdateLayout();
        Assert(ButtonIn(w,"TaskWebZoom").IsVisible,"Task web: inspect image at full size");
        Press(w,"TaskWebZoom");Press(w,"TaskWebCloseImage");
        string local=Path.Combine(folder,"offline-image.png");
        File.WriteAllBytes(local,WebPicture(3));
        content.TestPaste(new DataObject(DataFormats.FileDrop,new[]{local}));
        await Wait(()=>!content.Busy&&content.TestChecks.Count==4,"manual file import");
        for(int i=0;i<5;i++)content.TestPaste(new DataObject("PNG",WebPicture(i%4)));
        Assert(content.TestChecks.Count==9&&content.Selected.Length==1,"Task web: files and clipboard images need selection too");
        for(int i=0;i<TaskMaterial.MaxPictures;i++)content.TestChecks[i].IsChecked=true;
        Assert(content.Selected.Length==8&&!content.TestChecks[8].IsEnabled,"Task web: cap selection at eight");
        Press(w,"TaskWebBack");
        Assert(w.TestPreview.Text==""&&saved==null&&content.TestChecks.Count==0&&w.TestReplace.IsChecked==false,
          "Task web: cancel discards preview, pictures and acknowledgement");
        await browser.ExecuteScriptAsync("history.replaceState(null,'','/plans?id=43#detail')");
        await Wait(()=>!CanRead(),"different query disabled");
        Press(w,"TaskWebRead");
        Assert(w.TestPreview.Text==""&&saved==null,"Task web: other page cannot be read");
        await browser.ExecuteScriptAsync("history.replaceState(null,'','/plans?id=42#detail');window.diagrams=document.querySelector('#diagrams');document.body.replaceChildren(window.diagrams)");
        await Wait(CanRead,"return to exact address");
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestPreview.IsVisible,"images without text");
        w.TestReplace.IsChecked=true;
        Assert(w.TestPreview.Text.Length==0&&content.TestChecks.Count==2&&!ButtonIn(w,"TaskWebSave").IsEnabled,
          "Task web: no implicit save on image-only page");
        content.TestChecks[0].IsChecked=true;
        Assert(ButtonIn(w,"TaskWebSave").IsEnabled,"Task web: selected picture alone can be saved");
        await browser.ExecuteScriptAsync("document.body.insertAdjacentHTML('afterbegin','<input type=password>')");
        Press(w,"TaskWebSave");
        await Wait(()=>!w.TestPreview.IsVisible&&w.IsEnabled,"login appeared during review");
        Assert(saved==null&&content.TestChecks.Count==0,"Task web: reject a save after login state changed");
        await browser.ExecuteScriptAsync("document.body.replaceChildren(window.diagrams);document.body.insertAdjacentHTML('afterbegin','<p>'+ '字'.repeat(20500)+'</p>')");
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestPreview.IsVisible,"long preview");
        Assert(w.TestPreview.Text.Length==TaskMaterial.MaxSnapshot&&w.TestStatus.Contains("截取"),"Task web: snapshot cap and warning");
        content.TestChecks[0].IsChecked=true;
        await browser.ExecuteScriptAsync("location.hash='other'");
        await Wait(()=>w.TestPreview.Text==""&&!CanRead()&&content.TestChecks.Count==0,"route change invalidates text and images");
        Press(w,"TaskWebSave");
        Assert(saved==null,"Task web: cannot save stale content");
        // A rich text plan like the screenshot: a read-only editor, long
        // spreadsheet, a nested scrolling area, a canvas, CSS and CDN images.
        await browser.ExecuteScriptAsync(@"(()=>{
          const root=document.createElement('article');
          root.contentEditable='false';
          root.innerHTML='<div>任务单 · 奖励调整</div><div>美术效果图</div>'+
            '<div id=sheet style=""overflow:auto;height:75px""><div style=""height:95px""></div></div>'+
            '<div id=art style=""display:flex;gap:10px""><canvas width=132 height=78></canvas>'+
            '<div id=bg style=""width:180px;height:95px;background-size:contain""></div>'+
            '<img width=180 height=95 src=""https://pictures.example.test/example.png""></div>'+
            '<div contenteditable=true>草稿区</div><div hidden>隐藏区</div>';
          document.body.replaceChildren(root);
          const c=root.querySelector('canvas'),g=c.getContext('2d');
          g.fillStyle='#1652aa';g.fillRect(0,0,132,78);
          const b=document.createElement('canvas');b.width=1360;b.height=42;
          const paint=b.getContext('2d');paint.fillStyle='#59a76f';paint.fillRect(0,0,b.width,b.height);
          const strip=new Image();strip.width=620;strip.height=22;strip.src=b.toDataURL();
          root.querySelector('#sheet').append(strip);
          root.querySelector('#bg').style.backgroundImage='url('+window.diagrams.children[1].src+')';
          root.querySelector('[contenteditable=true]').append(window.diagrams.children[0].cloneNode());
          root.querySelector('[hidden]').append(window.diagrams.children[1].cloneNode());
          const thumb=window.diagrams.children[0].cloneNode();thumb.width=147;thumb.height=38;
          root.querySelector('#art').append(thumb);
          location.hash='detail';
        })()");
        await Wait(()=>CanRead()&&webCdnLoads==1,"intercepted simulated third-party image");
        await Task.Delay(250);
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestPreview.IsVisible,"rich task read");
        Assert(w.TestPreview.Text.Contains("美术效果图")&&!w.TestPreview.Text.Contains("草稿区")&&!w.TestPreview.Text.Contains("隐藏区"),
          "Task web: read-only editor allowed, editable and hidden siblings excluded");
        Assert(content.TestChecks.Count==5&&content.Selected.Length==0&&webCdnLoads==1&&webExcludedLoads==0,
          "Task web: wide sheet in nested scroller, thumbnail, canvas, CSS and cross-site image without refetch, total "+content.TestChecks.Count);
        ChatSnap(w,"-task-rich-images");
        content.TestChecks[1].IsChecked=true;
        var keep=content.Selected.Single();
        w.TestReplace.IsChecked=true;
        Press(w,"TaskWebSelect");
        Assert(!w.TestPreview.IsVisible&&ButtonIn(w,"TaskWebFreeze").IsVisible,"Task web: scroll before choosing an area");
        Press(w,"TaskWebResume");
        Assert(content.Selected.Single()==keep&&w.TestPreview.IsVisible,"Task web: return from browser keeps selection");
        Press(w,"TaskWebSelect");
        await Task.Delay(200);
        Press(w,"TaskWebFreeze");
        await Wait(()=>w.TestCrop.IsVisible,"freeze visible WebView only");
        Assert(!ButtonIn(w,"TaskWebCropAdd").IsEnabled,"Task web: must select an area first");
        w.TestCrop.TestSelect(new Rect(10,12,128,76));
        ChatSnap(w,"-task-crop");
        Press(w,"TaskWebCropAdd");
        Assert(w.TestPreview.IsVisible&&content.TestChecks.Count==6&&content.Selected.Single()==keep&&w.TestReplace.IsChecked==true,
          "Task web: crop appended unchecked, keeps prior choices");
        using(var bytes=new MemoryStream((byte[])content.TestChecks[5].Tag)){
          var crop=new JpegBitmapDecoder(bytes,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
          Assert(crop.PixelWidth==128&&crop.PixelHeight==76,"Task web: only selected pixels retained");
        }
        Press(w,"TaskWebSelect");await Task.Delay(150);Press(w,"TaskWebFreeze");
        await Wait(()=>w.TestCrop.IsVisible,"second crop");
        Press(w,"TaskWebCropCancel");
        Assert(w.TestPreview.IsVisible&&content.TestChecks.Count==6&&content.Selected.Single()==keep,"Task web: cancel leaves preview intact");
        Press(w,"TaskWebSelect");
        await browser.ExecuteScriptAsync("document.body.insertAdjacentHTML('afterbegin','<input type=password>')");
        Press(w,"TaskWebFreeze");
        await Wait(()=>!w.TestCrop.IsVisible&&content.TestChecks.Count==0&&CanRead(),"login during picking discards preview");
        await browser.ExecuteScriptAsync("location.hash='other'");
        await Wait(()=>!CanRead(),"leave simulated plan");
        await browser.ExecuteScriptAsync("document.body.replaceChildren(window.diagrams);document.body.insertAdjacentHTML('afterbegin','<p>活动规则</p><p>删掉</p>');location.hash='detail'");
        await Wait(CanRead,"exact route recovered");
        Press(w,"TaskWebRead");
        await Wait(()=>w.TestPreview.IsVisible,"review again");
        w.TestPreview.Select(4,w.TestPreview.Text.Length-4);
        Press(w,"TaskWebRemove");
        Assert(w.TestPreview.Text=="活动规则"&&saved==null,"Task web: remove selected text locally");
        content.TestChecks[1].IsChecked=true;
        var selected=content.Selected.Single();
        w.TestReplace.IsChecked=true;
        Press(w,"TaskWebSave");
        await Wait(()=>!w.IsVisible,"save confirmed");
        Assert(saved=="活动规则"&&stored.Length==1&&stored[0].SequenceEqual(selected),"Task web: only confirmed text and checked image saved");
        var snapshot=new TaskWebPreview("策划案 · 测试",saved,stored);
        try{
          snapshot.Show();snapshot.UpdateLayout();
          Assert(ButtonIn(snapshot,"TaskWebFiles")==null&&ButtonIn(snapshot,"TaskWebPaste")==null&&
            ButtonIn(snapshot,"TaskWebSave")==null,"Task web: offline snapshot is read-only");
          ChatSnap(snapshot,"-task-web-snapshot");
          Press(snapshot,"TaskWebImage1");snapshot.UpdateLayout();
          Assert(ButtonIn(snapshot,"TaskWebZoom").IsVisible,"Task web: offline stored image opens without browser");
        }finally{snapshot.Close();}
        var partial=new TaskWebPreview("缺少图片",saved,new byte[][]{null,stored[0]});
        try{
          partial.Show();partial.UpdateLayout();
          Assert(ButtonIn(partial,"TaskWebImage1")==null&&ButtonIn(partial,"TaskWebImage2")?.IsVisible==true,
            "Task web: a missing picture does not hide or renumber the remaining images");
        }finally{partial.Close();}
      }finally{if(w.IsVisible)w.Close();}
    }
  }
}
#endif
