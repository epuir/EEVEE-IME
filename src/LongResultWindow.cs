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
  // Keep the original string for copying. WPF only lays out one page,
  // including when the model returns an entire program on a single line.
  internal static class LongResultWindow {
    static int opened;
    internal static bool InUse=>opened!=0;
    internal static event Action LastClosed;
    internal const int PageSize=12000;
    internal static int PageEnd(string text,int start){
      int end=start+Math.Min(PageSize,text.Length-start);
      if(end<text.Length&&(char.IsSurrogatePair(text,end-1)||text[end-1]=='\r'&&text[end]=='\n'))--end;
      return end;
    }

    internal delegate Task Resume(CancellationToken token,Action<int> progress);
    internal static Window Create(string text,string reason,Resume resume=null){
      if(string.IsNullOrEmpty(text))throw new ArgumentException(nameof(text));
      var breaks=new List<int>{0};
      for(int at=0;at<text.Length;)breaks.Add(at=PageEnd(text,at));
      var work=SystemParameters.WorkArea;
      double width=Math.Min(780,work.Width-20),height=Math.Min(620,work.Height-20);
      var window=new Window{
        Title="EEVEE · 长结果预览",WindowStartupLocation=WindowStartupLocation.CenterScreen,
        Width=width,Height=height,MinWidth=Math.Min(540,width),MinHeight=Math.Min(360,height),
        ShowActivated=false,ShowInTaskbar=true,UseLayoutRounding=true,Background=SkinUI.Paper,
        Foreground=SkinUI.Ink,FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14
      };
      InputMethod.SetIsInputMethodEnabled(window,false);
      if(Application.Current?.MainWindow?.TryFindResource(typeof(ScrollBar)) is Style scrollStyle)
        window.Resources[typeof(ScrollBar)]=scrollStyle;
      var main=new DockPanel{Margin=new Thickness(18,14,18,14)};
      window.Content=main;
      void DockAt(UIElement child,Dock dock){
        DockPanel.SetDock(child,dock);
        main.Children.Add(child);
      }
      TextBlock Label(string value,int size,Brush color)=>new TextBlock{
        Text=value,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,
        VerticalAlignment=VerticalAlignment.Center
      };
      Button ActionButton(string caption,bool primary=false){
        var button=new Button{
          Content=caption,Padding=new Thickness(12,7,12,7),Margin=new Thickness(7,0,0,0),
          Style=Application.Current?.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style,
          Cursor=Cursors.Hand
        };
        if(!primary)button.Background=SkinUI.Soft;
        return button;
      }
      var heading=new DockPanel{Margin=new Thickness(0,0,0,12)};
      DockAt(heading,Dock.Top);
      heading.Children.Add(SkinUI.Mascot(46,12));
      var title=new StackPanel();
      heading.Children.Add(title);
      var count=Label("已保留生成内容  ·  "+text.Length.ToString("N0")+" 个字符",17,SkinUI.Ink);
      count.FontWeight=FontWeights.SemiBold;
      title.Children.Add(count);
      title.Children.Add(Label(reason,13,SkinUI.Muted));
      if(resume!=null){
        var bar=new DockPanel{Margin=new Thickness(0,0,0,12)};
        DockAt(bar,Dock.Top);
        var button=ActionButton("继续生成");
        button.Name="ResumeScript";
        DockPanel.SetDock(button,Dock.Right);
        bar.Children.Add(button);
        var hint=Label("继续时只将原指令和这里的片段发给当前模型，重新生成完整脚本供检查。",13,SkinUI.Muted);
        bar.Children.Add(hint);
        CancellationTokenSource active=null;
        window.Closed+=(s,e)=>active?.Cancel();
        button.Click+=async (s,e)=>{
          if(active!=null){active.Cancel();return;}
          using(var run=new CancellationTokenSource()){
            active=run;
            button.Content="停止";
            var started=System.Diagnostics.Stopwatch.StartNew();
            int size=0;
            var clock=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
            void Update()=>hint.Text="正在生成完整脚本 · "+(int)started.Elapsed.TotalSeconds+" 秒"+
              (size>0?" · "+size.ToString("N0")+" 字":"");
            clock.Tick+=(sender,args)=>Update();
            Update();clock.Start();
            try{
              await resume(run.Token,n=>Interlocked.Exchange(ref size,n));
              hint.Text="新结果已在脚本预览中打开，请检查后再使用。";
            }catch(OperationCanceledException){hint.Text="已停止，本页片段仍可复制。";}
             catch(Exception ex){hint.Text=ModelFailure.GenerationTimedOut(ex)?ex.Message:"未能生成完整脚本，原片段仍可复制。";}
             finally{clock.Stop();active=null;button.Content="继续生成";}
          }
        };
      }

      var footer=new DockPanel{Margin=new Thickness(0,12,0,0)};
      DockAt(footer,Dock.Bottom);
      var actions=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(actions,Dock.Right);
      footer.Children.Add(actions);
      Button selected=ActionButton("复制选中"),all=ActionButton("复制全文",true);
      actions.Children.Add(selected);
      actions.Children.Add(all);
      footer.Children.Add(Label("仅在此窗口保留，关闭前请复制所需内容。",13,SkinUI.Muted));

      var tools=new DockPanel{Margin=new Thickness(0,0,0,9)};
      DockAt(tools,Dock.Top);
      var nav=new StackPanel{Orientation=Orientation.Horizontal};
      DockPanel.SetDock(nav,Dock.Right);
      tools.Children.Add(nav);
      Button previous=ActionButton("上一页"),next=ActionButton("下一页");
      nav.Children.Add(previous);
      nav.Children.Add(next);
      var location=Label("",13,SkinUI.Accent);
      tools.Children.Add(location);
      var box=new TextBox{
        IsReadOnly=true,IsUndoEnabled=false,IsReadOnlyCaretVisible=true,
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=15,
        Background=Brushes.Transparent,Foreground=SkinUI.Ink,BorderThickness=new Thickness(0),
        TextWrapping=TextWrapping.Wrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto
      };
      AutomationProperties.SetName(box,"长结果正文");
      main.Children.Add(new Border{CornerRadius=new CornerRadius(9),Background=SkinUI.Card,
        Padding=new Thickness(10,8,6,8),BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,Child=box});
      int page=0;
      previous.Name="PreviousPage";next.Name="NextPage";box.Name="PreviewText";
      void Display(int index){
        if(index<0||index+1>=breaks.Count)return;
        page=index;
        int start=breaks[page],end=breaks[page+1];
        box.Text=text.Substring(start,end-start);
        box.Select(0,0);
        box.ScrollToHome();
        previous.IsEnabled=page>0;
        next.IsEnabled=page+2<breaks.Count;
        location.Text="第 "+(page+1)+" / "+(breaks.Count-1)+" 页  ·  "+(start+1).ToString("N0")+" – "+end.ToString("N0");
      }
      previous.Click+=(s,e)=>Display(page-1);
      next.Click+=(s,e)=>Display(page+1);
      selected.IsEnabled=false;
      box.SelectionChanged+=(s,e)=>selected.IsEnabled=box.SelectionLength>0;
      void Copy(string value,string message){
        var prefix="第 "+(page+1)+" / "+(breaks.Count-1)+" 页  ·  ";
        try{Clipboard.SetText(value);location.Text=prefix+message;}
        catch(System.Runtime.InteropServices.ExternalException){location.Text=prefix+"剪贴板正忙，请重试";}
      }
      selected.Click+=(s,e)=>Copy(box.SelectedText,"已复制选中内容");
      all.Click+=(s,e)=>Copy(text,"已复制全部 "+text.Length.ToString("N0")+" 个字符");
      Display(0);
      return window;
    }
    internal static void Show(string text,string reason){
      Show(Create(text,reason));
    }
    internal static void Show(Window window){
      window.Show();
      ++opened;
      window.Closed+=(s,e)=>{if(--opened==0)LastClosed?.Invoke();};
    }
  }
}
