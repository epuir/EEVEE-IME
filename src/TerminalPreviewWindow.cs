using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  // The rendered page is never a command source. Copy, repair and run are
  // bound to a complete, specific revision of a specific candidate.
  internal static class TerminalPreviewWindow {
    sealed class Revision {
      internal readonly TerminalOption Item;
      internal readonly List<int> Starts=new List<int>{0};
      internal int Page;
      internal Revision(TerminalOption item){
        if(string.IsNullOrEmpty(item?.Text))throw new ArgumentException("未收到脚本正文");
        Item=item;
        for(int at=0;at<item.Text.Length;)Starts.Add(at=LongResultWindow.PageEnd(item.Text,at));
      }
    }
    sealed class Choice {
      internal readonly List<Revision> History=new List<Revision>();
      internal int Version;
      internal Revision Current=>History[Version];
      internal string Label;
    }
    static string Caption(string name,int number){
      var value=name?.Trim();
      if(string.IsNullOrEmpty(value))return "方案 "+number;
      int end=value.IndexOfAny(new[]{'\r','\n','\t'});
      if(end>=0)value=value.Substring(0,end);
      if(value.Length>64)value=value.Substring(0,char.IsSurrogatePair(value,63)?63:64)+"…";
      return value;
    }
    static TextBlock Label(string value,double size,Brush color)=>new TextBlock{
      Text=value,FontSize=size,Foreground=color,TextTrimming=TextTrimming.CharacterEllipsis,
      VerticalAlignment=VerticalAlignment.Center
    };
    static Button ButtonFor(string caption,bool primary=false){
      var b=new Button{Content=caption,Margin=new Thickness(6,2,0,2),Padding=new Thickness(13,7,13,7),
        Cursor=Cursors.Hand,Style=Application.Current?.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style};
      if(!primary)b.Background=SkinUI.Soft;
      return b;
    }
    internal static bool Confirm(Window owner,TerminalOption item,string title)=>
      Confirmation(owner,item,title).ShowDialog()==true;
    internal static Window Confirmation(Window owner,TerminalOption item,string title){
      var area=SystemParameters.WorkArea;
      var prompt=new Window{
        Owner=owner,Title="EEVEE · 确认运行",WindowStartupLocation=WindowStartupLocation.CenterOwner,
        Width=Math.Min(655,area.Width-20),Height=Math.Min(540,area.Height-20),
        MinWidth=Math.Min(420,area.Width-20),MinHeight=Math.Min(410,area.Height-20),
        ResizeMode=ResizeMode.CanResize,ShowInTaskbar=false,UseLayoutRounding=true,Background=SkinUI.Paper,
        Foreground=SkinUI.Ink,FontFamily=owner.FontFamily,FontSize=14
      };
      var panel=new DockPanel{Margin=new Thickness(20,16,20,16)};
      DesktopWindowFrame.Mount(prompt,panel,"确认运行");
      var actions=new WrapPanel{Margin=new Thickness(0,15,0,0),HorizontalAlignment=HorizontalAlignment.Right};
      DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
      var cancel=ButtonFor("取消");var accept=ButtonFor("确认运行",true);
      cancel.IsCancel=true;actions.Children.Add(cancel);actions.Children.Add(accept);
      var heading=Label(title,16,SkinUI.Ink);
      heading.FontWeight=FontWeights.SemiBold;heading.ToolTip=title;
      DockPanel.SetDock(heading,Dock.Top);panel.Children.Add(heading);
      var summary=Label(item.Host+"  ·  "+item.Text.Length.ToString("N0")+" 个字符",13,SkinUI.Accent);
      summary.Margin=new Thickness(0,5,0,12);
      DockPanel.SetDock(summary,Dock.Top);panel.Children.Add(summary);
      var details=Label(item.Host==SceneProgram.Host?
        "将用跨平台引擎在屏幕上绘制，鼠标可穿透。可在「当前」调节效果或停止任务。":
        "请核对完整脚本。它将以当前用户权限运行，可能修改文件或系统设置。\n工作目录  "+EffectRecord.DefaultDirectory,13,SkinUI.Muted);
      details.Margin=new Thickness(0,10,0,0);details.TextWrapping=TextWrapping.Wrap;
      DockPanel.SetDock(details,Dock.Bottom);panel.Children.Add(details);
      // This view never supplies the command. The caller retains the selected
      // immutable version and rechecks it after the modal confirmation.
      var script=new TextBox{Name="ConfirmScript",Style=owner.TryFindResource("field") as Style,Text=item.Text,IsReadOnly=true,
        FontSize=14,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),TextWrapping=TextWrapping.Wrap,
        VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        Foreground=SkinUI.Ink,Background=SkinUI.Card,BorderBrush=SkinUI.Border,Padding=new Thickness(10,8,10,8)};
      InputMethod.SetIsInputMethodEnabled(script,false);
      AutomationProperties.SetName(script,"即将运行的完整脚本");
      panel.Children.Add(script);
      prompt.Loaded+=(s,e)=>cancel.Focus();
      prompt.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Return)e.Handled=true;};
      accept.Click+=(s,e)=>prompt.DialogResult=true;
      return prompt;
    }

    internal static Window Create(IReadOnlyList<TerminalOption> choices,
        Func<TerminalOption,CancellationToken,Task<TerminalOption>> repair,
        Func<TerminalOption,string> run,Func<TerminalOption,string> favorite,
        Func<TerminalOption,bool> isFavorite,Action openCenter,string sampleHint=null,string provider="当前模型")=>
        CreateCore(choices,repair,run,favorite,isFavorite,openCenter,Clipboard.SetText,Confirm,sampleHint,provider);
    internal static Window CreateCore(IReadOnlyList<TerminalOption> choices,
        Func<TerminalOption,CancellationToken,Task<TerminalOption>> repair,
        Func<TerminalOption,string> run,Func<TerminalOption,string> favorite,
        Func<TerminalOption,bool> isFavorite,Action openCenter,
        Action<string> copyText,Func<Window,TerminalOption,string,bool> confirm,string sampleHint=null,string provider="当前模型"){
      if(choices==null||choices.Count<1)throw new ArgumentException(nameof(choices));
      var work=SystemParameters.WorkArea;
      double width=Math.Min(880,work.Width-20),height=Math.Min(684,work.Height-20);
      var window=new Window{
        Title="EEVEE · 长结果预览",WindowStartupLocation=WindowStartupLocation.CenterScreen,
        Width=width,Height=height,MinWidth=Math.Min(560,width),MinHeight=Math.Min(438,height),
        ShowActivated=false,ShowInTaskbar=true,UseLayoutRounding=true,Background=SkinUI.Paper,
        Foreground=SkinUI.Ink,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14
      };
      window.SetResourceReference(Window.IconProperty,"SkinIcon");
      foreach(var type in new[]{typeof(ComboBox),typeof(ComboBoxItem),typeof(ScrollBar)})
        if(Application.Current?.MainWindow?.TryFindResource(type) is Style style)window.Resources[type]=style;
      InputMethod.SetIsInputMethodEnabled(window,false);
      NameScope.SetNameScope(window,new NameScope());
      void Register(string name,FrameworkElement element){
        element.Name=name;window.RegisterName(name,element);
      }
      var main=new DockPanel{Margin=new Thickness(18,13,18,13)};
      window.Content=main;
      void Place(UIElement control,Dock side){
        DockPanel.SetDock(control,side);
        main.Children.Add(control);
      }
      Button Add(Panel panel,string name,string label,bool primary=false){
        var button=ButtonFor(label,primary);
        Register(name,button);panel.Children.Add(button);
        return button;
      }
      var head=new DockPanel{Margin=new Thickness(0,0,0,10)};Place(head,Dock.Top);
      head.Children.Add(SkinUI.Mascot(46,11));
      var center=Add(head,"TaskCenter","任务中心");DockPanel.SetDock(center,Dock.Right);
      center.VerticalAlignment=VerticalAlignment.Center;
      var headings=new StackPanel{VerticalAlignment=VerticalAlignment.Center};head.Children.Add(headings);
      var title=Label("",18,SkinUI.Ink);title.FontWeight=FontWeights.SemiBold;
      headings.Children.Add(title);
      var summary=Label("",13,SkinUI.Accent);Register("ScriptSummary",summary);headings.Children.Add(summary);
      // Keep one global selection, with the same page-local keys as the IME.
      // The script body has its own, independent page per revision.
      const int pageSize=CommandChoice.PageSize;
      int pageCount=(choices.Count-1)/pageSize+1;
      var selector=new StackPanel{Background=Brushes.Transparent};
      if(choices.Count>1)Place(selector,Dock.Top);
      var pager=new DockPanel{Margin=new Thickness(0,0,0,6)};
      if(pageCount>1)selector.Children.Add(pager);
      var arrows=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(arrows,Dock.Right);pager.Children.Add(arrows);
      var back=Add(arrows,"PreviousOptions","上一页");var forward=Add(arrows,"NextOptions","下一页");
      back.Padding=forward.Padding=new Thickness(10,4,10,4);
      back.ToolTip="上一页方案 (PgUp)";forward.ToolTip="下一页方案 (PgDn)";
      var position=Label("",13,SkinUI.Accent);Register("OptionPosition",position);
      pager.Children.Add(position);
      var hints=Label("1–5 选择  ·  ↑↓ 切换  ·  PgUp / PgDn 翻页",12,SkinUI.Muted);
      hints.Margin=new Thickness(14,0,0,0);hints.ToolTip=hints.Text;pager.Children.Add(hints);
      var options=new Button[Math.Min(choices.Count,pageSize)];
      var labels=new TextBlock[options.Length];
      var strip=new UniformGrid{Columns=options.Length,Rows=1,Margin=new Thickness(-3,0,-3,9)};
      selector.Children.Add(strip);
      var entries=new Choice[choices.Count];
      for(int i=0;i<choices.Count;i++){
        var option=choices[i];
        var caption=Caption(option.Name,i+1);
        entries[i]=new Choice{Label=caption};entries[i].History.Add(new Revision(option));
      }
      for(int i=0;i<options.Length;i++){
        var content=new DockPanel();
        var badge=Label((i+1).ToString(),12,SkinUI.Accent);badge.TextAlignment=TextAlignment.Center;
        content.Children.Add(new Border{Background=SkinUI.Card,Width=21,Height=21,
          CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,6,0),Child=badge});
        labels[i]=Label("",13,SkinUI.Ink);content.Children.Add(labels[i]);
        var choice=Add(strip,"ScriptOption"+(i+1),"");
        choice.Content=content;choice.Margin=new Thickness(3,0,3,0);choice.Padding=new Thickness(8,6,8,6);
        options[i]=choice;
      }
      var tools=new DockPanel{Margin=new Thickness(0,0,0,6)};Place(tools,Dock.Top);
      var history=new ComboBox{MinWidth=118,Margin=new Thickness(0,2,10,2),Padding=new Thickness(8,4,8,4),
        Foreground=SkinUI.Ink,VerticalContentAlignment=VerticalAlignment.Center};
      AutomationProperties.SetName(history,"脚本版本");
      Register("ScriptVersion",history);tools.Children.Add(history);
      var nav=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(nav,Dock.Right);tools.Children.Add(nav);
      var previous=Add(nav,"PreviousPage",pageCount>1?"上页正文":"上一页");
      var next=Add(nav,"NextPage",pageCount>1?"下页正文":"下一页");
      previous.Padding=next.Padding=new Thickness(10,5,10,5);
      var location=Label("",13,SkinUI.Muted);tools.Children.Add(location);
      var footer=new StackPanel{Margin=new Thickness(0,9,0,0)};Place(footer,Dock.Bottom);
      var status=Label("",13,SkinUI.Ink);status.TextWrapping=TextWrapping.Wrap;
      Register("ScriptStatus",status);AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
      var messages=new ScrollViewer{Content=status,MaxHeight=51,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
      footer.Children.Add(messages);
      var disclosure=Label(sampleHint??"一键修复会将当前版本的完整脚本和报错发给 "+provider+"。修复后请先核对，再决定是否运行。",12,SkinUI.Muted);
      disclosure.TextWrapping=TextWrapping.Wrap;disclosure.Margin=new Thickness(0,3,0,7);footer.Children.Add(disclosure);
      var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};footer.Children.Add(actions);
      var selection=Add(actions,"CopySelection","复制选中");
      var copy=Add(actions,"CopyAll","复制全文");
      var fix=Add(actions,"RepairScript","一键修复");
      if(repair==null)fix.Visibility=Visibility.Collapsed;
      var star=Add(actions,"FavoriteScript","收藏");star.MinWidth=80;
      var launch=Add(actions,"RunScript","运行",true);launch.MinWidth=92;
      var box=new TextBox{
        IsReadOnly=true,IsUndoEnabled=false,IsReadOnlyCaretVisible=true,
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=15,
        Background=Brushes.Transparent,Foreground=SkinUI.Ink,BorderThickness=new Thickness(0),
        TextWrapping=TextWrapping.Wrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto
      };
      Register("PreviewText",box);AutomationProperties.SetName(box,"脚本正文");
      main.Children.Add(new Border{Background=SkinUI.Card,Child=box,CornerRadius=new CornerRadius(9),
        Padding=new Thickness(10,8,6,8),BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border});
      int index=0;
      int First()=>index/pageSize*pageSize;
      Choice current=entries[0];
      TerminalOption Item()=>current.Current.Item;
      bool changing=false,closed=false,confirming=false;
      CancellationTokenSource pending=null;
      bool Idle()=>!closed&&!confirming&&pending==null;
      void Notice(string text){
        status.Text=text;
        messages.ScrollToTop();
      }
      void DisplayPage(int page){
        var version=current.Current;
        var offsets=version.Starts;
        if(page<0||page>=offsets.Count-1)return;
        version.Page=page;
        box.Text=version.Item.Text.Substring(offsets[page],offsets[page+1]-offsets[page]);
        box.Select(0,0);box.ScrollToHome();selection.IsEnabled=false;
        previous.IsEnabled=page>0;next.IsEnabled=page+2<offsets.Count;
        location.Text="正文第 "+(page+1)+" / "+(offsets.Count-1)+" 页  ·  "+
          (offsets[page]+1).ToString("N0")+" – "+offsets[page+1].ToString("N0");
        location.ToolTip=location.Text;
      }
      void Refresh(){
        var item=Item();
        bool idle=Idle(),saved=item.Ready&&isFavorite(item);
        history.IsEnabled=idle&&current.History.Count>1;
        selector.IsEnabled=idle;
        back.IsEnabled=index>=pageSize;forward.IsEnabled=First()+pageSize<entries.Length;
        launch.IsEnabled=idle&&item.Ready;
        star.IsEnabled=idle&&item.Ready&&!saved;star.Content=saved?"已收藏":"收藏";
        fix.Content=pending==null?"一键修复":"取消修复";
        fix.IsEnabled=repair!=null&&!closed&&!confirming&&pending?.IsCancellationRequested!=true;
        center.IsEnabled=!closed&&!confirming;
      }
      string VersionName(int n)=>n==0?"原始版本":"修复版 "+n;
      void Select(int candidate,int version){
        if(!Idle()||changing)return;
        changing=true;
        index=candidate;current=entries[index];current.Version=version;
        var item=Item();
        if(history.Items.Count!=current.History.Count){
          history.Items.Clear();
          for(int i=0;i<current.History.Count;i++)history.Items.Add(VersionName(i));
        }
        history.SelectedIndex=version;
        history.Visibility=current.History.Count>1?Visibility.Visible:Visibility.Collapsed;
        position.Text="方案 "+(index+1)+" / "+entries.Length+"  ·  第 "+(index/pageSize+1)+" / "+pageCount+" 页";
        bool refocus=strip.IsKeyboardFocusWithin;
        for(int i=0;i<options.Length;i++){
          var button=options[i];
          int target=First()+i;
          button.Visibility=target<entries.Length?Visibility.Visible:Visibility.Collapsed;
          if(target>=entries.Length)continue;
          string caption=(entries[target].Current.Item.Ready?"":"待修复 · ")+entries[target].Label;
          labels[i].Text=caption;
          button.ToolTip=caption+"  ·  按 "+(i+1)+" 切换";
          AutomationProperties.SetName(button,"方案 "+(target+1)+" "+caption);
          button.Background=target==index?SkinUI.Selected:SkinUI.Soft;
          button.BorderBrush=target==index?SkinUI.Accent:Brushes.Transparent;
          button.FontWeight=target==index?FontWeights.SemiBold:FontWeights.Normal;
          AutomationProperties.SetItemStatus(button,target==index?"已选中":"");
        }
        if(refocus)options[index%pageSize].Focus();
        title.Text="终端脚本预览  ·  "+current.Label;title.ToolTip=current.Label;
        summary.Text=item.Host+"  ·  "+item.Text.Length.ToString("N0")+" 个字符  ·  "+(item.Ready?"已通过校验":"校验未通过");
        DisplayPage(current.Current.Page);
        Notice(item.Ready?"请先检查完整脚本。通过校验的脚本也可能修改文件或系统设置。":item.Error);
        Refresh();
        changing=false;
      }
      void Choose(int target){
        if(target<0||target>=entries.Length||target==index)return;
        Select(target,entries[target].Version);
      }
      for(int i=0;i<options.Length;i++){
        int slot=i;
        options[i].Click+=(s,e)=>Choose(First()+slot);
      }
      back.Click+=(s,e)=>Choose(First()-pageSize);
      forward.Click+=(s,e)=>Choose(First()+pageSize);
      int wheel=0;
      selector.PreviewMouseWheel+=(s,e)=>{
        if(!Idle()||pageCount<=1||Keyboard.Modifiers!=ModifierKeys.None)return;
        wheel+=e.Delta;
        int delta=wheel/Mouse.MouseWheelDeltaForOneLine;
        wheel%=Mouse.MouseWheelDeltaForOneLine;
        int target=Math.Max(0,Math.Min(pageCount-1,index/pageSize-delta));
        if(target!=index/pageSize)Choose(target*pageSize);
        e.Handled=true;
      };
      history.SelectionChanged+=(s,e)=>{if(!changing&&history.SelectedIndex>=0)Select(index,history.SelectedIndex);};
      window.PreviewKeyDown+=(s,e)=>{
        if(!Idle()||entries.Length<2||Keyboard.Modifiers!=ModifierKeys.None||history.IsDropDownOpen||
           history.IsKeyboardFocusWithin||box.IsKeyboardFocusWithin||e.OriginalSource==history||e.OriginalSource==box)return;
        int key=(int)e.Key;
        int n=key>=(int)Key.NumPad1&&key<=(int)Key.NumPad5?key-(int)Key.NumPad1:key-(int)Key.D1;
        if(n>=0&&n<pageSize)Choose(First()+n);
        else if(pageCount>1&&(e.Key==Key.PageUp||e.Key==Key.PageDown))Choose(First()+(e.Key==Key.PageUp?-pageSize:pageSize));
        else if(e.Key==Key.Left||e.Key==Key.Up)Choose(index>0?index-1:entries.Length-1);
        else if(e.Key==Key.Right||e.Key==Key.Down)Choose((index+1)%entries.Length);
        else return;
        e.Handled=true;
      };
      previous.Click+=(s,e)=>DisplayPage(current.Current.Page-1);
      next.Click+=(s,e)=>DisplayPage(current.Current.Page+1);
      box.SelectionChanged+=(s,e)=>selection.IsEnabled=box.SelectionLength>0;
      void Copy(string value){
        if(string.IsNullOrEmpty(value))return;
        try{copyText(value);Notice("已复制 "+value.Length.ToString("N0")+" 个字符");}
        catch(System.Runtime.InteropServices.ExternalException){Notice("剪贴板正忙，请重试");}
      }
      selection.Click+=(s,e)=>Copy(box.SelectedText);
      copy.Click+=(s,e)=>Copy(Item().Text);
      center.Click+=(s,e)=>openCenter();
      star.Click+=(s,e)=>{
        if(!Idle()||!Item().Ready||isFavorite(Item()))return;
        try{
          string error=favorite(Item());
          Notice(string.IsNullOrEmpty(error)?"已加入任务中心的收藏。":error);
        }
        catch(InvalidOperationException ex){Notice(ex.Message);}
        Refresh();
      };
      launch.Click+=(s,e)=>{
        var option=Item();
        if(!Idle()||!option.Ready)return;
        confirming=true;Refresh();
        try{
          string name=(index+1)+"  "+current.Label+"  ·  "+VersionName(current.Version);
          if(confirm(window,option,name)&&!closed&&option==Item()&&option.Ready){
            string error=run(option);
            Notice(string.IsNullOrEmpty(error)?"已提交到任务中心，请在「当前」查看运行状态。":error);
          }
        }catch(InvalidOperationException ex){Notice(ex.Message);}
        finally{confirming=false;if(!closed)Refresh();}
      };
      fix.Click+=async(s,e)=>{
        if(repair==null)return;
        if(pending!=null){pending.Cancel();if(!closed)Refresh();return;}
        if(!Idle())return;
        var request=pending=new CancellationTokenSource();
        Refresh();Notice("正在修复当前版本，原文会保留。");
        try{
          var revised=await repair(Item(),request.Token);
          request.Token.ThrowIfCancellationRequested();
          if(closed)return;
          if(string.IsNullOrWhiteSpace(revised?.Text)){Notice("没有收到修复结果，原文已保留。");return;}
          current.History.Add(new Revision(revised));
          pending=null;
          Select(index,current.History.Count-1);
          if(revised.Ready)Notice("修复版已通过校验，尚未运行。可在版本菜单切回原文。");
        }catch(OperationCanceledException){if(!closed)Notice("已取消修复，原文已保留。");}
        catch(Exception ex){if(!closed)Notice(ex is InvalidOperationException?ex.Message:"修复失败，原文已保留，请重试。");}
        finally{
          pending=null;request.Dispose();
          if(!closed)Refresh();
        }
      };
      window.Activated+=(s,e)=>Refresh();
      window.Closed+=(s,e)=>{closed=true;pending?.Cancel();};
      Select(Math.Max(0,Array.FindIndex(entries,x=>x.Current.Item.Ready)),0);
      return window;
    }
  }
}
