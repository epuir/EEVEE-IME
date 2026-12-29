using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    readonly Dictionary<string,StitchWindow> stitchWindows=new Dictionary<string,StitchWindow>();
#if CHECK
    internal StitchWindow TestStitchWindow(string id,string selection=null)=>stitchWindows.TryGetValue(PageWindowKey(id,selection),out var view)?view:null;
#endif
    // The IPC request is a turn handle. Manual addresses can be added only
    // in the local picker. No text, URLs or HTML go to a model on this route.
    internal string StartStitch(string id,string appName,string owner,string selection=null){
      if(!CanBuildPage(id,appName,owner))return "!\t请在普通浏览器地址栏重新发起公开查询";
      var log=taskBook.Dialogues;
      var options=selection==null?log.PageOptions(id,appName,owner):log.ChosenPages(id,appName,owner,selection);
      if(options==null||selection!=null&&options.Length<2)return InvalidPageSelection;
      var key=PageWindowKey(id,selection);
      try{
        bool Current()=>selection==null||taskBook.Dialogues==log&&CanBuildPage(id,appName,owner)&&
          log.ChosenPages(id,appName,owner,selection)?.SequenceEqual(options)==true;
        ShowStitch(key,options,Current);
        return "ok";
      }catch{
        return "!\t未能打开原网页拼接窗口，请重试";
      }
    }
    void ShowStitch(string key,PageCandidate[] options,Func<bool> current,WebArchive saved=null){
      if(stitchWindows.TryGetValue(key,out var active)){active.Present();return;}
      if(saved!=null){
        var prior=stitchWindows.Values.FirstOrDefault(v=>v.FilePage?.FileName==saved.FileName);
        if(prior!=null){prior.Present();return;}
      }
      var view=new StitchWindow(settingsFolder,options,current,TrackWebsite,OpenWebsites);
      view.Closed+=(s,e)=>{
        stitchWindows.Remove(key);
        if(!InDiscussion)LastDiscussionClosed?.Invoke();
      };
      stitchWindows.Add(key,view);
      try{
        if(saved!=null)view.Restore(saved);
        view.Present();
      }catch{view.Close();throw;}
    }
  }

  // One window owns the picker and all browser controls. Never reparent
  // or recreate a live control when switching tabs or changing the grid.
  internal sealed class StitchWindow:Window {
    readonly StitchPicker picker;
    readonly string folder;
    readonly Func<bool> current;
    readonly Action<LocalWebFile> track;
    readonly Action library;
    readonly Grid panes=new Grid();
    readonly List<FrameworkElement> tiles=new List<FrameworkElement>();
    readonly List<IDisposable> sites=new List<IDisposable>();
    readonly List<Button> tabs=new List<Button>();
    readonly DispatcherTimer lift=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
    bool closed,joining;
    int active=-1;
    TextBlock status;
    internal LocalWebFile FilePage{get;private set;}
#if CHECK
    internal SitePane[] TestPanes=>sites.Cast<SitePane>().ToArray();
#endif
    internal StitchWindow(string folder,PageCandidate[] options,Func<bool> current=null,
      Action<LocalWebFile> track=null,Action library=null){
      this.track=track;
      this.library=library;
      this.folder=folder;
      this.current=current;
      Title="EEVEE · 拼接原网页";
      Icon=SkinUI.Current.Buddy;
      UseLayoutRounding=true;Background=SkinUI.Paper;Foreground=SkinUI.Ink;
      FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;
      var work=SystemParameters.WorkArea;
      Width=Math.Min(538,work.Width-16);MaxHeight=work.Height-16;
      WindowStartupLocation=WindowStartupLocation.CenterScreen;
      SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.CanMinimize;
#if CHECK
      WindowStartupLocation=WindowStartupLocation.Manual;Left=-5000;Top=-2500;ShowInTaskbar=false;ShowActivated=false;
#endif
      picker=new StitchPicker(options,Join,Close);
      Content=picker;
      lift.Tick+=(s,e)=>EndLift();
      Deactivated+=(s,e)=>EndLift();
      StateChanged+=(s,e)=>{if(WindowState==WindowState.Minimized)EndLift();};
      Closed+=(s,e)=>{closed=true;lift.Stop();DisposeSites();};
    }
    // The address card is a non-activating, topmost window in the browser
    // process. Keep this window above it until the browser processes the reply.
    // Only a click can request activation. The timer can only lower the window.
    internal void Present(){
      if(closed)return;
      lift.Stop();
      Topmost=true;
      if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
      if(!IsVisible)Show();
      if(ShowActivated&&!IsActive&&!Activate())
        Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
      if(!closed&&Topmost)lift.Start();
    }
    void EndLift(){
      lift.Stop();
      if(!closed)Topmost=false;
    }
    void DisposeSites(){
      foreach(var site in sites)site.Dispose();
      sites.Clear();
    }
    internal void Restore(WebArchive saved){
      if(!saved.Stitched||saved.Sources.Length<1||saved.Sources.Length>5)throw new IOException();
      FilePage=new LocalWebFile(saved);
      joining=true;
      Display(saved.Sources);
    }
    void Join(PageCandidate[] selection){
      if(closed||joining)return;
      if(selection==null||selection.Length<2||selection.Length>5||selection.Any(p=>p==null||!PageCandidate.Allowed(p.Url))||
        selection.Select(p=>p.Url).Distinct(StringComparer.Ordinal).Count()!=selection.Length){
        picker.Error("请选择 2 到 5 个不同的公开网址。");return;
      }
      joining=true;
      try{
        var page=new LocalWebFile(folder,StitchDocument.Render(selection));
        page.Write(()=>!closed&&current?.Invoke()!=false,CancellationToken.None);
        FilePage=page;
        track?.Invoke(page);
      }catch(InvalidOperationException){
        joining=false;picker.Error("所选网页已失效，请回到网址候选重新勾选。");return;
      }catch{
        joining=false;picker.Error("无法保存拼接页面，请检查网址和本地目录写入权限。");return;
      }
      try{Display(selection);Present();}
      catch{
        DisposeSites();
        try{FilePage.Open();Close();}
        catch{Content=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Text="无法打开原网页，HTML 已保存到\n"+FilePage.FileName};}
      }
    }
    internal static Button Chip(string name,string text,string tip,Action action){
      var button=new Button{Name=name,Content=text,ToolTip=tip,Cursor=Cursors.Hand,FontSize=13,
        Style=Application.Current?.MainWindow?.TryFindResource(typeof(Button)) as Style,
        Padding=new Thickness(10,6,10,6),Margin=new Thickness(3),Background=SkinUI.Soft,Foreground=SkinUI.Ink};
      button.Click+=(s,e)=>action();
      return button;
    }
    void Display(PageCandidate[] entries){
      Title="EEVEE · 原网页拼接  ·  "+entries.Length+" 个网站";
      SizeToContent=SizeToContent.Manual;
      ResizeMode=ResizeMode.CanResize;
      MaxHeight=double.PositiveInfinity;
      var work=SystemParameters.WorkArea;
      Width=Math.Min(work.Width-20,Math.Max(1180,work.Width*.86));
      Height=Math.Min(work.Height-20,Math.Max(740,work.Height*.88));
      MinWidth=Math.Min(660,Width);MinHeight=Math.Min(400,Height);
#if !CHECK
      Left=work.Left+(work.Width-Width)/2;
      Top=work.Top+(work.Height-Height)/2;
#endif
      var root=new DockPanel{Margin=new Thickness(8,6,8,7)};
      var bar=new WrapPanel{Margin=new Thickness(2,0,2,4),VerticalAlignment=VerticalAlignment.Center};
      DockPanel.SetDock(bar,Dock.Top);
      root.Children.Add(bar);
      bar.Children.Add(SkinUI.Mascot(35,6));
      tabs.Add(Chip("GridSites","全部分栏","并排显示所有原网页",()=>ArrangeSites(-1)));
      for(int i=0;i<entries.Length;i++){
        int at=i;
        var entry=entries[i];
        string name=string.IsNullOrWhiteSpace(entry.Label)?new Uri(entry.Url).IdnHost:entry.Label;
        var tab=Chip("SiteTab"+(i+1),"",name+"\n"+entry.Url,()=>ArrangeSites(at));
        tab.Content=new TextBlock{Text=(i+1)+"  "+name,MaxWidth=155,TextTrimming=TextTrimming.CharacterEllipsis};
        tabs.Add(tab);
      }
      foreach(var tab in tabs)bar.Children.Add(tab);
      bar.Children.Add(Chip("OpenStitchHtml","打开 HTML","在默认浏览器里打开已保存的拼接文件",()=>{
        try{FilePage.Open();track?.Invoke(FilePage);}catch{status.Text="文件已移动或修改，无法打开。";}
      }));
      bar.Children.Add(Chip("StitchFolder","所在文件夹",FilePage.FileName,()=>{
        try{Process.Start(new ProcessStartInfo(Path.GetDirectoryName(FilePage.FileName)){UseShellExecute=true})?.Dispose();}
        catch{status.Text=FilePage.FileName;}
      }));
      if(library!=null)bar.Children.Add(Chip("ManageSites","网站管理器","查看、收藏和转发已保存的网页",library));
      status=new TextBlock{FontSize=12,Foreground=SkinUI.Muted,Margin=new Thickness(6,5,6,1),
        Text="各网站独立运行，切换标签保留页面。部分网站需要重新登录。已保存的 HTML 受原站嵌入限制。",
        TextWrapping=TextWrapping.Wrap,ToolTip=FilePage.FileName};
      DockPanel.SetDock(status,Dock.Bottom);
      root.Children.Add(status);
      root.Children.Add(panes);
      Content=root;
      for(int i=0;i<entries.Length;i++){
        int index=i;
        var site=new SitePane(entries[i],folder,()=>ArrangeSites(active==index?-1:index),
          full=>{if(full)ArrangeSites(index);else if(active==index)ArrangeSites(-1);});
        sites.Add(site);
        tiles.Add(site);
        panes.Children.Add(site);
      }
      ArrangeSites(-1);
    }
    void ArrangeSites(int selected){
      if(closed)return;
      active=selected;
      for(int i=0;i<tabs.Count;i++){
        tabs[i].Background=i==selected+1?SkinUI.Selected:SkinUI.Soft;
        tabs[i].FontWeight=i==selected+1?FontWeights.SemiBold:FontWeights.Normal;
      }
      int cols=selected>=0||tiles.Count==1?1:tiles.Count>=5?3:2;
      int rows=selected>=0?1:(tiles.Count+cols-1)/cols;
      panes.RowDefinitions.Clear();panes.ColumnDefinitions.Clear();
      for(int i=0;i<rows;i++)panes.RowDefinitions.Add(new RowDefinition());
      for(int i=0;i<cols;i++)panes.ColumnDefinitions.Add(new ColumnDefinition());
      for(int i=0;i<tiles.Count;i++){
        var view=tiles[i];
        Grid.SetRow(view,selected>=0?0:i/cols);Grid.SetColumn(view,selected>=0?0:i%cols);
        Grid.SetColumnSpan(view,selected<0&&i==tiles.Count-1?cols-i%cols:1);
        view.Visibility=selected<0||i==selected?Visibility.Visible:Visibility.Collapsed;
      }
    }
  }
}
