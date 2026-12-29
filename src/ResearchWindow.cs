using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal sealed class ResearchWindow:Window {
    const int Limit=5;
    readonly string topic;
    readonly PageCandidate[] options;
    readonly CheckBox[] picks;
    readonly StackPanel picker;
    readonly TextBlock title,subject,detail,count;
    readonly ProgressBar progress;
    readonly Button all,clear,cancel,merge,search,reselect,retry,open,manage;
    readonly Action<LocalWebFile> track;
    readonly Func<PageCandidate[],CancellationToken,Task<ResearchPage>> build;
    CancellationTokenSource pending;
    // Null while choosing. An empty snapshot explicitly requests a fresh search.
    PageCandidate[] selection;
    bool closed,started;
    internal ResearchPage Result{get;private set;}
    internal ResearchWindow(string topic,PageCandidate[] options,Func<PageCandidate[],CancellationToken,Task<ResearchPage>> build,
      Action<LocalWebFile> track=null,Action library=null){
      this.track=track;
      this.topic=topic;
      this.build=build;
      this.options=(options??Array.Empty<PageCandidate>()).ToArray();
      picks=new CheckBox[this.options.Length];
      NameScope.SetNameScope(this,new NameScope());
      Title="EEVEE · AI 生成网页";
      WindowStartupLocation=WindowStartupLocation.CenterScreen;
#if CHECK
      WindowStartupLocation=WindowStartupLocation.Manual;Left=-5000;Top=-2500;ShowInTaskbar=false;ShowActivated=false;
#endif
      Width=Math.Min(picks.Length>0?512:464,SystemParameters.WorkArea.Width-16);
      MaxHeight=SystemParameters.WorkArea.Height-16;
      SizeToContent=SizeToContent.Height;
      ResizeMode=ResizeMode.CanMinimize;
      Background=SkinUI.Paper;Foreground=SkinUI.Ink;UseLayoutRounding=true;
      FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;
      Icon=SkinUI.Current.Buddy;

      // Keep the actions reachable even if the list needs to scroll on a small display.
      var root=new DockPanel{Margin=new Thickness(20,18,20,16)};
      Content=root;
      var footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
      DockPanel.SetDock(footer,Dock.Bottom);
      root.Children.Add(footer);
      var stack=new StackPanel();
      root.Children.Add(new ScrollViewer{Content=stack,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false});
      var header=new DockPanel();
      header.Children.Add(SkinUI.Mascot(46,12));
      var captions=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
      title=new TextBlock{FontWeight=FontWeights.SemiBold,FontSize=18,TextWrapping=TextWrapping.Wrap};
      captions.Children.Add(title);
      captions.Children.Add(new TextBlock{Text="当前模型整理资料   ·   结果保存在本机",Foreground=SkinUI.Muted,
        FontSize=12,Margin=new Thickness(0,3,0,0),TextWrapping=TextWrapping.Wrap});
      header.Children.Add(captions);
      stack.Children.Add(header);
      subject=new TextBlock{TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,
        FontWeight=FontWeights.Medium,LineHeight=22,MaxHeight=66};
      stack.Children.Add(new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(13,10,13,10),
        Margin=new Thickness(0,15,0,12),Background=SkinUI.Soft,Child=subject});
      picker=new StackPanel();
      stack.Children.Add(picker);
      var tools=new DockPanel{Margin=new Thickness(1,0,0,2)};
      picker.Children.Add(tools);
      picker.Children.Add(new TextBlock{Text="生成时只读取勾选的公开网页，正文摘录会发给当前模型。读取失败时使用已有检索摘要。",TextWrapping=TextWrapping.Wrap,
        Foreground=SkinUI.Muted,FontSize=12,Margin=new Thickness(1,3,1,8)});
      var commands=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(commands,Dock.Right);
      tools.Children.Add(commands);
      count=new TextBlock{FontWeight=FontWeights.SemiBold,FontSize=13,Foreground=SkinUI.Accent,VerticalAlignment=VerticalAlignment.Center};
      tools.Children.Add(count);
      all=Add(commands,"SelectAllPages",picks.Length>Limit?"选前 5 项":"全选",()=>SelectAll(true),compact:true);
      clear=Add(commands,"ClearPages","清空",()=>SelectAll(false),compact:true);
      for(int i=0;i<picks.Length;i++)
        picks[i]=PagePickerUI.AddChoice(this,picker,this.options[i],"PagePick"+(i+1),box=>UpdateCount(),picks.Length<=Limit);
      progress=new ProgressBar{Height=4,BorderThickness=new Thickness(0),Background=SkinUI.Wash,
        Foreground=SkinUI.Accent,Margin=new Thickness(0,0,0,12)};
      stack.Children.Add(progress);
      detail=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,LineHeight=20,Foreground=SkinUI.Muted};
      stack.Children.Add(detail);

      cancel=Add(footer,"CancelPage","取消",Close);
      cancel.IsCancel=true;
      search=Add(footer,"SearchPages","按原问题搜索",()=>Generate(Array.Empty<PageCandidate>()));
      search.ToolTip="忽略勾选的网页，根据原问题重新联网查找资料";
      reselect=Add(footer,"ReselectPages","重新选择",()=>{Result=null;selection=null;Display();});
      merge=Add(footer,"MergePages","AI 生成",Merge,true);
      retry=Add(footer,"RetryPage","重新查证",()=>Generate(selection),true);
      if(library!=null)manage=Add(footer,"ManagePages","网站管理器",library);
      open=Add(footer,"OpenPage","打开网页",OpenPage,true);
      Closed+=(s,e)=>{closed=true;pending?.Cancel();};
      UpdateCount();
      Display();
    }

    Button Add(Panel parent,string name,string label,Action action,bool main=false,bool compact=false){
      var button=PagePickerUI.AddButton(this,parent,name,label,main,compact);
      button.Click+=(s,e)=>{if(!closed&&button.IsVisible&&button.IsEnabled)action();};
      return button;
    }
    void SelectAll(bool value){
      foreach(var box in picks.Skip(Limit))box.IsChecked=false;
      foreach(var box in picks.Take(Limit))box.IsChecked=value;
    }
    void UpdateCount(){
      int n=picks.Count(box=>box.IsChecked==true);
      count.Text="已选 "+n+(picks.Length>Limit?" 篇 · 最多 5 篇":" / "+picks.Length+" 篇");
      foreach(var box in picks)box.IsEnabled=n<Limit||box.IsChecked==true;
      all.IsEnabled=picks.Take(Limit).Any(box=>box.IsChecked!=true);
      clear.IsEnabled=n>0;
      merge.IsEnabled=n>0&&n<=Limit;
      merge.Content="AI 生成（"+n+"）";
    }
    void Display(){
      bool choosing=selection==null&&picks.Length>0;
      bool finished=selection!=null&&pending==null;
      bool working=!choosing&&!finished;
      picker.Visibility=search.Visibility=merge.Visibility=choosing?Visibility.Visible:Visibility.Collapsed;
      detail.Visibility=choosing?Visibility.Collapsed:Visibility.Visible;
      progress.Visibility=working?Visibility.Visible:Visibility.Collapsed;
      progress.IsIndeterminate=working;
      reselect.Visibility=finished&&picks.Length>0?Visibility.Visible:Visibility.Collapsed;
      retry.Visibility=finished&&Result==null?Visibility.Visible:Visibility.Collapsed;
      open.Visibility=finished&&Result!=null?Visibility.Visible:Visibility.Collapsed;
      if(manage!=null)manage.Visibility=open.Visibility;
      cancel.Content=finished?"关闭":"取消";
      subject.Text=Result?.Document.Title??topic;
      if(choosing)title.Text="选择交给 AI 整理的网页";
      else if(working)title.Text=selection?.Length>0?"AI 正在核对并整理资料":"正在查资料、整理网页";
      else title.Text=Result==null?"暂时没能做成网页":"网页已保存";
    }
    internal void Begin(){
      if(closed||started)return;
      started=true;
      if(picks.Length==0)Generate(Array.Empty<PageCandidate>());
    }
    void Merge(){
      var selected=options.Where((row,i)=>picks[i].IsChecked==true).ToArray();
      if(selected.Length>0&&selected.Length<=Limit)Generate(selected);
    }
    void OpenPage(){
      try{Result.Open();track?.Invoke(Result);if(picks.Length==0)Close();}
      catch{detail.Text="无法打开网页。请检查文件是否被移动或修改，以及默认浏览器设置。";}
    }
    async void Generate(PageCandidate[] selected){
      if(closed||pending!=null||Result!=null)return;
      selection=selected;
      var cancelJob=pending=new CancellationTokenSource(TimeSpan.FromMinutes(3));
      detail.Text=(selected.Length>0?"已选 "+selected.Length+" 篇，正在读取网页并整理可用资料。":"仅使用这次网址需求，不附截图或项目文件。")+
        "可以切回浏览器继续工作。";
      Display();
      try{
        var page=await build(selected,cancelJob.Token);
        if(closed)return;
        Result=page;
        track?.Invoke(page);
        var doc=page.Document;
        string sources=doc.SourceCount+" 个来源";
        if(doc.SelectedCount>0){
          int skipped=doc.SelectedCount-doc.ExcerptCount-doc.SummaryCount;
          sources="正文 "+doc.ExcerptCount+" 篇，摘要 "+doc.SummaryCount+" 篇"+(skipped>0?"，跳过 "+skipped+" 篇":"")+
            "，引用 "+doc.UsedCount+" 篇";
        }
        detail.Text=sources+"   ·   "+DateTime.Now.ToString("yyyy-MM-dd")+"\n"+page.FileName;
      }catch(OperationCanceledException){detail.Text="查证超时，未保存网页。可以重试或缩小查询范围。";}
       catch(InvalidOperationException e){detail.Text=e.Message;}
       catch{detail.Text="没能生成本地网页，请检查联网状态和本地目录写入权限。";}
      finally{
        pending=null;
        cancelJob.Dispose();
        if(!closed)Display();
      }
    }
  }

  internal static class PagePickerUI {
    internal static Button AddButton(FrameworkElement scope,Panel parent,string name,string label,bool main=false,bool compact=false){
      var button=new Button{Name=name,Content=label,Cursor=Cursors.Hand,
        Style=Application.Current?.MainWindow?.TryFindResource(main?(object)"primary":typeof(Button)) as Style,
        Padding=compact?new Thickness(9,3,9,3):new Thickness(14,7,14,7),
        Margin=compact?new Thickness(5,0,0,0):new Thickness(8,6,0,0),FontSize=compact?12:14};
      if(!main)button.Background=SkinUI.Soft;
      if(compact)button.Foreground=SkinUI.Accent;
      scope.RegisterName(name,button);
      parent.Children.Add(button);
      return button;
    }
    internal static CheckBox AddChoice(FrameworkElement scope,Panel parent,PageCandidate row,string name,Action<CheckBox> changed,bool selected=true){
      string label=row.Label;
      if(string.IsNullOrWhiteSpace(label)||label==row.Url)
        label=Uri.TryCreate(row.Url,UriKind.Absolute,out var uri)?uri.Host:row.Url;
      var lines=new StackPanel{Margin=new Thickness(4,6,8,6)};
      var heading=new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Foreground=SkinUI.Ink,
        TextTrimming=TextTrimming.CharacterEllipsis};
      if(!string.IsNullOrWhiteSpace(row.Intro)&&row.Intro!=label)
        heading.Inlines.Add(new Run("   ·   "+row.Intro){FontWeight=FontWeights.Normal,FontSize=12,Foreground=SkinUI.Muted});
      lines.Children.Add(heading);
      lines.Children.Add(new TextBlock{Text=row.Url,FontSize=12,Foreground=SkinUI.Muted,Margin=new Thickness(0,2,0,0),
        FlowDirection=FlowDirection.LeftToRight,TextTrimming=TextTrimming.CharacterEllipsis});
      var box=new CheckBox{Name=name,Content=lines,IsChecked=selected,Tag=row,
        HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,
        Style=Application.Current?.MainWindow?.TryFindResource(typeof(CheckBox)) as Style,
        ToolTip=new TextBlock{Text=label+"\n"+row.Url+(string.IsNullOrWhiteSpace(row.Intro)?"":"\n"+row.Intro),
          TextWrapping=TextWrapping.Wrap,MaxWidth=420}};
      AutomationProperties.SetName(box,label+" "+row.Url);
      scope.RegisterName(name,box);
      var tile=new Border{Child=box,Margin=new Thickness(0,5,0,0),Padding=new Thickness(11,0,0,0),
        CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,Background=selected?SkinUI.Wash:SkinUI.Paper};
      box.Checked+=(s,e)=>{tile.Background=SkinUI.Wash;changed(box);};
      box.Unchecked+=(s,e)=>{tile.Background=SkinUI.Paper;changed(box);};
      parent.Children.Add(tile);
      return box;
    }
  }
}
