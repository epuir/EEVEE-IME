using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;

namespace EeveeIme {
  // Normalized to the source window (0..10000). No desktop coordinates or
  // control values leave the PC. A collapsed selection is a valid caret.
  internal sealed class FocusBox {
    readonly int l,t,r,b;
    FocusBox(int left,int top,int right,int bottom){l=left;t=top;r=right;b=bottom;}
    internal static FocusBox Make(int l,int t,int r,int b){
      if(l<0||t<0||r<l||b<=t||r>10000||b>10000||b-t>4500)return null;
      return new FocusBox(l,t,r,b);
    }
    internal static FocusBox Parse(string raw){
      if(string.IsNullOrEmpty(raw)||raw.Length>23)return null;
      var parts=raw.Split(',');
      if(parts.Length!=4)return null;
      var n=new int[4];
      for(int i=0;i<4;i++)if(!int.TryParse(parts[i],NumberStyles.None,CultureInfo.InvariantCulture,out n[i]))return null;
      return Make(n[0],n[1],n[2],n[3]);
    }
    internal string Hint=>string.Format(CultureInfo.InvariantCulture,
      "原输入位置在整窗图的左上 ({0:0.##}%, {1:0.##}%) 至右下 ({2:0.##}%, {3:0.##}%)，坐标从左、上边缘起算。",l/100.0,t/100.0,r/100.0,b/100.0);
    internal Rectangle Pixels(int width,int height){
      int x=Math.Min(width-1,(int)Math.Round(l*width/10000.0));
      int y=Math.Min(height-1,(int)Math.Round(t*height/10000.0));
      return Rectangle.FromLTRB(x,y,Math.Max(x+1,(int)Math.Round(r*width/10000.0)),
        Math.Max(y+1,(int)Math.Round(b*height/10000.0)));
    }
    // Derive the detail from the *same* encoded frame. No second capture,
    // no overlays in the original, no files. Mark the margins, never the text.
    internal byte[] Detail(byte[] jpeg){
      if(jpeg==null||jpeg.Length>2*1024*1024-16384)return null;
      try{
        using(var data=new MemoryStream(jpeg,false))
        using(var bitmap=new Bitmap(data)){
          var focus=Pixels(bitmap.Width,bitmap.Height);
          int w=Math.Min(bitmap.Width,Math.Max(720,focus.Width+320));
          int h=Math.Min(bitmap.Height,Math.Max(320,focus.Height+240));
          int x=Math.Min(bitmap.Width-w,Math.Max(0,focus.Left+(focus.Width-w)/2));
          int y=Math.Min(bitmap.Height-h,Math.Max(0,focus.Top+(focus.Height-h)/2));
          double zoom=Math.Min(2.0,Math.Min(1440.0/w,760.0/h));
          using(var image=new Bitmap((int)Math.Ceiling(w*zoom),(int)Math.Ceiling(h*zoom))){
            using(var g=Graphics.FromImage(image)){
              g.InterpolationMode=InterpolationMode.HighQualityBicubic;
              g.DrawImage(bitmap,new Rectangle(0,0,image.Width,image.Height),new Rectangle(x,y,w,h),GraphicsUnit.Pixel);
              var rect=Rectangle.FromLTRB((int)((focus.Left-x)*zoom)-6,(int)((focus.Top-y)*zoom)-6,
                (int)((focus.Right-x)*zoom)+6,(int)((focus.Bottom-y)*zoom)+6);
              using(var edge=new Pen(Color.Black,6))
              using(var line=new Pen(Color.FromArgb(255,60,168),3)){
                g.DrawRectangle(edge,rect);
                g.DrawRectangle(line,rect);
              }
            }
            var detail=WindowShot.Encode(image);
            return detail!=null&&detail.Length+jpeg.Length<=2*1024*1024?detail:null;
          }
        }
      }catch{return null;}
    }
  }

  internal sealed partial class WindowShot {
    internal FocusBox Selection=>target.Selection;
    // Keep the placement anchor on this PC even for a text-only command.
    internal System.Drawing.Point? Placement(){
      if(Selection==null||!GetWindowRect(target.Window,out var rect)||rect.right<=rect.left||rect.bottom<=rect.top)return null;
      var field=Selection.Pixels(rect.right-rect.left,rect.bottom-rect.top);
      return new System.Drawing.Point(rect.left+field.Left,rect.top+field.Top);
    }
    internal void SetSelection(string value){target.Selection=FocusBox.Parse(value);}
    internal static FocusBox Relative(IntPtr hwnd,System.Windows.Rect area){
      if(area.IsEmpty||area.Height<=0||!GetWindowRect(hwnd,out var win)||
         win.right<=win.left||win.bottom<=win.top||area.Left<win.left||area.Top<win.top||
         area.Right>win.right||area.Bottom>win.bottom)return null;
      int X(double p)=>(int)Math.Round((p-win.left)*10000/(win.right-win.left));
      int Y(double p)=>(int)Math.Round((p-win.top)*10000/(win.bottom-win.top));
      return FocusBox.Make(X(area.Left),Y(area.Top),X(area.Right),Y(area.Bottom));
    }
  }
}
