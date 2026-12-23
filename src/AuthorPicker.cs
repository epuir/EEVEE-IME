using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal sealed partial class WindowShot {
    // Mouse-only, non-activating window so the TSF host keeps its original
    // selection and Esc continues to cancel through the original request.
    internal static Task<string> PickAuthor(string seen,GitIdentity.Choice[] choices,Func<bool> current,CancellationToken ct,bool remember=false,string binding=null){
      ct.ThrowIfCancellationRequested();
      if(!current()||choices.Length==0)return Task.FromResult<string>(null);
      var dialog=new Window{
        Title="EEVEE · 选择 Git 作者",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
        Width=Math.Min(530,SystemParameters.WorkArea.Width-24),Height=Math.Min(binding==null?498:528,SystemParameters.WorkArea.Height-24),
        ShowActivated=false,ShowInTaskbar=false,Topmost=true,Focusable=false,FontFamily=new FontFamily("Microsoft YaHei UI"),
        WindowStartupLocation=WindowStartupLocation.CenterScreen,AllowsTransparency=true,Background=Brushes.Transparent
      };
      dialog.SourceInitialized+=(s,e)=>{
        var h=new WindowInteropHelper(dialog).Handle;
        SetStyle(h,-20,new IntPtr(GetStyle(h,-20).ToInt64()|0x08000080L));
        HwndSource.FromHwnd(h).AddHook(NoActivate);
      };
      var main=new DockPanel();
      dialog.Content=new Border{Child=main,Padding=new Thickness(20,17,20,15),BorderBrush=Ink("#D7AA77"),BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(16),Background=Ink("#FFFAF0")};
      var header=new DockPanel();
      DockPanel.SetDock(header,Dock.Top);main.Children.Add(header);
      header.Children.Add(new Image{Source=EeveeArt.Buddy,Width=49,Height=49,Margin=new Thickness(0,0,12,0)});
      var title=new StackPanel();header.Children.Add(title);
      var caption=Label("选择 Git 作者",19,"#492B20");
      var heading=new DockPanel();title.Children.Add(heading);
      caption.FontWeight=FontWeights.SemiBold;heading.Children.Add(caption);
      var line=Label("",13,"#88401F");
      line.TextWrapping=TextWrapping.NoWrap;line.TextTrimming=TextTrimming.CharacterEllipsis;
      var quip=new Border{Child=line,IsHitTestVisible=false,Visibility=Visibility.Hidden,
        CornerRadius=new CornerRadius(9),Padding=new Thickness(9,2,9,2),Margin=new Thickness(10,0,0,0),
        HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Background=Ink("#FFEAC6")};
      heading.Children.Add(quip);
      var lastQuip=System.Diagnostics.Stopwatch.StartNew();
      void React(string message){
        if(!PanelMotion.Talk||lastQuip.ElapsedMilliseconds<1500)return;
        line.Text=message;quip.Visibility=Visibility.Visible;lastQuip.Restart();
      }
      string label=GitIdentity.Name(seen);
      var subtitle=Label(label==null?"无法从当前画面确定对象，请选择本次要查询的账号。":
        "「"+label+"」未唯一匹配，已按相似度排序。",13,"#85451C");
      subtitle.TextTrimming=TextTrimming.CharacterEllipsis;subtitle.MaxHeight=40;title.Children.Add(subtitle);
      var bottom=new StackPanel();
      DockPanel.SetDock(bottom,Dock.Bottom);main.Children.Add(bottom);
      var nav=new DockPanel{Margin=new Thickness(0,4,0,5)};
      var prev=ActionButton("上一页",false);prev.Name="AuthorPrev";
      var next=ActionButton("下一页",false);next.Name="AuthorNext";
      DockPanel.SetDock(next,Dock.Right);nav.Children.Add(next);
      DockPanel.SetDock(prev,Dock.Right);nav.Children.Add(prev);
      var number=Label("",13,"#784729");number.VerticalAlignment=VerticalAlignment.Center;nav.Children.Add(number);
      bottom.Children.Add(nav);
      if(binding!=null){
        var target=Label("记入项目  "+binding,12,"#85451C");
        target.TextTrimming=TextTrimming.CharacterEllipsis;target.ToolTip=binding;
        bottom.Children.Add(target);
      }
      bottom.Children.Add(Label(binding!=null?"仅在本机保存对应关系。可在项目资料里改绑，匹配记录会发送给 Codex。":remember?"同一单聊和项目内记住 15 分钟。仅发送所选账号的匹配记录给 Codex。":
        "仅本次有效。确认后发送所选账号的匹配记录给 Codex，名单留在本机。",12,"#735039"));
      var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,5,0,0)};
      var cancel=ActionButton("取消",false);cancel.Name="AuthorCancel";actions.Children.Add(cancel);
      var confirm=ActionButton(binding==null?"确认查询":"记住并查询",true);confirm.Name="AuthorConfirm";confirm.IsEnabled=false;
      actions.Children.Add(confirm);bottom.Children.Add(actions);
      var rows=new StackPanel();
      main.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,10,0,3),Focusable=false});
      const int per=7;
      int page=0,pages=(choices.Length+per-1)/per;
      string selected=null,accepted=null;
      void Draw(){
        rows.Children.Clear();
        prev.IsEnabled=page>0;next.IsEnabled=page+1<pages;
        number.Text="第 "+(page+1)+" / "+pages+" 页  ·  "+choices.Length+" 个本地账号";
        int i=0;
        foreach(var item in choices.Skip(page*per).Take(per)){
          bool picked=selected==item.Author;
          var row=ActionButton("",false);row.Name="AuthorRow"+i++;
          row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
          row.Margin=new Thickness(0,0,0,5);row.Padding=new Thickness(12,5,12,5);
          row.Background=Ink(picked?"#FFE1A7":"#FFFDF9");
          row.BorderBrush=Ink(picked?"#C67531":"#EFD9BB");row.BorderThickness=new Thickness(1);
          var line=new DockPanel();
          var date=Label("最近提交  "+item.Date,12,"#885936");date.VerticalAlignment=VerticalAlignment.Center;
          DockPanel.SetDock(date,Dock.Right);line.Children.Add(date);
          var identity=Label((picked?"●  ":"○  ")+item.Author,15,"#482819");
          identity.TextWrapping=TextWrapping.NoWrap;identity.TextTrimming=TextTrimming.CharacterEllipsis;
          identity.FontWeight=FontWeights.SemiBold;line.Children.Add(identity);
          row.Content=line;row.ToolTip=item.Author+"  ·  "+item.Source+"  ·  最近提交 "+item.Date;
          row.Click+=(s,e)=>{
            if(selected!=item.Author)React("我收好爪子，等你确认。");
            selected=item.Author;confirm.IsEnabled=true;Draw();
          };
          rows.Children.Add(row);
        }
      }
      void Page(int offset){
        React(offset>0?"我去下一页探探头！":"回头再瞧瞧。");
        page=Math.Max(0,Math.Min(pages-1,page+offset));selected=null;confirm.IsEnabled=false;Draw();
      }
      prev.Click+=(s,e)=>Page(-1);next.Click+=(s,e)=>Page(1);
      var done=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
      var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
      var until=DateTime.UtcNow.AddSeconds(36);
      bool closed=false;
      bool Active()=>!closed&&!ct.IsCancellationRequested&&DateTime.UtcNow<until&&current();
      timer.Tick+=(s,e)=>{
        if(!closed&&!Active())dialog.Close();
        if(quip.IsVisible&&lastQuip.ElapsedMilliseconds>2600)quip.Visibility=Visibility.Hidden;
      };
      cancel.Click+=(s,e)=>dialog.Close();
      confirm.Click+=(s,e)=>{
        if(selected==null||closed)return;
        if(Active())accepted=selected;
        dialog.Close();
      };
      var reg=ct.Register(()=>dialog.Dispatcher.BeginInvoke(new Action(()=>{if(!closed)dialog.Close();})));
      dialog.Closed+=(s,e)=>{
        closed=true;timer.Stop();reg.Dispose();
        done.TrySetResult(ct.IsCancellationRequested?null:accepted);
      };
      Draw();dialog.Show();timer.Start();
      return done.Task;
    }
  }
}
