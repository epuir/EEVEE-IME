using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;

namespace EeveeIme {
  // The caption stays outside the scrolling document. Windows handles dragging
  // and resizing as in Discussion.xaml, while EEVEE paints the entire frame.
  internal static class DesktopWindowFrame {
    internal static void Mount(Window window,FrameworkElement body,string title,
        TextBlock subtitle=null,TextBlock badge=null,Panel actions=null){
      bool compact=subtitle==null;
      bool resizable=window.ResizeMode==ResizeMode.CanResize||window.ResizeMode==ResizeMode.CanResizeWithGrip;
      window.WindowStyle=WindowStyle.None;
      window.SetResourceReference(Window.IconProperty,"SkinIcon");
      window.UseLayoutRounding=true;
      TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
      var radius=new CornerRadius(12);
      WindowChrome.SetWindowChrome(window,new WindowChrome{
        CaptionHeight=compact?50:64,ResizeBorderThickness=new Thickness(resizable?6:0),
        GlassFrameThickness=new Thickness(0),CornerRadius=radius,UseAeroCaptionButtons=false
      });
      var layout=new DockPanel();
      window.Content=new Border{BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,
        Background=SkinUI.Paper,CornerRadius=radius,Child=layout};
      var header=new DockPanel{Margin=new Thickness(16,10,9,10)};
      var rule=new Border{BorderBrush=SkinUI.Border,BorderThickness=new Thickness(0,0,0,1),Child=header};
      DockPanel.SetDock(rule,Dock.Top);layout.Children.Add(rule);layout.Children.Add(body);

      var controls=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
      WindowChrome.SetIsHitTestVisibleInChrome(controls,true);
      DockPanel.SetDock(controls,Dock.Right);header.Children.Add(controls);
      void Icon(string name,string glyph,Action click){
        var button=new Button{Content=glyph,ToolTip=name,Margin=new Thickness(2,0,2,0),
          Style=Application.Current.MainWindow?.TryFindResource("icon") as Style};
        AutomationProperties.SetName(button,name);
        button.Click+=(s,e)=>click();
        controls.Children.Add(button);
      }
      if(!compact)Icon("最小化","\uE921",()=>window.WindowState=WindowState.Minimized);
      Icon("关闭","\uE8BB",window.Close);
      if(actions!=null){
        WindowChrome.SetIsHitTestVisibleInChrome(actions,true);
        // Keep the caption and window controls usable on small work areas.
        DockPanel.SetDock(actions,window.Width<580?Dock.Bottom:Dock.Right);
        if(window.Width<580)actions.Margin=new Thickness(0,7,0,0);
        header.Children.Add(actions);
      }
      header.Children.Add(SkinUI.Mascot(compact?32:42,11));
      var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
      header.Children.Add(labels);
      var row=new DockPanel{HorizontalAlignment=HorizontalAlignment.Left};
      labels.Children.Add(row);
      if(badge!=null){
        var chip=new Border{Background=SkinUI.SuccessSurface,CornerRadius=new CornerRadius(7),
          Padding=new Thickness(8,2,8,2),Margin=new Thickness(10,1,0,1),Child=badge};
        DockPanel.SetDock(chip,Dock.Right);row.Children.Add(chip);
      }
      row.Children.Add(new TextBlock{Text=title,FontSize=17,FontWeight=FontWeights.SemiBold,
        Foreground=SkinUI.Ink,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center});
      if(subtitle!=null){
        subtitle.TextWrapping=TextWrapping.NoWrap;
        subtitle.TextTrimming=TextTrimming.CharacterEllipsis;
        subtitle.Margin=new Thickness(0,3,8,0);
        labels.Children.Add(subtitle);
      }
    }
  }
}
