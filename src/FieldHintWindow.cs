using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Pixel=System.Drawing.Point;
using Area=System.Drawing.Rectangle;
using Screen=System.Windows.Forms.Screen;

namespace EeveeIme {
  internal sealed class FieldHintWindow:Window {
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetStyle(IntPtr h,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetStyle(IntPtr h,int index,IntPtr value);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,uint flags);
    const long Passive=0x08000000|0x80|0x20; // NOACTIVATE | TOOLWINDOW | TRANSPARENT
    readonly TextBlock title=new TextBlock{FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=SkinUI.Accent};
    readonly TextBlock detail=new TextBlock{FontSize=13,Foreground=SkinUI.Ink,TextWrapping=TextWrapping.Wrap,MaxWidth=249,Margin=new Thickness(0,2,0,0)};
    readonly IntPtr handle;
    Action open;
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Pixel p);
    internal bool OverButton(Pixel p)=>open!=null&&IsVisible&&WindowFromPoint(p)==handle;
    internal bool ClickThrough=>(GetStyle(handle,-20).ToInt64()&Passive)==Passive;
    internal FieldHintWindow(){
      Title="EEVEE · 输入提示";
      WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;SizeToContent=SizeToContent.WidthAndHeight;
      ShowActivated=false;ShowInTaskbar=false;Focusable=false;IsHitTestVisible=false;Topmost=true;
      AllowsTransparency=true;Background=Brushes.Transparent;UseLayoutRounding=true;
      FontFamily=new FontFamily("Microsoft YaHei UI");
      var line=new DockPanel{LastChildFill=true};
      var icon=SkinUI.Mascot(27,9);
      RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
      line.Children.Add(icon);
      var text=new StackPanel();
      text.Children.Add(title);text.Children.Add(detail);line.Children.Add(text);
      Content=new Border{Child=line,Padding=new Thickness(11,7,12,8),CornerRadius=new CornerRadius(11),
        Background=SkinUI.Paper,BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border};
      handle=new WindowInteropHelper(this).EnsureHandle();
      SetStyle(handle,-20,new IntPtr(GetStyle(handle,-20).ToInt64()|Passive));
      PreviewMouseLeftButtonDown+=(s,e)=>{
        if(open==null)return;
        e.Handled=true;
        var action=open;Clear();action();
      };
    }
    internal static Pixel Place(Area screen,Rect field,Pixel click,int width,int height,double scale){
      int gap=(int)Math.Ceiling(scale*7);
      int top=(int)Math.Floor(field.Top),bottom=(int)Math.Ceiling(field.Bottom);
      if(field.Height>scale*96){top=click.Y-(int)(14*scale);bottom=click.Y+(int)(14*scale);}
      int left=Math.Max((int)field.Left,click.X-(int)(22*scale));
      int y=bottom+gap+height<=screen.Bottom-gap?bottom+gap:top-height-gap;
      return new Pixel(Math.Max(screen.Left+gap,Math.Min(left,screen.Right-gap-width)),
        Math.Max(screen.Top+gap,Math.Min(y,screen.Bottom-gap-height)));
    }
    internal void Present(FieldHint hint,Rect field,Pixel click){
      title.Text=hint.Title;detail.Text=hint.Detail;
      PlaceHint(field,click,null);
    }
    internal void Offer(Rect field,string shortcut,Action activate){
      title.Text="兼容输入   ›";
      detail.Text="拼音和 AI 指令    "+shortcut;
      PlaceHint(field,new Pixel((int)field.Left,(int)(field.Top+field.Height/2)),activate);
    }
    void PlaceHint(Rect field,Pixel click,Action activate){
      bool button=activate!=null;
      open=activate;
      IsHitTestVisible=button;
      Cursor=button?System.Windows.Input.Cursors.Hand:null;
      var style=GetStyle(handle,-20).ToInt64()|Passive;
      SetStyle(handle,-20,new IntPtr(button?style&~0x20L:style));
      var screen=Screen.FromPoint(click).WorkingArea;
      // Move onto the target monitor before measuring. UIA and SetWindowPos
      // use physical screen pixels, WPF layout uses monitor-dependent DIPs.
      Opacity=0;
      const uint moveOnly=0x15; // NOSIZE | NOZORDER | NOACTIVATE
      SetWindowPos(handle,IntPtr.Zero,click.X,click.Y,0,0,moveOnly);
      Show();UpdateLayout();
      var applied=GetStyle(handle,-20).ToInt64();
      if((applied&0x08000080)!=0x08000080||ClickThrough==button){Clear();return;}
      var scale=VisualTreeHelper.GetDpi(this);
      var pt=Place(screen,field,click,(int)Math.Ceiling(ActualWidth*scale.DpiScaleX),
        (int)Math.Ceiling(ActualHeight*scale.DpiScaleY),scale.DpiScaleX);
      if(!SetWindowPos(handle,IntPtr.Zero,pt.X,pt.Y,0,0,moveOnly)){Hide();return;}
      Opacity=1;
    }
    internal void Clear(){Hide();open=null;title.Text=detail.Text="";}
  }
}
