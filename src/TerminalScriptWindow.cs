using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal enum TerminalChoice { Cancel, Save, Direct }

  // This window only returns a choice. The caller owns the original, validated
  // strings and must recheck the request before creating a file or a candidate.
  internal static class TerminalScriptWindow {
    internal static Task<TerminalChoice> Choose(string script,string path,string launcher,bool canDirect,
                                                Func<bool> current,CancellationToken ct){
      if(ct.IsCancellationRequested||!current())return Task.FromResult(TerminalChoice.Cancel);
      canDirect=canDirect&&TerminalCommand.SingleLine(script);
      var work=SystemParameters.WorkArea;
      double width=Math.Min(820,work.Width-20),height=Math.Min(680,work.Height-20);
      // The standard frame keeps the title draggable even when a topmost
      // composition card overlaps the preview. No nested ShowDialog loop.
      var dialog=new Window{
        Title="EEVEE · 终端脚本预览",WindowStartupLocation=WindowStartupLocation.CenterScreen,
        Width=width,Height=height,MinWidth=Math.Min(600,width),MinHeight=Math.Min(510,height),
        WindowStyle=WindowStyle.ToolWindow,ResizeMode=ResizeMode.CanResizeWithGrip,
        Topmost=true,ShowActivated=false,ShowInTaskbar=false,UseLayoutRounding=true,Background=SkinUI.Paper,
        FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14,Foreground=SkinUI.Ink
      };
      NameScope.SetNameScope(dialog,new NameScope());
      if(Application.Current?.MainWindow?.TryFindResource(typeof(ScrollBar)) is Style scrollStyle)
        dialog.Resources[typeof(ScrollBar)]=scrollStyle;
      InputMethod.SetIsInputMethodEnabled(dialog,false);
      var main=new DockPanel{Margin=new Thickness(18,14,18,14)};
      dialog.Content=main;
      void DockAt(UIElement child,Dock dock){
        DockPanel.SetDock(child,dock);
        main.Children.Add(child);
      }
      TextBlock Label(string value,int size,Brush color)=>new TextBlock{
        Text=value,FontSize=size,Foreground=color,TextWrapping=TextWrapping.Wrap,
        VerticalAlignment=VerticalAlignment.Center
      };
      Button ActionButton(string name,string caption,bool primary=false){
        var button=new Button{
          Name="TerminalScript"+name,Content=caption,Padding=new Thickness(13,8,13,8),
          Style=Application.Current?.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style,
          Cursor=Cursors.Hand,Margin=new Thickness(7,2,0,2)
        };
        if(!primary)button.Background=SkinUI.Soft;
        dialog.RegisterName(button.Name,button);
        return button;
      }
      TextBox ReadOnly(string name,string label,string value){
        var box=new TextBox{
          Name="TerminalScript"+name,IsReadOnly=true,IsUndoEnabled=false,IsReadOnlyCaretVisible=true,
          FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=14,
          Background=Brushes.Transparent,Foreground=SkinUI.Ink,BorderThickness=new Thickness(0),
          TextWrapping=TextWrapping.Wrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
          VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=value
        };
        dialog.RegisterName(box.Name,box);
        AutomationProperties.SetName(box,label);
        return box;
      }
      var heading=new DockPanel();
      DockAt(heading,Dock.Top);
      heading.Children.Add(SkinUI.Mascot(46,12));
      var title=new StackPanel();
      heading.Children.Add(title);
      var count=Label("PowerShell 脚本  ·  "+script.Length.ToString("N0")+" 个字符  ·  "+
        (script.IndexOf('\n')>=0?"多行脚本仅保存为文件":"请先核对内容"),17,SkinUI.Ink);
      count.FontWeight=FontWeights.SemiBold;
      title.Children.Add(count);
      title.Children.Add(Label("你要求保存脚本。请先核对正文和位置，确认后只提供启动命令，不自动执行。",13,SkinUI.Accent));

      var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
      DockAt(actions,Dock.Bottom);
      var cancel=ActionButton("Cancel","取消");
      actions.Children.Add(cancel);
      var done=new TaskCompletionSource<TerminalChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
      var choice=TerminalChoice.Cancel;
      bool closed=false;
      void Finish(TerminalChoice value){
        if(closed)return;
        if(value!=TerminalChoice.Cancel&&!ct.IsCancellationRequested&&current())choice=value;
        dialog.Close();
      }
      cancel.Click+=(s,e)=>Finish(TerminalChoice.Cancel);
      dialog.PreviewKeyDown+=(s,e)=>{
        if(e.Key!=Key.Escape)return;
        e.Handled=true;
        Finish(TerminalChoice.Cancel);
      };
      if(canDirect){
        var direct=ActionButton("Direct","我用 PowerShell，直接预览");
        direct.ToolTip="确认当前标签页运行的是 PowerShell 后，可直接预览完整命令，不保存文件。";
        direct.Click+=(s,e)=>Finish(TerminalChoice.Direct);
        actions.Children.Add(direct);
      }
      var save=ActionButton("Save","保存脚本并预览短命令",true);
      save.Click+=(s,e)=>Finish(TerminalChoice.Save);
      actions.Children.Add(save);

      var details=new StackPanel();
      void Detail(string name,string label,string value){
        var row=new DockPanel{Margin=new Thickness(0,3,0,3)};
        var caption=Label(label,13,SkinUI.Muted);
        caption.Width=78;caption.VerticalAlignment=VerticalAlignment.Top;
        row.Children.Add(caption);
        row.Children.Add(ReadOnly(name,label,value));
        details.Children.Add(row);
      }
      Detail("Path","保存位置",path);
      Detail("Launcher","返回短命令",launcher);
      var info=Label("尚未保存。确认保存后，明文 .ps1 文件会保留在此处。短命令遵循本机 PowerShell 执行策略。",13,SkinUI.Accent);
      info.Margin=new Thickness(0,5,0,0);
      details.Children.Add(info);
      DockAt(new Border{
        Background=SkinUI.Wash,CornerRadius=new CornerRadius(9),Padding=new Thickness(12,7,12,9),
        Child=new ScrollViewer{Content=details,Focusable=false,MaxHeight=Math.Min(180,height*.29),
                               VerticalScrollBarVisibility=ScrollBarVisibility.Auto}
      },Dock.Bottom);

      var tools=new DockPanel{Margin=new Thickness(0,10,0,6)};
      DockAt(tools,Dock.Top);
      var copy=ActionButton("Copy","复制全文");
      copy.Padding=new Thickness(11,4,11,4);
      DockPanel.SetDock(copy,Dock.Right);tools.Children.Add(copy);
      var headingText=Label("PowerShell 脚本正文",14,SkinUI.Ink);
      headingText.FontWeight=FontWeights.SemiBold;
      tools.Children.Add(headingText);
      // Keep a single selectable string. The bounded TextBox owns scrolling
      // and soft wraps, so Ctrl+A/C never inserts breaks into a long line.
      var body=ReadOnly("Body",headingText.Text,script);
      body.FontSize=15;
      body.ToolTip="Ctrl + 滚轮调整字号，Ctrl + A 全选，Ctrl + C 复制";
      body.PreviewMouseWheel+=(s,e)=>{
        if(Keyboard.Modifiers!=ModifierKeys.Control)return;
        body.FontSize=Math.Min(28,Math.Max(11,body.FontSize+Math.Sign(e.Delta)));
        e.Handled=true;
      };
      main.Children.Add(new Border{CornerRadius=new CornerRadius(9),Background=SkinUI.Card,
        Padding=new Thickness(10,8,6,8),BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,
        Margin=new Thickness(0,0,0,10),Child=body});
      copy.Click+=(s,e)=>{
        try{Clipboard.SetText(script);copy.Content="已复制全文";}
        catch(System.Runtime.InteropServices.ExternalException){copy.Content="剪贴板忙，点击重试";}
      };
      // The user may already be typing in another app by the time generation
      // finishes. Don't take focus until they interact with this preview.
      bool firstActivation=true;
      dialog.Activated+=(s,e)=>{
        if(!firstActivation)return;
        firstActivation=false;
        cancel.Focus();
      };
      var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
      timer.Tick+=(s,e)=>{if(!closed&&(ct.IsCancellationRequested||!current()))dialog.Close();};
      CancellationTokenRegistration registration=default;
      void Complete(){
        if(closed)return;
        closed=true;
        timer.Stop();
        registration.Dispose();
        done.TrySetResult(ct.IsCancellationRequested?TerminalChoice.Cancel:choice);
      }
      dialog.Closed+=(s,e)=>Complete();
      registration=ct.Register(()=>dialog.Dispatcher.BeginInvoke(new Action(()=>Finish(TerminalChoice.Cancel))));
      try{
        dialog.Show();
        if(!closed)timer.Start();
      }catch{
        Complete();
        throw;
      }
      return done.Task;
    }
  }
}
