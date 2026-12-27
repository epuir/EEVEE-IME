using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal sealed class StitchPicker:UserControl {
    const int Limit=5;
    const string Full="最多拼接 5 个网页，请先取消勾选一项。";
    readonly List<CheckBox> picks=new List<CheckBox>();
    readonly StackPanel list;
    readonly TextBlock count,notice;
    readonly TextBox url;
    readonly Button all,clear,join;
    readonly Border empty;

    internal StitchPicker(PageCandidate[] options,Action<PageCandidate[]> onJoin,Action onCancel){
      NameScope.SetNameScope(this,new NameScope());
      Background=SkinUI.Paper;Foreground=SkinUI.Ink;UseLayoutRounding=true;
      FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;
      HorizontalContentAlignment=HorizontalAlignment.Stretch;
      VerticalContentAlignment=VerticalAlignment.Stretch;
      var root=new DockPanel{Margin=new Thickness(20,18,20,16)};
      Content=root;

      // The URL field and actions stay accessible while a long list scrolls.
      var footer=new StackPanel{Margin=new Thickness(0,14,0,0)};
      DockPanel.SetDock(footer,Dock.Bottom);
      root.Children.Add(footer);
      var entry=new DockPanel();
      footer.Children.Add(entry);
      var add=PagePickerUI.AddButton(this,entry,"AddSite","添加");
      DockPanel.SetDock(add,Dock.Right);
      add.Margin=new Thickness(8,0,0,0);
      add.Click+=(s,e)=>AddUrl();
      var field=new Grid();
      entry.Children.Add(field);
      url=new TextBox{Name="SiteUrl",Style=Application.Current?.MainWindow?.TryFindResource("field") as Style,
        Padding=new Thickness(10,6,10,6),VerticalContentAlignment=VerticalAlignment.Center,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,FlowDirection=FlowDirection.LeftToRight};
      RegisterName(url.Name,url);
      AutomationProperties.SetName(url,"手动添加公开网址");
      field.Children.Add(url);
      var hint=new TextBlock{Text="粘贴公开网址，每次添加一个",Foreground=SkinUI.Muted,FontSize=13,
        Margin=new Thickness(11,0,8,0),VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false,
        TextTrimming=TextTrimming.CharacterEllipsis};
      field.Children.Add(hint);
      url.TextChanged+=(s,e)=>hint.Visibility=url.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
      url.PreviewKeyDown+=(s,e)=>{
        if(e.Key!=Key.Enter)return;
        e.Handled=true;
        if(!e.IsRepeat)AddUrl();
      };
      notice=new TextBlock{FontSize=12,LineHeight=18,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(1,6,0,2),
        MaxHeight=54,TextTrimming=TextTrimming.CharacterEllipsis};
      footer.Children.Add(notice);
      var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
      footer.Children.Add(buttons);
      var cancel=PagePickerUI.AddButton(this,buttons,"CancelStitch","取消");
      cancel.IsCancel=true;
      cancel.Click+=(s,e)=>onCancel();
      join=PagePickerUI.AddButton(this,buttons,"JoinPages","拼接并打开",main:true);
      join.Click+=(s,e)=>{
        var selected=picks.Where(box=>box.IsChecked==true).Select(box=>(PageCandidate)box.Tag).ToArray();
        if(!join.IsEnabled||selected.Length<2||selected.Length>Limit)return;
        onJoin(selected);
      };

      var content=new StackPanel();
      root.Children.Add(new ScrollViewer{Content=content,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Focusable=false,MaxHeight=420});
      var header=new DockPanel();
      header.Children.Add(SkinUI.Mascot(46,12));
      var captions=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
      captions.Children.Add(new TextBlock{Text="拼接原网页",FontWeight=FontWeights.SemiBold,FontSize=18});
      captions.Children.Add(new TextBlock{Text="直接访问原站，保留网页交互，不调用 AI。",Foreground=SkinUI.Muted,
        FontSize=13,Margin=new Thickness(0,3,0,0),TextWrapping=TextWrapping.Wrap});
      header.Children.Add(captions);
      content.Children.Add(header);
      content.Children.Add(new Border{CornerRadius=new CornerRadius(9),Padding=new Thickness(12,9,12,9),
        Margin=new Thickness(0,14,0,12),Background=SkinUI.Soft,Child=new TextBlock{FontSize=13,LineHeight=20,
          Text="拼接后会在本机保存 HTML 文件。部分网站可能需要重新登录。",TextWrapping=TextWrapping.Wrap}});
      var tools=new DockPanel{Margin=new Thickness(1,0,0,2)};
      content.Children.Add(tools);
      var commands=new WrapPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(commands,Dock.Right);
      tools.Children.Add(commands);
      count=new TextBlock{FontWeight=FontWeights.SemiBold,FontSize=13,Foreground=SkinUI.Accent,
        VerticalAlignment=VerticalAlignment.Center};
      tools.Children.Add(count);
      var import=PagePickerUI.AddButton(this,commands,"ImportSites","导入 HTML",compact:true);
      import.ToolTip="从 EEVEE 的 AI 生成页或拼接页中提取原站地址，勾选后再打开";
      import.Click+=(s,e)=>Import();
      all=PagePickerUI.AddButton(this,commands,"SelectSites","全选",compact:true);
      clear=PagePickerUI.AddButton(this,commands,"ClearSites","清空",compact:true);
      all.Click+=(s,e)=>{
        foreach(var box in picks.Skip(Limit))box.IsChecked=false;
        foreach(var box in picks.Take(Limit))box.IsChecked=true;
      };
      clear.Click+=(s,e)=>{foreach(var box in picks)box.IsChecked=false;};
      empty=new Border{BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,CornerRadius=new CornerRadius(8),
        Background=SkinUI.Wash,Padding=new Thickness(12,20,12,20),Margin=new Thickness(0,5,0,0),
        Child=new TextBlock{Text="在下方添加要拼接的网页",HorizontalAlignment=HorizontalAlignment.Center,
          Foreground=SkinUI.Muted,TextWrapping=TextWrapping.Wrap}};
      content.Children.Add(empty);
      list=new StackPanel();
      content.Children.Add(list);
      foreach(var row in options??Array.Empty<PageCandidate>()){
        if(row!=null&&PageCandidate.Allowed(row.Url)&&Duplicate(new Uri(row.Url))==null)AddChoice(row,options.Length<=Limit);
      }
      RefreshCount();
    }

    // Keep distinct hash routes, including different lessons in one web app.
    CheckBox Duplicate(Uri uri)=>picks.FirstOrDefault(box=>uri.AbsoluteUri==new Uri(((PageCandidate)box.Tag).Url).AbsoluteUri);

    // Read only the fixed link formats that EEVEE itself writes. No HTML
    // engine, external resources, or execution before the user reviews it.
    internal static string[] ReadLinks(string html){
      if(string.IsNullOrEmpty(html)||html.Length>2097152)return Array.Empty<string>();
      int footer=html.IndexOf("<footer id='sources'>",StringComparison.Ordinal);
      string pattern;
      if(footer>=0&&html.Contains(" · EEVEE</title>")){
        html=html.Substring(footer);
        pattern="<a href='(https?://[^'<>]{1,8192})' rel='noopener noreferrer'";
      }else if(html.Contains("<title>网页拼接 · EEVEE</title>"))
        pattern="<iframe src='(https?://[^'<>]{1,8192})'";
      else return Array.Empty<string>();
      return Regex.Matches(html,pattern).Cast<Match>().Select(m=>WebUtility.HtmlDecode(m.Groups[1].Value))
        .Where(PageCandidate.Allowed).Distinct(StringComparer.Ordinal).Take(30).ToArray();
    }
    void Import(){
      try{
        var dialog=new Microsoft.Win32.OpenFileDialog{
          InitialDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME","WebPages"),
          Filter="EEVEE 网页 (*.html)|*.html",Title="导入已保存网页的原站地址",CheckFileExists=true
        };
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        var file=new FileInfo(dialog.FileName);
        if(new Uri(file.FullName).IsUnc||file.Length>2097152||(file.Attributes&FileAttributes.ReparsePoint)!=0){
          Error("请选择不超过 2 MB 的本机 HTML 文件。");return;
        }
        var links=ReadLinks(File.ReadAllText(file.FullName));
        if(links.Length==0){Error("未找到公开网址，请选 EEVEE 保存的网页。");return;}
        foreach(var box in picks)box.IsChecked=false;
        foreach(var link in links){
          var uri=new Uri(link);
          var existing=Duplicate(uri);
          if(existing==null){AddChoice(new PageCandidate(uri.IdnHost,link,"从 HTML 导入"));existing=picks.Last();}
          existing.IsChecked=false;
        }
        RefreshCount();
        notice.Text="已导入 "+links.Length+" 个网址，请勾选要打开的原站。";
      }catch{Error("暂时无法读取这个文件，请重新选择。");}
    }

    void AddChoice(PageCandidate row,bool selected=true){
      var box=PagePickerUI.AddChoice(this,list,row,"PickSite"+(picks.Count+1),changed=>{
        if(changed.IsChecked==true&&picks.Count(item=>item.IsChecked==true)>Limit){
          changed.IsChecked=false;Error(Full);return;
        }
        RefreshCount();
      },selected);
      picks.Add(box);
    }
    void AddUrl(){
      string value=url.Text.Trim();
      if(!PageCandidate.Allowed(value)||!Uri.TryCreate(value,UriKind.Absolute,out var uri)){
        Error("请填写完整的公开 http:// 或 https:// 网址，避免含有登录凭证的链接。");
        return;
      }
      var existing=Duplicate(uri);
      if(existing!=null){
        existing.BringIntoView();
        Error("这个网址已在列表中，请直接勾选。");
        return;
      }
      if(picks.Count(box=>box.IsChecked==true)>=Limit){Error(Full);return;}
      AddChoice(new PageCandidate(uri.Host,value,"手动添加"));
      url.Clear();RefreshCount();
      list.UpdateLayout();
      picks.Last().BringIntoView();
      url.Focus();
    }
    void RefreshCount(){
      int n=picks.Count(box=>box.IsChecked==true);
      count.Text="已选 "+n+" / "+Limit+" 个网页";
      empty.Visibility=picks.Count==0?Visibility.Visible:Visibility.Collapsed;
      all.Content=picks.Count>Limit?"选前 5 项":"全选";
      all.IsEnabled=picks.Take(Limit).Any(box=>box.IsChecked!=true);
      clear.IsEnabled=n>0;
      join.IsEnabled=n>=2&&n<=Limit;
      join.Content="拼接并打开（"+n+"）";
      notice.Foreground=SkinUI.Muted;
      notice.ToolTip=null;
      notice.Text=n<2?"请勾选 2 至 5 个网页。":"按列表顺序拼接勾选的网页。";
    }
    internal void Error(string message){
      notice.Foreground=SkinUI.Accent;
      notice.Text=message;
      notice.ToolTip=message;
    }
  }
}
