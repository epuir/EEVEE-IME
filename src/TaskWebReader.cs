using System;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace EeveeIme {
  // WebView2 owns the login session. The only data crossing into the
  // snapshot store is the preview text and pictures confirmed by the user.
  internal sealed class TaskWebReader:Window {
    const int Limit=TaskMaterial.MaxSnapshot;
    readonly string bound,project;
    readonly Func<string,byte[][],bool> save;
    readonly WebView2 view=new WebView2();
    readonly Button home,read,back,remove,confirm,freeze,resume;
    readonly TaskWebCrop crop;
    readonly TextBlock origin=new TextBlock(),status=new TextBlock();
    readonly TaskWebContent content;
    readonly CheckBox replace;
    TextBox preview=>content.Text;
    bool closed,started,ready,reading,showing,truncated,saving,selecting;
    long generation;
    ulong navigation;
    string reviewedUrl;
#if CHECK
    internal CoreWebView2 TestBrowser=>view.CoreWebView2;
    internal TextBox TestPreview=>preview;
    internal TaskWebContent TestContent=>content;
    internal TaskWebCrop TestCrop=>crop;
    internal CheckBox TestReplace=>replace;
    internal string TestStatus=>status.Text;
#endif

    internal TaskWebReader(string title,string url,Func<string,byte[][],bool> save,string projectId,int previousPictures=0,bool autoBrief=false,bool hasBrief=false){
      bound=TaskWebsite.Normalize(url)??throw new ArgumentException(nameof(url));
      if(!Guid.TryParseExact(projectId,"N",out var id))throw new ArgumentException(nameof(projectId));
      project=id.ToString("N");
      this.save=save??throw new ArgumentNullException(nameof(save));
      Title="EEVEE · 子任务网页";TaskWebPreview.Configure(this);
      var layout=new DockPanel{Margin=new Thickness(16,12,16,12)};
      Content=layout;
      var header=new DockPanel();
      DockPanel.SetDock(header,Dock.Top);layout.Children.Add(header);
      header.Children.Add(SkinUI.Mascot(38,10));
      var actions=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(actions,Dock.Right);header.Children.Add(actions);
      Button Add(string name,string label,string tip,Action action){
        var b=StitchWindow.Chip(name,label,tip,action);
        actions.Children.Add(b);
        return b;
      }
      home=Add("TaskWebHome","返回绑定页","登录后回到绑定的完整网址",GoHome);
      read=Add("TaskWebRead","读取正文和图片","提取已加载的图片，部分图片只截取本页可见区域。确认后才保存",Read);
      resume=Add("TaskWebResume","返回预览","保留预览内容和已勾选的图片",()=>ResumePreview(null));
      freeze=Add("TaskWebFreeze","开始框选","仅截取内置浏览器当前可见区域，拖动选择图片",Freeze);
      freeze.Background=SkinUI.Selected;
      back=Add("TaskWebBack","放弃预览","不保存，返回网页",()=>ShowPreview(false));
      remove=Add("TaskWebRemove","删选中文字","移除预览中的选中文字，不改动网页",RemoveSelection);
      confirm=Add("TaskWebSave",previousPictures>0||hasBrief?"确认替换":"确认保存","加密保存正文和已勾选的图片",Save);
      read.Background=confirm.Background=SkinUI.Selected;
      var labels=new StackPanel{Margin=new Thickness(0,0,10,0)};
      labels.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=16,
        TextTrimming=TextTrimming.CharacterEllipsis});
      origin.FontSize=12;origin.Foreground=SkinUI.Muted;origin.TextTrimming=TextTrimming.CharacterEllipsis;
      labels.Children.Add(origin);header.Children.Add(labels);
      var help=new TextBlock{Foreground=SkinUI.Muted,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0),
        Text="确认后在本机加密保存最多 20,000 字和 "+TaskMaterial.MaxPictures+" 张图片。"+(autoBrief?"已开启自动总结，保存时将正文和勾选图片发给 OpenAI。":"首次用 Codex 总结前会询问。")+"AI 指令读取另行授权。"};
      DockPanel.SetDock(help,Dock.Bottom);layout.Children.Add(help);
      if(previousPictures>0||hasBrief){
        replace=new CheckBox{Margin=new Thickness(0,8,0,0),Foreground=SkinUI.Ink,Content=new TextBlock{FontSize=13,TextWrapping=TextWrapping.Wrap,
          Text="我确认替换原快照"+(previousPictures>0?"（含 "+previousPictures+" 张图片）":"")+
            (hasBrief?"及其摘要":"")+"。只保留本次正文和勾选的图片。"}};
        replace.Checked+=(s,e)=>UpdateCount();replace.Unchecked+=(s,e)=>UpdateCount();
        DockPanel.SetDock(replace,Dock.Bottom);layout.Children.Add(replace);
      }
      status.Foreground=SkinUI.Ink;status.FontSize=13;status.TextWrapping=TextWrapping.Wrap;
      status.Margin=new Thickness(10,7,10,7);
      var strip=new Border{Background=SkinUI.Wash,CornerRadius=new CornerRadius(6),Margin=new Thickness(0,10,0,10),Child=status};
      DockPanel.SetDock(strip,Dock.Top);layout.Children.Add(strip);
      var body=new Grid();layout.Children.Add(body);
      body.Children.Add(view);
      content=new TaskWebContent(UpdateCount,SelectOnPage);
      preview.SelectionChanged+=(s,e)=>remove.IsEnabled=preview.SelectionLength>0;
      body.Children.Add(content);
      crop=new TaskWebCrop(ResumePreview);body.Children.Add(crop);
      ShowPreview(false);home.IsEnabled=false;status.Text="正在打开内置浏览器…";
      Loaded+=(s,e)=>Start();
      Closed+=(s,e)=>{closed=true;generation++;view.Dispose();crop.Reset();content.Reset();};
    }

    static bool Web(string address)=>Uri.TryCreate(address,UriKind.Absolute,out var uri)&&
      (uri.Scheme=="https"||uri.Scheme=="http")&&uri.UserInfo.Length==0&&uri.Host.Length>0;
    static string Profile(string root,string id){
      foreach(string name in new[]{"TaskWeb",id}){
        root=Path.Combine(root,name);
        Directory.CreateDirectory(root);
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
      }
      return root;
    }
    async void Start(){
      if(closed||started)return;
      started=true;
      try{
        SitePane.EnsureLoader();
#if CHECK
        string root=Checks.TaskWebTestRoot;
#else
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
#endif
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        view.CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=Profile(root,project),IsInPrivateModeEnabled=false};
        await view.EnsureCoreWebView2Async();
        if(closed)return;
        var core=view.CoreWebView2;
        core.Settings.AreHostObjectsAllowed=false;core.Settings.IsWebMessageEnabled=false;
        core.Settings.IsPasswordAutosaveEnabled=false;core.Settings.IsGeneralAutofillEnabled=false;
        view.AllowExternalDrop=false;
        core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
        core.DownloadStarting+=(s,e)=>e.Cancel=true;
        core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
        core.NewWindowRequested+=(s,e)=>{
          e.Handled=true;
          if(!closed&&!showing&&e.IsUserInitiated&&Web(e.Uri))core.Navigate(e.Uri);
        };
        core.NavigationStarting+=(s,e)=>{
          if(closed||!Web(e.Uri)){e.Cancel=true;return;}
          navigation=e.NavigationId;ready=false;
          Changed();
        };
        core.SourceChanged+=(s,e)=>{if(!closed)Changed();};
        core.NavigationCompleted+=(s,e)=>{
          if(closed||e.NavigationId!=navigation)return;
          ready=e.IsSuccess&&e.HttpStatusCode>=200&&e.HttpStatusCode<300;
          Changed();
          if(!ready)status.Text="网页加载失败，请检查网络或点「返回绑定页」重试。";
        };
        core.ProcessFailed+=(s,e)=>{if(!closed){ready=false;Changed();status.Text="浏览器进程已中断，请重新打开此窗口。";}};
#if CHECK
        Checks.BindTaskWebFixture(core);
#endif
        home.IsEnabled=true;
        GoHome();
      }catch{
        if(!closed)status.Text="无法启动内置浏览器，请检查 WebView2 运行时和项目浏览器目录。";
      }
    }
    void GoHome(){
      try{view.CoreWebView2.Navigate(bound);}
      catch{status.Text="未能打开绑定页，请重新打开此窗口。";}
    }
    string Current(){
      if(closed)return null;
      try{return view.CoreWebView2?.Source;}catch{return null;}
    }
    bool Matches(string address)=>ready&&TaskWebsite.Normalize(address)==bound;
    void Changed(){
      generation++;
      reading=false;
      ShowPreview(false);
    }
    void ShowPreview(bool visible){
      selecting=false;crop.Reset();
      resume.Visibility=freeze.Visibility=Visibility.Collapsed;
      showing=visible;
      home.Visibility=read.Visibility=visible?Visibility.Collapsed:Visibility.Visible;
      confirm.Visibility=back.Visibility=remove.Visibility=content.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
      if(replace!=null){replace.IsChecked=false;replace.Visibility=content.Visibility;}
      view.Visibility=visible?Visibility.Collapsed:Visibility.Visible;
      if(visible)return;
      reviewedUrl=null;content.Reset();confirm.IsEnabled=false;
      var url=Current();
      origin.Text=Web(url)?new Uri(url).GetLeftPart(UriPartial.Authority):"";
      origin.ToolTip=origin.Text;
      read.IsEnabled=Matches(url)&&!reading;
      status.Text=!ready?"正在加载网页…":read.IsEnabled?"登录后点「读取正文和图片」。部分图片仅截取网页可见区域，也可能加载标为下载的同源图片附件。":
        "当前地址与绑定页不一致，无法读取。登录完成后请点「返回绑定页」。";
    }
    void SelectOnPage(){
      if(closed||saving||reading||!showing||content.Busy)return;
      if(reviewedUrl!=Current()||!Matches(reviewedUrl)){Changed();return;}
      showing=false;selecting=true;
      confirm.Visibility=back.Visibility=remove.Visibility=content.Visibility=Visibility.Collapsed;
      if(replace!=null)replace.Visibility=Visibility.Collapsed;
      freeze.IsEnabled=resume.IsEnabled=true;
      freeze.Visibility=resume.Visibility=view.Visibility=Visibility.Visible;
      status.Text="滚动到要保存的图片，可先放大。点「开始框选」后拖动选择。跳转到其他网址会清空预览。";
    }
    async void Freeze(){
      if(!selecting||reading||closed||crop.IsVisible)return;
      long version=generation;
      var url=reviewedUrl;
      bool Valid()=>!closed&&selecting&&version==generation&&Current()==url&&Matches(url);
      if(!Valid()){Changed();return;}
      reading=true;freeze.IsEnabled=resume.IsEnabled=false;
      status.Text="正在读取当前网页可见区域…";
      try{
        if(!await Reviewable(url,version)||!Valid())return;
        var image=await TaskWebImages.Viewport(view.CoreWebView2,Valid);
        if(!Valid()||!await Reviewable(url,version)||!Valid())return;
        if(image==null)throw new InvalidOperationException();
        view.Visibility=freeze.Visibility=resume.Visibility=Visibility.Collapsed;
        status.Text="仅框选要添加的内容，避开账号、草稿和其他隐私。添加后还需勾选才会保存。";
        crop.Begin(image);
      }catch{
        if(Valid())status.Text="暂时无法框选，请等图片加载完成再试，或返回预览后粘贴图片。";
      }finally{
        if(!closed&&version==generation){
          reading=false;freeze.IsEnabled=resume.IsEnabled=true;
          read.IsEnabled=Matches(Current());
        }
      }
    }
    void ResumePreview(AttachedPicture picture){
      if(!selecting||closed||reading)return;
      if(reviewedUrl!=Current()||!Matches(reviewedUrl)){Changed();return;}
      selecting=false;showing=true;
      view.Visibility=freeze.Visibility=resume.Visibility=Visibility.Collapsed;
      confirm.Visibility=back.Visibility=remove.Visibility=content.Visibility=Visibility.Visible;
      if(replace!=null)replace.Visibility=Visibility.Visible;
      if(picture!=null)content.AddCrop(picture);
      content.Refresh();
      if(picture!=null)status.Text="已添加框选图。请勾选需要保留的图片，再确认保存。";
    }
    async void Read(){
      var url=Current();
      if(!Matches(url)||reading||showing||selecting)return;
      long version=generation;
      reading=true;read.IsEnabled=false;status.Text="正在提取本页可见正文和图片…";
      try{
        var json=new JavaScriptSerializer();
        var result=await view.CoreWebView2.ExecuteScriptAsync(Extraction(json.Serialize(url)));
        if(closed||generation!=version||Current()!=url)return;
        string text=json.Deserialize<string>(result);
        if(text=="login"){status.Text="此页有登录控件，请先登录后再读取。";return;}
        truncated=text?.StartsWith("more:",StringComparison.Ordinal)==true;
        if(text==null||text.Length>Limit+5||!truncated&&!text.StartsWith("text:",StringComparison.Ordinal)){
          status.Text="未能读取，请确认页面已加载完成。";return;
        }
        bool Valid()=>!closed&&generation==version&&Current()==url;
        var images=await TaskWebImages.Read(view.CoreWebView2,url,Valid);
        if(!Valid())return;
        if(!await Reviewable(url,version))return;
        preview.Text=text.Substring(5).TrimEnd();preview.ScrollToHome();
        foreach(var image in images)content.AddPage(image);
        reviewedUrl=url;remove.IsEnabled=false;
        ShowPreview(true);content.Refresh();
      }catch{
        if(!closed&&version==generation)status.Text="未能提取正文，请检查绑定页后重试。";
      }finally{
        if(!closed&&version==generation){reading=false;read.IsEnabled=Matches(Current());}
      }
    }
    void UpdateCount(){
      if(!showing)return;
      bool hasText=!string.IsNullOrWhiteSpace(preview.Text);
      confirm.IsEnabled=!saving&&!content.Busy&&(replace==null||replace.IsChecked==true)&&(hasText||content.Selected.Length>0);
      status.Text=hasText?(truncated?"正文较长，已截取开头。":"")+"预览 "+preview.Text.Length+" / 20,000 字。请删掉敏感文字，并勾选需要保存的图片。":
        "没有正文。可以只勾选图片保存，也可以添加本地图片。";
    }
    void RemoveSelection(){
      if(!showing||preview.SelectionLength==0)return;
      int start=preview.SelectionStart;
      preview.Text=preview.Text.Remove(start,preview.SelectionLength);
      preview.Select(start,0);content.Refresh();
    }
    async Task<bool> Reviewable(string url,long version){
      var result=await view.CoreWebView2.ExecuteScriptAsync(Guard(new JavaScriptSerializer().Serialize(url))+"return true;})()");
      if(closed||generation!=version||Current()!=url)return false;
      if(result=="true")return true;
      ShowPreview(false);status.Text="页面状态已改变，请确认已登录后重新读取。";
      return false;
    }
    async void Save(){
      if(closed||!showing||!confirm.IsEnabled||saving)return;
      if(reviewedUrl!=Current()||!Matches(reviewedUrl)){Changed();return;}
      long version=generation;
      saving=true;IsEnabled=false;
      try{
        if(!await Reviewable(reviewedUrl,version)||!showing)return;
        if(save(preview.Text.Trim(),content.Selected)){Close();return;}
      }catch{}finally{saving=false;if(!closed)IsEnabled=true;}
      if(closed||generation!=version)return;
      status.Text="保存失败，请检查子任务关联、网址和预览内容。";
    }

    // Never collect a full DOM or form values. Check location again inside
    // the document before touching it, then prune non-content subtrees.
    static string Guard(string expected)=>@"(()=>{
      if(location.href!=="+expected+@"||!document.body||document.body.isContentEditable)return null;
      for(const field of document.querySelectorAll('input[type=password],input[autocomplete~=username],input[autocomplete~=one-time-code],input[autocomplete~=current-password],input[autocomplete~=new-password]')){
        if(field.getClientRects().length)return 'login';
      }";
    static string Extraction(string expected)=>Guard(expected)+@"
      const hidden=e=>{
        if(e.hidden||e.getAttribute('aria-hidden')==='true')return true;
        const c=getComputedStyle(e);
        return c.display==='none'||c.visibility!=='visible'||c.contentVisibility==='hidden'||
          c.opacity==='0'||c.fontSize==='0px'&&e.childElementCount===0||
          c.clip!=='auto'||c.clipPath!=='none'||
          ((c.overflowY==='hidden'||c.overflowY==='clip')&&e.clientHeight===0)||
          ((c.overflowX==='hidden'||c.overflowX==='clip')&&e.clientWidth===0);
      };
      if(hidden(document.documentElement)||hidden(document.body))return null;
      const exclude='script,style,template,noscript,iframe,object,embed,svg,canvas,input,textarea,button,select,option,datalist,output,[contenteditable]:not([contenteditable=false i]),[role=textbox],[role=combobox],[role=searchbox],[role=spinbutton],[role=listbox]';
      const walker=document.createTreeWalker(document.body,NodeFilter.SHOW_ELEMENT|NodeFilter.SHOW_TEXT,{
        acceptNode(n){
          if(n.nodeType===3)return NodeFilter.FILTER_ACCEPT;
          if(n.isContentEditable||n.matches(exclude)||hidden(n))return NodeFilter.FILTER_REJECT;
          return NodeFilter.FILTER_SKIP;
        }
      });
      if(document.body.isContentEditable)return null;
      let n,out='',lastY=null;
      const range=document.createRange();
      while((n=walker.nextNode())&&out.length<="+Limit+@"){
        range.selectNodeContents(n);
        const rect=Array.from(range.getClientRects()).find(r=>r.width>0&&r.height>0&&r.right+scrollX>0&&r.bottom+scrollY>0);
        if(!rect)continue;
        const t=n.data.replace(/\s+/g,' ').trim();
        if(!t)continue;
        if(out)out+=Math.abs(rect.top-lastY)>4?'\r\n':' ';
        out+=t;lastY=rect.top;
      }
      const cap="+Limit+@";
      if(out.length>cap){
        const end=out.charCodeAt(cap-1);
        return 'more:'+out.slice(0,end>=0xd800&&end<=0xdbff?cap-1:cap);
      }
      return 'text:'+out;
    })()";
  }
}
