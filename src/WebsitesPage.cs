using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    enum WebsiteTab { Recent, Stars, Local, Shares }
    static readonly string[] webTabs={"WebRecent","WebStars","WebLocal","WebShares"};
    static readonly string[] webLabels={"最近","收藏","合成网页","转发记录"};
    WebsiteLibrary websites;
    WebsiteEntry[] webEntries=Array.Empty<WebsiteEntry>();
    WebsiteShare[] webTransfers=Array.Empty<WebsiteShare>();
    WebsiteTab webTab;
    WebsiteEntry webDetail;
    bool webBusy,webConfirm;
    int webRevision;
#if CHECK
    internal Action<string> TestWebLaunch;
    internal Action<DataObject> TestWebCopy;
#endif

    sealed class WebsiteRow {
      internal readonly WebsiteEntry Entry;
      public string Title=>Entry.Title;
      public bool Favorite=>Entry.Favorite;
      public string Glyph=>Entry.Name==""?"\uE774":Entry.Stitched?"\uE8A9":"\uE8A5";
      public string Tip=>Title+"\n"+(Entry.Name==""?Entry.Url:Entry.Name);
      public string StarHint=>Favorite?"取消收藏":"收藏";
      public string ShareHint=>Entry.Name==""?"选择网址或 PDF 转发":"选择 HTML 或 PDF 转发";
      public string OpenHint=>Entry.Stitched?"在分栏窗口打开原网页":"用默认浏览器打开";
      public string Meta{get;}
      internal WebsiteRow(WebsiteEntry item,DateTime? shared=null,bool pdf=false){
        Entry=item;
        var date=(shared??item.LastUtc).ToLocalTime();
        var stamp=date.ToString(date.Date==DateTime.Today?"今天 HH:mm":date.Year==DateTime.Today.Year?"MM-dd HH:mm":"yyyy-MM-dd HH:mm");
        var kind=item.Name==""?new Uri(item.Url).IdnHost:
          (item.Stitched?"拼接网页":"AI 生成")+"  ·  "+item.Sources.Length+" 个来源";
        Meta=shared.HasValue?(pdf?"已复制 PDF":item.Name==""?"已复制链接":"已复制 HTML")+"  ·  "+stamp+"  ·  "+kind:kind+"  ·  "+stamp;
      }
    }

    void InitWebsites(){
      websites=new WebsiteLibrary(settingsFolder);
      InitWebSharing();
      Get<Grid>("WebsitesPage").IsVisibleChanged+=(s,e)=>{
        if((bool)e.NewValue)ReloadWebsites();
        else{
          webRevision++;
          WebBackToList();
          Get<TextBox>("WebSearch").Clear();
          WebConfirmReset();
        }
      };
      for(int i=0;i<webTabs.Length;i++){
        var tab=(WebsiteTab)i;
        On(webTabs[i],()=>{webTab=tab;DrawWebsites();});
      }
      var search=Get<TextBox>("WebSearch");
      search.TextChanged+=(s,e)=>DrawWebsites();
      On("WebReset",()=>{search.Clear();search.Focus();});
      On("WebRefresh",()=>ReloadWebsites());
      On("WebAdd",()=>EditWebsite(null));
      On("WebJoin",()=>PickWebsites(null));
      On("WebRejoin",()=>PickWebsites(webDetail));
      On("WebClear",ClearWebTransfers);
      On("WebBack",()=>{WebBackToList();DrawWebsites();});
      On("WebRemove",RemoveWebsite);
      On("WebSave",SaveWebsite);
      On("WebStar",()=>StarWebsite(webDetail));
      On("WebShare",()=>ChooseWebFormat(webDetail));
      On("WebOpen",()=>OpenWebsite(webDetail));
      On("WebFolder",()=>OpenWebsite(webDetail,true));
      Get<DockPanel>("WebEdit").PreviewKeyDown+=(s,e)=>{
        if(e.Key==Key.Enter&&e.OriginalSource is TextBox){e.Handled=true;SaveWebsite();}
      };
      var list=Get<ListBox>("WebList");
      list.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
        if(!(e.OriginalSource is Button button)||!(button.DataContext is WebsiteRow row)||webBusy)return;
        e.Handled=true;
        switch(button.Tag as string){
          case "star":StarWebsite(row.Entry);break;
          case "share":ChooseWebFormat(row.Entry);break;
          case "open":OpenWebsite(row.Entry);break;
          case "detail":EditWebsite(row.Entry);break;
        }
      }));
      list.KeyDown+=(s,e)=>{
        if(e.Key==Key.Enter&&!e.Handled&&list.SelectedItem is WebsiteRow row){e.Handled=true;OpenWebsite(row.Entry);}
      };
    }
    void OpenWebsites(){
      if(closing||transferring)return;
      if(!webBusy){
        WebBackToList();
        webTab=WebsiteTab.Recent;
        Get<TextBox>("WebSearch").Clear();
        if(Get<Grid>("WebsitesPage").IsVisible)ReloadWebsites();
      }
      OpenCenter("WebsitesPage");
    }
    // Saving a page stays independent of the optional encrypted index.
    async void TrackWebsite(LocalWebFile page){
      try{await Task.Run(()=>websites.Track(page.FileName));}
      catch{
        if(!closing&&Get<Grid>("WebsitesPage").IsVisible)WebMessage("网页已保存，记录暂未更新。请刷新列表。");
        return;
      }
      if(!closing&&Get<Grid>("WebsitesPage").IsVisible)ReloadWebsites();
    }
    async void ReloadWebsites(string message=null){
      int ticket=++webRevision;
      WebConfirmReset();
      WebMessage("正在读取本机网站…");
      try{
        var snapshot=await Task.Run(()=>(Entries:websites.Load(),Shares:websites.Shares()));
        if(closing||ticket!=webRevision)return;
        webEntries=snapshot.Entries;webTransfers=snapshot.Shares;
        Show("WebPdfFolder",WebArchive.LocalDirectory(WebsitePdf.DirectoryName(settingsFolder)));
        if(webDetail!=null){
          webDetail=webEntries.FirstOrDefault(x=>x.Id==webDetail.Id);
          if(webDetail==null)WebBackToList();
          else{
            B("WebStar").Content=webDetail.Favorite?"取消收藏":"收藏";
            if(webDetail.Name!="")DrawWebsiteSources(webDetail);
          }
        }
        DrawWebsites(message);
      }catch(Exception ex){
        if(!closing&&ticket==webRevision)WebError(ex);
      }
    }
    void WebMessage(string message){
      Label("WebStatus").Text=message??(webTab==WebsiteTab.Shares?
        "保留最近 200 次复制记录。是否发送请在聊天中确认。":
        "点「转发」选择 HTML、PDF 或网址，再到聊天窗口粘贴发送。");
    }
    void WebError(Exception error)=>WebMessage(error is InvalidOperationException?error.Message:"操作未完成，请刷新列表后重试。");
    void WebConfirmReset(){
      webConfirm=false;
      B("WebClear").Content="清空记录";B("WebRemove").Content="移除记录";
    }
    void DrawWebsites(string message=null){
      WebConfirmReset();
      var search=Get<TextBox>("WebSearch").Text;
      Show("WebHint",search.Length==0);Show("WebReset",search.Length>0);
      string query=search.Trim();
      bool Hit(string text)=>text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
      bool Match(WebsiteEntry x)=>query==""||Hit(x.Title)||Hit(x.Url)||Hit(x.Name)||
        Hit(x.Name==""?"网址":x.Stitched?"拼接网页":"AI 生成")||x.Sources.Any(p=>Hit(p.Label)||Hit(p.Url));
      var items=webEntries.Where(Match).ToArray();
      var starred=items.Where(x=>x.Favorite).ToArray();
      var local=items.Where(x=>x.Name!="").ToArray();
      var shares=webTransfers.Where(x=>Match(x.Entry)).ToArray();
      var counts=new[]{items.Length,starred.Length,local.Length,shares.Length};
      for(int i=0;i<webTabs.Length;i++){
        var button=B(webTabs[i]);
        bool on=(int)webTab==i;
        button.Content=webLabels[i]+"  "+counts[i];
        button.FontWeight=on?FontWeights.SemiBold:FontWeights.Normal;
        button.SetResourceReference(Control.ForegroundProperty,on?"Accent":"Muted");
        if(on)button.SetResourceReference(Control.BackgroundProperty,"Selected");
        else button.Background=Brushes.Transparent;
        AutomationProperties.SetItemStatus(button,on?"当前分类":"");
      }
      Show("WebClear",webTab==WebsiteTab.Shares&&webTransfers.Length>0&&query=="");
      var chosen=webTab==WebsiteTab.Stars?starred:webTab==WebsiteTab.Local?local:items;
      var rows=webTab==WebsiteTab.Shares?shares.Select(x=>new WebsiteRow(x.Entry,x.WhenUtc,x.Pdf)):chosen.Select(x=>new WebsiteRow(x));
      var list=Get<ListBox>("WebList");
      list.ItemsSource=rows.ToArray();
      bool empty=list.Items.Count==0;
      Show("WebBlank",empty);
      if(empty){
        Label("WebEmpty").Text=query!=""?"没有匹配的网站":new[]{"还没有最近使用的网站","还没有收藏","还没有合成网页","还没有转发记录"}[(int)webTab];
        Label("WebEmptyHelp").Text=query!=""?"试试网站名称、域名或来源关键词。":new[]{
          "收藏一个网址，或拼接网页。已有的本地作品也会出现在这里。","点击网站旁的星标，或在右上角收藏网址。",
          "拼接网页和 AI 生成的网页会自动收录在这里。","点击网站旁的「转发」，复制成功后会显示在这里。"}[(int)webTab];
      }
      WebMessage(message);
    }
    async void ChangeWebsites(Func<Task<string>> action){
      if(webBusy||closing)return;
      webBusy=true;
      var page=Get<Grid>("WebsitesPage");
      page.IsEnabled=false;
      WebConfirmReset();
      try{
        var message=await action();
        if(!closing&&page.IsVisible)ReloadWebsites(message);
      }catch(Exception ex){if(!closing&&page.IsVisible)WebError(ex);}
      finally{page.IsEnabled=true;webBusy=false;}
    }
    void StarWebsite(WebsiteEntry item){
      ChangeWebsites(async()=>{
        await Task.Run(()=>websites.Favorite(item,!item.Favorite));
        return item.Favorite?"已取消收藏，仍可在「最近」中找到。":"已收藏。";
      });
    }
    void ClearWebTransfers(){
      if(!webConfirm){
        webConfirm=true;B("WebClear").Content="确认清空";
        WebMessage("再次点击清空全部转发记录，收藏和网页会保留。");return;
      }
      ChangeWebsites(async()=>{await Task.Run(websites.ClearShares);return "已清空转发记录。";});
    }
    void RemoveWebsite(){
      if(!webConfirm){
        webConfirm=true;B("WebRemove").Content="确认移除";
        WebMessage("再次点击移除这条网站及相关转发记录。本地 HTML 文件会保留。");return;
      }
      var item=webDetail;
      ChangeWebsites(async()=>{
        await Task.Run(()=>websites.Forget(item));WebBackToList();
        return item.Name==""?"已移除网站记录。":"已移除网页记录，原 HTML 文件已保留。";
      });
    }

    void WebBackToList(){
      CloseWebFormat();
      webDetail=null;
      Show("WebBrowse",true);Show("WebEdit",false);
      Get<TextBox>("WebName").Clear();Get<TextBox>("WebAddress").Clear();
      Get<StackPanel>("WebSourceList").Children.Clear();
      WebConfirmReset();
    }
    void EditWebsite(WebsiteEntry entry){
      WebConfirmReset();
      webDetail=entry;
      var address=Get<TextBox>("WebAddress");
      var name=Get<TextBox>("WebName");
      bool add=entry==null,local=!add&&entry.Name!="";
      Show("WebBrowse",false);Show("WebEdit",true);Show("WebActions",!add);
      Show("WebFolder",local);Show("WebRejoin",local);
      Label("WebEditTitle").Text=add?"收藏网址":!local?"网站详情":entry.Stitched?"拼接网页":"AI 生成网页";
      Label("WebAddressTitle").Text=local?"本地 HTML 文件":"公开网址";
      Label("WebNameTitle").Text=add?"网站名称（可选）":"显示名称";
      address.IsReadOnly=!add;
      address.Text=local?entry.Name:entry?.Url??"";
      name.Text=entry?.Title??"";
      B("WebSave").Content=add?"保存收藏":"保存名称";
      B("WebStar").Content=entry?.Favorite==true?"取消收藏":"收藏";
      B("WebShare").ToolTip=local?"选择 HTML 或 PDF 转发":"选择网址或 PDF 转发";
      Label("WebInfo").Text=add?"可以直接输入域名。留空名称时使用网站域名。":
        (local?"生成于 ":"添加于 ")+entry.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")+"    ·    最近使用 "+
        entry.LastUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
      DrawWebsiteSources(entry);
      WebMessage(add?"仅保存主动收藏的公开网址。请勿填写含密码或登录凭据的链接。":
        local?"改名只影响列表显示，原始文件和网页内容保持不变。":null);
      if(add)address.Focus();
    }
    void DrawWebsiteSources(WebsiteEntry entry){
      var list=Get<StackPanel>("WebSourceList");
      list.Children.Clear();
      if(entry==null){
        Label("WebSourcesTitle").Text="从最近浏览的网页填写";
        foreach(bool prior in new[]{false,true}){
          var page=RecentPages.Get(prior);
          if(page==null||!PageCandidate.Allowed(page.Url))continue;
          WebSource(new PageCandidate(page.Title,page.Url),"填入",()=>{
            if(!RecentPages.Valid(page,prior)){WebMessage("该网页已过期，请手动填写。");return;}
            Get<TextBox>("WebAddress").Text=page.Url;
            Get<TextBox>("WebName").Text=page.Title?.Length<=100?page.Title:"";
          });
        }
      }else if(entry.Name!=""){
        Label("WebSourcesTitle").Text="原始网站  ·  "+entry.Sources.Length;
        foreach(var source in entry.Sources){
          var saved=webEntries.FirstOrDefault(x=>x.Url==source.Url);
          WebSource(source,saved?.Favorite==true?"已收藏":"收藏",()=>{
            if(saved?.Favorite==true){WebMessage("已在「收藏」中。");return;}
            ChangeWebsites(async()=>{
              await Task.Run(()=>websites.Add(source.Url,saved!=null||source.Label?.Length>100?"":source.Label));
              return "已收藏来源网站。";
            });
          },()=>{
            if(saved!=null)OpenWebsite(saved);
            else try{DeliverWebsite(source.Url,false,false);}
            catch{WebMessage("无法打开原网址，请检查默认浏览器设置。");}
          });
        }
      }
      Show("WebSources",list.Children.Count>0);
    }
    void WebSource(PageCandidate source,string action,Action click,Action open=null){
      var line=new DockPanel{Margin=new Thickness(1,5,1,5)};
      void Command(string caption,Action run){
        var button=new Button{Content=caption,Style=(Style)Window.FindResource("LibraryAction"),VerticalAlignment=VerticalAlignment.Center};
        button.Click+=(s,e)=>run();
        DockPanel.SetDock(button,Dock.Right);
        line.Children.Add(button);
      }
      Command(action,click);
      if(open!=null)Command("打开",open);
      var captionPanel=new StackPanel{ToolTip=source.Url,Margin=new Thickness(5,0,6,0)};
      var title=new TextBlock{Text=source.Label,FontSize=13,TextTrimming=TextTrimming.CharacterEllipsis};
      title.SetResourceReference(TextBlock.ForegroundProperty,"Ink");
      captionPanel.Children.Add(title);
      captionPanel.Children.Add(new TextBlock{Text=source.Url,Style=(Style)Window.FindResource("label"),TextTrimming=TextTrimming.CharacterEllipsis});
      line.Children.Add(captionPanel);
      Get<StackPanel>("WebSourceList").Children.Add(line);
    }
    void SaveWebsite(){
      var entry=webDetail;
      string title=Get<TextBox>("WebName").Text.Trim(),url=Get<TextBox>("WebAddress").Text.Trim();
      if(entry==null&&!url.Contains("://"))url="https://"+url;
      ChangeWebsites(async()=>{
        if(entry==null){
          await Task.Run(()=>websites.Add(url,title));
          Get<TextBox>("WebSearch").Clear();
          webTab=WebsiteTab.Stars;
        }else await Task.Run(()=>websites.Rename(entry,title));
        WebBackToList();
        return entry==null?"已添加到收藏。":"名称已保存。";
      });
    }
    void PickWebsites(WebsiteEntry item){
      try{
        var choices=item!=null?websites.Verify(item).Sources:webEntries
          .Where(x=>x.Name==""&&x.Favorite).Select(x=>new PageCandidate(x.Title,x.Url)).ToArray();
        ShowStitch("web-pick:"+Guid.NewGuid().ToString("N"),choices,()=>!closing);
      }catch(Exception ex){WebError(ex);}
    }
    void OpenWebsite(WebsiteEntry item,bool folder=false){
      ChangeWebsites(async()=>{
        var file=await Task.Run(()=>websites.Verify(item));
        if(closing||!Get<Grid>("WebsitesPage").IsVisible)return null;
        try{
          if(folder){
            Process.Start(new ProcessStartInfo(Path.GetDirectoryName(file.FileName)){UseShellExecute=true})?.Dispose();
            return "已打开网页所在文件夹。";
          }
          if(item.Stitched)ShowStitch("web-view:"+item.Id,file.Sources,()=>!closing,file);
          else DeliverWebsite(file?.FileName??item.Url,file!=null,false);
        }catch{
          throw new InvalidOperationException("无法打开，请检查本地文件或默认浏览器设置。");
        }
        try{await Task.Run(()=>websites.Opened(item));}
        catch{return "已打开，最近记录未能更新。";}
        return "已打开网页。";
      });
    }
    void DeliverWebsite(string target,bool file,bool share){
      if(!file&&!PageCandidate.Allowed(target))throw new InvalidOperationException("此网址无法打开或转发。");
      if(!share){
#if CHECK
        if(TestWebLaunch!=null){TestWebLaunch(target);return;}
#endif
        Process.Start(new ProcessStartInfo(target){UseShellExecute=true})?.Dispose();
        return;
      }
      var data=new DataObject();
      if(file)data.SetFileDropList(new StringCollection{target});
      else data.SetText(target);
#if CHECK
      if(TestWebCopy!=null){TestWebCopy(data);return;}
#endif
      Clipboard.SetDataObject(data,true);
    }
  }
}
