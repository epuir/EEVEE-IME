using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // Work only on the captured WebView. Keep the selection in source pixels
  // so resize, letterboxing and per-monitor scaling never change the crop.
  internal sealed class TaskWebCrop:Grid {
    readonly Action<AttachedPicture> done;
    readonly Surface surface=new Surface();
    readonly Button add,clear;
    readonly TextBlock hint=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0),
      TextWrapping=TextWrapping.Wrap,FontSize=13,Foreground=SkinUI.Ink};

    internal TaskWebCrop(Action<AttachedPicture> done){
      this.done=done;
      Visibility=Visibility.Collapsed;Background=SkinUI.Paper;Focusable=true;
      KeyboardNavigation.SetTabNavigation(this,KeyboardNavigationMode.Cycle);
      RowDefinitions.Add(new RowDefinition());
      RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
      Children.Add(new Border{BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,Child=surface});
      var bar=new DockPanel{Margin=new Thickness(0,6,-3,0)};
      SetRow(bar,1);Children.Add(bar);
      add=StitchWindow.Chip("TaskWebCropAdd","添加到预览","添加框选区域，勾选后才能保存",Accept);
      add.Background=SkinUI.Selected;
      clear=StitchWindow.Chip("TaskWebCropClear","重选","清除选区，重新框选",()=>{surface.Clear();Focus();});
      var cancel=StitchWindow.Chip("TaskWebCropCancel","取消","放弃框选并返回（Esc）",()=>Finish(null));
      foreach(var button in new[]{add,cancel,clear}){
        DockPanel.SetDock(button,Dock.Right);bar.Children.Add(button);
      }
      bar.Children.Add(hint);
      surface.Changed=()=>{
        var r=surface.Region;
        bool ready=!r.IsEmpty;
        clear.IsEnabled=add.IsEnabled=ready;
        hint.Text=ready?r.Width+" × "+r.Height+" 像素   ·   可重新拖动框选":"拖动框选网页上的图片，按 Esc 取消。";
      };
      surface.MouseLeftButtonDown+=(s,e)=>Focus();
      PreviewKeyDown+=(s,e)=>{
        if(e.Key==Key.Escape){e.Handled=true;Finish(null);}
        else if(e.Key==Key.Enter&&IsKeyboardFocused){e.Handled=true;Accept();}
      };
    }
    internal void Begin(BitmapSource bitmap){
      surface.Source=bitmap??throw new ArgumentNullException(nameof(bitmap));
      surface.Clear();
      Visibility=Visibility.Visible;
      Focus();
    }
    internal void Reset(){
      Visibility=Visibility.Collapsed;
      surface.Source=null;surface.Clear();
    }
    void Finish(AttachedPicture picture){
      if(surface.Source==null)return;
      Reset();done(picture);
    }
    void Accept(){
      if(surface.Source==null||surface.Region.IsEmpty||surface.IsMouseCaptured)return;
      AttachedPicture picture;
      try{picture=AttachedPicture.FromBitmap(new CroppedBitmap(surface.Source,surface.Region));}
      catch(Exception){hint.Text="图片处理失败，请框选小一些的区域。";return;}
      Finish(picture);
    }
#if CHECK
    internal void TestSelect(Rect pixels)=>surface.Select(pixels);
#endif

    sealed class Surface:FrameworkElement {
      readonly Brush shade=new SolidColorBrush(Color.FromArgb(112,16,21,33));
      readonly Pen outer=new Pen(Brushes.White,4),inner=new Pen(SkinUI.Accent,2);
      internal BitmapSource Source;
      internal Action Changed;
      internal Int32Rect Region{get;private set;}
      Point start;
      internal Surface(){
        ClipToBounds=true;Cursor=Cursors.Cross;
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        MouseLeftButtonDown+=(s,e)=>{
          var p=e.GetPosition(this);
          if(Source==null||!Bounds().Contains(p))return;
          start=ToPixels(p);
          Clear();CaptureMouse();
        };
        MouseMove+=(s,e)=>{
          if(IsMouseCaptured&&Source!=null)Select(new Rect(start,ToPixels(e.GetPosition(this))));
        };
        MouseLeftButtonUp+=(s,e)=>{
          if(!IsMouseCaptured)return;
          if(Source!=null)Select(new Rect(start,ToPixels(e.GetPosition(this))));
          ReleaseMouseCapture();
        };
      }
      Rect Bounds(){
        double scale=Math.Min(ActualWidth/Source.PixelWidth,ActualHeight/Source.PixelHeight);
        double w=scale*Source.PixelWidth,h=scale*Source.PixelHeight;
        return new Rect((ActualWidth-w)/2,(ActualHeight-h)/2,w,h);
      }
      Point ToPixels(Point point){
        var r=Bounds();
        if(r.Width<=0||r.Height<=0)return start;
        return new Point((point.X-r.X)*Source.PixelWidth/r.Width,(point.Y-r.Y)*Source.PixelHeight/r.Height);
      }
      internal void Clear(){
        if(IsMouseCaptured)ReleaseMouseCapture();
        Region=Int32Rect.Empty;InvalidateVisual();Changed();
      }
      internal void Select(Rect pixels){
        if(Source==null)return;
        pixels.Intersect(new Rect(0,0,Source.PixelWidth,Source.PixelHeight));
        if(pixels.IsEmpty||pixels.Width<2||pixels.Height<2)Region=Int32Rect.Empty;
        else{
          int x=(int)Math.Floor(pixels.X),y=(int)Math.Floor(pixels.Y);
          int right=Math.Min(Source.PixelWidth,(int)Math.Ceiling(pixels.Right));
          int bottom=Math.Min(Source.PixelHeight,(int)Math.Ceiling(pixels.Bottom));
          Region=new Int32Rect(x,y,right-x,bottom-y);
        }
        InvalidateVisual();Changed();
      }
      protected override void OnRender(DrawingContext dc){
        dc.DrawRectangle(SkinUI.Wash,null,new Rect(RenderSize));
        if(Source==null)return;
        var r=Bounds();
        dc.DrawImage(Source,r);
        if(Region.IsEmpty)return;
        double scale=r.Width/Source.PixelWidth;
        var selected=new Rect(r.Left+Region.X*scale,r.Top+Region.Y*scale,Region.Width*scale,Region.Height*scale);
        var mask=new GeometryGroup{FillRule=FillRule.EvenOdd};
        mask.Children.Add(new RectangleGeometry(r));
        mask.Children.Add(new RectangleGeometry(selected));
        dc.DrawGeometry(shade,null,mask);
        dc.DrawRectangle(null,outer,selected);
        dc.DrawRectangle(null,inner,selected);
      }
    }
  }
}
